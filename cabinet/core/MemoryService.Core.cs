using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace MemoryBridge.Service;

public sealed class ServiceOptions
{
    public string Profile { get; set; } = "";
    public string Root { get; set; } = "";
    public IClock Clock { get; set; } = new SystemClock();
    public TimeSpan RebuildDelay { get; set; } = TimeSpan.Zero;
    public TimeSpan PreviewLifetime { get; set; } = TimeSpan.FromMinutes(2);
    public TimeSpan GrantPreviewLifetime { get; set; } = TimeSpan.FromMinutes(2);
    public TimeSpan PurgeConfirmationLifetime { get; set; } = TimeSpan.FromMinutes(2);
    public TimeSpan PairingLifetime { get; set; } = TimeSpan.FromMinutes(2);
    public bool AllowInProcessTestAdapter { get; init; }
    public bool PruneAuditOnStart { get; set; } = true;
}

public enum ConnectionRole
{
    Unauthenticated,
    PairingPending,
    Desktop,
    Adapter,
}

public sealed class ConnectionContext
{
    public string ConnectionId { get; set; } = Guid.NewGuid().ToString("N");
    public ConnectionRole Role { get; set; } = ConnectionRole.Unauthenticated;
    public string? ClientId { get; set; }
    public string? PairingId { get; set; }
    internal Func<bool>? VerifyLaunch { get; set; }
    public bool Closed { get; set; }

    public string Actor => Role == ConnectionRole.Adapter ? "adapter:" + ClientId : "desktop";
}

public sealed class PeerProcessInfo
{
    public string ExePath { get; set; } = "";
    public string ExeSha256 { get; set; } = "";
    public int ProcessId { get; init; }
    public long StartTicks { get; init; }
    public string ParentExe { get; set; } = "";
    public string ParentSha256 { get; set; } = "";
    public string? Instance { get; set; }

    internal bool ValidLaunch(string instance, bool allowTest) =>
        !string.IsNullOrWhiteSpace(ParentExe) && ParentSha256.Length == 64 &&
        (Instance == instance || (allowTest && ProcessId == Environment.ProcessId));

    internal bool StillRunning()
    {
        var live = ProcessIdentity.ForProcess(ProcessId);
        return live != null && live.StartTicks == StartTicks && live.ExePath == ExePath &&
               live.ExeSha256 == ExeSha256 && live.ParentExe == ParentExe &&
               live.ParentSha256 == ParentSha256 && live.Instance == Instance;
    }
}

public sealed class PreviewSession
{
    public string PreviewId { get; set; } = "";
    public string ConnectionId { get; set; } = "";
    public string Ref { get; set; } = "";
    public string MemoryId { get; set; } = "";
    public int Version { get; set; }
    public string UpdatedAt { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public bool Checked { get; set; }
    public bool OriginCurrent { get; set; }
}

public sealed class GrantPreviewSession
{
    public string PreviewId { get; set; } = "";
    public string ConnectionId { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string Capability { get; set; } = "";
    public ScopeData Scope { get; set; } = new();
    public int MaxResults { get; set; }
    public bool AllowSensitive { get; set; }
    public string? ExpiresAt { get; set; }
    public DateTimeOffset CreatedAbs { get; set; }
    public DateTimeOffset ExpiresAbs { get; set; }
    public string? ExistingGrantId { get; set; }
    public string? ExistingGrantCreatedAt { get; set; }
    public string? ExistingGrantRevokedAt { get; set; }
    public string? ExistingGrantReplacedAt { get; set; }
    public List<string> EligibleRefs { get; set; } = new();
}

public sealed class PurgeConfirmation
{
    public string ConfirmationId { get; set; } = "";
    public string ConnectionId { get; set; } = "";
    public string Ref { get; set; } = "";
    public string MemoryId { get; set; } = "";
    public int Version { get; set; }
    public string UpdatedAt { get; set; } = "";
    public int VersionCount { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed partial class MemoryService : IDisposable
{
    public ServiceOptions Options { get; }
    public string Profile => Options.Profile;
    public string Root => Options.Root;
    public PolicyStore Policy { get; }
    public IndexStore Index { get; }
    public AuditLog Audit { get; }
    public string EntriesDir => Path.Combine(Root, "entries");
    public string HistoryDir => Path.Combine(Root, "history");
    public string InboxDir => Path.Combine(Root, "inbox");
    public string LogsDir => Path.Combine(Root, "logs");
    public string CacheDir => Path.Combine(Root, "cache");
    public string TmpDir => Path.Combine(Root, "tmp");
    public string QuarantineDir => Path.Combine(Root, "quarantine");
    public string BackupsDir => Path.Combine(Root, "backups");

    private readonly object _gate = new();
    private volatile bool _maintenance;
    private volatile string _indexState = "ready";
    private volatile string? _maintenanceReason;
    private readonly Dictionary<string, PreviewSession> _previews = new();
    private readonly Dictionary<string, GrantPreviewSession> _grantPreviews = new();
    private readonly Dictionary<string, PurgeConfirmation> _purgeConfirmations = new();
    private FileStream? _instanceLock;

    private static readonly HashSet<string> OwnerMethods = new()
    {
        "collection.create", "memory.create", "memory.update", "memory.confirm", "memory.set_sharing",
        "clients.list", "library.get", "library.search", "library.preview", "preview.check", "preview.finish", "preview.cancel",
        "grant.preview", "grant.save", "grant.revoke", "status.get", "history.list",
        "purge.prepare", "purge.commit", "purge.retry", "index.rebuild", "pairing.approve",
    };

    private static readonly HashSet<string> ReconcileBefore = new()
    {
        "library.get", "library.search", "library.preview", "memory.search", "memory.confirm", "memory.set_sharing",
        "memory.update", "grant.preview", "grant.save", "purge.prepare", "purge.commit", "purge.retry",
        "preview.check", "preview.finish",
    };

    public MemoryService(ServiceOptions options)
    {
        Options = options;
        foreach (var dir in new[] { Root, EntriesDir, HistoryDir, InboxDir, LogsDir, CacheDir, TmpDir, QuarantineDir, BackupsDir })
            Directory.CreateDirectory(dir);
        Policy = new PolicyStore(Root);
        Policy.Initialize();
        try
        {
            _instanceLock = new FileStream(Path.Combine(Root, ".instance.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw new InvalidOperationException("INSTANCE_LOCKED");
        }
        Index = new IndexStore(Root);
        Index.EnsureSchema();
        var salt = Policy.MetaGet("query_salt") ?? throw new InvalidOperationException("missing salt");
        Audit = new AuditLog(LogsDir, Options.Clock, salt);
        if (Options.PruneAuditOnStart) Audit.Prune();
        lock (_gate)
        {
            EnsureReconciled();
        }
    }

    public bool IsMaintenance => _maintenance;
    public string IndexState => _indexState;
    public string? MaintenanceReason => _maintenanceReason;

    public void Dispose()
    {
        try { _instanceLock?.Dispose(); } catch { }
        _instanceLock = null;
    }

    // ---------- dispatch ----------
    public JsonObject HandleRequest(ConnectionContext ctx, string requestId, string method, JsonObject parameters)
    {
        var started = _clockNow();
        if (_maintenance && method != "status.get")
        {
            return Error(requestId, ResultCodes.LocalServiceUnavailable);
        }
        if (method == "index.rebuild")
        {
            return HandleIndexRebuild(ctx, requestId, parameters);
        }
        lock (_gate)
        {
            if (_maintenance && method != "status.get") return Error(requestId, ResultCodes.LocalServiceUnavailable);
            try
            {
                if (method == "memory.search")
                {
                    if (ctx.Role != ConnectionRole.Adapter)
                    {
                        AuditEvent("desktop", requestId, "deny", ResultCodes.DeniedCapability, started);
                        return Error(requestId, ResultCodes.DeniedCapability);
                    }
                    if (ReconcileBefore.Contains(method)) EnsureReconciled();
                    return HandleMemorySearch(ctx, requestId, parameters);
                }
                if (method == "pairing.begin")
                {
                    if (ctx.Role != ConnectionRole.Unauthenticated) throw new ProtocolException(ResultCodes.InvalidParams);
                    return Error(requestId, ResultCodes.InvalidParams);
                }
                if (method == "pairing.status")
                {
                    if (ctx.Role != ConnectionRole.PairingPending || ctx.PairingId is null)
                        throw new ProtocolException(ResultCodes.PairingUnknown);
                    return HandlePairingStatus(ctx, requestId, parameters);
                }
                if (OwnerMethods.Contains(method))
                {
                    if (ctx.Role != ConnectionRole.Desktop)
                    {
                        if (method == "pairing.approve") throw new ProtocolException(ResultCodes.InvalidParams);
                        AuditEvent(ctx.Role == ConnectionRole.Adapter ? "adapter:" + ctx.ClientId : "service", requestId, "deny",
                            ResultCodes.DeniedCapability, started, clientId: ctx.ClientId);
                        return Error(requestId, ResultCodes.DeniedCapability);
                    }
                    if (ReconcileBefore.Contains(method)) EnsureReconciled();
                    JsonObject result = method switch
                    {
                        "collection.create" => HandleCollectionCreate(requestId, parameters),
                        "memory.create" => HandleMemoryCreate(requestId, parameters),
                        "memory.update" => HandleMemoryUpdate(requestId, parameters),
                        "memory.confirm" => HandleMemoryConfirm(requestId, parameters),
                        "memory.set_sharing" => HandleMemorySetSharing(requestId, parameters),
                        "clients.list" => HandleClientsList(requestId, parameters),
                        "library.get" => HandleLibraryGet(requestId, parameters),
                        "library.search" => HandleLibrarySearch(requestId, parameters),
                        "library.preview" => HandleLibraryPreview(ctx, requestId, parameters),
                        "preview.check" => HandlePreviewCheck(ctx, requestId, parameters),
                        "preview.finish" => HandlePreviewFinish(ctx, requestId, parameters),
                        "preview.cancel" => HandlePreviewCancel(ctx, requestId, parameters),
                        "grant.preview" => HandleGrantPreview(ctx, requestId, parameters),
                        "grant.save" => HandleGrantSave(ctx, requestId, parameters),
                        "grant.revoke" => HandleGrantRevoke(requestId, parameters),
                        "status.get" => HandleStatusGet(requestId, parameters),
                        "history.list" => HandleHistoryList(requestId, parameters),
                        "purge.prepare" => HandlePurgePrepare(ctx, requestId, parameters),
                        "purge.commit" => HandlePurgeCommit(ctx, requestId, parameters),
                        "purge.retry" => HandlePurgeRetry(requestId, parameters),
                        "pairing.approve" => HandlePairingApprove(ctx, requestId, parameters),
                        _ => throw new ProtocolException(ResultCodes.InvalidParams),
                    };
                    return result;
                }
                return Error(requestId, ResultCodes.InvalidParams);
            }
            catch (ProtocolException pe)
            {
                return Error(requestId, pe.Code);
            }
            catch (Exception ex)
            {
                // Never expose or log exception message text.
                AuditEvent(ctx.Role == ConnectionRole.Adapter ? "adapter:" + ctx.ClientId : "desktop", requestId,
                    SafeAction(method), ErrorSanitizer.CodeOf(ex), started, clientId: ctx.ClientId);
                return Error(requestId, ResultCodes.InternalError);
            }
        }
    }

    private DateTimeOffset _clockNow() => Options.Clock.Now;

    private static string SafeAction(string method) => method switch
    {
        "memory.search" => "search",
        _ when method.StartsWith("grant.", StringComparison.Ordinal) => "grant",
        _ when method.StartsWith("purge.", StringComparison.Ordinal) => "purge",
        _ => "save",
    };

    public static JsonObject Ok(string requestId, string code, JsonObject? data = null)
    {
        return new JsonObject
        {
            ["v"] = Protocol.Version,
            ["request_id"] = requestId,
            ["code"] = code,
            ["data"] = data ?? new JsonObject(),
        };
    }

    public static JsonObject Error(string requestId, string code) => Ok(requestId, code, new JsonObject());

    public void OnDisconnected(ConnectionContext ctx)
    {
        ctx.Closed = true;
        lock (_gate)
        {
            foreach (var id in _previews.Where(kv => kv.Value.ConnectionId == ctx.ConnectionId).Select(kv => kv.Key).ToList())
                _previews.Remove(id);
            foreach (var id in _grantPreviews.Where(kv => kv.Value.ConnectionId == ctx.ConnectionId).Select(kv => kv.Key).ToList())
                _grantPreviews.Remove(id);
            foreach (var id in _purgeConfirmations.Where(kv => kv.Value.ConnectionId == ctx.ConnectionId).Select(kv => kv.Key).ToList())
                _purgeConfirmations.Remove(id);
        }
    }

    // ---------- audit helpers ----------
    private void AuditEvent(string actor, string requestId, string action, string resultCode, DateTimeOffset started,
        List<string>? memoryIds = null, string? queryHash = null, int? queryLength = null, int? count = null,
        JsonObject? target = null, string? clientId = null, string? capability = null, string? grantId = null)
    {
        Audit.Append(new AuditEvent
        {
            EventId = IdGenerator.NewOpaqueId("evt", 8),
            OccurredAt = FieldRules.FormatTime(Options.Clock.Now),
            Actor = actor,
            RequestId = requestId,
            Action = action,
            MemoryIds = memoryIds ?? new List<string>(),
            ResultCode = resultCode,
            QueryHash = queryHash,
            QueryLength = queryLength,
            Count = count,
            DurationMs = Math.Max(0, (long)(Options.Clock.Now - started).TotalMilliseconds),
            Target = target,
            ClientId = clientId,
            Capability = capability,
            GrantId = grantId,
        });
    }

    // ---------- file helpers ----------
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static void WriteFileAtomic(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var bytes = Utf8NoBom.GetBytes(content);
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            File.Move(tmp, path, true);
        }
        finally
        {
            if (File.Exists(tmp))
            {
                try { File.Delete(tmp); } catch { /* best effort */ }
            }
        }
    }

    public string CurrentFilePath(EntryMeta meta)
    {
        FieldRules.TryParseTime(meta.CreatedAt, out var created);
        return Path.Combine(EntriesDir, created.ToString("yyyy", CultureInfo.InvariantCulture),
            created.ToString("MM", CultureInfo.InvariantCulture), meta.Id + ".md");
    }

    public string HistoryFilePath(string memoryId, int version) =>
        Path.Combine(HistoryDir, memoryId, "v" + version.ToString(CultureInfo.InvariantCulture) + ".md");

    private string NextUpdatedAt(string? previousUpdatedAt)
    {
        var now = Options.Clock.Now;
        if (FieldRules.TryParseTime(previousUpdatedAt, out var prev) && now.ToUnixTimeMilliseconds() <= prev.ToUnixTimeMilliseconds())
        {
            var delta = prev.UtcDateTime - now.UtcDateTime + TimeSpan.FromMilliseconds(1);
            now = now.Add(delta);
        }
        return FieldRules.FormatTime(now);
    }

    private static EntryStateRecord MakeState(EntryDocument doc, bool current, string state)
    {
        return new EntryStateRecord
        {
            MemoryId = doc.Meta.Id,
            Version = doc.Meta.Version,
            IsCurrent = current,
            State = state,
            BodySha256 = Hashing.Sha256Hex(doc.Body),
            MetaJson = MetaJson.Serialize(doc.Meta),
            UpdatedAt = doc.Meta.UpdatedAt,
            Lifecycle = doc.Meta.Lifecycle,
        };
    }

    private EntryDocument ReadCurrentDocument(EntryStateRecord state)
    {
        var meta = state.Meta();
        var path = CurrentFilePath(meta);
        if (!File.Exists(path)) throw new ProtocolException(ResultCodes.StateConflict);
        if (!MarkdownFormat.TryParse(File.ReadAllText(path, Utf8NoBom), out var doc, out _) || doc is null)
            throw new ProtocolException(ResultCodes.StateConflict);
        if (doc.Meta.Id != state.MemoryId || doc.Meta.Version != state.Version ||
            doc.Meta.ContentHash != Hashing.ContentHash(doc.Body) || !MetaJson.Same(doc.Meta, meta))
            throw new ProtocolException(ResultCodes.StateConflict);
        return doc;
    }

    private bool TryReadVersionDocument(string memoryId, int version, out EntryDocument? doc)
    {
        doc = null;
        var state = Policy.GetEntryState(memoryId, version);
        if (state is null) return false;
        string path;
        if (state.IsCurrent && state.State == "ok") path = CurrentFilePath(state.Meta());
        else path = HistoryFilePath(memoryId, version);
        if (!File.Exists(path)) return false;
        if (!MarkdownFormat.TryParse(File.ReadAllText(path, Utf8NoBom), out var parsed, out _) || parsed is null) return false;
        if (parsed.Meta.Id != memoryId || parsed.Meta.Version != version) return false;
        if (parsed.Meta.ContentHash != Hashing.ContentHash(parsed.Body)) return false;
        doc = parsed;
        return true;
    }

    // ---------- reconciliation: external edits never become shareable ----------
    public void EnsureReconciled()
    {
        var manifest = Policy.ListAllEntryStates();
        var currentById = manifest.Where(s => s.IsCurrent).ToDictionary(s => s.MemoryId);
        var deletions = Policy.ListDeletions().Select(d => d.MemoryId).ToHashSet();
        var indexEntries = Index.LoadAllEntries().ToDictionary(e => e.MemoryId, e => e);
        var seenCurrent = new HashSet<string>();
        var dirtyIndexIds = new HashSet<string>();
        var changed = false;

        // 1. deletion markers always win (e.g. after restoring an old backup copy)
        foreach (var id in deletions)
        {
            var files = Directory.Exists(EntriesDir)
                ? Directory.GetFiles(EntriesDir, id + ".md", SearchOption.AllDirectories)
                : Array.Empty<string>();
            foreach (var f in files)
            {
                QuarantineFile(f, "deleted_marker");
                changed = true;
            }
            var hdir = Path.Combine(HistoryDir, id);
            if (Directory.Exists(hdir))
            {
                Directory.Delete(hdir, true);
                changed = true;
            }
            if (indexEntries.ContainsKey(id)) dirtyIndexIds.Add(id);
            if (manifest.Any(s => s.MemoryId == id))
            {
                Policy.DeleteEntryStates(id);
                changed = true;
            }
        }

        // 2. scan current version files
        var entryFiles = Directory.Exists(EntriesDir)
            ? Directory.GetFiles(EntriesDir, "*.md", SearchOption.AllDirectories)
            : Array.Empty<string>();
        foreach (var file in entryFiles.OrderBy(f => f, StringComparer.Ordinal))
        {
            var fileName = Path.GetFileNameWithoutExtension(file);
            string text;
            try { text = File.ReadAllText(file, Utf8NoBom); }
            catch (IOException) { continue; }
            bool parsed = MarkdownFormat.TryParse(text, out var doc, out _);
            currentById.TryGetValue(fileName, out var expected);

            if (!parsed || doc is null)
            {
                QuarantineFile(file, "invalid_format");
                SuspendTracked(expected, indexEntries, dirtyIndexIds, fileName);
                changed = true;
                continue;
            }
            if (fileName != doc.Meta.Id)
            {
                QuarantineFile(file, "id_mismatch");
                if (expected is not null) SuspendTracked(expected, indexEntries, dirtyIndexIds, fileName);
                if (currentById.TryGetValue(doc.Meta.Id, out var other)) SuspendTracked(other, indexEntries, dirtyIndexIds, doc.Meta.Id);
                changed = true;
                continue;
            }
            if (expected is null || doc.Meta.Version != expected.Version)
            {
                // Untracked file, or version number tampered outside the service.
                QuarantineFile(file, expected is null ? "untracked" : "version_mismatch");
                if (expected is not null) SuspendTracked(expected, indexEntries, dirtyIndexIds, fileName);
                changed = true;
                continue;
            }

            seenCurrent.Add(doc.Meta.Id);
            var expectedMeta = expected.Meta();
            var bodySha = Hashing.Sha256Hex(doc.Body);
            var computed = "sha256:" + bodySha;
            bool matchesManifest = MetaJson.Same(doc.Meta, expectedMeta) && doc.Meta.ContentHash == computed &&
                                   bodySha == expected.BodySha256;
            if (!matchesManifest)
            {
                HandleExternalEdit(expected, expectedMeta, doc, computed, indexEntries, dirtyIndexIds);
                changed = true;
                continue;
            }
            if (expected.State != "ok")
            {
                if (indexEntries.ContainsKey(expected.MemoryId)) dirtyIndexIds.Add(expected.MemoryId);
                continue;
            }
            // Repair index if it was lost or stale (e.g. crash between file and index commit or deleted index.db).
            indexEntries.TryGetValue(expected.MemoryId, out var idx);
            // A matching timestamp and hash alone cannot establish who may read this row.
            bool indexOk = idx is not null && idx.Matches(doc);
            if (!indexOk)
            {
                if (doc.Meta.Lifecycle == "active")
                {
                    Index.UpsertEntry(doc);
                    indexEntries[expected.MemoryId] = IndexEntry.FromDocument(doc);
                }
                changed = true;
            }
        }

        // 3. tracked current files that disappeared
        foreach (var state in currentById.Values)
        {
            if (state.State == "ok" && !seenCurrent.Contains(state.MemoryId))
            {
                SuspendTracked(state, indexEntries, dirtyIndexIds, state.MemoryId);
                changed = true;
            }
        }

        // 4. drop index rows that are not verified current active versions
        var freshCurrent = Policy.ListCurrentEntryStates().ToDictionary(s => s.MemoryId);
        foreach (var kv in indexEntries)
        {
            if (!freshCurrent.TryGetValue(kv.Key, out var state) || state.State != "ok" ||
                state.Version != kv.Value.Version || state.Meta().Lifecycle != "active" || deletions.Contains(kv.Key))
            {
                dirtyIndexIds.Add(kv.Key);
            }
        }
        foreach (var id in dirtyIndexIds)
        {
            var keep = freshCurrent.TryGetValue(id, out var st) && st.State == "ok" && st.Meta().Lifecycle == "active" &&
                       !deletions.Contains(id) && indexEntries.ContainsKey(id) && indexEntries[id].Version == st.Version;
            if (!keep)
            {
                Index.DeleteMemory(id);
                changed = true;
            }
        }
        _ = changed;
    }

    private void SuspendTracked(EntryStateRecord? expected, Dictionary<string, IndexEntry> indexEntries,
        HashSet<string> dirtyIndexIds, string memoryId)
    {
        if (expected is null) return;
        if (expected.State != "external_pending")
        {
            Policy.SetEntryStateStatus(expected.MemoryId, expected.Version, "external_pending");
            AuditEvent("service", "", "save", ResultCodes.ExternalEditQuarantined, _clockNow(),
                new List<string> { expected.Meta().Ref });
        }
        if (indexEntries.ContainsKey(memoryId)) dirtyIndexIds.Add(memoryId);
        if (indexEntries.ContainsKey(expected.MemoryId)) dirtyIndexIds.Add(expected.MemoryId);
    }

    private void HandleExternalEdit(EntryStateRecord expected, EntryMeta oldMeta, EntryDocument edited,
        string computedHash, Dictionary<string, IndexEntry> indexEntries, HashSet<string> dirtyIndexIds)
    {
        // External edits never keep or gain confirmation/sharing. They become a new pending, private version.
        var oldRef = oldMeta.Ref;
        int newVersion = expected.Version + 1;
        var updatedAt = NextUpdatedAt(oldMeta.UpdatedAt);
        var nm = edited.Meta.Clone();
        nm.Version = newVersion;
        nm.Supersedes = new List<string> { oldRef };
        nm.DerivedFrom = new List<string>(oldMeta.DerivedFrom);
        nm.SharingScope = "private";
        nm.ConfirmedBy = null;
        nm.ConfirmedAt = null;
        if (nm.Kind == "memory")
        {
            nm.Confirmation = "pending";
            if (nm.Category == "inference") nm.Source = "inference";
            else if (nm.Source == "inference") nm.Category = "inference";
        }
        else
        {
            nm.Category = null;
            nm.Confirmation = null;
            nm.Source = nm.Source == "inference" ? oldMeta.Source : nm.Source;
        }
        nm.Lifecycle = "active";
        nm.ConflictState = "none";
        nm.CreatedAt = oldMeta.CreatedAt;
        nm.UpdatedAt = updatedAt;
        nm.ContentHash = computedHash;
        if (!MarkdownFormat.Validate(nm))
        {
            // Fall back to a private, pending copy of the previous facts with the externally edited body.
            nm = oldMeta.Clone();
            nm.Version = newVersion;
            nm.Supersedes = new List<string> { oldRef };
            nm.SharingScope = "private";
            nm.ConfirmedBy = null;
            nm.ConfirmedAt = null;
            if (nm.Kind == "memory") nm.Confirmation = "pending";
            nm.Lifecycle = "active";
            nm.ConflictState = "none";
            nm.UpdatedAt = updatedAt;
            nm.ContentHash = computedHash;
            if (!MarkdownFormat.Validate(nm))
            {
                QuarantineFile(CurrentFilePath(oldMeta), "invalid_external_edit");
                SuspendTracked(expected, indexEntries, dirtyIndexIds, expected.MemoryId);
                return;
            }
        }
        var newDoc = new EntryDocument { Meta = nm, Body = edited.Body };
        var oldHistoryMeta = oldMeta.Clone();
        oldHistoryMeta.Lifecycle = "superseded";
        oldHistoryMeta.UpdatedAt = updatedAt;
        var oldState = expected;
        oldState.IsCurrent = false;
        oldState.State = "ok";
        oldState.MetaJson = MetaJson.Serialize(oldHistoryMeta);
        oldState.UpdatedAt = updatedAt;
        oldState.Lifecycle = "superseded";

        WriteFileAtomic(CurrentFilePath(nm), MarkdownFormat.Serialize(newDoc));
        var newState = MakeState(newDoc, true, "ok");
        Policy.SaveNewVersion(newState, oldState);
        if (nm.Lifecycle == "active") Index.ReplaceEntry(nm, newDoc);
        else Index.DeleteMemory(nm.Id);
        indexEntries[nm.Id] = IndexEntry.FromDocument(newDoc);
        dirtyIndexIds.Remove(nm.Id);
        AuditEvent("service", "", "save", ResultCodes.ExternalEditSuspended, _clockNow(), new List<string> { nm.Ref });
    }

    private void QuarantineFile(string path, string reason)
    {
        try
        {
            if (!File.Exists(path)) return;
            Directory.CreateDirectory(QuarantineDir);
            var name = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + "_" + Guid.NewGuid().ToString("N")[..8] + "_" +
                       Path.GetFileName(path);
            File.Move(path, Path.Combine(QuarantineDir, name), true);
        }
        catch (IOException)
        {
            // keep going; reconciliation is retried on the next request
        }
    }

    // ---------- document persistence ----------
    private void PersistNewDocument(EntryDocument doc)
    {
        WriteFileAtomic(CurrentFilePath(doc.Meta), MarkdownFormat.Serialize(doc));
        Policy.SaveNewVersion(MakeState(doc, true, "ok"), null);
        if (doc.Meta.Lifecycle == "active") Index.UpsertEntry(doc);
        else Index.DeleteMemory(doc.Meta.Id);
    }

    private void PersistReplacement(EntryStateRecord oldState, EntryDocument oldDoc, EntryDocument newDoc, string updatedAt)
    {
        var oldHistoryMeta = oldDoc.Meta.Clone();
        oldHistoryMeta.Lifecycle = "superseded";
        oldHistoryMeta.UpdatedAt = updatedAt;
        var historyDoc = new EntryDocument { Meta = oldHistoryMeta, Body = oldDoc.Body };
        WriteFileAtomic(HistoryFilePath(oldDoc.Meta.Id, oldDoc.Meta.Version), MarkdownFormat.Serialize(historyDoc));
        var oldUpdated = oldState;
        oldUpdated.IsCurrent = false;
        oldUpdated.State = "ok";
        oldUpdated.MetaJson = MetaJson.Serialize(oldHistoryMeta);
        oldUpdated.UpdatedAt = updatedAt;
        oldUpdated.Lifecycle = "superseded";
        WriteFileAtomic(CurrentFilePath(newDoc.Meta), MarkdownFormat.Serialize(newDoc));
        Policy.SaveNewVersion(MakeState(newDoc, true, "ok"), oldUpdated);
        if (newDoc.Meta.Lifecycle == "active") Index.ReplaceEntry(newDoc.Meta, newDoc);
        else Index.DeleteMemory(newDoc.Meta.Id);
    }

    private void PersistMetadataUpdate(EntryDocument doc)
    {
        WriteFileAtomic(CurrentFilePath(doc.Meta), MarkdownFormat.Serialize(doc));
        Policy.MarkEntryState(doc.Meta.Id, doc.Meta.Version, true, "ok", doc.Meta);
        if (doc.Meta.Lifecycle == "active") Index.UpsertEntry(doc);
        else Index.DeleteMemory(doc.Meta.Id);
    }

    private EntryDocument RequireCurrentEntry(string refText, string? ifUpdatedAt, out EntryStateRecord state, out EntryMeta meta)
    {
        if (!RefParser.TryParse(refText, out var id, out var version)) throw new ProtocolException(ResultCodes.InvalidParams);
        state = Policy.GetCurrentEntryState(id) ?? throw new ProtocolException(ResultCodes.NotFound);
        if (Policy.HasBlockingPurge(id) || Policy.GetDeletion(id) is not null) throw new ProtocolException(ResultCodes.NotFound);
        if (state.State != "ok" || state.Version != version) throw new ProtocolException(ResultCodes.StaleEntry);
        meta = state.Meta();
        if (RefParser.Make(meta.Id, meta.Version) != refText) throw new ProtocolException(ResultCodes.InvalidParams);
        if (ifUpdatedAt is not null && meta.UpdatedAt != ifUpdatedAt) throw new ProtocolException(ResultCodes.StaleEntry);
        return ReadCurrentDocument(state);
    }

    // ---------- collection.create / memory.create / memory.update / confirm / sharing ----------
    private JsonObject HandleCollectionCreate(string requestId, JsonObject p)
    {
        var started = _clockNow();
        JsonHelp.CheckKeys(p, "body", "source", "provenance", "speaker", "subject", "source_excerpt", "source_event_key");
        var body = RequireBody(p);
        var source = JsonHelp.RequiredString(p, "source", 32);
        if (!FieldRules.IsOneOf(source, FieldRules.Sources) || source == "inference")
            throw new ProtocolException(ResultCodes.InvalidParams);
        var provenance = ProvenanceData.Parse(p["provenance"] ?? throw new ProtocolException(ResultCodes.InvalidParams));
        ApplyExcerptHash(p, provenance);
        var speaker = JsonHelp.OptionalString(p, "speaker", 128) ?? "unknown";
        if (!FieldRules.IsValidSpeaker(speaker)) throw new ProtocolException(ResultCodes.InvalidParams);
        var subject = JsonHelp.OptionalString(p, "subject", 128) ?? "unknown";
        if (!FieldRules.IsValidSubject(subject)) throw new ProtocolException(ResultCodes.InvalidParams);
        var eventKey = JsonHelp.OptionalString(p, "source_event_key", 256);

        var now = FieldRules.FormatTime(Options.Clock.Now);
        var id = IdGenerator.NewMemoryId();
        while (Policy.GetEntryState(id, 1) is not null) id = IdGenerator.NewMemoryId();
        var meta = new EntryMeta
        {
            Id = id,
            Version = 1,
            Kind = "collection",
            Sensitivity = "normal",
            Speaker = speaker,
            Subject = subject,
            Source = source,
            Provenance = provenance,
            SourceEventKey = eventKey,
            Category = null,
            Confirmation = null,
            SharingScope = "private",
            Lifecycle = "active",
            ConflictState = "none",
            Supersedes = new List<string>(),
            DerivedFrom = new List<string>(),
            CreatedAt = now,
            UpdatedAt = now,
            ContentHash = Hashing.ContentHash(body),
        };
        var doc = new EntryDocument { Meta = meta, Body = body };
        if (!MarkdownFormat.Validate(meta)) throw new ProtocolException(ResultCodes.InvalidParams);
        PersistNewDocument(doc);
        AuditEvent("desktop", requestId, "save", ResultCodes.CollectionCreated, started, new List<string> { meta.Ref });
        return Ok(requestId, ResultCodes.CollectionCreated, new JsonObject
        {
            ["id"] = id,
            ["version"] = 1,
            ["ref"] = meta.Ref,
            ["kind"] = "collection",
            ["category"] = null,
            ["confirmation"] = null,
            ["sharing_scope"] = "private",
            ["updated_at"] = now,
        });
    }

    private static string RequireBody(JsonObject p)
    {
        var body = JsonHelp.RequiredString(p, "body", 100_000);
        body = body.Replace("\r\n", "\n").Replace('\r', '\n');
        if (body.Trim().Length == 0) throw new ProtocolException(ResultCodes.InvalidParams);
        return body;
    }

    private static void ApplyExcerptHash(JsonObject p, ProvenanceData provenance)
    {
        var excerpt = JsonHelp.OptionalString(p, "source_excerpt", 10_000);
        if (excerpt is null) return;
        var hash = "sha256:" + Hashing.Sha256Hex(excerpt);
        if (provenance.SourceExcerptHash is not null && provenance.SourceExcerptHash != hash)
            throw new ProtocolException(ResultCodes.InvalidParams);
        provenance.SourceExcerptHash = hash;
    }

    private JsonObject HandleMemoryCreate(string requestId, JsonObject p)
    {
        var started = _clockNow();
        JsonHelp.CheckKeys(p, "body", "category", "subject", "speaker", "source", "provenance",
            "derived_from", "sensitivity", "valid_until", "source_excerpt", "source_event_key");
        var body = RequireBody(p);
        var category = JsonHelp.RequiredString(p, "category", 32);
        if (!FieldRules.IsOneOf(category, FieldRules.Categories)) throw new ProtocolException(ResultCodes.InvalidParams);
        var subject = JsonHelp.OptionalString(p, "subject", 128) ?? "unknown";
        if (!FieldRules.IsValidSubject(subject)) throw new ProtocolException(ResultCodes.InvalidParams);
        var sensitivity = JsonHelp.OptionalString(p, "sensitivity", 16) ?? "normal";
        if (!FieldRules.IsOneOf(sensitivity, FieldRules.Sensitivities)) throw new ProtocolException(ResultCodes.InvalidParams);
        var validUntil = ParseOptionalFutureTime(p, "valid_until");
        var eventKey = JsonHelp.OptionalString(p, "source_event_key", 256);

        var derivedFrom = new List<string>();
        if (p.ContainsKey("derived_from"))
            derivedFrom = JsonHelp.StringArrayOrThrow(p["derived_from"]);
        foreach (var r in derivedFrom)
        {
            if (!RefParser.TryParse(r, out var did, out var dver)) throw new ProtocolException(ResultCodes.InvalidParams);
            if (Policy.GetDeletion(did) is not null || Policy.HasBlockingPurge(did)) throw new ProtocolException(ResultCodes.RefNotFound);
            if (Policy.GetEntryState(did, dver) is null) throw new ProtocolException(ResultCodes.RefNotFound);
        }

        string source;
        string speaker;
        ProvenanceData provenance;
        if (derivedFrom.Count > 0)
        {
            // From a collection: source, speaker and provenance are copied from the first source version.
            if (p.ContainsKey("source") || p.ContainsKey("provenance") || p.ContainsKey("speaker"))
                throw new ProtocolException(ResultCodes.InvalidParams);
            if (!RefParser.TryParse(derivedFrom[0], out var sid, out var sver) || !TryReadVersionDocument(sid, sver, out var srcDoc) || srcDoc is null)
                throw new ProtocolException(ResultCodes.RefNotFound);
            if (srcDoc.Meta.Kind != "collection") throw new ProtocolException(ResultCodes.InvalidParams);
            source = srcDoc.Meta.Source;
            speaker = srcDoc.Meta.Speaker;
            provenance = srcDoc.Meta.Provenance;
            if (category == "inference")
            {
                source = "inference";
                provenance.DerivedBy ??= speaker.StartsWith("assistant:", StringComparison.Ordinal) ? speaker : "assistant:model";
            }
            if (p.ContainsKey("source_excerpt")) throw new ProtocolException(ResultCodes.InvalidParams);
        }
        else
        {
            source = JsonHelp.RequiredString(p, "source", 32);
            if (!FieldRules.IsOneOf(source, FieldRules.Sources)) throw new ProtocolException(ResultCodes.InvalidParams);
            provenance = ProvenanceData.Parse(p["provenance"] ?? throw new ProtocolException(ResultCodes.InvalidParams));
            ApplyExcerptHash(p, provenance);
            speaker = JsonHelp.OptionalString(p, "speaker", 128) ?? "unknown";
            if (!FieldRules.IsValidSpeaker(speaker)) throw new ProtocolException(ResultCodes.InvalidParams);
        }
        if (category == "inference" && source != "inference") throw new ProtocolException(ResultCodes.InvalidParams);
        if (source == "inference" && category != "inference") throw new ProtocolException(ResultCodes.InvalidParams);
        if (category == "inference" && derivedFrom.Count == 0) throw new ProtocolException(ResultCodes.InvalidParams);

        var now = FieldRules.FormatTime(Options.Clock.Now);
        var id = IdGenerator.NewMemoryId();
        while (Policy.GetEntryState(id, 1) is not null) id = IdGenerator.NewMemoryId();
        var meta = new EntryMeta
        {
            Id = id,
            Version = 1,
            Kind = "memory",
            Sensitivity = sensitivity,
            Speaker = speaker,
            Subject = subject,
            Source = source,
            Provenance = provenance,
            SourceEventKey = eventKey,
            Category = category,
            Confirmation = "pending",
            SharingScope = "private",
            Lifecycle = "active",
            ConflictState = "none",
            Supersedes = new List<string>(),
            DerivedFrom = derivedFrom,
            ValidUntil = validUntil,
            CreatedAt = now,
            UpdatedAt = now,
            ContentHash = Hashing.ContentHash(body),
        };
        var doc = new EntryDocument { Meta = meta, Body = body };
        if (!MarkdownFormat.Validate(meta)) throw new ProtocolException(ResultCodes.InvalidParams);
        PersistNewDocument(doc);
        AuditEvent("desktop", requestId, "save", ResultCodes.DraftCreated, started, new List<string> { meta.Ref });
        return Ok(requestId, ResultCodes.DraftCreated, new JsonObject
        {
            ["id"] = id,
            ["version"] = 1,
            ["ref"] = meta.Ref,
            ["kind"] = "memory",
            ["category"] = category,
            ["confirmation"] = "pending",
            ["sharing_scope"] = "private",
            ["source"] = source,
            ["speaker"] = speaker,
            ["subject"] = subject,
            ["derived_from"] = JsonHelp.ToArray(derivedFrom),
            ["updated_at"] = now,
        });
    }

    private static string? ParseOptionalFutureTime(JsonObject p, string key)
    {
        if (!p.ContainsKey(key) || p[key] is null) return null;
        var raw = JsonHelp.RequiredString(p, key, 64);
        if (!FieldRules.TryParseTime(raw, out var t)) throw new ProtocolException(ResultCodes.InvalidParams);
        return FieldRules.FormatTime(t);
    }

    private JsonObject HandleMemoryUpdate(string requestId, JsonObject p)
    {
        var started = _clockNow();
        JsonHelp.CheckKeys(p, "ref", "if_updated_at", "body", "category", "subject", "speaker",
            "source", "provenance", "sensitivity", "valid_until", "source_excerpt");
        var refText = JsonHelp.RequiredString(p, "ref", 64);
        var ifUpdated = JsonHelp.RequiredString(p, "if_updated_at", 64);
        if (!FieldRules.IsValidTimeText(ifUpdated)) throw new ProtocolException(ResultCodes.InvalidParams);
        var oldDoc = RequireCurrentEntry(refText, ifUpdated, out var oldState, out var oldMeta);
        if (oldMeta.Kind == "collection") throw new ProtocolException(ResultCodes.InvalidParams);
        bool hasChange = false;
        var nm = oldMeta.Clone();
        var newBody = oldDoc.Body;
        if (p.ContainsKey("body"))
        {
            newBody = RequireBody(p);
            hasChange = true;
        }
        if (p.ContainsKey("category"))
        {
            var cat = JsonHelp.RequiredString(p, "category", 32);
            if (!FieldRules.IsOneOf(cat, FieldRules.Categories)) throw new ProtocolException(ResultCodes.InvalidParams);
            nm.Category = cat; hasChange = true;
        }
        if (p.ContainsKey("subject"))
        {
            var s = JsonHelp.OptionalString(p, "subject", 128);
            if (s is null || !FieldRules.IsValidSubject(s)) throw new ProtocolException(ResultCodes.InvalidParams);
            nm.Subject = s; hasChange = true;
        }
        if (p.ContainsKey("speaker"))
        {
            var s = JsonHelp.OptionalString(p, "speaker", 128);
            if (s is null || !FieldRules.IsValidSpeaker(s)) throw new ProtocolException(ResultCodes.InvalidParams);
            nm.Speaker = s; hasChange = true;
        }
        if (p.ContainsKey("source"))
        {
            var s = JsonHelp.RequiredString(p, "source", 32);
            if (!FieldRules.IsOneOf(s, FieldRules.Sources)) throw new ProtocolException(ResultCodes.InvalidParams);
            nm.Source = s; hasChange = true;
        }
        if (p.ContainsKey("provenance"))
        {
            nm.Provenance = ProvenanceData.Parse(p["provenance"]);
            hasChange = true;
        }
        if (p.ContainsKey("source_excerpt"))
        {
            var excerpt = JsonHelp.OptionalString(p, "source_excerpt", 10_000);
            if (excerpt is null) throw new ProtocolException(ResultCodes.InvalidParams);
            nm.Provenance.SourceExcerptHash = "sha256:" + Hashing.Sha256Hex(excerpt);
            hasChange = true;
        }
        if (p.ContainsKey("sensitivity"))
        {
            var s = JsonHelp.RequiredString(p, "sensitivity", 16);
            if (!FieldRules.IsOneOf(s, FieldRules.Sensitivities)) throw new ProtocolException(ResultCodes.InvalidParams);
            nm.Sensitivity = s; hasChange = true;
        }
        if (p.ContainsKey("valid_until"))
        {
            nm.ValidUntil = ParseOptionalFutureTime(p, "valid_until");
            hasChange = true;
        }
        if (!hasChange) throw new ProtocolException(ResultCodes.InvalidParams);
        if (nm.Category == "inference" && nm.Source != "inference") throw new ProtocolException(ResultCodes.InvalidParams);
        if (nm.Source == "inference" && nm.Category != "inference") throw new ProtocolException(ResultCodes.InvalidParams);

        var updatedAt = NextUpdatedAt(oldMeta.UpdatedAt);
        nm.Version = oldMeta.Version + 1;
        nm.Supersedes = new List<string> { oldMeta.Ref };
        nm.Lifecycle = "active";
        nm.ConflictState = "none";
        nm.Confirmation = "pending";
        nm.ConfirmedBy = null;
        nm.ConfirmedAt = null;
        nm.UpdatedAt = updatedAt;
        nm.ContentHash = Hashing.ContentHash(newBody);
        if (!MarkdownFormat.Validate(nm)) throw new ProtocolException(ResultCodes.InvalidParams);
        var newDoc = new EntryDocument { Meta = nm, Body = newBody };
        PersistReplacement(oldState, oldDoc, newDoc, updatedAt);
        InvalidatePreviewsFor(nm.Id);
        AuditEvent("desktop", requestId, "save", ResultCodes.VersionCreated, started, new List<string> { nm.Ref });
        return Ok(requestId, ResultCodes.VersionCreated, new JsonObject
        {
            ["id"] = nm.Id,
            ["version"] = nm.Version,
            ["ref"] = nm.Ref,
            ["supersedes"] = JsonHelp.ToArray(nm.Supersedes),
            ["confirmation"] = nm.Confirmation,
            ["sharing_scope"] = nm.SharingScope,
            ["updated_at"] = updatedAt,
        });
    }

    private static void nmBody(JsonObject p, out string body)
    {
        body = RequireBody(p);
    }

    private JsonObject HandleMemoryConfirm(string requestId, JsonObject p)
    {
        var started = _clockNow();
        JsonHelp.CheckKeys(p, "ref", "if_updated_at");
        var refText = JsonHelp.RequiredString(p, "ref", 64);
        var ifUpdated = JsonHelp.RequiredString(p, "if_updated_at", 64);
        if (!FieldRules.IsValidTimeText(ifUpdated)) throw new ProtocolException(ResultCodes.InvalidParams);
        var doc = RequireCurrentEntry(refText, ifUpdated, out var state, out var meta);
        if (meta.Kind != "memory") throw new ProtocolException(ResultCodes.InvalidParams);
        if (meta.Subject == "unknown") throw new ProtocolException(ResultCodes.SubjectRequired);
        if (meta.Category == "inference") throw new ProtocolException(ResultCodes.InvalidParams);
        if (meta.Confirmation == "confirmed")
        {
            return Ok(requestId, ResultCodes.Confirmed, new JsonObject
            {
                ["ref"] = meta.Ref,
                ["confirmation"] = "confirmed",
                ["sharing_scope"] = meta.SharingScope,
                ["updated_at"] = meta.UpdatedAt,
            });
        }
        var updatedAt = NextUpdatedAt(meta.UpdatedAt);
        var nm = meta.Clone();
        nm.Confirmation = "confirmed";
        nm.ConfirmedBy = "user:local";
        nm.ConfirmedAt = updatedAt;
        nm.UpdatedAt = updatedAt;
        if (!MarkdownFormat.Validate(nm)) throw new ProtocolException(ResultCodes.InvalidParams);
        doc.Meta = nm;
        PersistMetadataUpdate(doc);
        AuditEvent("desktop", requestId, "confirm", ResultCodes.Confirmed, started, new List<string> { nm.Ref });
        return Ok(requestId, ResultCodes.Confirmed, new JsonObject
        {
            ["ref"] = nm.Ref,
            ["confirmation"] = "confirmed",
            ["sharing_scope"] = nm.SharingScope,
            ["updated_at"] = updatedAt,
        });
    }

    private JsonObject HandleMemorySetSharing(string requestId, JsonObject p)
    {
        var started = _clockNow();
        JsonHelp.CheckKeys(p, "ref", "if_updated_at", "sharing_scope");
        var refText = JsonHelp.RequiredString(p, "ref", 64);
        var ifUpdated = JsonHelp.RequiredString(p, "if_updated_at", 64);
        if (!FieldRules.IsValidTimeText(ifUpdated)) throw new ProtocolException(ResultCodes.InvalidParams);
        var scope = JsonHelp.RequiredString(p, "sharing_scope", 16);
        if (scope != "private" && scope != "grantable") throw new ProtocolException(ResultCodes.InvalidParams);
        var doc = RequireCurrentEntry(refText, ifUpdated, out var state, out var meta);
        if (meta.Kind != "memory") throw new ProtocolException(ResultCodes.InvalidParams);
        if (meta.SharingScope == scope)
        {
            return Ok(requestId, ResultCodes.SharingUpdated, new JsonObject
            {
                ["ref"] = meta.Ref,
                ["confirmation"] = meta.Confirmation,
                ["sharing_scope"] = meta.SharingScope,
                ["updated_at"] = meta.UpdatedAt,
            });
        }
        var updatedAt = NextUpdatedAt(meta.UpdatedAt);
        var nm = meta.Clone();
        nm.SharingScope = scope;
        nm.UpdatedAt = updatedAt;
        doc.Meta = nm;
        PersistMetadataUpdate(doc);
        AuditEvent("desktop", requestId, "sharing", ResultCodes.SharingUpdated, started, new List<string> { nm.Ref });
        return Ok(requestId, ResultCodes.SharingUpdated, new JsonObject
        {
            ["ref"] = nm.Ref,
            ["confirmation"] = nm.Confirmation,
            ["sharing_scope"] = nm.SharingScope,
            ["updated_at"] = updatedAt,
        });
    }

    // ---------- owner library search & preview ----------
    private JsonObject HandleClientsList(string requestId, JsonObject p)
    {
        JsonHelp.CheckKeys(p);
        var rows = new JsonArray();
        foreach (var client in Policy.ListClients())
        {
            var status = HandleStatusGet(requestId, new JsonObject { ["client_id"] = client.ClientId });
            var row = status["data"]!.DeepClone().AsObject();
            row["display_name"] = $"{client.ClientName} ({client.Instance})";
            // 配对只建立身份。未完成客户端验证时仍允许本人撤权。
            row["query_verified"] = false;
            rows.Add(row);
        }
        return Ok(requestId, ResultCodes.Clients, new JsonObject { ["clients"] = rows });
    }

    private JsonObject HandleLibraryGet(string requestId, JsonObject p)
    {
        JsonHelp.CheckKeys(p, "ref");
        if (!RefParser.TryParse(JsonHelp.RequiredString(p, "ref", 64), out var id, out var version))
            throw new ProtocolException(ResultCodes.InvalidParams);
        var state = Policy.GetEntryState(id, version);
        if (state is null || !state.IsCurrent || state.State != "ok" ||
            Policy.GetDeletion(id) is not null || Policy.HasBlockingPurge(id))
            throw new ProtocolException(ResultCodes.NotFound);
        var doc = ReadCurrentDocument(state);
        var m = doc.Meta;
        return Ok(requestId, ResultCodes.Entry, new JsonObject
        {
            ["id"] = m.Id, ["ref"] = m.Ref, ["version"] = m.Version, ["body"] = doc.Body,
            ["kind"] = m.Kind, ["category"] = m.Category, ["updated_at"] = m.UpdatedAt,
            ["source"] = m.Source, ["provenance"] = m.Provenance.ToJson(),
            ["speaker"] = m.Speaker, ["subject"] = m.Subject, ["sensitivity"] = m.Sensitivity,
            ["confirmation"] = m.Confirmation, ["sharing_scope"] = m.SharingScope,
            ["lifecycle"] = m.Lifecycle, ["conflict_state"] = m.ConflictState,
            ["derived_from"] = JsonHelp.ToArray(m.DerivedFrom), ["supersedes"] = JsonHelp.ToArray(m.Supersedes),
        });
    }

    private JsonObject HandleLibrarySearch(string requestId, JsonObject p)
    {
        JsonHelp.CheckKeys(p, "kind", "query", "speaker", "subject", "limit");
        string? kind = JsonHelp.OptionalString(p, "kind", 16);
        if (kind is not null && kind != "collection" && kind != "memory") throw new ProtocolException(ResultCodes.InvalidParams);
        string? speaker = JsonHelp.OptionalString(p, "speaker", 128);
        if (speaker is not null && !FieldRules.IsValidSpeaker(speaker)) throw new ProtocolException(ResultCodes.InvalidParams);
        string? subject = JsonHelp.OptionalString(p, "subject", 128);
        if (subject is not null && !FieldRules.IsValidSubject(subject)) throw new ProtocolException(ResultCodes.InvalidParams);
        string? query = null;
        if (p.ContainsKey("query") && p["query"] is not null)
        {
            query = JsonHelp.RequiredString(p, "query", 512).Trim();
        }
        int limit = JsonHelp.OptionalInt(p, "limit") ?? 20;
        if (limit < 1 || limit > 100) throw new ProtocolException(ResultCodes.InvalidParams);

        var now = Options.Clock.Now;
        var deletions = Policy.ListDeletions().Select(d => d.MemoryId).ToHashSet();
        var items = new List<IndexEntry>();
        foreach (var e in Index.LoadAllEntries())
        {
            if (e.Lifecycle != "active" || deletions.Contains(e.MemoryId)) continue;
            if (kind is not null && e.Kind != kind) continue;
            if (speaker is not null && e.Speaker != speaker) continue;
            if (subject is not null && e.Subject != subject) continue;
            if (query is { Length: > 0 } && !e.Body.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            var state = Policy.GetCurrentEntryState(e.MemoryId);
            if (state is null || state.State != "ok" || state.Version != e.Version) continue;
            if (Policy.HasBlockingPurge(e.MemoryId)) continue;
            items.Add(e);
        }
        var ordered = items
            .OrderByDescending(e => ParseTimeOrMin(e.UpdatedAt))
            .ThenBy(e => e.MemoryId, StringComparer.Ordinal)
            .Take(limit)
            .Select(e => (JsonNode)new JsonObject
            {
                ["ref"] = e.Ref,
                ["updated_at"] = e.UpdatedAt,
                ["id"] = e.MemoryId, ["version"] = e.Version,
                ["lifecycle"] = e.Lifecycle, ["sensitivity"] = e.Sensitivity,
                ["conflict_state"] = e.ConflictState,
                ["is_expired"] = e.ValidUntil != null && ParseTimeOrMin(e.ValidUntil) <= now,
                ["provenance"] = new JsonObject { ["client"] = e.Provenance().Client },
                ["excerpt"] = MakeExcerpt(e.Body, query),
                ["speaker"] = e.Speaker,
                ["subject"] = e.Subject,
                ["sharing_scope"] = e.SharingScope,
                ["kind"] = e.Kind,
                ["category"] = e.Category,
                ["confirmation"] = e.Confirmation,
            })
            .ToArray();
        return Ok(requestId, ResultCodes.Searched, new JsonObject { ["items"] = new JsonArray(ordered) });
    }

    private static DateTimeOffset ParseTimeOrMin(string text)
    {
        return FieldRules.TryParseTime(text, out var t) ? t : DateTimeOffset.MinValue;
    }

    internal static string MakeExcerpt(string body, string? query)
    {
        const int max = 160;
        if (body.Length <= max) return body;
        if (!string.IsNullOrEmpty(query))
        {
            int idx = body.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                int start = Math.Max(0, idx - 60);
                int len = Math.Min(max, body.Length - start);
                return (start > 0 ? "…" : "") + body.Substring(start, len) + (start + len < body.Length ? "…" : "");
            }
        }
        return body[..max] + "…";
    }

    private JsonObject HandleLibraryPreview(ConnectionContext ctx, string requestId, JsonObject p)
    {
        JsonHelp.CheckKeys(p, "ref");
        var refText = JsonHelp.RequiredString(p, "ref", 64);
        if (!RefParser.TryParse(refText, out var id, out var version)) throw new ProtocolException(ResultCodes.InvalidParams);
        if (Policy.GetDeletion(id) is not null || Policy.HasBlockingPurge(id)) throw new ProtocolException(ResultCodes.NotFound);
        var state = Policy.GetEntryState(id, version) ?? throw new ProtocolException(ResultCodes.NotFound);
        EntryDocument? doc = null;
        bool originCurrent = false;
        if (state.IsCurrent && state.State == "ok")
        {
            doc = ReadCurrentDocument(state);
            originCurrent = true;
        }
        else if (!state.IsCurrent)
        {
            if (!TryReadVersionDocument(id, version, out doc)) throw new ProtocolException(ResultCodes.NotFound);
        }
        else
        {
            throw new ProtocolException(ResultCodes.NotFound);
        }
        var previewId = IdGenerator.NewOpaqueId("preview", 10);
        var session = new PreviewSession
        {
            PreviewId = previewId,
            ConnectionId = ctx.ConnectionId,
            Ref = doc!.Meta.Ref,
            MemoryId = doc.Meta.Id,
            Version = doc.Meta.Version,
            UpdatedAt = doc.Meta.UpdatedAt,
            Body = doc.Body,
            ExpiresAt = Options.Clock.Now.Add(Options.PreviewLifetime),
            OriginCurrent = originCurrent,
        };
        _previews[previewId] = session;
        return Ok(requestId, ResultCodes.PreviewReady, new JsonObject
        {
            ["ref"] = doc.Meta.Ref,
            ["updated_at"] = doc.Meta.UpdatedAt,
            ["body"] = doc.Body,
            ["kind"] = doc.Meta.Kind,
            ["category"] = doc.Meta.Category,
            ["confirmation"] = doc.Meta.Confirmation,
            ["sharing_scope"] = doc.Meta.SharingScope,
            ["lifecycle"] = doc.Meta.Lifecycle,
            ["speaker"] = doc.Meta.Speaker,
            ["subject"] = doc.Meta.Subject,
            ["source"] = doc.Meta.Source,
            ["provenance"] = doc.Meta.Provenance.ToJson(),
            ["preview_id"] = previewId,
        });
    }

    private bool PreviewStillValid(PreviewSession s)
    {
        var now = Options.Clock.Now;
        if (now >= s.ExpiresAt) return false;
        if (Policy.GetDeletion(s.MemoryId) is not null || Policy.HasBlockingPurge(s.MemoryId)) return false;
        var state = Policy.GetCurrentEntryState(s.MemoryId);
        if (state is null || state.State != "ok" || state.Version != s.Version) return false;
        var meta = state.Meta();
        return meta.UpdatedAt == s.UpdatedAt && meta.Ref == s.Ref && meta.Lifecycle == "active";
    }

    private PreviewSession RequirePreview(ConnectionContext ctx, string previewId, out bool valid)
    {
        if (!_previews.TryGetValue(previewId, out var s) || s.ConnectionId != ctx.ConnectionId)
            throw new ProtocolException(ResultCodes.PreviewInvalid);
        valid = PreviewStillValid(s);
        if (!valid)
        {
            _previews.Remove(previewId);
            throw new ProtocolException(ResultCodes.PreviewInvalid);
        }
        return s;
    }

    private JsonObject HandlePreviewCheck(ConnectionContext ctx, string requestId, JsonObject p)
    {
        JsonHelp.CheckKeys(p, "preview_id", "action");
        var previewId = JsonHelp.RequiredString(p, "preview_id", 64);
        var action = JsonHelp.RequiredString(p, "action", 32);
        if (action != "insert_to_input" && action != "copy_to_clipboard") throw new ProtocolException(ResultCodes.InvalidParams);
        var s = RequirePreview(ctx, previewId, out _);
        s.Checked = true;
        return Ok(requestId, ResultCodes.PreviewValid, new JsonObject { ["ref"] = s.Ref });
    }

    private JsonObject HandlePreviewFinish(ConnectionContext ctx, string requestId, JsonObject p)
    {
        var started = _clockNow();
        JsonHelp.CheckKeys(p, "preview_id", "result_code", "target");
        var previewId = JsonHelp.RequiredString(p, "preview_id", 64);
        var resultCode = JsonHelp.RequiredString(p, "result_code", 64);
        if (!FieldRules.IsOneOf(resultCode, FieldRules.ManualResultCodes)) throw new ProtocolException(ResultCodes.InvalidParams);
        JsonObject? target = null;
        if (p.ContainsKey("target") && p["target"] is not null)
        {
            var t = JsonHelp.RequireObject(p["target"]);
            JsonHelp.CheckKeys(t, "app", "process", "role");
            target = new JsonObject();
            foreach (var key in new[] { "app", "process", "role" })
            {
                var v = JsonHelp.OptionalString(t, key, 128);
                if (v is not null)
                {
                    foreach (var c in v)
                        if (char.IsControl(c)) throw new ProtocolException(ResultCodes.InvalidParams);
                    target[key] = v;
                }
            }
            if (target.Count == 0) target = null;
        }
        if (resultCode == ResultCodes.InsertedToInput && target is null) throw new ProtocolException(ResultCodes.InvalidParams);

        var s = RequirePreview(ctx, previewId, out _);
        bool terminal = resultCode != ResultCodes.TargetUnrecognized;
        bool successCode = resultCode == ResultCodes.InsertedToInput || resultCode == ResultCodes.CopiedToClipboard;
        if (successCode && !s.Checked && resultCode == ResultCodes.InsertedToInput)
            throw new ProtocolException(ResultCodes.InvalidParams);
        if (terminal) _previews.Remove(previewId);
        string action = resultCode switch
        {
            ResultCodes.InsertedToInput => "insert_to_input",
            ResultCodes.CopiedToClipboard or ResultCodes.CopyFailed => "copy_to_clipboard",
            _ => "insert_failed",
        };
        AuditEvent("desktop", requestId, action, resultCode, started, new List<string> { s.Ref }, target: target);
        return Ok(requestId, ResultCodes.Recorded, new JsonObject { ["result_code"] = resultCode });
    }

    private JsonObject HandlePreviewCancel(ConnectionContext ctx, string requestId, JsonObject p)
    {
        var started = _clockNow();
        JsonHelp.CheckKeys(p, "preview_id");
        var previewId = JsonHelp.RequiredString(p, "preview_id", 64);
        if (!_previews.TryGetValue(previewId, out var s) || s.ConnectionId != ctx.ConnectionId)
            throw new ProtocolException(ResultCodes.PreviewInvalid);
        _previews.Remove(previewId);
        AuditEvent("desktop", requestId, "insert_failed", ResultCodes.InsertCancelledByUser, started, new List<string> { s.Ref });
        return Ok(requestId, ResultCodes.Recorded, new JsonObject { ["result_code"] = ResultCodes.InsertCancelledByUser });
    }

    private void InvalidatePreviewsFor(string memoryId)
    {
        foreach (var id in _previews.Where(kv => kv.Value.MemoryId == memoryId).Select(kv => kv.Key).ToList())
            _previews.Remove(id);
    }

    // ---------- client read-only search ----------
    private JsonObject HandleMemorySearch(ConnectionContext ctx, string requestId, JsonObject p)
    {
        var started = _clockNow();
        JsonHelp.CheckKeys(p, "query", "limit");
        var rawQuery = JsonHelp.RequiredString(p, "query", 512);
        var query = rawQuery.Trim();
        if (query.Length == 0) throw new ProtocolException(ResultCodes.InvalidParams);
        int? requestedLimit = JsonHelp.OptionalInt(p, "limit");
        if (requestedLimit is not null && (requestedLimit < 1 || requestedLimit > 100))
            throw new ProtocolException(ResultCodes.InvalidParams);
        var clientId = ctx.ClientId ?? "";
        var actor = "adapter:" + clientId;
        var now = Options.Clock.Now;
        var qhash = Audit.QueryHash(query);

        var grant = Policy.GetCurrentGrant(clientId, "memory.search");
        if (grant is null || grant.RevokedAt is not null)
        {
            AuditEvent(actor, requestId, "deny", ResultCodes.DeniedNoGrant, started, queryHash: qhash, queryLength: query.Length, clientId: clientId);
            return Ok(requestId, ResultCodes.NoResults, new JsonObject { ["items"] = new JsonArray() });
        }
        if (grant.ExpiresAt is not null && (!FieldRules.TryParseTime(grant.ExpiresAt, out var exp) || now.UtcDateTime >= exp.UtcDateTime))
        {
            AuditEvent(actor, requestId, "deny", ResultCodes.DeniedExpired, started, queryHash: qhash, queryLength: query.Length, clientId: clientId);
            return Ok(requestId, ResultCodes.NoResults, new JsonObject { ["items"] = new JsonArray() });
        }
        if (grant.Capability != "memory.search")
        {
            AuditEvent(actor, requestId, "deny", ResultCodes.DeniedCapability, started, queryHash: qhash, queryLength: query.Length, clientId: clientId);
            return Ok(requestId, ResultCodes.NoResults, new JsonObject { ["items"] = new JsonArray() });
        }
        var scope = grant.Scope;
        var deletions = Policy.ListDeletions().Select(d => d.MemoryId).ToHashSet();

        // Only rows inside the authorized scope are loaded from the index at all.
        var candidates = new List<IndexEntry>();
        foreach (var e in Index.LoadEntriesInScope(scope))
        {
            if (e.Kind != "memory" || e.Lifecycle != "active" || e.Version < 1) continue;
            if (deletions.Contains(e.MemoryId)) continue;
            if (!e.Body.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            candidates.Add(e);
        }

        var qualifying = new List<IndexEntry>();
        string? firstDeny = null;
        var deniedRefs = new List<string>();
        foreach (var e in candidates)
        {
            var reason = QualifyReason(e, scope, now, deletions);
            if (reason is null) qualifying.Add(e);
            else
            {
                firstDeny ??= reason;
                deniedRefs.Add(e.Ref);
            }
        }
        int limit = Math.Min(requestedLimit ?? grant.MaxResults, grant.MaxResults);
        var returned = qualifying
            .GroupBy(e => e.MemoryId)
            .Select(g => g.OrderByDescending(x => ParseTimeOrMin(x.UpdatedAt)).First())
            .OrderByDescending(e => ParseTimeOrMin(e.UpdatedAt))
            .ThenBy(e => e.MemoryId, StringComparer.Ordinal)
            .Take(limit)
            .ToList();

        if (returned.Count > 0)
        {
            // Final recheck immediately before delivery.
            foreach (var e in returned)
            {
                var still = Policy.GetCurrentEntryState(e.MemoryId);
                var currentGrant = Policy.GetCurrentGrant(clientId, "memory.search");
                if (still is null || still.Version != e.Version || still.State != "ok" || currentGrant is null ||
                    QualifyReason(e, currentGrant.Scope, Options.Clock.Now, deletions) is not null ||
                    !currentGrant.IsActiveAt(Options.Clock.Now) || !currentGrant.Scope.Contains(e.Category ?? "", e.MemoryId) ||
                    Policy.HasBlockingPurge(e.MemoryId) || Policy.GetDeletion(e.MemoryId) is not null)
                {
                    AuditEvent(actor, requestId, "deny", ResultCodes.DeniedNoGrant, started, queryHash: qhash, queryLength: query.Length, clientId: clientId);
                    return Ok(requestId, ResultCodes.NoResults, new JsonObject { ["items"] = new JsonArray() });
                }
            }
            var items = returned.Select(e => (JsonNode)new JsonObject
            {
                ["id"] = e.MemoryId,
                ["version"] = e.Version,
                ["ref"] = e.Ref,
                ["updated_at"] = e.UpdatedAt,
                ["snippet"] = MakeExcerpt(e.Body, query),
            }).ToArray();
            AuditEvent(actor, requestId, "return", ResultCodes.Returned, started,
                returned.Select(e => e.Ref).ToList(), qhash, query.Length, returned.Count, clientId: clientId);
            return Ok(requestId, ResultCodes.Returned, new JsonObject { ["items"] = new JsonArray(items) });
        }
        if (firstDeny is not null)
        {
            AuditEvent(actor, requestId, "deny", firstDeny, started, deniedRefs, qhash, query.Length, deniedRefs.Count, clientId: clientId);
        }
        else
        {
            AuditEvent(actor, requestId, "search", ResultCodes.Miss, started, queryHash: qhash, queryLength: query.Length, count: 0, clientId: clientId);
        }
        return Ok(requestId, ResultCodes.NoResults, new JsonObject { ["items"] = new JsonArray() });
    }

    private string? QualifyReason(IndexEntry e, ScopeData scope, DateTimeOffset now, HashSet<string> deletions)
    {
        if (deletions.Contains(e.MemoryId) || Policy.GetDeletion(e.MemoryId) is not null || Policy.HasBlockingPurge(e.MemoryId))
            return ResultCodes.DeniedScope;
        var state = Policy.GetCurrentEntryState(e.MemoryId);
        if (state is null || !state.IsCurrent || state.Version != e.Version || state.State != "ok")
            return ResultCodes.DeniedUnconfirmed;
        // Authorization is authoritative in the verified document, never in the rebuildable index.
        if (!e.Matches(ReadCurrentDocument(state))) return ResultCodes.DeniedScope;
        if (e.Kind != "memory" || !scope.Contains(e.Category ?? "", e.MemoryId)) return ResultCodes.DeniedScope;
        if (e.Lifecycle != "active") return ResultCodes.DeniedScope;
        if (e.SharingScope != "grantable") return ResultCodes.DeniedPrivate;
        if (e.Confirmation != "confirmed") return ResultCodes.DeniedUnconfirmed;
        if (e.Subject == "unknown") return ResultCodes.DeniedUnconfirmed;
        if (e.Sensitivity != "normal") return ResultCodes.DeniedSensitive;
        if (e.ConflictState != "none") return ResultCodes.DeniedConflict;
        if (e.ValidUntil is not null && (!FieldRules.TryParseTime(e.ValidUntil, out var vu) || now.UtcDateTime >= vu.UtcDateTime))
            return ResultCodes.DeniedExpired;
        if (e.Category == "inference") return ResultCodes.DeniedUnconfirmed;
        return null;
    }
}
