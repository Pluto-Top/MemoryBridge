using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MemoryBridge.Service;

/// <summary>
/// Shared message constants, field validation, result codes and version reference parsing.
/// This file has no dependency on windows, databases or models.
/// </summary>
public static class Protocol
{
    public const int Version = 1;
    public const int MaxFrameBytes = 1024 * 1024;
}

public static class ResultCodes
{
    // handshake and transport
    public const string Authenticated = "AUTHENTICATED";
    public const string AuthFailed = "AUTH_FAILED";
    public const string UnsupportedVersion = "UNSUPPORTED_VERSION";
    public const string InvalidParams = "INVALID_PARAMS";
    public const string InternalError = "INTERNAL_ERROR";
    public const string LocalServiceUnavailable = "LOCAL_SERVICE_UNAVAILABLE";

    // owner save & library
    public const string CollectionCreated = "COLLECTION_CREATED";
    public const string DraftCreated = "DRAFT_CREATED";
    public const string VersionCreated = "VERSION_CREATED";
    public const string Confirmed = "CONFIRMED";
    public const string SubjectRequired = "SUBJECT_REQUIRED";
    public const string SharingUpdated = "SHARING_UPDATED";
    public const string StaleEntry = "STALE_ENTRY";
    public const string Entry = "ENTRY";
    public const string Clients = "CLIENTS";
    public const string Searched = "SEARCHED";
    public const string PreviewReady = "PREVIEW_READY";
    public const string PreviewValid = "PREVIEW_VALID";
    public const string PreviewInvalid = "PREVIEW_INVALID";
    public const string Recorded = "RECORDED";
    public const string History = "HISTORY";
    public const string Status = "STATUS";

    // grants
    public const string InvalidScope = "INVALID_SCOPE";
    public const string GrantPreview = "GRANT_PREVIEW";
    public const string StalePreview = "STALE_PREVIEW";
    public const string GrantCreated = "GRANT_CREATED";
    public const string GrantRevoked = "GRANT_REVOKED";
    public const string StaleGrant = "STALE_GRANT";

    // client query
    public const string Returned = "RETURNED";
    public const string NoResults = "NO_RESULTS";

    // local audit result codes
    public const string Miss = "MISS";
    public const string DeniedNoGrant = "DENIED_NO_GRANT";
    public const string DeniedCapability = "DENIED_CAPABILITY";
    public const string DeniedScope = "DENIED_SCOPE";
    public const string DeniedPrivate = "DENIED_PRIVATE";
    public const string DeniedUnconfirmed = "DENIED_UNCONFIRMED";
    public const string DeniedConflict = "DENIED_CONFLICT";
    public const string DeniedSensitive = "DENIED_SENSITIVE";
    public const string DeniedExpired = "DENIED_EXPIRED";

    // purge & maintenance
    public const string PurgeConfirmRequired = "PURGE_CONFIRM_REQUIRED";
    public const string PurgePending = "PURGE_PENDING";
    public const string PurgeFailed = "PURGE_FAILED";
    public const string Purged = "PURGED";
    public const string IndexRebuilt = "INDEX_REBUILT";
    public const string ExternalEditSuspended = "EXTERNAL_EDIT_SUSPENDED";
    public const string ExternalEditQuarantined = "EXTERNAL_EDIT_QUARANTINED";

    // pairing
    public const string PairingCodeIssued = "PAIRING_CODE_ISSUED";
    public const string PairingApproved = "PAIRING_APPROVED";
    public const string PairingPending = "PAIRING_PENDING";
    public const string PairingRejected = "PAIRING_REJECTED";
    public const string PairingExpired = "PAIRING_EXPIRED";
    public const string PairingUnknown = "PAIRING_UNKNOWN";

    // manual delivery result codes
    public const string InsertedToInput = "INSERTED_TO_INPUT";
    public const string CopiedToClipboard = "COPIED_TO_CLIPBOARD";
    public const string InsertCancelledByUser = "INSERT_CANCELLED_BY_USER";
    public const string InsertUnverified = "INSERT_UNVERIFIED";
    public const string InsertFailed = "INSERT_FAILED";
    public const string CopyFailed = "COPY_FAILED";
    public const string TargetUnrecognized = "TARGET_UNRECOGNIZED";

    public const string Forbidden = "FORBIDDEN";
    public const string NotFound = "NOT_FOUND";
    public const string RefNotFound = "REF_NOT_FOUND";
    public const string ClientNotFound = "CLIENT_NOT_FOUND";
    public const string StateConflict = "STATE_CONFLICT";
}

/// <summary>Thrown by validators and handlers. Only the code is safe to expose or log.</summary>
public sealed class ProtocolException : Exception
{
    public string Code { get; }
    public ProtocolException(string code) : base(code) { Code = code; }
}

public static class FieldRules
{
    public static readonly Regex ProfileRegex = new("^test-[0-9]{8}$", RegexOptions.CultureInvariant);
    public static readonly Regex MemoryIdRegex = new("^mem_[0-9A-HJKMNP-TV-Z]{26}$", RegexOptions.CultureInvariant);
    public static readonly Regex RefRegex = new("^(mem_[0-9A-HJKMNP-TV-Z]{26})@v([1-9][0-9]{0,8})$", RegexOptions.CultureInvariant);
    public static readonly Regex RequestIdRegex = new("^[A-Za-z0-9_.-]{1,64}$", RegexOptions.CultureInvariant);
    public static readonly Regex SafeNameRegex = new("^[A-Za-z0-9_.-]{1,64}$", RegexOptions.CultureInvariant);
    public static readonly Regex TokenIdRegex = new("^[a-z]+_[A-Za-z0-9]{4,64}$", RegexOptions.CultureInvariant);
    public static readonly Regex Sha256HashRegex = new("^sha256:[0-9a-f]{64}$", RegexOptions.CultureInvariant);
    public static readonly Regex IsoTimeRegex = new("^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\\.[0-9]{1,7})?(Z|[+-][0-9]{2}:[0-9]{2})$", RegexOptions.CultureInvariant);
    public static readonly Regex QueryHashRegex = new("^[0-9a-f]{16}$", RegexOptions.CultureInvariant);
    public static readonly Regex TokenRegex = new("^[A-Za-z0-9_-]{20,128}$", RegexOptions.CultureInvariant);

    public static readonly string[] Kinds = { "collection", "memory" };
    public static readonly string[] Categories = { "fact", "preference", "experience", "relationship", "plan", "inference" };
    public static readonly string[] Sources = { "manual", "chat_capture", "import", "inference", "system" };
    public static readonly string[] Sensitivities = { "normal", "sensitive" };
    public static readonly string[] SharingScopes = { "private", "grantable" };
    public static readonly string[] Confirmations = { "draft", "pending", "confirmed", "rejected" };
    public static readonly string[] Lifecycles = { "active", "superseded", "retracted", "deleted" };
    public static readonly string[] ConflictStates = { "none", "open", "resolved" };
    public static readonly string[] ScopeModes = { "categories", "entries" };
    public static readonly string[] ManualResultCodes =
    {
        ResultCodes.InsertedToInput, ResultCodes.CopiedToClipboard, ResultCodes.InsertCancelledByUser,
        ResultCodes.InsertUnverified, ResultCodes.InsertFailed, ResultCodes.CopyFailed, ResultCodes.TargetUnrecognized
    };

    public static bool IsValidProfileName(string? value) => value is not null && ProfileRegex.IsMatch(value);
    public static bool IsValidMemoryId(string? value) => value is not null && MemoryIdRegex.IsMatch(value);
    public static bool IsValidRequestId(string? value) => value is not null && RequestIdRegex.IsMatch(value);
    public static bool IsValidTokenId(string? value) => value is not null && TokenIdRegex.IsMatch(value);
    public static bool IsOneOf(string? value, string[] allowed) => value is not null && Array.IndexOf(allowed, value) >= 0;

    public static bool IsValidSpeaker(string? value)
    {
        if (value == "unknown") return true;
        if (value is null) return false;
        string[] prefixes = { "user:", "assistant:", "other:" };
        foreach (var p in prefixes)
        {
            if (value.StartsWith(p, StringComparison.Ordinal))
                return IsValidPartyToken(value[p.Length..]);
        }
        return false;
    }

    public static bool IsValidSubject(string? value)
    {
        if (value == "unknown") return true;
        if (value is null) return false;
        string[] prefixes = { "user:", "other:", "project:" };
        foreach (var p in prefixes)
        {
            if (value.StartsWith(p, StringComparison.Ordinal))
                return IsValidPartyToken(value[p.Length..]);
        }
        return false;
    }

    private static bool IsValidPartyToken(string token)
    {
        if (token.Length < 1 || token.Length > 64) return false;
        foreach (var c in token)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c)) return false;
        }
        return true;
    }

    public static bool IsValidTimeText(string? value)
    {
        if (value is null || !IsoTimeRegex.IsMatch(value)) return false;
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _);
    }

    public static bool TryParseTime(string? value, out DateTimeOffset result)
    {
        result = default;
        if (value is null || !IsoTimeRegex.IsMatch(value)) return false;
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out result);
    }

    public static string FormatTime(DateTimeOffset value) =>
        value.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);

    public static bool IsSafeText(string? value, int maxLength = 128)
    {
        if (string.IsNullOrEmpty(value) || value.Length > maxLength) return false;
        foreach (var c in value)
        {
            if (char.IsControl(c) && c != '\n' && c != '\r' && c != '\t') return false;
        }
        return true;
    }
}

public static class RefParser
{
    public static bool TryParse(string? value, out string id, out int version)
    {
        id = string.Empty;
        version = 0;
        if (value is null) return false;
        var m = FieldRules.RefRegex.Match(value);
        if (!m.Success) return false;
        if (!int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out version) || version < 1) return false;
        id = m.Groups[1].Value;
        return true;
    }

    public static string Parse(string? value)
    {
        if (!TryParse(value, out _, out _)) throw new ProtocolException(ResultCodes.InvalidParams);
        return value!;
    }

    public static string Make(string id, int version)
    {
        if (!FieldRules.IsValidMemoryId(id) || version < 1) throw new ArgumentException("invalid ref parts");
        return id + "@v" + version.ToString(CultureInfo.InvariantCulture);
    }
}

public static class IdGenerator
{
    private const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private static readonly object Gate = new();
    private static long _lastMs = -1;
    private static ulong _lastRandom;

    public static string NewMemoryId() => "mem_" + NewUlid();

    public static string NewGrantId() => "grt_" + NewUlid();

    public static string NewClientId() => "cli_" + NewUlid();

    public static string NewClientOrderId(string prefix) => prefix + "_" + NewUlid();

    public static string NewOpaqueId(string prefix, int byteCount = 12)
    {
        var bytes = RandomNumberGenerator.GetBytes(byteCount);
        return prefix + "_" + Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string NewToken()
    {
        return Base64Url(RandomNumberGenerator.GetBytes(32));
    }

    public static string NewPairingCode()
    {
        var n = RandomNumberGenerator.GetInt32(0, 1_000_000);
        return n.ToString("D6", CultureInfo.InvariantCulture);
    }

    private static string NewUlid()
    {
        lock (Gate)
        {
            var ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (ms <= _lastMs)
            {
                _lastMs = _lastMs + 1;
            }
            else
            {
                _lastMs = ms;
            }
            ulong timePart = (ulong)_lastMs;
            Span<byte> full = stackalloc byte[16];
            full[0] = (byte)((timePart >> 40) & 0xFF);
            full[1] = (byte)((timePart >> 32) & 0xFF);
            full[2] = (byte)((timePart >> 24) & 0xFF);
            full[3] = (byte)((timePart >> 16) & 0xFF);
            full[4] = (byte)((timePart >> 8) & 0xFF);
            full[5] = (byte)(timePart & 0xFF);
            RandomNumberGenerator.Fill(full[6..]);
            ulong tail = 0;
            for (int i = 8; i < 16; i++) tail = (tail << 8) | full[i];
            if (tail <= _lastRandom) tail = _lastRandom + 1;
            _lastRandom = tail;
            for (int i = 15; i >= 8; i--)
            {
                full[i] = (byte)(tail & 0xFF);
                tail >>= 8;
            }
            return EncodeUlid(full);
        }
    }

    private static string EncodeUlid(ReadOnlySpan<byte> bytes)
    {
        // Encode 128 bits into 26 base32 chars (130 bits, top 2 bits zero).
        char[] chars = new char[26];
        int charIndex = 25;
        int bitBuffer = 0;
        int bitCount = 0;
        for (int i = bytes.Length - 1; i >= 0; i--)
        {
            bitBuffer |= bytes[i] << bitCount;
            bitCount += 8;
            while (bitCount >= 5 && charIndex >= 0)
            {
                chars[charIndex--] = Crockford[bitBuffer & 31];
                bitBuffer >>= 5;
                bitCount -= 5;
            }
        }
        if (bitCount > 0 && charIndex >= 0)
        {
            chars[charIndex--] = Crockford[bitBuffer & 31];
        }
        while (charIndex >= 0) chars[charIndex--] = '0';
        return new string(chars);
    }

    public static string Base64Url(byte[] bytes)
    {
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}

public sealed class ProvenanceData
{
    public string Client { get; set; } = "unavailable";
    public string SessionRef { get; set; } = "unavailable";
    public string MessageRef { get; set; } = "unavailable";
    public string CapturedAt { get; set; } = "";
    public string? SourceExcerptHash { get; set; }
    public string? DerivedBy { get; set; }

    public static ProvenanceData Parse(JsonNode? node)
    {
        if (node is not JsonObject obj) throw new ProtocolException(ResultCodes.InvalidParams);
        JsonHelp.CheckKeys(obj, "client", "session_ref", "message_ref", "captured_at", "source_excerpt_hash", "derived_by");
        var p = new ProvenanceData
        {
            Client = JsonHelp.RequiredString(obj, "client", 128),
            SessionRef = JsonHelp.RequiredString(obj, "session_ref", 256),
            MessageRef = JsonHelp.RequiredString(obj, "message_ref", 256),
            CapturedAt = JsonHelp.RequiredString(obj, "captured_at", 64),
        };
        if (p.Client.Length < 1 || p.SessionRef.Length < 1 || p.MessageRef.Length < 1)
            throw new ProtocolException(ResultCodes.InvalidParams);
        if (!FieldRules.IsValidTimeText(p.CapturedAt)) throw new ProtocolException(ResultCodes.InvalidParams);
        var hash = JsonHelp.OptionalString(obj, "source_excerpt_hash", 80);
        if (hash is not null)
        {
            if (!FieldRules.Sha256HashRegex.IsMatch(hash)) throw new ProtocolException(ResultCodes.InvalidParams);
            p.SourceExcerptHash = hash;
        }
        p.DerivedBy = JsonHelp.OptionalString(obj, "derived_by", 128);
        if (p.DerivedBy is not null && !FieldRules.IsValidSpeaker(p.DerivedBy)) throw new ProtocolException(ResultCodes.InvalidParams);
        return p;
    }

    public JsonObject ToJson()
    {
        var o = new JsonObject
        {
            ["client"] = Client,
            ["session_ref"] = SessionRef,
            ["message_ref"] = MessageRef,
            ["captured_at"] = CapturedAt,
        };
        if (SourceExcerptHash is not null) o["source_excerpt_hash"] = SourceExcerptHash;
        if (DerivedBy is not null) o["derived_by"] = DerivedBy;
        return o;
    }

    public bool EqualsData(ProvenanceData other)
    {
        return Client == other.Client && SessionRef == other.SessionRef && MessageRef == other.MessageRef &&
               CapturedAt == other.CapturedAt && SourceExcerptHash == other.SourceExcerptHash &&
               DerivedBy == other.DerivedBy;
    }
}

public sealed class ScopeData
{
    public string Mode { get; init; } = "";
    public List<string> Categories { get; init; } = new();
    public List<string> EntryIds { get; init; } = new();

    public static ScopeData Parse(JsonNode? node)
    {
        if (node is not JsonObject obj) throw new ProtocolException(ResultCodes.InvalidScope);
        try
        {
            JsonHelp.CheckKeys(obj, "mode", "categories", "entry_ids");
        }
        catch (ProtocolException)
        {
            throw new ProtocolException(ResultCodes.InvalidScope);
        }
        if (!obj.ContainsKey("mode") || !obj.ContainsKey("categories") || !obj.ContainsKey("entry_ids"))
            throw new ProtocolException(ResultCodes.InvalidScope);
        var mode = obj["mode"]?.GetValue<string>();
        if (!FieldRules.IsOneOf(mode, FieldRules.ScopeModes)) throw new ProtocolException(ResultCodes.InvalidScope);
        var categories = JsonHelp.StringArrayOrThrow(obj["categories"], ResultCodes.InvalidScope);
        var entryIds = JsonHelp.StringArrayOrThrow(obj["entry_ids"], ResultCodes.InvalidScope);
        if (categories.Count == 0 && entryIds.Count == 0) throw new ProtocolException(ResultCodes.InvalidScope);
        if (categories.Count > 0 && entryIds.Count > 0) throw new ProtocolException(ResultCodes.InvalidScope);
        if (mode == "categories")
        {
            if (categories.Count == 0 || entryIds.Count != 0) throw new ProtocolException(ResultCodes.InvalidScope);
            if (categories.Count > 6) throw new ProtocolException(ResultCodes.InvalidScope);
            var seen = new HashSet<string>();
            foreach (var c in categories)
            {
                if (!FieldRules.IsOneOf(c, FieldRules.Categories) || !seen.Add(c))
                    throw new ProtocolException(ResultCodes.InvalidScope);
            }
        }
        else
        {
            if (entryIds.Count == 0 || categories.Count != 0) throw new ProtocolException(ResultCodes.InvalidScope);
            if (entryIds.Count > 1000) throw new ProtocolException(ResultCodes.InvalidScope);
            var seen = new HashSet<string>();
            foreach (var id in entryIds)
            {
                if (!FieldRules.IsValidMemoryId(id) || id.Contains('@') || !seen.Add(id))
                    throw new ProtocolException(ResultCodes.InvalidScope);
            }
        }
        return new ScopeData { Mode = mode!, Categories = categories, EntryIds = entryIds };
    }

    public JsonObject ToJson()
    {
        return new JsonObject
        {
            ["mode"] = Mode,
            ["categories"] = new JsonArray(Categories.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
            ["entry_ids"] = new JsonArray(EntryIds.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
        };
    }

    public bool Contains(string category, string memoryId)
    {
        return Mode == "categories" ? Categories.Contains(category) : EntryIds.Contains(memoryId);
    }
}

public static class JsonHelp
{
    public static JsonObject RequireObject(JsonNode? node, string code = ResultCodes.InvalidParams)
    {
        return node as JsonObject ?? throw new ProtocolException(code);
    }

    public static void CheckKeys(JsonObject obj, params string[] allowed)
    {
        foreach (var kv in obj)
        {
            if (Array.IndexOf(allowed, kv.Key) < 0) throw new ProtocolException(ResultCodes.InvalidParams);
        }
    }

    public static string RequiredString(JsonObject obj, string key, int maxLength = 256)
    {
        if (!obj.ContainsKey(key)) throw new ProtocolException(ResultCodes.InvalidParams);
        return StringOfType(obj[key], maxLength);
    }

    public static string? OptionalString(JsonObject obj, string key, int maxLength = 256)
    {
        if (!obj.ContainsKey(key) || obj[key] is null) return null;
        return StringOfType(obj[key], maxLength);
    }

    private static string StringOfType(JsonNode? node, int maxLength)
    {
        if (node is not JsonValue v || !v.TryGetValue<string>(out var s)) throw new ProtocolException(ResultCodes.InvalidParams);
        if (s.Length > maxLength) throw new ProtocolException(ResultCodes.InvalidParams);
        return s;
    }

    public static bool? OptionalBool(JsonObject obj, string key)
    {
        if (!obj.ContainsKey(key) || obj[key] is null) return null;
        if (obj[key] is JsonValue v && v.TryGetValue<bool>(out var b)) return b;
        throw new ProtocolException(ResultCodes.InvalidParams);
    }

    public static int? OptionalInt(JsonObject obj, string key)
    {
        if (!obj.ContainsKey(key) || obj[key] is null) return null;
        if (obj[key] is JsonValue v && v.TryGetValue<int>(out var n)) return n;
        throw new ProtocolException(ResultCodes.InvalidParams);
    }

    public static int RequiredInt(JsonObject obj, string key)
    {
        if (!obj.ContainsKey(key)) throw new ProtocolException(ResultCodes.InvalidParams);
        if (obj[key] is JsonValue v && v.TryGetValue<int>(out var n)) return n;
        throw new ProtocolException(ResultCodes.InvalidParams);
    }

    public static List<string> StringArrayOrThrow(JsonNode? node, string errorCode = ResultCodes.InvalidParams)
    {
        if (node is not JsonArray arr) throw new ProtocolException(errorCode);
        var list = new List<string>(arr.Count);
        foreach (var item in arr)
        {
            if (item is not JsonValue v || !v.TryGetValue<string>(out var s)) throw new ProtocolException(errorCode);
            list.Add(s);
        }
        return list;
    }

    public static JsonArray ToArray(IEnumerable<string> values)
    {
        var arr = new JsonArray();
        foreach (var v in values) arr.Add(JsonValue.Create(v));
        return arr;
    }
}

public static class Hashing
{
    public static string Sha256Hex(string text) => Sha256Hex(Encoding.UTF8.GetBytes(text));

    public static string Sha256Hex(byte[] bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    public static string ContentHash(string body) => "sha256:" + Sha256Hex(body);
}

/// <summary>Normalizes unhandled exceptions to a code and never exposes their message.</summary>
public static class ErrorSanitizer
{
    public static string CodeOf(Exception ex)
    {
        if (ex is ProtocolException pe && FieldRules.SafeNameRegex.IsMatch(pe.Code)) return pe.Code;
        return ResultCodes.InternalError;
    }
}
