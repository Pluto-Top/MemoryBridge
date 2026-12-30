using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace MemoryBridge.Service;

public sealed partial class MemoryService
{
    public Func<string, bool>? IsPairingConnectionAlive { get; set; }

    // ---------- grants ----------
    private List<string> ComputeEligibleRefs(ScopeData scope, DateTimeOffset now)
    {
        var deletions = Policy.ListDeletions().Select(d => d.MemoryId).ToHashSet();
        var result = new List<string>();
        foreach (var e in Index.LoadEntriesInScope(scope))
        {
            if (e.Kind != "memory" || e.Lifecycle != "active") continue;
            if (QualifyReason(e, scope, now, deletions) is not null) continue;
            result.Add(e.Ref);
        }
        result.Sort(StringComparer.Ordinal);
        return result;
    }

    private JsonObject HandleGrantPreview(ConnectionContext ctx, string requestId, JsonObject p)
    {
        JsonHelp.CheckKeys(p, "client_id", "capability", "scope", "max_results", "allow_sensitive", "expires_at");
        var clientId = JsonHelp.RequiredString(p, "client_id", 64);
        if (!FieldRules.IsValidTokenId(clientId)) throw new ProtocolException(ResultCodes.InvalidParams);
        var client = Policy.GetClient(clientId) ?? throw new ProtocolException(ResultCodes.ClientNotFound);
        var capability = JsonHelp.RequiredString(p, "capability", 64);
        if (capability != "memory.search") throw new ProtocolException(ResultCodes.DeniedCapability);
        var scope = ScopeData.Parse(p["scope"] ?? throw new ProtocolException(ResultCodes.InvalidScope));
        int maxResults = JsonHelp.OptionalInt(p, "max_results") ?? 3;
        if (maxResults < 1 || maxResults > 100) throw new ProtocolException(ResultCodes.InvalidParams);
        bool allowSensitive = JsonHelp.OptionalBool(p, "allow_sensitive") ?? false;
        if (allowSensitive) throw new ProtocolException(ResultCodes.InvalidParams);

        var now = Options.Clock.Now;
        string? expiresAt;
        if (!p.ContainsKey("expires_at"))
        {
            expiresAt = FieldRules.FormatTime(now.AddDays(30));
        }
        else if (p["expires_at"] is null)
        {
            expiresAt = null;
        }
        else
        {
            var raw = JsonHelp.RequiredString(p, "expires_at", 64);
            if (!FieldRules.TryParseTime(raw, out var parsed)) throw new ProtocolException(ResultCodes.InvalidParams);
            expiresAt = FieldRules.FormatTime(parsed);
        }

        var existing = Policy.GetCurrentGrant(client.ClientId, capability);
        var eligible = ComputeEligibleRefs(scope, now);
        var currentEligible = existing is not null && existing.IsActiveAt(now)
            ? ComputeEligibleRefs(existing.Scope, now)
            : new List<string>();
        var added = eligible.Except(currentEligible).ToList();
        var removed = currentEligible.Except(eligible).ToList();
        var previewId = IdGenerator.NewOpaqueId("grant", 10);
        _grantPreviews[previewId] = new GrantPreviewSession
        {
            PreviewId = previewId,
            ConnectionId = ctx.ConnectionId,
            ClientId = client.ClientId,
            Capability = capability,
            Scope = scope,
            MaxResults = maxResults,
            AllowSensitive = false,
            ExpiresAt = expiresAt,
            CreatedAbs = now,
            ExpiresAbs = now.Add(Options.GrantPreviewLifetime),
            ExistingGrantId = existing?.GrantId,
            ExistingGrantCreatedAt = existing?.CreatedAt,
            ExistingGrantRevokedAt = existing?.RevokedAt,
            ExistingGrantReplacedAt = existing?.ReplacedAt,
            EligibleRefs = eligible,
        };
        return Ok(requestId, ResultCodes.GrantPreview, new JsonObject
        {
            ["client_id"] = client.ClientId,
            ["capability"] = capability,
            ["scope"] = scope.ToJson(),
            ["max_results"] = maxResults,
            ["allow_sensitive"] = false,
            ["expires_at"] = expiresAt,
            ["eligible_refs"] = JsonHelp.ToArray(eligible),
            ["added_refs"] = JsonHelp.ToArray(added),
            ["removed_refs"] = JsonHelp.ToArray(removed),
            ["preview_id"] = previewId,
        });
    }

    private JsonObject HandleGrantSave(ConnectionContext ctx, string requestId, JsonObject p)
    {
        var started = _clockNow();
        JsonHelp.CheckKeys(p, "preview_id");
        var previewId = JsonHelp.RequiredString(p, "preview_id", 64);
        if (!_grantPreviews.TryGetValue(previewId, out var s) || s.ConnectionId != ctx.ConnectionId)
            throw new ProtocolException(ResultCodes.StalePreview);
        _grantPreviews.Remove(previewId);
        var now = Options.Clock.Now;
        if (now >= s.ExpiresAbs) throw new ProtocolException(ResultCodes.StalePreview);
        if (Policy.GetClient(s.ClientId) is null) throw new ProtocolException(ResultCodes.StalePreview);
        var cur = Policy.GetCurrentGrant(s.ClientId, s.Capability);
        if (!SameNullable(cur?.GrantId, s.ExistingGrantId) || !SameNullable(cur?.CreatedAt, s.ExistingGrantCreatedAt) ||
            !SameNullable(cur?.RevokedAt, s.ExistingGrantRevokedAt) || !SameNullable(cur?.ReplacedAt, s.ExistingGrantReplacedAt))
            throw new ProtocolException(ResultCodes.StalePreview);
        var eligible = ComputeEligibleRefs(s.Scope, now);
        if (!eligible.SequenceEqual(s.EligibleRefs)) throw new ProtocolException(ResultCodes.StalePreview);

        var grant = new GrantRecord
        {
            GrantId = IdGenerator.NewGrantId(),
            ClientId = s.ClientId,
            Capability = s.Capability,
            ScopeMode = s.Scope.Mode,
            CategoriesJson = JsonHelp.ToArray(s.Scope.Categories).ToJsonString(MetaJson.Options),
            EntryIdsJson = JsonHelp.ToArray(s.Scope.EntryIds).ToJsonString(MetaJson.Options),
            MaxResults = s.MaxResults,
            AllowSensitive = false,
            CreatedBy = "user:local",
            CreatedAt = FieldRules.FormatTime(now),
            ExpiresAt = s.ExpiresAt,
        };
        Policy.CreateGrantReplacing(grant, grant.CreatedAt);
        // Any earlier grant preview for this client is stale now.
        foreach (var id in _grantPreviews.Where(kv => kv.Value.ClientId == s.ClientId && kv.Value.Capability == s.Capability)
                     .Select(kv => kv.Key).ToList())
            _grantPreviews.Remove(id);
        AuditEvent("desktop", requestId, "grant", ResultCodes.GrantCreated, started, clientId: s.ClientId,
            capability: s.Capability, grantId: grant.GrantId);
        return Ok(requestId, ResultCodes.GrantCreated, new JsonObject
        {
            ["grant_id"] = grant.GrantId,
            ["client_id"] = grant.ClientId,
            ["capability"] = grant.Capability,
            ["scope"] = s.Scope.ToJson(),
            ["max_results"] = grant.MaxResults,
            ["allow_sensitive"] = false,
            ["expires_at"] = grant.ExpiresAt,
        });
    }

    private static bool SameNullable(string? a, string? b) => a == b;

    private JsonObject HandleGrantRevoke(string requestId, JsonObject p)
    {
        var started = _clockNow();
        JsonHelp.CheckKeys(p, "client_id", "capability", "grant_id");
        var clientId = JsonHelp.RequiredString(p, "client_id", 64);
        if (!FieldRules.IsValidTokenId(clientId)) throw new ProtocolException(ResultCodes.InvalidParams);
        if (Policy.GetClient(clientId) is null) throw new ProtocolException(ResultCodes.ClientNotFound);
        var capability = JsonHelp.RequiredString(p, "capability", 64);
        if (capability != "memory.search") throw new ProtocolException(ResultCodes.DeniedCapability);
        var grantId = JsonHelp.RequiredString(p, "grant_id", 64);
        if (!FieldRules.IsValidTokenId(grantId)) throw new ProtocolException(ResultCodes.InvalidParams);

        var current = Policy.GetCurrentGrant(clientId, capability);
        var grant = Policy.GetGrant(grantId);
        if (current is null || current.GrantId != grantId)
        {
            if (current is null && grant is not null && grant.ClientId == clientId && grant.Capability == capability &&
                grant.RevokedAt is not null)
            {
                return Ok(requestId, ResultCodes.GrantRevoked, new JsonObject
                {
                    ["client_id"] = clientId,
                    ["active"] = false,
                    ["revoked_at"] = grant.RevokedAt,
                });
            }
            throw new ProtocolException(ResultCodes.StaleGrant);
        }
        if (current.RevokedAt is not null)
        {
            return Ok(requestId, ResultCodes.GrantRevoked, new JsonObject
            {
                ["client_id"] = clientId,
                ["active"] = false,
                ["revoked_at"] = current.RevokedAt,
            });
        }
        var revokedAt = FieldRules.FormatTime(Options.Clock.Now);
        if (!Policy.RevokeGrant(grantId, revokedAt)) throw new ProtocolException(ResultCodes.StaleGrant);
        foreach (var id in _grantPreviews.Where(kv => kv.Value.ClientId == clientId && kv.Value.Capability == capability)
                     .Select(kv => kv.Key).ToList())
            _grantPreviews.Remove(id);
        AuditEvent("desktop", requestId, "revoke", ResultCodes.GrantRevoked, started, clientId: clientId,
            capability: capability, grantId: grantId);
        return Ok(requestId, ResultCodes.GrantRevoked, new JsonObject
        {
            ["client_id"] = clientId,
            ["active"] = false,
            ["revoked_at"] = revokedAt,
        });
    }

    // ---------- status & history ----------
    private JsonObject HandleStatusGet(string requestId, JsonObject p)
    {
        JsonHelp.CheckKeys(p, "client_id", "operation_id");
        var clientId = JsonHelp.OptionalString(p, "client_id", 64);
        var operationId = JsonHelp.OptionalString(p, "operation_id", 64);
        if (clientId is not null && operationId is not null) throw new ProtocolException(ResultCodes.InvalidParams);
        var service = _maintenance ? "maintenance" : "ready";
        var index = _maintenance ? "rebuilding" : _indexState;
        if (clientId is not null)
        {
            if (!FieldRules.IsValidTokenId(clientId)) throw new ProtocolException(ResultCodes.InvalidParams);
            if (Policy.GetClient(clientId) is null) throw new ProtocolException(ResultCodes.ClientNotFound);
            var cur = Policy.GetCurrentGrant(clientId, "memory.search");
            var active = cur is not null && cur.IsActiveAt(Options.Clock.Now);
            JsonNode? activeGrant = active
                ? new JsonObject
                {
                    ["grant_id"] = cur!.GrantId,
                    ["capability"] = cur.Capability,
                    ["scope"] = cur.Scope.ToJson(),
                    ["max_results"] = cur.MaxResults,
                    ["allow_sensitive"] = cur.AllowSensitive,
                    ["expires_at"] = cur.ExpiresAt,
                    ["created_at"] = cur.CreatedAt,
                }
                : null;
            var data = new JsonObject
            {
                ["service"] = service,
                ["index"] = index,
                ["paired"] = true,
                ["client_id"] = clientId,
                ["capability"] = "memory.search",
                ["active_grant"] = activeGrant,
                ["revoked_at"] = cur?.RevokedAt,
            };
            if (_maintenance) data["reason"] = "INDEX_MAINTENANCE";
            return Ok(requestId, ResultCodes.Status, data);
        }
        if (operationId is not null)
        {
            if (!FieldRules.IsValidTokenId(operationId)) throw new ProtocolException(ResultCodes.InvalidParams);
            var op = Policy.GetPurgeOp(operationId) ?? throw new ProtocolException(ResultCodes.NotFound);
            var data = new JsonObject
            {
                ["service"] = service,
                ["index"] = index,
                ["operation"] = new JsonObject
                {
                    ["state"] = op.State,
                    ["count"] = op.Count,
                },
            };
            if (_maintenance) data["reason"] = "INDEX_MAINTENANCE";
            return Ok(requestId, ResultCodes.Status, data);
        }
        var basic = new JsonObject { ["service"] = service, ["index"] = index };
        if (_maintenance) basic["reason"] = "INDEX_MAINTENANCE";
        return Ok(requestId, ResultCodes.Status, basic);
    }

    private JsonObject HandleHistoryList(string requestId, JsonObject p)
    {
        JsonHelp.CheckKeys(p, "client_id", "limit");
        var clientId = JsonHelp.OptionalString(p, "client_id", 64);
        if (clientId is not null && !FieldRules.IsValidTokenId(clientId)) throw new ProtocolException(ResultCodes.InvalidParams);
        int limit = JsonHelp.OptionalInt(p, "limit") ?? 50;
        if (limit < 1 || limit > 200) throw new ProtocolException(ResultCodes.InvalidParams);
        var events = Audit.ListForOwner(clientId, limit);
        var arr = new JsonArray();
        foreach (var e in events) arr.Add(e);
        return Ok(requestId, ResultCodes.History, new JsonObject { ["events"] = arr });
    }

    // ---------- index rebuild ----------
    private JsonObject HandleIndexRebuild(ConnectionContext ctx, string requestId, JsonObject p)
    {
        var started = _clockNow();
        if (_maintenance) return Error(requestId, ResultCodes.LocalServiceUnavailable);
        if (ctx.Role != ConnectionRole.Desktop)
        {
            lock (_gate)
            {
                AuditEvent(ctx.Role == ConnectionRole.Adapter ? "adapter:" + ctx.ClientId : "service", requestId, "deny",
                    ResultCodes.DeniedCapability, started, clientId: ctx.ClientId);
            }
            return Error(requestId, ResultCodes.DeniedCapability);
        }
        try
        {
            JsonHelp.CheckKeys(p);
        }
        catch (ProtocolException pe)
        {
            return Error(requestId, pe.Code);
        }
        lock (_gate)
        {
            if (_maintenance) return Error(requestId, ResultCodes.LocalServiceUnavailable);
            _maintenance = true;
            _indexState = "rebuilding";
            _maintenanceReason = "INDEX_MAINTENANCE";
            _previews.Clear();
            _grantPreviews.Clear();
            _purgeConfirmations.Clear();
        }
        RebuildCounts counts;
        try
        {
            counts = RebuildIndexCore();
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _maintenance = false;
                _indexState = "ready";
                _maintenanceReason = null;
                AuditEvent("desktop", requestId, "index", ErrorSanitizer.CodeOf(ex), started);
            }
            return Error(requestId, ErrorSanitizer.CodeOf(ex));
        }
        lock (_gate)
        {
            _maintenance = false;
            _indexState = "ready";
            _maintenanceReason = null;
            AuditEvent("desktop", requestId, "index", ResultCodes.IndexRebuilt, started, count: counts.Indexed);
        }
        return Ok(requestId, ResultCodes.IndexRebuilt, new JsonObject
        {
            ["indexed"] = counts.Indexed,
            ["history_validated"] = counts.HistoryValidated,
            ["skipped"] = counts.Skipped,
        });
    }

    private sealed class RebuildCounts
    {
        public int Indexed;
        public int HistoryValidated;
        public int Skipped;
    }

    private RebuildCounts RebuildIndexCore()
    {
        var counts = new RebuildCounts();
        // Policy data is only read during rebuild. index.db is deleted and rebuilt from Markdown files.
        var manifest = Policy.ListCurrentEntryStatesReadOnly().ToDictionary(s => s.MemoryId);
        var deletions = Policy.ListDeletionsReadOnly().Select(d => d.MemoryId).ToHashSet();
        foreach (var blocked in Policy.ListBlockedPurgeIdsReadOnly()) deletions.Add(blocked);

        Index.DeleteDatabaseFiles();
        Index.EnsureSchema();
        if (Options.RebuildDelay > TimeSpan.Zero) Thread.Sleep(Options.RebuildDelay);

        var entryFiles = Directory.Exists(EntriesDir)
            ? Directory.GetFiles(EntriesDir, "*.md", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
            : Enumerable.Empty<string>();
        foreach (var file in entryFiles)
        {
            if (!File.Exists(file)) continue;
            var fileName = Path.GetFileNameWithoutExtension(file);
            if (File.Exists(file) && MarkdownFormat.TryParse(File.ReadAllText(file, Utf8NoBom), out var doc, out _) &&
                doc is not null && fileName == doc.Meta.Id && doc.Meta.Lifecycle == "active" &&
                doc.Meta.ContentHash == Hashing.ContentHash(doc.Body) &&
                manifest.TryGetValue(doc.Meta.Id, out var state) && state.State == "ok" &&
                state.Version == doc.Meta.Version && state.BodySha256 == Hashing.Sha256Hex(doc.Body) &&
                MetaJson.Same(doc.Meta, state.Meta()) && !deletions.Contains(doc.Meta.Id))
            {
                Index.UpsertEntry(doc);
                counts.Indexed++;
            }
            else
            {
                counts.Skipped++;
            }
        }

        if (Directory.Exists(HistoryDir))
        {
            foreach (var dir in Directory.GetDirectories(HistoryDir).OrderBy(d => d, StringComparer.Ordinal))
            {
                var memoryId = Path.GetFileName(dir);
                foreach (var file in Directory.GetFiles(dir, "v*.md").OrderBy(f => f, StringComparer.Ordinal))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    bool valid = false;
                    if (name.Length > 1 && int.TryParse(name[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var ver) && ver >= 1)
                    {
                        if (MarkdownFormat.TryParse(File.ReadAllText(file, Utf8NoBom), out var hdoc, out _) && hdoc is not null &&
                            hdoc.Meta.Id == memoryId && hdoc.Meta.Version == ver &&
                            hdoc.Meta.ContentHash == Hashing.ContentHash(hdoc.Body))
                            valid = true;
                    }
                    if (valid) counts.HistoryValidated++;
                    else counts.Skipped++;
                }
            }
        }
        return counts;
    }

    // ---------- purge ----------
    private JsonObject HandlePurgePrepare(ConnectionContext ctx, string requestId, JsonObject p)
    {
        JsonHelp.CheckKeys(p, "ref", "if_updated_at");
        var refText = JsonHelp.RequiredString(p, "ref", 64);
        var ifUpdated = JsonHelp.RequiredString(p, "if_updated_at", 64);
        if (!FieldRules.IsValidTimeText(ifUpdated)) throw new ProtocolException(ResultCodes.InvalidParams);
        var doc = RequireCurrentEntry(refText, ifUpdated, out var state, out var meta);
        int versionCount = 1; // current file
        var hdir = Path.Combine(HistoryDir, meta.Id);
        if (Directory.Exists(hdir)) versionCount += Directory.GetFiles(hdir, "v*.md").Length;
        var confirmationId = IdGenerator.NewOpaqueId("delete", 10);
        _purgeConfirmations[confirmationId] = new PurgeConfirmation
        {
            ConfirmationId = confirmationId,
            ConnectionId = ctx.ConnectionId,
            Ref = meta.Ref,
            MemoryId = meta.Id,
            Version = meta.Version,
            UpdatedAt = meta.UpdatedAt,
            VersionCount = versionCount,
            ExpiresAt = Options.Clock.Now.Add(Options.PurgeConfirmationLifetime),
        };
        return Ok(requestId, ResultCodes.PurgeConfirmRequired, new JsonObject
        {
            ["ref"] = meta.Ref,
            ["version_count"] = versionCount,
            ["confirmation_id"] = confirmationId,
        });
    }

    private JsonObject HandlePurgeCommit(ConnectionContext ctx, string requestId, JsonObject p)
    {
        var started = _clockNow();
        JsonHelp.CheckKeys(p, "confirmation_id", "ref");
        var confirmationId = JsonHelp.RequiredString(p, "confirmation_id", 64);
        var refText = JsonHelp.RequiredString(p, "ref", 64);
        if (!_purgeConfirmations.TryGetValue(confirmationId, out var conf) || conf.ConnectionId != ctx.ConnectionId)
            throw new ProtocolException(ResultCodes.StalePreview);
        _purgeConfirmations.Remove(confirmationId);
        var now = Options.Clock.Now;
        if (now >= conf.ExpiresAt || conf.Ref != refText) throw new ProtocolException(ResultCodes.StalePreview);
        var state = Policy.GetCurrentEntryState(conf.MemoryId) ?? throw new ProtocolException(ResultCodes.NotFound);
        if (state.Version != conf.Version || state.Meta().UpdatedAt != conf.UpdatedAt || state.State != "ok")
            throw new ProtocolException(ResultCodes.StaleEntry);
        if (Policy.HasBlockingPurge(conf.MemoryId) || Policy.GetDeletion(conf.MemoryId) is not null)
            throw new ProtocolException(ResultCodes.StateConflict);

        var op = new PurgeOpRecord
        {
            OperationId = IdGenerator.NewOpaqueId("purge", 10),
            MemoryId = conf.MemoryId,
            State = ResultCodes.PurgePending,
            Count = 0,
            ReasonCode = "user_purge",
            MaxVersion = state.Version,
            CreatedAt = FieldRules.FormatTime(now),
            UpdatedAt = FieldRules.FormatTime(now),
        };
        Policy.InsertPurgeOp(op);
        return ExecutePurge(op, started, requestId);
    }

    private JsonObject HandlePurgeRetry(string requestId, JsonObject p)
    {
        var started = _clockNow();
        JsonHelp.CheckKeys(p, "operation_id");
        var operationId = JsonHelp.RequiredString(p, "operation_id", 64);
        if (!FieldRules.IsValidTokenId(operationId)) throw new ProtocolException(ResultCodes.InvalidParams);
        var op = Policy.GetPurgeOp(operationId) ?? throw new ProtocolException(ResultCodes.NotFound);
        if (op.State == ResultCodes.Purged || op.MemoryId is null)
        {
            return Ok(requestId, ResultCodes.Purged, new JsonObject { ["operation_id"] = op.OperationId, ["count"] = op.Count });
        }
        return ExecutePurge(op, started, requestId);
    }

    private JsonObject ExecutePurge(PurgeOpRecord op, DateTimeOffset started, string requestId)
    {
        try
        {
            CleanupAndVerifyPurge(op);
            var nowStr = FieldRules.FormatTime(Options.Clock.Now);
            Policy.UpdatePurgeOp(op.OperationId, ResultCodes.Purged, 1, true, nowStr, null);
            AuditEvent("desktop", requestId, "purge", ResultCodes.Purged, started, count: 1);
            return Ok(requestId, ResultCodes.PurgePending, new JsonObject
            {
                ["operation_id"] = op.OperationId,
                ["blocked"] = true,
            });
        }
        catch (Exception ex)
        {
            var errorCode = ErrorSanitizer.CodeOf(ex);
            Policy.UpdatePurgeOp(op.OperationId, ResultCodes.PurgeFailed, 0, false, FieldRules.FormatTime(Options.Clock.Now),
                errorCode == ResultCodes.InternalError ? "PURGE_FAILED" : errorCode);
            AuditEvent("desktop", requestId, "purge", ResultCodes.PurgeFailed, started, count: 0);
            return Ok(requestId, ResultCodes.PurgeFailed, new JsonObject
            {
                ["operation_id"] = op.OperationId,
                ["blocked"] = true,
            });
        }
    }

    private HashSet<string> CollectPurgeNeedles(string memoryId)
    {
        var bodies = new HashSet<string>(StringComparer.Ordinal);
        void AddBodyFromFile(string path)
        {
            if (!File.Exists(path)) return;
            var text = File.ReadAllText(path, Utf8NoBom);
            if (MarkdownFormat.TryParse(text, out var doc, out _) && doc is not null)
            {
                if (doc.Body.Length > 0) bodies.Add(doc.Body);
            }
            else if (text.Length > 0)
            {
                bodies.Add(text);
            }
        }
        if (Directory.Exists(EntriesDir))
        {
            foreach (var f in Directory.GetFiles(EntriesDir, memoryId + ".md", SearchOption.AllDirectories)) AddBodyFromFile(f);
        }
        var hdir = Path.Combine(HistoryDir, memoryId);
        if (Directory.Exists(hdir))
        {
            foreach (var f in Directory.GetFiles(hdir)) AddBodyFromFile(f);
        }
        if (Index.Exists)
        {
            foreach (var e in Index.LoadAllEntries().Where(e => e.MemoryId == memoryId))
            {
                if (e.Body.Length > 0) bodies.Add(e.Body);
            }
        }
        return bodies;
    }

    private static void SafeDeleteFile(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    private void PurgeManagedDir(string dir, string memoryId, IReadOnlyCollection<string> bodyNeedles)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
        {
            bool match = Path.GetFileName(file).Contains(memoryId, StringComparison.Ordinal);
            if (!match)
            {
                // Do not discard the only copy of the search text while any managed file
                // is unreadable. A later retry must still find caches without an ID in their name.
                var text = File.ReadAllText(file, Utf8NoBom);
                if (text.Contains(memoryId, StringComparison.Ordinal) ||
                    bodyNeedles.Any(b => text == b || (Utf8NoBom.GetByteCount(b) >= 12 && text.Contains(b, StringComparison.Ordinal))))
                    match = true;
            }
            if (match) SafeDeleteFile(file);
        }
    }

    private void CleanupAndVerifyPurge(PurgeOpRecord op)
    {
        var memoryId = op.MemoryId ?? throw new ProtocolException(ResultCodes.NotFound);
        var nowStr = FieldRules.FormatTime(Options.Clock.Now);
        var bodies = CollectPurgeNeedles(memoryId);
        var bodyList = bodies.Where(b => b.Length > 0).ToList();

        // 1. Managed caches and staging files first, so a locked cache file fails before body files are gone.
        PurgeManagedDir(CacheDir, memoryId, bodyList);
        PurgeManagedDir(TmpDir, memoryId, bodyList);

        // 2. Related inbox drafts.
        PurgeManagedDir(InboxDir, memoryId, bodyList);

        // Files quarantined by reconciliation retain their original ID in the name.
        foreach (var f in Directory.EnumerateFiles(QuarantineDir, "*_" + memoryId + ".md"))
            SafeDeleteFile(f);

        // 3. Current body and all historical versions.
        if (Directory.Exists(EntriesDir))
        {
            foreach (var f in Directory.GetFiles(EntriesDir, memoryId + ".md", SearchOption.AllDirectories))
                SafeDeleteFile(f);
        }
        var hdir = Path.Combine(HistoryDir, memoryId);
        if (Directory.Exists(hdir)) Directory.Delete(hdir, true);
        if (Directory.Exists(HistoryDir))
        {
            foreach (var f in Directory.GetFiles(HistoryDir, memoryId + ".md", SearchOption.AllDirectories))
                SafeDeleteFile(f);
        }

        // 4. Remove links to the memory from audit history while keeping time/action/result.
        Audit.ScrubMemory(memoryId);

        // 5. Index rows, FTS rows, list cache; secure_delete + VACUUM.
        if (Index.Exists)
        {
            Index.DeleteMemory(memoryId);
            Index.Vacuum();
        }

        // 6. Policy finalization: per-card grant removal, manifest cleanup, minimal deletion marker.
        var changes = Policy.FinalizePurge(memoryId, new DeletionRecord
        {
            MemoryId = memoryId,
            MaxVersion = op.MaxVersion,
            DeletedAt = nowStr,
            ReasonCode = "user_purge",
        }, nowStr);
        foreach (var change in changes)
        {
            AuditEvent("desktop", "", "revoke", change.Revoked ? ResultCodes.GrantRevoked : "GRANT_UPDATED", _clockNow(),
                count: 1, clientId: change.ClientId, grantId: change.GrantId);
        }
        _previews.Clear();

        // 7. Verification over managed files and index.db. policy.db is excluded because the deletion marker lives there.
        int residue = CountResidue(memoryId, bodyList);
        if (residue > 0) throw new InvalidOperationException("PURGE_RESIDUE");
    }

    private int CountResidue(string memoryId, IReadOnlyList<string> bodies)
    {
        int hits = 0;
        // Target body files must be gone.
        if (Directory.Exists(EntriesDir) && Directory.GetFiles(EntriesDir, memoryId + ".md", SearchOption.AllDirectories).Length > 0)
            hits++;
        if (Directory.Exists(Path.Combine(HistoryDir, memoryId))) hits++;
        // Managed caches, staging files, inbox drafts and logs must not mention the id or any version body.
        var textNeedles = new List<string> { memoryId };
        // One-character bodies can occur in every JSON key or SQLite header.
        // Short strings use logical record checks and exact cache contents instead.
        textNeedles.AddRange(bodies.Where(b => Utf8NoBom.GetByteCount(b) >= 12));
        foreach (var dir in new[] { CacheDir, TmpDir, InboxDir, LogsDir })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(file, Utf8NoBom);
                if (dir != LogsDir && bodies.Contains(text)) hits++;
                foreach (var n in textNeedles)
                    if (text.Contains(n, StringComparison.Ordinal)) hits++;
            }
        }
        // Index rows for the memory itself must be gone.
        if (Index.Exists) hits += Index.CountRowsForMemory(memoryId);
        // Binary residue scan for needles that are not legitimately shared with other live entries
        // (duplicate bodies or dangling derived_from references in other cards are not residue of this entry).
        var others = Index.Exists ? Index.LoadAllEntries() : new List<IndexEntry>();
        var indexNeedles = new List<string>();
        foreach (var b in bodies.Where(b => Utf8NoBom.GetByteCount(b) >= 12))
        {
            if (!others.Any(o => o.Body.Contains(b, StringComparison.Ordinal))) indexNeedles.Add(b);
        }
        bool idReferencedElsewhere = others.Any(o => o.DerivedFromJson.Contains(memoryId, StringComparison.Ordinal) ||
                                                     o.SupersedesJson.Contains(memoryId, StringComparison.Ordinal));
        if (!idReferencedElsewhere) indexNeedles.Add(memoryId);
        var needleBytes = indexNeedles.Select(n => Utf8NoBom.GetBytes(n)).Where(b => b.Length > 0).ToList();
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            var p = Index.DatabasePath + suffix;
            if (!File.Exists(p)) continue;
            var data = File.ReadAllBytes(p);
            foreach (var n in needleBytes)
                if (ContainsBytes(data, n)) hits++;
        }
        return hits;
    }

    private static bool ContainsBytes(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0) return false;
        if (needle.Length > haystack.Length) return false;
        return haystack.AsSpan().IndexOf(needle) >= 0;
    }

    // ---------- pairing ----------
    public JsonObject BeginPairing(ConnectionContext ctx, string requestId, JsonObject p, PeerProcessInfo peer)
    {
        if (ctx.Role != ConnectionRole.Unauthenticated) return Error(requestId, ResultCodes.InvalidParams);
        try
        {
            JsonHelp.CheckKeys(p, "client_name", "instance");
            var clientName = JsonHelp.RequiredString(p, "client_name", 64);
            var instance = JsonHelp.RequiredString(p, "instance", 64);
            if (!FieldRules.SafeNameRegex.Match(clientName).Success || !FieldRules.SafeNameRegex.Match(instance).Success)
                throw new ProtocolException(ResultCodes.InvalidParams);
            if (string.IsNullOrEmpty(peer.ExePath) || string.IsNullOrEmpty(peer.ExeSha256) ||
                !peer.ValidLaunch(instance, Options.AllowInProcessTestAdapter) || !peer.StillRunning())
                return Error(requestId, ResultCodes.PairingRejected);
            lock (_gate)
            {
                var now = Options.Clock.Now;
                var pairingId = IdGenerator.NewOpaqueId("pair", 10);
                var code = IdGenerator.NewPairingCode();
                var salt = IdGenerator.NewOpaqueId("cs", 8);
                var rec = new PairingRecord
                {
                    PairingId = pairingId,
                    CodeHash = Hashing.Sha256Hex(salt + "|" + code),
                    CodeSalt = salt,
                    ClientName = clientName,
                    Instance = instance,
                    ExePath = peer.ExePath,
                    ExeSha256 = peer.ExeSha256,
                    ParentExe = peer.ParentExe,
                    ParentSha256 = peer.ParentSha256,
                    CreatedAt = FieldRules.FormatTime(now),
                    ExpiresAt = FieldRules.FormatTime(now.Add(Options.PairingLifetime)),
                };
                Policy.InsertPairing(rec);
                ctx.VerifyLaunch = peer.StillRunning;
                ctx.Role = ConnectionRole.PairingPending;
                ctx.PairingId = pairingId;
                return Ok(requestId, ResultCodes.PairingCodeIssued, new JsonObject
                {
                    ["pairing_id"] = pairingId,
                    ["pairing_code"] = code,
                    ["expires_at"] = rec.ExpiresAt,
                });
            }
        }
        catch (ProtocolException pe)
        {
            return Error(requestId, pe.Code);
        }
    }

    private JsonObject HandlePairingApprove(ConnectionContext ctx, string requestId, JsonObject p)
    {
        JsonHelp.CheckKeys(p, "pairing_id", "pairing_code");
        var pairingId = JsonHelp.RequiredString(p, "pairing_id", 64);
        var code = JsonHelp.RequiredString(p, "pairing_code", 16);
        if (!FieldRules.IsValidTokenId(pairingId)) throw new ProtocolException(ResultCodes.InvalidParams);
        var rec = Policy.GetPairing(pairingId) ?? throw new ProtocolException(ResultCodes.PairingUnknown);
        var now = Options.Clock.Now;
        if (rec.ApprovedAt is not null) throw new ProtocolException(ResultCodes.PairingRejected);
        if (!FieldRules.TryParseTime(rec.ExpiresAt, out var exp) || now.UtcDateTime >= exp.UtcDateTime)
            throw new ProtocolException(ResultCodes.PairingExpired);
        if (Hashing.Sha256Hex(rec.CodeSalt + "|" + code) != rec.CodeHash)
            throw new ProtocolException(ResultCodes.PairingRejected);
        if (rec.ParentSha256.Length != 64 || IsPairingConnectionAlive?.Invoke(pairingId) != true)
            throw new ProtocolException(ResultCodes.PairingRejected);

        var clientId = IdGenerator.NewClientId();
        while (Policy.GetClient(clientId) is not null) clientId = IdGenerator.NewClientId();
        var token = IdGenerator.NewToken();
        var tokenSalt = IdGenerator.NewOpaqueId("ts", 8);
        var client = new ClientRecord
        {
            ClientId = clientId,
            ClientName = rec.ClientName,
            Instance = rec.Instance,
            ExePath = rec.ExePath,
            ExeSha256 = rec.ExeSha256,
            ParentExe = rec.ParentExe,
            ParentSha256 = rec.ParentSha256,
            PairedAt = FieldRules.FormatTime(now),
            TokenHash = Hashing.Sha256Hex(tokenSalt + "|" + token),
            TokenSalt = tokenSalt,
        };
        if (!Policy.ApprovePairing(pairingId, client, client.PairedAt))
            throw new ProtocolException(ResultCodes.PairingRejected);
        CredentialStore.Write(Profile, "client:" + clientId, token);
        AuditEvent("desktop", requestId, "pair", "CLIENT_PAIRED", _clockNow(), clientId: clientId, capability: "memory.search");
        return Ok(requestId, ResultCodes.PairingApproved, new JsonObject
        {
            ["client_id"] = clientId,
            ["exe_sha256"] = client.ExeSha256,
            ["authorized"] = false,
        });
    }

    private JsonObject HandlePairingStatus(ConnectionContext ctx, string requestId, JsonObject p)
    {
        JsonHelp.CheckKeys(p, "pairing_id");
        var pairingId = JsonHelp.RequiredString(p, "pairing_id", 64);
        if (pairingId != ctx.PairingId) throw new ProtocolException(ResultCodes.PairingUnknown);
        var rec = Policy.GetPairing(pairingId) ?? throw new ProtocolException(ResultCodes.PairingUnknown);
        var now = Options.Clock.Now;
        if (rec.ApprovedAt is null)
        {
            if (!FieldRules.TryParseTime(rec.ExpiresAt, out var exp) || now.UtcDateTime >= exp.UtcDateTime)
                throw new ProtocolException(ResultCodes.PairingExpired);
            return Ok(requestId, ResultCodes.PairingPending, new JsonObject
            {
                ["state"] = "pending",
                ["expires_at"] = rec.ExpiresAt,
            });
        }
        if (rec.Used || rec.ClientId is null) throw new ProtocolException(ResultCodes.PairingRejected);
        var token = CredentialStore.Read(Profile, "client:" + rec.ClientId);
        if (token is null) throw new ProtocolException(ResultCodes.PairingRejected);
        if (!Policy.MarkPairingUsed(pairingId)) throw new ProtocolException(ResultCodes.PairingRejected);
        ctx.PairingId = null;
        return Ok(requestId, ResultCodes.PairingApproved, new JsonObject
        {
            ["client_id"] = rec.ClientId,
            ["token"] = token,
            ["exe_sha256"] = rec.ExeSha256,
        });
    }
}
