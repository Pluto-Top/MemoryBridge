using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace MemoryBridge.Service;

// The offline edition has one local parent and no listening endpoint. The two
// practice identities can only be used via the owner's explicit local probe.
internal static class LocalHost
{
    public static int Main(string[] args)
    {
        if (args.Length != 0 || !Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        try
        {
            var home = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrEmpty(home) || !Path.IsPathFullyQualified(home)) return 3;
            string root = Path.Combine(home, "MemoryBridge", "Cabinet");
            Directory.CreateDirectory(root);
            using var exclusive = new FileStream(Path.Combine(root, ".cabinet.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            using var service = new MemoryService(new ServiceOptions { Profile = "cabinet", Root = root });
            service.PrepareCabinet();
            var owner = new ConnectionContext { Role = ConnectionRole.Desktop };
            while (PipeFraming.ReadFrame(input) is JsonObject frame)
            {
                var id = frame["request_id"]?.GetValue<string>();
                if (!FieldRules.IsValidRequestId(id) || frame["v"]?.GetValue<int>() != Protocol.Version ||
                    frame["params"] is not JsonObject p || frame["method"]?.GetValue<string>() is not string method)
                    return 4;
                JsonObject reply;
                try { reply = service.LocalRequest(owner, id!, method, p); }
                catch (ProtocolException e) { reply = MemoryService.Error(id!, e.Code); }
                catch { reply = MemoryService.Error(id!, ResultCodes.InternalError); }
                PipeFraming.WriteFrame(output, reply);
            }
            service.OnDisconnected(owner);
            return 0;
        }
        catch (IOException) { return 5; }
        catch { return 6; }
    }
}

public sealed partial class MemoryService
{
    private static readonly string[] PracticeIds = ["cli_localA", "cli_localB"];

    internal void PrepareCabinet()
    {
        if (Policy.MetaGet("cabinet_id") is null) Policy.MetaSet("cabinet_id", Guid.NewGuid().ToString("N"));
        using var db = Policy.OpenWrite();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS disputes (a TEXT PRIMARY KEY, b TEXT NOT NULL UNIQUE);
            INSERT OR IGNORE INTO clients
            (client_id, client_name, instance, exe_path, exe_sha256, parent_exe, parent_sha256, paired_at, token_hash, token_salt)
            VALUES ('cli_localA','本机练习甲','A','','','','',@now,'',''),
                   ('cli_localB','本机练习乙','B','','','','',@now,'','');
            """;
        cmd.Parameters.AddWithValue("@now", FieldRules.FormatTime(_clockNow()));
        cmd.ExecuteNonQuery();
        tx.Commit();
        RecoverDisputes();
    }

    internal JsonObject LocalRequest(ConnectionContext owner, string id, string method, JsonObject p)
    {
        if (owner.Role != ConnectionRole.Desktop || owner.Closed || method.StartsWith("pairing.", StringComparison.Ordinal))
            return Error(id, ResultCodes.DeniedCapability);
        if (method == "preview.finish" && p.ContainsKey("target"))
            return Error(id, ResultCodes.DeniedCapability);
        // Require attributed edits through local.revise. Unlike the experimental
        // endpoint this guarantees a new version starts private.
        if (method == "memory.update") return Error(id, ResultCodes.InvalidParams);
        if (method == "local.probe")
        {
            JsonHelp.CheckKeys(p, "client_id", "query");
            var client = JsonHelp.RequiredString(p, "client_id", 64);
            if (!PracticeIds.Contains(client)) throw new ProtocolException(ResultCodes.DeniedCapability);
            return HandleRequest(new ConnectionContext { Role = ConnectionRole.Adapter, ClientId = client },
                id, "memory.search", new JsonObject { ["query"] = JsonHelp.RequiredString(p, "query", 512) });
        }
        if (method.StartsWith("local.", StringComparison.Ordinal) || method == "memory.set_lifecycle")
        {
            if (IsMaintenance) return Error(id, ResultCodes.LocalServiceUnavailable);
            EnsureReconciled();
            return method switch
            {
                "local.catalog" => Catalog(id, p),
                "local.version" => VersionInfo(id, p),
                "local.revise" => Revise(id, p),
                "memory.set_lifecycle" => Lifecycle(id, p),
                "local.dispute" => Dispute(id, p),
                "local.resolve" => Resolve(id, p),
                "local.candidate" => Candidate(id, p),
                "local.backup" => SaveBackup(id, p),
                "local.inspect" => RestoreBackup(id, p, false),
                "local.restore" => RestoreBackup(id, p, true),
                _ => Error(id, ResultCodes.InvalidParams)
            };
        }
        if (method is "memory.confirm" or "memory.set_sharing" or "library.preview")
        {
            var doc = RequireCurrentEntry(JsonHelp.RequiredString(p, "ref", 64), null, out _, out var m);
            if (m.Lifecycle != "active" || m.ConflictState == "open" || InDispute(m.Id))
                throw new ProtocolException(ResultCodes.StateConflict);
        }
        if (method == "preview.finish" && p["result_code"]?.GetValue<string>() == "COPIED_TO_CLIPBOARD" &&
            !RequirePreview(owner, JsonHelp.RequiredString(p, "preview_id", 64), out _).Checked)
            throw new ProtocolException(ResultCodes.PreviewInvalid);
        var result = HandleRequest(owner, id, method, p);
        if (method is "purge.commit" or "purge.retry") RecoverDisputes();
        return result;
    }

    private static JsonObject Data(string id, JsonObject data) => Ok(id, ResultCodes.Entry, data);

    private JsonObject Catalog(string id, JsonObject p)
    {
        JsonHelp.CheckKeys(p, "offset", "query");
        var offset = JsonHelp.OptionalInt(p,"offset") ?? 0;
        if (offset < 0) throw new ProtocolException(ResultCodes.InvalidParams);
        var term = JsonHelp.OptionalString(p,"query",512) ?? "";
        var rows = new JsonArray();
        var grants = Policy.ListCurrentUnrevokedGrants().Where(g => g.IsActiveAt(_clockNow())).ToList();
        var blocked = Policy.ListBlockedPurgeIdsReadOnly().ToHashSet();
        var pairs = Pairs().SelectMany(x => new[] { (x.a,x.b), (x.b,x.a) }).ToDictionary(x => x.Item1, x => x.Item2);
        int unavailable = 0, total = 0;
        foreach (var st in Policy.ListCurrentEntryStates().OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.MemoryId))
        {
            if (blocked.Contains(st.MemoryId) || Policy.GetDeletion(st.MemoryId) != null) continue;
            if (st.State != "ok") { unavailable++; continue; }
            var doc = ReadCurrentDocument(st);
            var m = doc.Meta;
            if (term.Length != 0 && !new[]{ doc.Body, m.Provenance.Client, m.Subject, m.Speaker }
                .Any(t=>t.Contains(term, StringComparison.OrdinalIgnoreCase))) continue;
            if (total++ < offset || rows.Count >= 100) continue;
            var covered = grants.Where(g => g.Scope.Contains(m.Category ?? "", m.Id)).Select(g => g.ClientId).ToList();
            rows.Add(new JsonObject {
                ["id"]=m.Id, ["ref"]=m.Ref, ["updated_at"]=m.UpdatedAt, ["kind"]=m.Kind, ["version"]=m.Version,
                ["excerpt"]=MakeExcerpt(doc.Body, term), ["category"]=m.Category, ["confirmation"]=m.Confirmation,
                ["speaker"]=m.Speaker, ["subject"]=m.Subject, ["client"]=m.Provenance.Client,
                ["lifecycle"]=m.Lifecycle, ["sharing_scope"]=m.SharingScope, ["sensitivity"]=m.Sensitivity,
                ["peer"]=pairs.GetValueOrDefault(m.Id), ["conflict_state"]=m.ConflictState,
                ["is_expired"]=m.ValidUntil != null && ParseTimeOrMin(m.ValidUntil) <= _clockNow(),
                ["covered"]=JsonHelp.ToArray(covered)
            });
        }
        var pending = new JsonArray();
        using var db = Policy.OpenReadOnly();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT operation_id FROM purge_ops WHERE memory_id IS NOT NULL AND state IN ('PURGE_PENDING','PURGE_FAILED')";
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) pending.Add(reader.GetString(0));
        return Data(id,new JsonObject { ["items"]=rows, ["total"]=total, ["unavailable"]=unavailable, ["pending"]=pending });
    }

    private JsonObject VersionInfo(string id, JsonObject p)
    {
        JsonHelp.CheckKeys(p,"ref");
        var reference = JsonHelp.RequiredString(p, "ref", 64);
        if (!RefParser.TryParse(reference, out var key, out var version) || Policy.GetDeletion(key)!=null ||
            Policy.HasBlockingPurge(key) || Policy.GetCurrentEntryState(key)?.State!="ok")
            throw new ProtocolException(ResultCodes.NotFound);
        var state = Policy.GetEntryState(key,version);
        if (state == null || state.State!="ok" || !TryReadVersionDocument(key,version,out var doc) || doc==null ||
            !MetaJson.Same(doc.Meta,state.Meta()) || Hashing.Sha256Hex(doc.Body)!=state.BodySha256)
            throw new ProtocolException(ResultCodes.StateConflict);
        var m=doc.Meta;
        return Data(id, new JsonObject { ["ref"]=m.Ref, ["body"]=doc.Body, ["speaker"]=m.Speaker, ["subject"]=m.Subject,
            ["client"]=m.Provenance.Client, ["captured_at"]=m.Provenance.CapturedAt, ["updated_at"]=m.UpdatedAt,
            ["current"]=state.IsCurrent, ["category"]=m.Category, ["version"]=m.Version });
    }
}
