using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;

namespace MemoryBridge.Service;

public interface IClock
{
    DateTimeOffset Now { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;
}

/// <summary>Test clock with an explicitly controlled instant.</summary>
public sealed class ManualClock : IClock
{
    public DateTimeOffset Current { get; set; }
    public ManualClock(DateTimeOffset start) { Current = start; }
    public DateTimeOffset Now => Current;
    public void Advance(TimeSpan delta) => Current = Current.Add(delta);
}

public static class ProfileResolver
{
    public const string AppFolderName = "LocalMemory";

    public static string ResolveRoot(string profile, string? localAppDataOverride = null)
    {
        if (!FieldRules.IsValidProfileName(profile)) throw new ProtocolException(ResultCodes.InvalidParams);
        var baseDir = localAppDataOverride
                      ?? Environment.GetEnvironmentVariable("LOCALAPPDATA")
                      ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDir, AppFolderName, profile);
    }

    public static string CurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("no user sid");
    }

    public static string PipeName(string profile, string? sid = null)
    {
        if (!FieldRules.IsValidProfileName(profile)) throw new ProtocolException(ResultCodes.InvalidParams);
        return $"MemoryBridge.{sid ?? CurrentUserSid()}.{profile}.v1";
    }

    public static string CredentialTarget(string profile, string key) => $"MemoryBridge:{profile}:{key}";
}

/// <summary>Windows Credential Manager wrapper (generic credentials, local machine persistence).</summary>
public static class CredentialStore
{
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref CREDENTIAL credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint reservedFlag, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredFree")]
    private static extern void CredFree(IntPtr buffer);

    public static bool Write(string profile, string key, string secret)
    {
        var target = ProfileResolver.CredentialTarget(profile, key);
        var bytes = Encoding.Unicode.GetBytes(secret);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var cred = new CREDENTIAL
            {
                Flags = 0,
                Type = CredTypeGeneric,
                TargetName = target,
                Comment = null,
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = CredPersistLocalMachine,
                AttributeCount = 0,
                Attributes = IntPtr.Zero,
                TargetAlias = null,
                UserName = "memorybridge",
            };
            return CredWrite(ref cred, 0);
        }
        finally
        {
            Marshal.FreeHGlobal(blob);
        }
    }

    public static string? Read(string profile, string key)
    {
        var target = ProfileResolver.CredentialTarget(profile, key);
        if (!CredRead(target, CredTypeGeneric, 0, out var ptr)) return null;
        try
        {
            var cred = Marshal.PtrToStructure<CREDENTIAL>(ptr);
            if (cred.CredentialBlobSize == 0 || cred.CredentialBlob == IntPtr.Zero) return "";
            var bytes = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
            return Encoding.Unicode.GetString(bytes);
        }
        finally
        {
            CredFree(ptr);
        }
    }

    public static void Delete(string profile, string key)
    {
        var target = ProfileResolver.CredentialTarget(profile, key);
        if (!CredDelete(target, CredTypeGeneric, 0))
        {
            int err = Marshal.GetLastWin32Error();
            if (err != ErrorNotFound) throw new InvalidOperationException("credential delete failed");
        }
    }
}

public static class AuditPolicy
{
    public const int NormalRetentionDays = 30;
    public const int SensitiveRetentionDays = 180;

    public static bool IsLongLived(string action, string resultCode)
    {
        return action is "grant" or "revoke" or "purge"
               || resultCode.StartsWith("GRANT_", StringComparison.Ordinal)
               || resultCode.StartsWith("PURGE", StringComparison.Ordinal)
               || resultCode == ResultCodes.Purged
               || resultCode.StartsWith("DENIED_", StringComparison.Ordinal);
    }
}

public sealed class AuditEvent
{
    public string EventId { get; set; } = "";
    public string OccurredAt { get; set; } = "";
    public string Actor { get; set; } = "";
    public string RequestId { get; set; } = "";
    public string Action { get; set; } = "";
    public List<string> MemoryIds { get; set; } = new();
    public string ResultCode { get; set; } = "";
    public string? QueryHash { get; set; }
    public int? QueryLength { get; set; }
    public int? Count { get; set; }
    public long? DurationMs { get; set; }
    public JsonObject? Target { get; set; }
    public string? Capability { get; set; }
    public string? ClientId { get; set; }
    public string? GrantId { get; set; }

    public JsonObject ToJson()
    {
        var o = new JsonObject
        {
            ["event_id"] = EventId,
            ["occurred_at"] = OccurredAt,
            ["actor"] = Actor,
            ["request_id"] = RequestId,
            ["action"] = Action,
            ["memory_ids"] = JsonHelp.ToArray(MemoryIds),
            ["result_code"] = ResultCode,
        };
        if (QueryHash is not null) o["query_hash"] = QueryHash;
        if (QueryLength is not null) o["query_length"] = QueryLength;
        if (Count is not null) o["count"] = Count;
        if (DurationMs is not null) o["duration_ms"] = DurationMs;
        if (Target is not null) o["target"] = Target.DeepClone();
        if (Capability is not null) o["capability"] = Capability;
        if (ClientId is not null) o["client_id"] = ClientId;
        if (GrantId is not null) o["grant_id"] = GrantId;
        return o;
    }
}

/// <summary>Append-only, body-free audit log stored as daily JSONL files under logs/.</summary>
public sealed class AuditLog
{
    private readonly string _logsDir;
    private readonly IClock _clock;
    private readonly string _querySalt;
    private readonly object _gate = new();

    public AuditLog(string logsDir, IClock clock, string querySalt)
    {
        _logsDir = logsDir;
        _clock = clock;
        _querySalt = querySalt;
        Directory.CreateDirectory(_logsDir);
    }

    public string QueryHash(string query)
    {
        return Hashing.Sha256Hex(_querySalt + "|" + query)[..16];
    }

    public void Append(AuditEvent evt)
    {
        lock (_gate)
        {
            var now = _clock.Now;
            if (string.IsNullOrEmpty(evt.EventId)) evt.EventId = IdGenerator.NewOpaqueId("evt", 8);
            if (string.IsNullOrEmpty(evt.OccurredAt)) evt.OccurredAt = FieldRules.FormatTime(now);
            var file = Path.Combine(_logsDir, "audit-" + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".jsonl");
            var line = evt.ToJson().ToJsonString(MetaJson.Options) + "\n";
            File.AppendAllText(file, line, new UTF8Encoding(false));
        }
    }

    public List<AuditEvent> ReadAll()
    {
        lock (_gate)
        {
            var result = new List<AuditEvent>();
            foreach (var file in Directory.GetFiles(_logsDir, "audit-*.jsonl").OrderBy(f => f, StringComparer.Ordinal))
            {
                foreach (var line in SafeReadLines(file))
                {
                    var evt = TryParse(line);
                    if (evt is not null) result.Add(evt);
                }
            }
            return result;
        }
    }

    public List<JsonObject> ListForOwner(string? clientId, int limit)
    {
        var all = ReadAll();
        IEnumerable<AuditEvent> q = all;
        if (clientId is not null) q = q.Where(e => e.Actor == "adapter:" + clientId);
        var selected = q
            .Select((e, i) => (e, i))
            .OrderByDescending(x => x.e.OccurredAt, StringComparer.Ordinal)
            .ThenByDescending(x => x.i)
            .Take(limit)
            .Select(x => new JsonObject
            {
                ["occurred_at"] = x.e.OccurredAt,
                ["request_id"] = x.e.RequestId,
                ["actor"] = x.e.Actor,
                ["action"] = x.e.Action,
                ["result_code"] = x.e.ResultCode,
            })
            .ToList();
        return selected;
    }

    /// <summary>Removes links between history events and a purged memory id. Only counts and results remain.</summary>
    public int ScrubMemory(string memoryId)
    {
        lock (_gate)
        {
            int changed = 0;
            foreach (var file in Directory.GetFiles(_logsDir, "audit-*.jsonl"))
            {
                var lines = SafeReadLines(file);
                bool fileChanged = false;
                var outLines = new List<string>(lines.Count);
                foreach (var line in lines)
                {
                    var evt = TryParse(line);
                    if (evt is null)
                    {
                        // Unknown line: drop it if it mentions the id, otherwise keep as-is.
                        if (line.Contains(memoryId, StringComparison.Ordinal)) { changed++; fileChanged = true; }
                        else outLines.Add(line);
                        continue;
                    }
                    bool touched = false;
                    var kept = new List<string>();
                    foreach (var m in evt.MemoryIds)
                    {
                        if (m == memoryId || m.StartsWith(memoryId + "@", StringComparison.Ordinal)) touched = true;
                        else kept.Add(m);
                    }
                    if (touched)
                    {
                        evt.MemoryIds = kept;
                        changed++;
                        fileChanged = true;
                        outLines.Add(evt.ToJson().ToJsonString(MetaJson.Options));
                    }
                    else
                    {
                        outLines.Add(line);
                    }
                }
                if (fileChanged)
                {
                    var tmp = file + ".tmp";
                    File.WriteAllText(tmp, string.Join('\n', outLines) + (outLines.Count > 0 ? "\n" : ""), new UTF8Encoding(false));
                    File.Move(tmp, file, true);
                }
            }
            return changed;
        }
    }

    /// <summary>Scans log files for residual byte needles, returning only a count.</summary>
    public int CountResidue(IReadOnlyList<string> needles)
    {
        lock (_gate)
        {
            int hits = 0;
            foreach (var file in Directory.GetFiles(_logsDir))
            {
                string text;
                try { text = File.ReadAllText(file, Encoding.UTF8); }
                catch (IOException) { throw; }
                foreach (var n in needles)
                {
                    if (n.Length > 0 && text.Contains(n, StringComparison.Ordinal)) hits++;
                }
            }
            return hits;
        }
    }

    /// <summary>Retention pruning: 30 days for ordinary events, 180 days for grants, purge and deny audit events.</summary>
    public void Prune()
    {
        lock (_gate)
        {
            var now = _clock.Now;
            foreach (var file in Directory.GetFiles(_logsDir, "audit-*.jsonl"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (name.Length != 14) continue;
                if (!DateTime.TryParseExact(name[6..], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                    continue;
                var ageDays = (now.Date - new DateTime(day.Year, day.Month, day.Day)).TotalDays;
                if (ageDays <= AuditPolicy.NormalRetentionDays) continue;
                if (ageDays > AuditPolicy.SensitiveRetentionDays)
                {
                    File.Delete(file);
                    continue;
                }
                var lines = SafeReadLines(file);
                var kept = new List<string>();
                foreach (var line in lines)
                {
                    var evt = TryParse(line);
                    if (evt is not null && AuditPolicy.IsLongLived(evt.Action, evt.ResultCode)) kept.Add(line);
                }
                if (kept.Count == lines.Count) continue;
                if (kept.Count == 0) File.Delete(file);
                else
                {
                    var tmp = file + ".tmp";
                    File.WriteAllText(tmp, string.Join('\n', kept) + "\n", new UTF8Encoding(false));
                    File.Move(tmp, file, true);
                }
            }
        }
    }

    private static List<string> SafeReadLines(string file)
    {
        try
        {
            return File.ReadAllLines(file, Encoding.UTF8).Where(l => l.Length > 0).ToList();
        }
        catch (IOException)
        {
            return new List<string>();
        }
    }

    private static AuditEvent? TryParse(string line)
    {
        try
        {
            var obj = JsonNode.Parse(line) as JsonObject;
            if (obj is null) return null;
            var evt = new AuditEvent
            {
                EventId = obj["event_id"]?.GetValue<string>() ?? "",
                OccurredAt = obj["occurred_at"]?.GetValue<string>() ?? "",
                Actor = obj["actor"]?.GetValue<string>() ?? "",
                RequestId = obj["request_id"]?.GetValue<string>() ?? "",
                Action = obj["action"]?.GetValue<string>() ?? "",
                ResultCode = obj["result_code"]?.GetValue<string>() ?? "",
                MemoryIds = obj["memory_ids"] is JsonArray arr
                    ? arr.Select(n => n?.GetValue<string>() ?? "").Where(s => s.Length > 0).ToList()
                    : new List<string>(),
                QueryHash = obj["query_hash"]?.GetValue<string>(),
                QueryLength = obj["query_length"]?.GetValue<int>(),
                Count = obj["count"]?.GetValue<int>(),
                DurationMs = obj["duration_ms"]?.GetValue<long>(),
                Target = obj["target"] as JsonObject,
                Capability = obj["capability"]?.GetValue<string>(),
                ClientId = obj["client_id"]?.GetValue<string>(),
                GrantId = obj["grant_id"]?.GetValue<string>(),
            };
            return evt;
        }
        catch
        {
            return null;
        }
    }
}
