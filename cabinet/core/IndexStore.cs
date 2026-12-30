using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text.Json;

namespace MemoryBridge.Service;

public sealed class IndexEntry
{
    public string MemoryId { get; set; } = "";
    public int Version { get; set; }
    public string Kind { get; set; } = "";
    public string? Category { get; set; }
    public string Speaker { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Source { get; set; } = "";
    public string ProvenanceJson { get; set; } = "";
    public string? Confirmation { get; set; }
    public string SharingScope { get; set; } = "";
    public string Sensitivity { get; set; } = "";
    public string Lifecycle { get; set; } = "";
    public string ConflictState { get; set; } = "";
    public string? ValidUntil { get; set; }
    public string DerivedFromJson { get; set; } = "[]";
    public string SupersedesJson { get; set; } = "[]";
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public string Body { get; set; } = "";
    public string ContentHash { get; set; } = "";

    public string Ref => RefParser.Make(MemoryId, Version);

    public ProvenanceData Provenance()
    {
        try
        {
            var obj = System.Text.Json.Nodes.JsonNode.Parse(ProvenanceJson) as System.Text.Json.Nodes.JsonObject;
            return obj is null ? new ProvenanceData() : ProvenanceData.Parse(obj);
        }
        catch
        {
            return new ProvenanceData();
        }
    }

    public bool Matches(EntryDocument doc)
    {
        var m = doc.Meta;
        return MemoryId == m.Id && Version == m.Version && UpdatedAt == m.UpdatedAt &&
            Kind == m.Kind && Sensitivity == m.Sensitivity && Speaker == m.Speaker && Subject == m.Subject &&
            Source == m.Source && Category == m.Category && Confirmation == m.Confirmation &&
            SharingScope == m.SharingScope && Lifecycle == m.Lifecycle && ConflictState == m.ConflictState &&
            ValidUntil == m.ValidUntil && CreatedAt == m.CreatedAt && ContentHash == m.ContentHash && Body == doc.Body &&
            ProvenanceJson == m.Provenance.ToJson().ToJsonString(MetaJson.Options) &&
            DerivedFromJson == JsonSerializer.Serialize(m.DerivedFrom, MetaJson.Options) &&
            SupersedesJson == JsonSerializer.Serialize(m.Supersedes, MetaJson.Options);
    }

    public static IndexEntry FromDocument(EntryDocument doc)
    {
        var m = doc.Meta;
        return new IndexEntry
        {
            MemoryId = m.Id,
            Version = m.Version,
            Kind = m.Kind,
            Category = m.Category,
            Speaker = m.Speaker,
            Subject = m.Subject,
            Source = m.Source,
            ProvenanceJson = m.Provenance.ToJson().ToJsonString(MetaJson.Options),
            Confirmation = m.Confirmation,
            SharingScope = m.SharingScope,
            Sensitivity = m.Sensitivity,
            Lifecycle = m.Lifecycle,
            ConflictState = m.ConflictState,
            ValidUntil = m.ValidUntil,
            DerivedFromJson = JsonSerializer.Serialize(m.DerivedFrom, MetaJson.Options),
            SupersedesJson = JsonSerializer.Serialize(m.Supersedes, MetaJson.Options),
            CreatedAt = m.CreatedAt,
            UpdatedAt = m.UpdatedAt,
            Body = doc.Body,
            ContentHash = m.ContentHash,
        };
    }
}

/// <summary>Rebuildable index database (entries, FTS5 table, list cache). Never holds authorization or deletion markers.</summary>
public sealed class IndexStore
{
    public string DatabasePath { get; }
    private readonly string _connectionString;

    public IndexStore(string root)
    {
        DatabasePath = Path.Combine(root, "index.db");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
    }

    public SqliteConnection Open()
    {
        var cn = new SqliteConnection(_connectionString);
        cn.Open();
        Exec(cn, "PRAGMA busy_timeout=5000; PRAGMA secure_delete=ON;");
        return cn;
    }

    private static void Exec(SqliteConnection cn, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = cn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public bool Exists => File.Exists(DatabasePath);

    public void DeleteDatabaseFiles()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            var p = DatabasePath + suffix;
            if (File.Exists(p)) File.Delete(p);
        }
    }

    public void EnsureSchema()
    {
        using var cn = Open();
        Exec(cn, "PRAGMA journal_mode=DELETE;");
        CreateSchema(cn);
    }

    public void CreateSchema(SqliteConnection cn)
    {
        Exec(cn, "PRAGMA journal_mode=DELETE;");
        Exec(cn, @"
CREATE TABLE IF NOT EXISTS entries (
  memory_id TEXT NOT NULL,
  version INTEGER NOT NULL,
  kind TEXT NOT NULL,
  category TEXT,
  speaker TEXT NOT NULL,
  subject TEXT NOT NULL,
  source TEXT NOT NULL,
  provenance_json TEXT NOT NULL,
  confirmation TEXT,
  sharing_scope TEXT NOT NULL,
  sensitivity TEXT NOT NULL,
  lifecycle TEXT NOT NULL,
  conflict_state TEXT NOT NULL,
  valid_until TEXT,
  derived_from_json TEXT NOT NULL,
  supersedes_json TEXT NOT NULL,
  created_at TEXT NOT NULL,
  updated_at TEXT NOT NULL,
  body TEXT NOT NULL,
  content_hash TEXT NOT NULL,
  PRIMARY KEY (memory_id, version)
);
CREATE TABLE IF NOT EXISTS list_cache (
  memory_id TEXT PRIMARY KEY,
  ref TEXT NOT NULL,
  kind TEXT NOT NULL,
  category TEXT,
  speaker TEXT NOT NULL,
  subject TEXT NOT NULL,
  updated_at TEXT NOT NULL,
  excerpt TEXT NOT NULL
);");
        try
        {
            Exec(cn, "CREATE VIRTUAL TABLE IF NOT EXISTS fts_entries USING fts5(body, memory_id UNINDEXED, version UNINDEXED, tokenize='trigram');");
        }
        catch (SqliteException)
        {
            Exec(cn, "CREATE VIRTUAL TABLE IF NOT EXISTS fts_entries USING fts5(body, memory_id UNINDEXED, version UNINDEXED, tokenize='unicode61');");
        }
    }

    public void UpsertEntry(EntryDocument doc)
    {
        using var cn = Open();
        using var tx = cn.BeginTransaction();
        DeleteMemoryRows(cn, tx, doc.Meta.Id);
        InsertRows(cn, tx, doc);
        tx.Commit();
    }

    public void ReplaceEntry(EntryMeta newMeta, EntryDocument newDoc)
    {
        using var cn = Open();
        using var tx = cn.BeginTransaction();
        DeleteMemoryRows(cn, tx, newMeta.Id);
        InsertRows(cn, tx, newDoc);
        tx.Commit();
    }

    public void DeleteMemory(string memoryId)
    {
        using var cn = Open();
        using var tx = cn.BeginTransaction();
        DeleteMemoryRows(cn, tx, memoryId);
        tx.Commit();
    }

    public static void DeleteMemoryRows(SqliteConnection cn, SqliteTransaction? tx, string memoryId)
    {
        foreach (var table in new[] { "entries", "fts_entries", "list_cache" })
        {
            using var cmd = cn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"DELETE FROM {table} WHERE memory_id=@id";
            cmd.Parameters.AddWithValue("@id", memoryId);
            cmd.ExecuteNonQuery();
        }
    }

    public static void InsertRows(SqliteConnection cn, SqliteTransaction? tx, EntryDocument doc)
    {
        if (doc.Meta.Lifecycle != "active") return;
        var e = IndexEntry.FromDocument(doc);
        using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = @"INSERT INTO entries(memory_id, version, kind, category, speaker, subject, source, provenance_json, confirmation, sharing_scope, sensitivity, lifecycle, conflict_state, valid_until, derived_from_json, supersedes_json, created_at, updated_at, body, content_hash)
VALUES(@id,@v,@kind,@cat,@spk,@subj,@src,@prov,@conf,@share,@sens,@life,@conflict,@vu,@df,@sup,@ca,@ua,@body,@ch)";
            cmd.Parameters.AddWithValue("@id", e.MemoryId);
            cmd.Parameters.AddWithValue("@v", e.Version);
            cmd.Parameters.AddWithValue("@kind", e.Kind);
            cmd.Parameters.AddWithValue("@cat", (object?)e.Category ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@spk", e.Speaker);
            cmd.Parameters.AddWithValue("@subj", e.Subject);
            cmd.Parameters.AddWithValue("@src", e.Source);
            cmd.Parameters.AddWithValue("@prov", e.ProvenanceJson);
            cmd.Parameters.AddWithValue("@conf", (object?)e.Confirmation ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@share", e.SharingScope);
            cmd.Parameters.AddWithValue("@sens", e.Sensitivity);
            cmd.Parameters.AddWithValue("@life", e.Lifecycle);
            cmd.Parameters.AddWithValue("@conflict", e.ConflictState);
            cmd.Parameters.AddWithValue("@vu", (object?)e.ValidUntil ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@df", e.DerivedFromJson);
            cmd.Parameters.AddWithValue("@sup", e.SupersedesJson);
            cmd.Parameters.AddWithValue("@ca", e.CreatedAt);
            cmd.Parameters.AddWithValue("@ua", e.UpdatedAt);
            cmd.Parameters.AddWithValue("@body", e.Body);
            cmd.Parameters.AddWithValue("@ch", e.ContentHash);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO fts_entries(body, memory_id, version) VALUES(@body,@id,@v)";
            cmd.Parameters.AddWithValue("@body", e.Body);
            cmd.Parameters.AddWithValue("@id", e.MemoryId);
            cmd.Parameters.AddWithValue("@v", e.Version);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO list_cache(memory_id, ref, kind, category, speaker, subject, updated_at, excerpt) VALUES(@id,@ref,@kind,@cat,@spk,@subj,@ua,@ex)";
            cmd.Parameters.AddWithValue("@id", e.MemoryId);
            cmd.Parameters.AddWithValue("@ref", e.Ref);
            cmd.Parameters.AddWithValue("@kind", e.Kind);
            cmd.Parameters.AddWithValue("@cat", (object?)e.Category ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@spk", e.Speaker);
            cmd.Parameters.AddWithValue("@subj", e.Subject);
            cmd.Parameters.AddWithValue("@ua", e.UpdatedAt);
            cmd.Parameters.AddWithValue("@ex", e.Body.Length <= 120 ? e.Body : e.Body[..120]);
            cmd.ExecuteNonQuery();
        }
    }

    public List<IndexEntry> LoadAllEntries()
    {
        var list = new List<IndexEntry>();
        if (!File.Exists(DatabasePath)) return list;
        using var cn = Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = @"SELECT memory_id, version, kind, category, speaker, subject, source, provenance_json, confirmation, sharing_scope, sensitivity, lifecycle, conflict_state, valid_until, derived_from_json, supersedes_json, created_at, updated_at, body, content_hash FROM entries ORDER BY memory_id, version";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(ReadEntry(r));
        }
        return list;
    }

    /// <summary>Loads only rows inside the authorized scope; out-of-scope bodies are never read for a client query.</summary>
    public List<IndexEntry> LoadEntriesInScope(ScopeData scope)
    {
        var list = new List<IndexEntry>();
        if (!File.Exists(DatabasePath)) return list;
        using var cn = Open();
        using var cmd = cn.CreateCommand();
        var sb = new System.Text.StringBuilder();
        sb.Append("SELECT memory_id, version, kind, category, speaker, subject, source, provenance_json, confirmation, sharing_scope, sensitivity, lifecycle, conflict_state, valid_until, derived_from_json, supersedes_json, created_at, updated_at, body, content_hash FROM entries WHERE ");
        if (scope.Mode == "categories")
        {
            sb.Append("category IN (");
            for (int i = 0; i < scope.Categories.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var p = "@c" + i;
                sb.Append(p);
                cmd.Parameters.AddWithValue(p, scope.Categories[i]);
            }
            sb.Append(')');
        }
        else
        {
            sb.Append("memory_id IN (");
            for (int i = 0; i < scope.EntryIds.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var p = "@e" + i;
                sb.Append(p);
                cmd.Parameters.AddWithValue(p, scope.EntryIds[i]);
            }
            sb.Append(')');
        }
        sb.Append(" ORDER BY memory_id, version");
        cmd.CommandText = sb.ToString();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadEntry(r));
        return list;
    }

    private static IndexEntry ReadEntry(SqliteDataReader r)
    {
        return new IndexEntry
        {
            MemoryId = r.GetString(0),
            Version = r.GetInt32(1),
            Kind = r.GetString(2),
            Category = r.IsDBNull(3) ? null : r.GetString(3),
            Speaker = r.GetString(4),
            Subject = r.GetString(5),
            Source = r.GetString(6),
            ProvenanceJson = r.GetString(7),
            Confirmation = r.IsDBNull(8) ? null : r.GetString(8),
            SharingScope = r.GetString(9),
            Sensitivity = r.GetString(10),
            Lifecycle = r.GetString(11),
            ConflictState = r.GetString(12),
            ValidUntil = r.IsDBNull(13) ? null : r.GetString(13),
            DerivedFromJson = r.GetString(14),
            SupersedesJson = r.GetString(15),
            CreatedAt = r.GetString(16),
            UpdatedAt = r.GetString(17),
            Body = r.GetString(18),
            ContentHash = r.GetString(19),
        };
    }

    public IndexEntry? GetEntry(string memoryId, int version)
    {
        return LoadAllEntries().FirstOrDefault(e => e.MemoryId == memoryId && e.Version == version);
    }

    public Dictionary<string, int> CountRows()
    {
        var d = new Dictionary<string, int>();
        if (!File.Exists(DatabasePath)) return d;
        using var cn = Open();
        foreach (var table in new[] { "entries", "fts_entries", "list_cache" })
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM {table}";
            d[table] = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        return d;
    }

    public void Vacuum()
    {
        using var cn = Open();
        Exec(cn, "PRAGMA secure_delete=ON; VACUUM;");
    }

    public int CountTextResidue(IReadOnlyList<string> needles)
    {
        if (!File.Exists(DatabasePath)) return 0;
        using var cn = Open();
        foreach (var table in new[] { "entries", "fts_entries", "list_cache" })
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM {table}";
            var cnt = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            if (cnt > 0) return cnt;
        }
        return 0;
    }

    public int CountRowsForMemory(string memoryId)
    {
        if (!File.Exists(DatabasePath)) return 0;
        using var cn = Open();
        int total = 0;
        foreach (var table in new[] { "entries", "fts_entries", "list_cache" })
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM {table} WHERE memory_id=@id";
            cmd.Parameters.AddWithValue("@id", memoryId);
            total += Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        return total;
    }
}
