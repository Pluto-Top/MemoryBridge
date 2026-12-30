using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MemoryBridge.Service;

/// <summary>Content and factual metadata of one entry version. Stored in front matter and mirrored in policy manifest.</summary>
public sealed class EntryMeta
{
    public string Id { get; set; } = "";
    public int Version { get; set; }
    public string Kind { get; set; } = "";
    public string Sensitivity { get; set; } = "normal";
    public string Speaker { get; set; } = "unknown";
    public string Subject { get; set; } = "unknown";
    public string Source { get; set; } = "";
    public ProvenanceData Provenance { get; set; } = new();
    public string? SourceEventKey { get; set; }
    public string? Category { get; set; }
    public string? Confirmation { get; set; }
    public string? ConfirmedBy { get; set; }
    public string? ConfirmedAt { get; set; }
    public string SharingScope { get; set; } = "private";
    public string Lifecycle { get; set; } = "active";
    public string ConflictState { get; set; } = "none";
    public List<string> Supersedes { get; set; } = new();
    public List<string> DerivedFrom { get; set; } = new();
    public string? ValidUntil { get; set; }
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public string ContentHash { get; set; } = "";

    public string Ref => RefParser.Make(Id, Version);

    public EntryMeta Clone()
    {
        var json = JsonSerializer.Serialize(this, MetaJson.Options);
        return JsonSerializer.Deserialize<EntryMeta>(json, MetaJson.Options)!;
    }
}

public static class MetaJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Serialize(EntryMeta meta) => JsonSerializer.Serialize(meta, Options);
    public static EntryMeta Deserialize(string json) => JsonSerializer.Deserialize<EntryMeta>(json, Options)!;
    public static bool Same(EntryMeta a, EntryMeta b) => Serialize(a) == Serialize(b);
}

public sealed class EntryDocument
{
    public EntryMeta Meta { get; set; } = new();
    public string Body { get; set; } = "";

    public string Ref => Meta.Ref;
}

/// <summary>Uniform Markdown format for current and historical versions (YAML-ish front matter + body).</summary>
public static class MarkdownFormat
{
    private static readonly string[] KnownKeys =
    {
        "id", "version", "kind", "sensitivity", "speaker", "subject", "source", "provenance",
        "source_event_key", "category", "confirmation", "confirmed_by", "confirmed_at",
        "sharing_scope", "lifecycle", "conflict_state", "supersedes", "derived_from",
        "valid_until", "created_at", "updated_at", "content_hash"
    };

    private static readonly string[] ProvenanceKeys =
    {
        "client", "session_ref", "message_ref", "captured_at", "source_excerpt_hash", "derived_by"
    };

    public static string Serialize(EntryDocument doc)
    {
        var m = doc.Meta;
        var sb = new StringBuilder();
        sb.Append("---\n");
        Line(sb, "id", m.Id);
        Line(sb, "version", m.Version.ToString(CultureInfo.InvariantCulture));
        Line(sb, "kind", m.Kind);
        Line(sb, "sensitivity", m.Sensitivity);
        Line(sb, "speaker", m.Speaker);
        Line(sb, "subject", m.Subject);
        Line(sb, "source", m.Source);
        sb.Append("provenance:\n");
        sb.Append("  client: ").Append(Scalar(m.Provenance.Client)).Append('\n');
        sb.Append("  session_ref: ").Append(Scalar(m.Provenance.SessionRef)).Append('\n');
        sb.Append("  message_ref: ").Append(Scalar(m.Provenance.MessageRef)).Append('\n');
        sb.Append("  captured_at: ").Append(Scalar(m.Provenance.CapturedAt)).Append('\n');
        if (m.Provenance.SourceExcerptHash is not null)
            sb.Append("  source_excerpt_hash: ").Append(Scalar(m.Provenance.SourceExcerptHash)).Append('\n');
        if (m.Provenance.DerivedBy is not null)
            sb.Append("  derived_by: ").Append(Scalar(m.Provenance.DerivedBy)).Append('\n');
        if (m.SourceEventKey is not null) Line(sb, "source_event_key", m.SourceEventKey);
        if (m.Category is not null) Line(sb, "category", m.Category);
        if (m.Confirmation is not null) Line(sb, "confirmation", m.Confirmation);
        if (m.ConfirmedBy is not null) Line(sb, "confirmed_by", m.ConfirmedBy);
        if (m.ConfirmedAt is not null) Line(sb, "confirmed_at", m.ConfirmedAt);
        Line(sb, "sharing_scope", m.SharingScope);
        Line(sb, "lifecycle", m.Lifecycle);
        Line(sb, "conflict_state", m.ConflictState);
        sb.Append("supersedes: ").Append(ListScalar(m.Supersedes)).Append('\n');
        sb.Append("derived_from: ").Append(ListScalar(m.DerivedFrom)).Append('\n');
        if (m.ValidUntil is not null) Line(sb, "valid_until", m.ValidUntil);
        Line(sb, "created_at", m.CreatedAt);
        Line(sb, "updated_at", m.UpdatedAt);
        Line(sb, "content_hash", m.ContentHash);
        sb.Append("---\n\n");
        sb.Append(doc.Body);
        return sb.ToString();
    }

    private static void Line(StringBuilder sb, string key, string value)
    {
        sb.Append(key).Append(": ").Append(Scalar(value)).Append('\n');
    }

    private static string Scalar(string value)
    {
        if (value.Length == 0) return "\"\"";
        bool needsQuote = false;
        foreach (var c in value)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c) || c == '"' || c == '\'' || c == '[' || c == ']' ||
                c == '{' || c == '}' || c == ',' || c == '#' || c == '&' || c == '*' || c == '!' || c == '|' ||
                c == '>' || c == '%' || c == '@' || c == '`')
            {
                needsQuote = true;
                break;
            }
        }
        if (!needsQuote && (value == "null" || value == "~" || value.StartsWith(' ') || value.EndsWith(' ')))
            needsQuote = true;
        if (!needsQuote) return value;
        return JsonSerializer.Serialize(value, MetaJson.Options);
    }

    private static string ListScalar(List<string> values)
    {
        if (values.Count == 0) return "[]";
        return "[" + string.Join(", ", values.Select(Scalar)) + "]";
    }

    /// <summary>Parses and structurally validates a Markdown file. Does not compare content_hash to body.</summary>
    public static bool TryParse(string content, out EntryDocument? document, out string reason)
    {
        document = null;
        reason = "malformed";
        if (content.Length > 0 && content[0] == '\uFEFF') content = content[1..];
        content = content.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = content.Split('\n');
        if (lines.Length < 3 || lines[0] != "---") { reason = "missing_front_matter"; return false; }
        int close = -1;
        for (int i = 1; i < lines.Length; i++)
        {
            if (lines[i] == "---") { close = i; break; }
        }
        if (close < 0) { reason = "unterminated_front_matter"; return false; }

        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        var provenance = new Dictionary<string, string>(StringComparer.Ordinal);
        bool inProvenance = false;
        for (int i = 1; i < close; i++)
        {
            var line = lines[i];
            if (line.Length == 0) continue;
            if (line.StartsWith("  ", StringComparison.Ordinal))
            {
                if (!inProvenance) { reason = "unexpected_indent"; return false; }
                var sub = line[2..];
                var idx = sub.IndexOf(':');
                if (idx <= 0) { reason = "malformed_provenance"; return false; }
                var k = sub[..idx].Trim();
                if (Array.IndexOf(ProvenanceKeys, k) < 0 || provenance.ContainsKey(k)) { reason = "unknown_provenance_field"; return false; }
                if (!TryParseScalar(sub[(idx + 1)..], out var v) || v is null) { reason = "malformed_provenance"; return false; }
                provenance[k] = v;
                continue;
            }
            inProvenance = false;
            var colon = line.IndexOf(':');
            if (colon <= 0) { reason = "malformed_line"; return false; }
            var key = line[..colon].Trim();
            if (Array.IndexOf(KnownKeys, key) < 0) { reason = "unknown_field"; return false; }
            if (values.ContainsKey(key)) { reason = "duplicate_field"; return false; }
            var raw = line[(colon + 1)..];
            if (key == "provenance")
            {
                if (raw.Trim().Length != 0) { reason = "malformed_provenance"; return false; }
                inProvenance = true;
                values[key] = "";
                continue;
            }
            if (raw.Trim() == "[")
            {
                // allow multi-line lists for external tools
                var sb = new StringBuilder("[");
                bool closed = false;
                for (int j = i + 1; j < close; j++)
                {
                    var l = lines[j].Trim();
                    sb.Append(' ').Append(l);
                    if (l.EndsWith(']')) { closed = true; i = j; break; }
                }
                if (!closed) { reason = "malformed_list"; return false; }
                raw = sb.ToString();
            }
            if (!TryParseScalar(raw.Trim(), out var parsed)) { reason = "malformed_scalar"; return false; }
            values[key] = parsed;
        }

        try
        {
            var meta = BuildMeta(values, provenance);
            string body;
            if (close + 1 >= lines.Length) body = "";
            else if (lines[close + 1].Length == 0) body = string.Join('\n', lines[(close + 2)..]);
            else body = string.Join('\n', lines[(close + 1)..]);
            var doc = new EntryDocument { Meta = meta, Body = body };
            if (!Validate(meta)) { reason = "invalid_value"; return false; }
            document = doc;
            reason = "ok";
            return true;
        }
        catch (Exception)
        {
            reason = "invalid_value";
            return false;
        }
    }

    private static bool TryParseScalar(string raw, out string? value)
    {
        value = null;
        raw = raw.Trim();
        if (raw.Length == 0 || raw == "null" || raw == "~") return true;
        if (raw.StartsWith('"'))
        {
            try
            {
                var s = JsonSerializer.Deserialize<string>(raw);
                if (s is null) return false;
                value = s;
                return true;
            }
            catch
            {
                return false;
            }
        }
        if (raw.StartsWith('\''))
        {
            if (raw.Length < 2 || !raw.EndsWith('\'')) return false;
            value = raw[1..^1].Replace("''", "'");
            return true;
        }
        value = raw;
        return true;
    }

    private static List<string> ParseList(string? raw)
    {
        var result = new List<string>();
        if (raw is null) return result;
        raw = raw.Trim();
        if (raw == "[]" || raw.Length == 0) return result;
        if (!raw.StartsWith('[') || !raw.EndsWith(']')) throw new FormatException();
        var inner = raw[1..^1].Trim();
        if (inner.Length == 0) return result;
        int i = 0;
        while (i < inner.Length)
        {
            while (i < inner.Length && char.IsWhiteSpace(inner[i])) i++;
            if (i >= inner.Length) break;
            if (inner[i] == '"')
            {
                int start = i;
                i++;
                while (i < inner.Length)
                {
                    if (inner[i] == '\\') { i += 2; continue; }
                    if (inner[i] == '"') { i++; break; }
                    i++;
                }
                var token = inner[start..i];
                var s = JsonSerializer.Deserialize<string>(token);
                if (s is null) throw new FormatException();
                result.Add(s);
                while (i < inner.Length && char.IsWhiteSpace(inner[i])) i++;
                if (i < inner.Length && inner[i] == ',') i++;
                else if (i < inner.Length) throw new FormatException();
            }
            else
            {
                int start = i;
                while (i < inner.Length && inner[i] != ',') i++;
                var token = inner[start..i].Trim();
                if (token.Length > 0) result.Add(token);
                if (i < inner.Length && inner[i] == ',') i++;
            }
        }
        return result;
    }

    private static EntryMeta BuildMeta(Dictionary<string, string?> v, Dictionary<string, string> prov)
    {
        string Req(string key)
        {
            if (!v.TryGetValue(key, out var val) || val is null) throw new FormatException();
            return val;
        }
        string? Opt(string key) => v.TryGetValue(key, out var val) ? val : null;

        var meta = new EntryMeta
        {
            Id = Req("id"),
            Version = int.Parse(Req("version"), NumberStyles.None, CultureInfo.InvariantCulture),
            Kind = Req("kind"),
            Sensitivity = Req("sensitivity"),
            Speaker = Req("speaker"),
            Subject = Req("subject"),
            Source = Req("source"),
            SourceEventKey = Opt("source_event_key"),
            Category = Opt("category"),
            Confirmation = Opt("confirmation"),
            ConfirmedBy = Opt("confirmed_by"),
            ConfirmedAt = Opt("confirmed_at"),
            SharingScope = Req("sharing_scope"),
            Lifecycle = Req("lifecycle"),
            ConflictState = Req("conflict_state"),
            Supersedes = ParseList(Req("supersedes")),
            DerivedFrom = ParseList(Req("derived_from")),
            ValidUntil = Opt("valid_until"),
            CreatedAt = Req("created_at"),
            UpdatedAt = Req("updated_at"),
            ContentHash = Req("content_hash"),
        };
        if (!prov.ContainsKey("client") || !prov.ContainsKey("captured_at")) throw new FormatException();
        meta.Provenance = new ProvenanceData
        {
            Client = prov["client"],
            SessionRef = prov.GetValueOrDefault("session_ref", "unavailable"),
            MessageRef = prov.GetValueOrDefault("message_ref", "unavailable"),
            CapturedAt = prov["captured_at"],
            SourceExcerptHash = prov.GetValueOrDefault("source_excerpt_hash"),
            DerivedBy = prov.GetValueOrDefault("derived_by"),
        };
        return meta;
    }

    public static bool Validate(EntryMeta m)
    {
        if (!FieldRules.IsValidMemoryId(m.Id) || m.Version < 1) return false;
        if (!FieldRules.IsOneOf(m.Kind, FieldRules.Kinds)) return false;
        if (!FieldRules.IsOneOf(m.Sensitivity, FieldRules.Sensitivities)) return false;
        if (!FieldRules.IsValidSpeaker(m.Speaker) || !FieldRules.IsValidSubject(m.Subject)) return false;
        if (!FieldRules.IsOneOf(m.Source, FieldRules.Sources)) return false;
        if (!FieldRules.IsOneOf(m.SharingScope, FieldRules.SharingScopes)) return false;
        if (!FieldRules.IsOneOf(m.Lifecycle, FieldRules.Lifecycles)) return false;
        if (!FieldRules.IsOneOf(m.ConflictState, FieldRules.ConflictStates)) return false;
        if (!FieldRules.IsValidTimeText(m.CreatedAt) || !FieldRules.IsValidTimeText(m.UpdatedAt)) return false;
        if (m.ValidUntil is not null && !FieldRules.IsValidTimeText(m.ValidUntil)) return false;
        if (m.Provenance is null || !FieldRules.IsSafeText(m.Provenance.Client, 128) ||
            string.IsNullOrEmpty(m.Provenance.SessionRef) || string.IsNullOrEmpty(m.Provenance.MessageRef) ||
            !FieldRules.IsValidTimeText(m.Provenance.CapturedAt)) return false;
        if (m.Provenance.SourceExcerptHash is not null && !FieldRules.Sha256HashRegex.IsMatch(m.Provenance.SourceExcerptHash)) return false;
        if (m.Provenance.DerivedBy is not null && !FieldRules.IsValidSpeaker(m.Provenance.DerivedBy)) return false;
        if (m.SourceEventKey is not null && (!FieldRules.IsSafeText(m.SourceEventKey, 256) || m.SourceEventKey.Contains('\n'))) return false;
        if (!FieldRules.Sha256HashRegex.IsMatch(m.ContentHash)) return false;
        foreach (var r in m.Supersedes.Concat(m.DerivedFrom))
        {
            if (!RefParser.TryParse(r, out _, out _)) return false;
        }
        if (m.Kind == "collection")
        {
            if (m.Category is not null || m.Confirmation is not null || m.ConfirmedBy is not null || m.ConfirmedAt is not null) return false;
            if (m.SharingScope != "private") return false;
            if (m.Supersedes.Count != 0 || m.DerivedFrom.Count != 0) return false;
            if (m.Source == "inference") return false;
        }
        else if (m.Kind == "memory")
        {
            if (!FieldRules.IsOneOf(m.Category, FieldRules.Categories)) return false;
            if (!FieldRules.IsOneOf(m.Confirmation, FieldRules.Confirmations)) return false;
            if (m.ConfirmedBy is not null && !FieldRules.IsValidSpeaker(m.ConfirmedBy)) return false;
            if (m.ConfirmedAt is not null && !FieldRules.IsValidTimeText(m.ConfirmedAt)) return false;
            if (m.Category == "inference" && (m.Source != "inference" || m.Confirmation != "pending")) return false;
        }
        else return false;
        return true;
    }
}
