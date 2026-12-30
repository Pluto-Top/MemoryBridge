using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text.Json.Nodes;

namespace MemoryBridge.Service;

public sealed class OwnerRecord
{
    public string ExePath { get; set; } = "";
    public string ExeSha256 { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public string TokenSalt { get; set; } = "";
    public string RegisteredAt { get; set; } = "";
}

public sealed class ClientRecord
{
    public string ClientId { get; set; } = "";
    public string ClientName { get; set; } = "";
    public string Instance { get; set; } = "";
    public string ExePath { get; set; } = "";
    public string ExeSha256 { get; set; } = "";
    public string ParentExe { get; set; } = "";
    public string ParentSha256 { get; set; } = "";
    public string PairedAt { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public string TokenSalt { get; set; } = "";
}

public sealed class PairingRecord
{
    public string PairingId { get; set; } = "";
    public string CodeHash { get; set; } = "";
    public string CodeSalt { get; set; } = "";
    public string ClientName { get; set; } = "";
    public string Instance { get; set; } = "";
    public string ExePath { get; set; } = "";
    public string ExeSha256 { get; set; } = "";
    public string ParentExe { get; set; } = "";
    public string ParentSha256 { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public string ExpiresAt { get; set; } = "";
    public string? ApprovedAt { get; set; }
    public string? ClientId { get; set; }
    public bool Used { get; set; }
}

public sealed class GrantRecord
{
    public string GrantId { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string Capability { get; set; } = "";
    public string ScopeMode { get; set; } = "";
    public string CategoriesJson { get; set; } = "[]";
    public string EntryIdsJson { get; set; } = "[]";
    public int MaxResults { get; set; }
    public bool AllowSensitive { get; set; }
    public string CreatedBy { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public string? ExpiresAt { get; set; }
    public string? RevokedAt { get; set; }
    public string? ReplacedAt { get; set; }
    public string? ReplacedBy { get; set; }

    public ScopeData Scope
    {
        get
        {
            var cats = JsonNode.Parse(CategoriesJson) as JsonArray;
            var ids = JsonNode.Parse(EntryIdsJson) as JsonArray;
            return new ScopeData
            {
                Mode = ScopeMode,
                Categories = cats?.Select(n => n!.GetValue<string>()).ToList() ?? new List<string>(),
                EntryIds = ids?.Select(n => n!.GetValue<string>()).ToList() ?? new List<string>(),
            };
        }
    }

    public bool IsUnrevokedCurrent => RevokedAt is null && ReplacedAt is null;

    public bool IsActiveAt(DateTimeOffset now)
    {
        if (!IsUnrevokedCurrent) return false;
        if (ExpiresAt is null) return true;
        return FieldRules.TryParseTime(ExpiresAt, out var exp) && now.UtcDateTime < exp.UtcDateTime;
    }
}

public sealed class DeletionRecord
{
    public string MemoryId { get; set; } = "";
    public int MaxVersion { get; set; }
    public string DeletedAt { get; set; } = "";
    public string ReasonCode { get; set; } = "";
}

public sealed class PurgeOpRecord
{
    public string OperationId { get; set; } = "";
    public string? MemoryId { get; set; }
    public string State { get; set; } = "";
    public int Count { get; set; }
    public string ReasonCode { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public string? ErrorCode { get; set; }
    public int MaxVersion { get; set; }
}

public sealed class EntryStateRecord
{
    public string MemoryId { get; set; } = "";
    public int Version { get; set; }
    public bool IsCurrent { get; set; }
    public string State { get; set; } = "ok"; // ok | external_pending
    public string BodySha256 { get; set; } = "";
    public string MetaJson { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public string Lifecycle { get; set; } = "active";

    public EntryMeta Meta()
    {
        var m = MemoryBridge.Service.MetaJson.Deserialize(MetaJson);
        return m;
    }
}

/// <summary>Independent policy database: owner/client pairing, grants, deletion markers and entry governance manifest.</summary>
public sealed class PolicyStore
{
    public string DatabasePath { get; }
    private readonly string _connectionString;
    private readonly string _connectionStringReadOnly;

    public PolicyStore(string root)
    {
        DatabasePath = Path.Combine(root, "policy.db");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
        _connectionStringReadOnly = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();
    }

    public SqliteConnection OpenWrite()
    {
        var cn = new SqliteConnection(_connectionString);
        cn.Open();
        Exec(cn, "PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;");
        return cn;
    }

    public SqliteConnection OpenReadOnly()
    {
        var cn = new SqliteConnection(_connectionStringReadOnly);
        cn.Open();
        Exec(cn, "PRAGMA busy_timeout=5000; PRAGMA query_only=ON;");
        return cn;
    }

    public void Initialize()
    {
        using var cn = OpenWrite();
        Exec(cn, "PRAGMA journal_mode=DELETE;");
        Exec(cn, @"
CREATE TABLE IF NOT EXISTS meta (
  key TEXT PRIMARY KEY,
  value TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS owner (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  exe_path TEXT NOT NULL,
  exe_sha256 TEXT NOT NULL,
  token_hash TEXT NOT NULL,
  token_salt TEXT NOT NULL,
  registered_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS clients (
  client_id TEXT PRIMARY KEY,
  client_name TEXT NOT NULL,
  instance TEXT NOT NULL,
  exe_path TEXT NOT NULL,
  exe_sha256 TEXT NOT NULL,
  parent_exe TEXT NOT NULL,
  paired_at TEXT NOT NULL,
  token_hash TEXT NOT NULL,
  token_salt TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS pairing (
  pairing_id TEXT PRIMARY KEY,
  code_hash TEXT NOT NULL,
  code_salt TEXT NOT NULL,
  client_name TEXT NOT NULL,
  instance TEXT NOT NULL,
  exe_path TEXT NOT NULL,
  exe_sha256 TEXT NOT NULL,
  parent_exe TEXT NOT NULL,
  created_at TEXT NOT NULL,
  expires_at TEXT NOT NULL,
  approved_at TEXT,
  client_id TEXT,
  used INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS grants (
  grant_id TEXT PRIMARY KEY,
  client_id TEXT NOT NULL,
  capability TEXT NOT NULL,
  scope_mode TEXT NOT NULL,
  categories TEXT NOT NULL,
  entry_ids TEXT NOT NULL,
  max_results INTEGER NOT NULL,
  allow_sensitive INTEGER NOT NULL,
  created_by TEXT NOT NULL,
  created_at TEXT NOT NULL,
  expires_at TEXT,
  revoked_at TEXT,
  replaced_at TEXT,
  replaced_by TEXT
);
CREATE TABLE IF NOT EXISTS deletions (
  memory_id TEXT PRIMARY KEY,
  max_version INTEGER NOT NULL,
  deleted_at TEXT NOT NULL,
  reason_code TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS purge_ops (
  operation_id TEXT PRIMARY KEY,
  memory_id TEXT,
  state TEXT NOT NULL,
  count INTEGER NOT NULL,
  reason_code TEXT NOT NULL,
  max_version INTEGER NOT NULL,
  created_at TEXT NOT NULL,
  updated_at TEXT NOT NULL,
  error_code TEXT
);
CREATE TABLE IF NOT EXISTS entry_state (
  memory_id TEXT NOT NULL,
  version INTEGER NOT NULL,
  is_current INTEGER NOT NULL,
  state TEXT NOT NULL,
  body_sha256 TEXT NOT NULL,
  meta_json TEXT NOT NULL,
  updated_at TEXT NOT NULL,
  lifecycle TEXT NOT NULL,
  PRIMARY KEY (memory_id, version)
);
");
        // 旧记录没有宿主摘要，保留撤权能力，重新配对前禁止认证。
        foreach (var table in new[] { "clients", "pairing" })
        {
            using var check = cn.CreateCommand();
            check.CommandText = $"SELECT count(*) FROM pragma_table_info('{table}') WHERE name='parent_sha256'";
            if ((long)check.ExecuteScalar()! == 0)
                Exec(cn, $"ALTER TABLE {table} ADD COLUMN parent_sha256 TEXT NOT NULL DEFAULT ''");
        }
        if (MetaGet("query_salt") is null)
        {
            MetaSet("query_salt", IdGenerator.NewOpaqueId("salt", 16));
        }
        if (MetaGet("schema_version") is null) MetaSet("schema_version", "1");
    }

    private static void Exec(SqliteConnection cn, string sql)
    {
        using var cmd = cn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public string? MetaGet(string key)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT value FROM meta WHERE key=@k";
        cmd.Parameters.AddWithValue("@k", key);
        return cmd.ExecuteScalar() as string;
    }

    public void MetaSet(string key, string value)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "INSERT INTO meta(key,value) VALUES(@k,@v) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
        cmd.Parameters.AddWithValue("@k", key);
        cmd.Parameters.AddWithValue("@v", value);
        cmd.ExecuteNonQuery();
    }

    // ---------- owner ----------
    public OwnerRecord? GetOwner()
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT exe_path, exe_sha256, token_hash, token_salt, registered_at FROM owner WHERE id=1";
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new OwnerRecord
        {
            ExePath = r.GetString(0), ExeSha256 = r.GetString(1), TokenHash = r.GetString(2),
            TokenSalt = r.GetString(3), RegisteredAt = r.GetString(4),
        };
    }

    public void InsertOwner(OwnerRecord o)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "INSERT INTO owner(id, exe_path, exe_sha256, token_hash, token_salt, registered_at) VALUES(1,@p,@h,@th,@ts,@at)";
        cmd.Parameters.AddWithValue("@p", o.ExePath);
        cmd.Parameters.AddWithValue("@h", o.ExeSha256);
        cmd.Parameters.AddWithValue("@th", o.TokenHash);
        cmd.Parameters.AddWithValue("@ts", o.TokenSalt);
        cmd.Parameters.AddWithValue("@at", o.RegisteredAt);
        cmd.ExecuteNonQuery();
    }

    // ---------- clients ----------
    public ClientRecord? GetClient(string clientId)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT client_id, client_name, instance, exe_path, exe_sha256, parent_exe, paired_at, token_hash, token_salt, parent_sha256 FROM clients WHERE client_id=@id";
        cmd.Parameters.AddWithValue("@id", clientId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new ClientRecord
        {
            ClientId = r.GetString(0), ClientName = r.GetString(1), Instance = r.GetString(2), ExePath = r.GetString(3),
            ExeSha256 = r.GetString(4), ParentExe = r.GetString(5), ParentSha256 = r.GetString(9), PairedAt = r.GetString(6),
            TokenHash = r.GetString(7), TokenSalt = r.GetString(8),
        };
    }

    public List<ClientRecord> ListClients()
    {
        var list = new List<ClientRecord>();
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT client_id, client_name, instance, exe_path, exe_sha256, parent_exe, paired_at, token_hash, token_salt, parent_sha256 FROM clients ORDER BY client_id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ClientRecord
            {
                ClientId = r.GetString(0), ClientName = r.GetString(1), Instance = r.GetString(2), ExePath = r.GetString(3),
                ExeSha256 = r.GetString(4), ParentExe = r.GetString(5), ParentSha256 = r.GetString(9), PairedAt = r.GetString(6),
                TokenHash = r.GetString(7), TokenSalt = r.GetString(8),
            });
        }
        return list;
    }

    // ---------- pairing ----------
    public void InsertPairing(PairingRecord p)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = @"INSERT INTO pairing(pairing_id, code_hash, code_salt, client_name, instance, exe_path, exe_sha256, parent_exe, parent_sha256, created_at, expires_at)
VALUES(@pid,@ch,@cs,@cn,@ins,@ep,@eh,@pe,@ph,@ca,@ea)";
        cmd.Parameters.AddWithValue("@pid", p.PairingId);
        cmd.Parameters.AddWithValue("@ch", p.CodeHash);
        cmd.Parameters.AddWithValue("@cs", p.CodeSalt);
        cmd.Parameters.AddWithValue("@cn", p.ClientName);
        cmd.Parameters.AddWithValue("@ins", p.Instance);
        cmd.Parameters.AddWithValue("@ep", p.ExePath);
        cmd.Parameters.AddWithValue("@eh", p.ExeSha256);
        cmd.Parameters.AddWithValue("@ph", p.ParentSha256);
        cmd.Parameters.AddWithValue("@pe", p.ParentExe);
        cmd.Parameters.AddWithValue("@ca", p.CreatedAt);
        cmd.Parameters.AddWithValue("@ea", p.ExpiresAt);
        cmd.ExecuteNonQuery();
    }

    public PairingRecord? GetPairing(string pairingId)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT pairing_id, code_hash, code_salt, client_name, instance, exe_path, exe_sha256, parent_exe, created_at, expires_at, approved_at, client_id, used, parent_sha256 FROM pairing WHERE pairing_id=@id";
        cmd.Parameters.AddWithValue("@id", pairingId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new PairingRecord
        {
            PairingId = r.GetString(0), CodeHash = r.GetString(1), CodeSalt = r.GetString(2), ClientName = r.GetString(3),
            Instance = r.GetString(4), ExePath = r.GetString(5), ExeSha256 = r.GetString(6), ParentExe = r.GetString(7), ParentSha256 = r.GetString(13),
            CreatedAt = r.GetString(8), ExpiresAt = r.GetString(9), ApprovedAt = r.IsDBNull(10) ? null : r.GetString(10),
            ClientId = r.IsDBNull(11) ? null : r.GetString(11), Used = r.GetInt64(12) != 0,
        };
    }

    public bool ApprovePairing(string pairingId, ClientRecord client, string approvedAt)
    {
        using var cn = OpenWrite();
        using var tx = cn.BeginTransaction();
        using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE pairing SET approved_at=@at, client_id=@cid WHERE pairing_id=@pid AND approved_at IS NULL AND used=0";
            cmd.Parameters.AddWithValue("@at", approvedAt);
            cmd.Parameters.AddWithValue("@cid", client.ClientId);
            cmd.Parameters.AddWithValue("@pid", pairingId);
            if (cmd.ExecuteNonQuery() != 1) return false;
        }
        using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = @"INSERT INTO clients(client_id, client_name, instance, exe_path, exe_sha256, parent_exe, parent_sha256, paired_at, token_hash, token_salt)
VALUES(@cid,@cn,@ins,@ep,@eh,@pe,@ph,@at,@th,@ts)";
            cmd.Parameters.AddWithValue("@cid", client.ClientId);
            cmd.Parameters.AddWithValue("@cn", client.ClientName);
            cmd.Parameters.AddWithValue("@ins", client.Instance);
            cmd.Parameters.AddWithValue("@ep", client.ExePath);
            cmd.Parameters.AddWithValue("@eh", client.ExeSha256);
            cmd.Parameters.AddWithValue("@ph", client.ParentSha256);
            cmd.Parameters.AddWithValue("@pe", client.ParentExe);
            cmd.Parameters.AddWithValue("@at", client.PairedAt);
            cmd.Parameters.AddWithValue("@th", client.TokenHash);
            cmd.Parameters.AddWithValue("@ts", client.TokenSalt);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return true;
    }

    public List<EntryStateRecord> ListCurrentEntryStatesReadOnly()
    {
        var list = new List<EntryStateRecord>();
        using var cn = OpenReadOnly();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT memory_id, version, is_current, state, body_sha256, meta_json, updated_at, lifecycle FROM entry_state WHERE is_current=1 ORDER BY memory_id";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadEntryState(r));
        return list;
    }

    public List<DeletionRecord> ListDeletionsReadOnly()
    {
        var list = new List<DeletionRecord>();
        using var cn = OpenReadOnly();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT memory_id, max_version, deleted_at, reason_code FROM deletions ORDER BY memory_id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new DeletionRecord { MemoryId = r.GetString(0), MaxVersion = r.GetInt32(1), DeletedAt = r.GetString(2), ReasonCode = r.GetString(3) });
        }
        return list;
    }

    public List<string> ListBlockedPurgeIdsReadOnly()
    {
        var list = new List<string>();
        using var cn = OpenReadOnly();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT memory_id FROM purge_ops WHERE memory_id IS NOT NULL";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (!r.IsDBNull(0)) list.Add(r.GetString(0));
        }
        return list;
    }

    public bool MarkPairingUsed(string pairingId)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "UPDATE pairing SET used=1 WHERE pairing_id=@pid AND used=0";
        cmd.Parameters.AddWithValue("@pid", pairingId);
        return cmd.ExecuteNonQuery() == 1;
    }

    // ---------- grants ----------
    private static GrantRecord ReadGrant(SqliteDataReader r) => new()
    {
        GrantId = r.GetString(0),
        ClientId = r.GetString(1),
        Capability = r.GetString(2),
        ScopeMode = r.GetString(3),
        CategoriesJson = r.GetString(4),
        EntryIdsJson = r.GetString(5),
        MaxResults = r.GetInt32(6),
        AllowSensitive = r.GetInt64(7) != 0,
        CreatedBy = r.GetString(8),
        CreatedAt = r.GetString(9),
        ExpiresAt = r.IsDBNull(10) ? null : r.GetString(10),
        RevokedAt = r.IsDBNull(11) ? null : r.GetString(11),
        ReplacedAt = r.IsDBNull(12) ? null : r.GetString(12),
        ReplacedBy = r.IsDBNull(13) ? null : r.GetString(13),
    };

    private const string GrantColumns = "grant_id, client_id, capability, scope_mode, categories, entry_ids, max_results, allow_sensitive, created_by, created_at, expires_at, revoked_at, replaced_at, replaced_by";

    public GrantRecord? GetGrant(string grantId)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = $"SELECT {GrantColumns} FROM grants WHERE grant_id=@id";
        cmd.Parameters.AddWithValue("@id", grantId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadGrant(r) : null;
    }

    /// <summary>Current grant row for a client and capability (latest not replaced, may be revoked or expired).</summary>
    public GrantRecord? GetCurrentGrant(string clientId, string capability)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = $"SELECT {GrantColumns} FROM grants WHERE client_id=@c AND capability=@cap AND replaced_at IS NULL ORDER BY created_at DESC, rowid DESC LIMIT 1";
        cmd.Parameters.AddWithValue("@c", clientId);
        cmd.Parameters.AddWithValue("@cap", capability);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadGrant(r) : null;
    }

    public List<GrantRecord> ListAllGrants()
    {
        var list = new List<GrantRecord>();
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = $"SELECT {GrantColumns} FROM grants ORDER BY rowid";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadGrant(r));
        return list;
    }

    public List<GrantRecord> ListCurrentUnrevokedGrants()
    {
        var list = new List<GrantRecord>();
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = $"SELECT {GrantColumns} FROM grants WHERE revoked_at IS NULL AND replaced_at IS NULL ORDER BY rowid";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadGrant(r));
        return list;
    }

    /// <summary>Replaces any current grant for the same client and capability in one transaction.</summary>
    public bool CreateGrantReplacing(GrantRecord grant, string now)
    {
        using var cn = OpenWrite();
        using var tx = cn.BeginTransaction();
        using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE grants SET replaced_at=@now, replaced_by=@new WHERE client_id=@c AND capability=@cap AND replaced_at IS NULL AND revoked_at IS NULL";
            cmd.Parameters.AddWithValue("@now", now);
            cmd.Parameters.AddWithValue("@new", grant.GrantId);
            cmd.Parameters.AddWithValue("@c", grant.ClientId);
            cmd.Parameters.AddWithValue("@cap", grant.Capability);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = @"INSERT INTO grants(grant_id, client_id, capability, scope_mode, categories, entry_ids, max_results, allow_sensitive, created_by, created_at, expires_at)
VALUES(@gid,@cid,@cap,@mode,@cats,@ids,@max,@sens,@by,@at,@exp)";
            cmd.Parameters.AddWithValue("@gid", grant.GrantId);
            cmd.Parameters.AddWithValue("@cid", grant.ClientId);
            cmd.Parameters.AddWithValue("@cap", grant.Capability);
            cmd.Parameters.AddWithValue("@mode", grant.ScopeMode);
            cmd.Parameters.AddWithValue("@cats", grant.CategoriesJson);
            cmd.Parameters.AddWithValue("@ids", grant.EntryIdsJson);
            cmd.Parameters.AddWithValue("@max", grant.MaxResults);
            cmd.Parameters.AddWithValue("@sens", grant.AllowSensitive ? 1 : 0);
            cmd.Parameters.AddWithValue("@by", grant.CreatedBy);
            cmd.Parameters.AddWithValue("@at", grant.CreatedAt);
            cmd.Parameters.AddWithValue("@exp", (object?)grant.ExpiresAt ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return true;
    }

    public bool RevokeGrant(string grantId, string revokedAt)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "UPDATE grants SET revoked_at=@at WHERE grant_id=@id AND revoked_at IS NULL AND replaced_at IS NULL";
        cmd.Parameters.AddWithValue("@at", revokedAt);
        cmd.Parameters.AddWithValue("@id", grantId);
        return cmd.ExecuteNonQuery() == 1;
    }

    // ---------- deletions ----------
    public void InsertDeletion(DeletionRecord d)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "INSERT INTO deletions(memory_id, max_version, deleted_at, reason_code) VALUES(@id,@mv,@at,@rc) ON CONFLICT(memory_id) DO UPDATE SET max_version=MAX(max_version, excluded.max_version), deleted_at=excluded.deleted_at, reason_code=excluded.reason_code";
        cmd.Parameters.AddWithValue("@id", d.MemoryId);
        cmd.Parameters.AddWithValue("@mv", d.MaxVersion);
        cmd.Parameters.AddWithValue("@at", d.DeletedAt);
        cmd.Parameters.AddWithValue("@rc", d.ReasonCode);
        cmd.ExecuteNonQuery();
    }

    public DeletionRecord? GetDeletion(string memoryId)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT memory_id, max_version, deleted_at, reason_code FROM deletions WHERE memory_id=@id";
        cmd.Parameters.AddWithValue("@id", memoryId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new DeletionRecord { MemoryId = r.GetString(0), MaxVersion = r.GetInt32(1), DeletedAt = r.GetString(2), ReasonCode = r.GetString(3) };
    }

    public List<DeletionRecord> ListDeletions()
    {
        var list = new List<DeletionRecord>();
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT memory_id, max_version, deleted_at, reason_code FROM deletions ORDER BY memory_id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new DeletionRecord { MemoryId = r.GetString(0), MaxVersion = r.GetInt32(1), DeletedAt = r.GetString(2), ReasonCode = r.GetString(3) });
        }
        return list;
    }

    // ---------- purge operations ----------
    public void InsertPurgeOp(PurgeOpRecord op)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = @"INSERT INTO purge_ops(operation_id, memory_id, state, count, reason_code, max_version, created_at, updated_at, error_code)
VALUES(@oid,@mid,@st,@cnt,@rc,@mv,@ca,@ua,NULL)";
        cmd.Parameters.AddWithValue("@oid", op.OperationId);
        cmd.Parameters.AddWithValue("@mid", (object?)op.MemoryId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@st", op.State);
        cmd.Parameters.AddWithValue("@cnt", op.Count);
        cmd.Parameters.AddWithValue("@rc", op.ReasonCode);
        cmd.Parameters.AddWithValue("@mv", op.MaxVersion);
        cmd.Parameters.AddWithValue("@ca", op.CreatedAt);
        cmd.Parameters.AddWithValue("@ua", op.UpdatedAt);
        cmd.ExecuteNonQuery();
    }

    public PurgeOpRecord? GetPurgeOp(string operationId)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT operation_id, memory_id, state, count, reason_code, max_version, created_at, updated_at, error_code FROM purge_ops WHERE operation_id=@id";
        cmd.Parameters.AddWithValue("@id", operationId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new PurgeOpRecord
        {
            OperationId = r.GetString(0), MemoryId = r.IsDBNull(1) ? null : r.GetString(1), State = r.GetString(2),
            Count = r.GetInt32(3), ReasonCode = r.GetString(4), MaxVersion = r.GetInt32(5), CreatedAt = r.GetString(6),
            UpdatedAt = r.GetString(7), ErrorCode = r.IsDBNull(8) ? null : r.GetString(8),
        };
    }

    public void UpdatePurgeOp(string operationId, string state, int count, bool clearMemoryId, string updatedAt, string? errorCode)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = clearMemoryId
            ? "UPDATE purge_ops SET state=@st, count=@cnt, memory_id=NULL, updated_at=@ua, error_code=@ec WHERE operation_id=@id"
            : "UPDATE purge_ops SET state=@st, count=@cnt, updated_at=@ua, error_code=@ec WHERE operation_id=@id";
        cmd.Parameters.AddWithValue("@st", state);
        cmd.Parameters.AddWithValue("@cnt", count);
        cmd.Parameters.AddWithValue("@ua", updatedAt);
        cmd.Parameters.AddWithValue("@ec", (object?)errorCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@id", operationId);
        cmd.ExecuteNonQuery();
    }

    public bool HasBlockingPurge(string memoryId)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM purge_ops WHERE memory_id=@mid";
        cmd.Parameters.AddWithValue("@mid", memoryId);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    // ---------- entry governance manifest ----------
    private static EntryStateRecord ReadEntryState(SqliteDataReader r) => new()
    {
        MemoryId = r.GetString(0), Version = r.GetInt32(1), IsCurrent = r.GetInt64(2) != 0, State = r.GetString(3),
        BodySha256 = r.GetString(4), MetaJson = r.GetString(5), UpdatedAt = r.GetString(6), Lifecycle = r.GetString(7),
    };

    public EntryStateRecord? GetEntryState(string memoryId, int version)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT memory_id, version, is_current, state, body_sha256, meta_json, updated_at, lifecycle FROM entry_state WHERE memory_id=@id AND version=@v";
        cmd.Parameters.AddWithValue("@id", memoryId);
        cmd.Parameters.AddWithValue("@v", version);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadEntryState(r) : null;
    }

    public EntryStateRecord? GetCurrentEntryState(string memoryId)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT memory_id, version, is_current, state, body_sha256, meta_json, updated_at, lifecycle FROM entry_state WHERE memory_id=@id AND is_current=1 LIMIT 1";
        cmd.Parameters.AddWithValue("@id", memoryId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadEntryState(r) : null;
    }

    public List<EntryStateRecord> ListCurrentEntryStates()
    {
        var list = new List<EntryStateRecord>();
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT memory_id, version, is_current, state, body_sha256, meta_json, updated_at, lifecycle FROM entry_state WHERE is_current=1 ORDER BY memory_id";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadEntryState(r));
        return list;
    }

    public List<EntryStateRecord> ListAllEntryStates()
    {
        var list = new List<EntryStateRecord>();
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT memory_id, version, is_current, state, body_sha256, meta_json, updated_at, lifecycle FROM entry_state ORDER BY memory_id, version";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadEntryState(r));
        return list;
    }

    public void UpsertEntryState(EntryStateRecord s)
    {
        using var cn = OpenWrite();
        UpsertEntryState(cn, null, s);
    }

    private static void UpsertEntryState(SqliteConnection cn, SqliteTransaction? tx, EntryStateRecord s)
    {
        using var cmd = cn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = @"INSERT INTO entry_state(memory_id, version, is_current, state, body_sha256, meta_json, updated_at, lifecycle)
VALUES(@id,@v,@cur,@st,@bh,@mj,@ua,@lc)
ON CONFLICT(memory_id, version) DO UPDATE SET is_current=excluded.is_current, state=excluded.state,
 body_sha256=excluded.body_sha256, meta_json=excluded.meta_json, updated_at=excluded.updated_at, lifecycle=excluded.lifecycle";
        cmd.Parameters.AddWithValue("@id", s.MemoryId);
        cmd.Parameters.AddWithValue("@v", s.Version);
        cmd.Parameters.AddWithValue("@cur", s.IsCurrent ? 1 : 0);
        cmd.Parameters.AddWithValue("@st", s.State);
        cmd.Parameters.AddWithValue("@bh", s.BodySha256);
        cmd.Parameters.AddWithValue("@mj", s.MetaJson);
        cmd.Parameters.AddWithValue("@ua", s.UpdatedAt);
        cmd.Parameters.AddWithValue("@lc", s.Lifecycle);
        cmd.ExecuteNonQuery();
    }

    public void SaveNewVersion(EntryStateRecord newState, EntryStateRecord? supersededOld)
    {
        using var cn = OpenWrite();
        using var tx = cn.BeginTransaction();
        if (supersededOld is not null) UpsertEntryState(cn, tx, supersededOld);
        UpsertEntryState(cn, tx, newState);
        tx.Commit();
    }

    public void MarkEntryState(string memoryId, int version, bool isCurrent, string state, EntryMeta updatedMeta)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "UPDATE entry_state SET is_current=@cur, state=@st, meta_json=@mj, updated_at=@ua, lifecycle=@lc WHERE memory_id=@id AND version=@v";
        cmd.Parameters.AddWithValue("@cur", isCurrent ? 1 : 0);
        cmd.Parameters.AddWithValue("@st", state);
        cmd.Parameters.AddWithValue("@mj", MetaJson.Serialize(updatedMeta));
        cmd.Parameters.AddWithValue("@ua", updatedMeta.UpdatedAt);
        cmd.Parameters.AddWithValue("@lc", updatedMeta.Lifecycle);
        cmd.Parameters.AddWithValue("@id", memoryId);
        cmd.Parameters.AddWithValue("@v", version);
        cmd.ExecuteNonQuery();
    }

    public void SetEntryStateStatus(string memoryId, int version, string state)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "UPDATE entry_state SET state=@st WHERE memory_id=@id AND version=@v";
        cmd.Parameters.AddWithValue("@st", state);
        cmd.Parameters.AddWithValue("@id", memoryId);
        cmd.Parameters.AddWithValue("@v", version);
        cmd.ExecuteNonQuery();
    }

    public void DeleteEntryStates(string memoryId)
    {
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "DELETE FROM entry_state WHERE memory_id=@id";
        cmd.Parameters.AddWithValue("@id", memoryId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Final purge transaction: removes the id from per-card grants (revoking grants that become empty),
    /// clears the entry manifest rows and writes the minimal deletion marker. No content hash is stored in the marker.
    /// </summary>
    public List<(string GrantId, string ClientId, bool Revoked)> FinalizePurge(string memoryId, DeletionRecord deletion, string now)
    {
        var changes = new List<(string, string, bool)>();
        using var cn = OpenWrite();
        using var tx = cn.BeginTransaction();
        var grants = new List<(string GrantId, string ClientId, string EntryIdsJson, string? RevokedAt, string? ReplacedAt)>();
        using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT grant_id, client_id, entry_ids, revoked_at, replaced_at FROM grants WHERE scope_mode='entries'";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                grants.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                    r.IsDBNull(4) ? null : r.GetString(4)));
        }
        foreach (var g in grants)
        {
            var ids = JsonNode.Parse(g.EntryIdsJson) as JsonArray ?? new JsonArray();
            var list = ids.Select(n => n!.GetValue<string>()).ToList();
            if (!list.Remove(memoryId)) continue;
            bool wasCurrent = g.RevokedAt is null && g.ReplacedAt is null;
            bool revoked = wasCurrent && list.Count == 0;
            using var cmd = cn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = revoked
                ? "UPDATE grants SET entry_ids=@ids, revoked_at=@now WHERE grant_id=@gid AND revoked_at IS NULL"
                : "UPDATE grants SET entry_ids=@ids WHERE grant_id=@gid";
            cmd.Parameters.AddWithValue("@ids", new JsonArray(list.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()).ToJsonString(MetaJson.Options));
            cmd.Parameters.AddWithValue("@gid", g.GrantId);
            if (revoked) cmd.Parameters.AddWithValue("@now", now);
            cmd.ExecuteNonQuery();
            if (wasCurrent) changes.Add((g.GrantId, g.ClientId, revoked));
        }
        using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM entry_state WHERE memory_id=@id";
            cmd.Parameters.AddWithValue("@id", memoryId);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = @"INSERT INTO deletions(memory_id, max_version, deleted_at, reason_code) VALUES(@id,@mv,@at,@rc)
ON CONFLICT(memory_id) DO UPDATE SET max_version=MAX(max_version, excluded.max_version), deleted_at=excluded.deleted_at, reason_code=excluded.reason_code";
            cmd.Parameters.AddWithValue("@id", deletion.MemoryId);
            cmd.Parameters.AddWithValue("@mv", deletion.MaxVersion);
            cmd.Parameters.AddWithValue("@at", deletion.DeletedAt);
            cmd.Parameters.AddWithValue("@rc", deletion.ReasonCode);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return changes;
    }

    // ---------- test-facing row exports ----------
    public List<string> ExportGrantRows()
    {
        var rows = new List<string>();
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = $"SELECT {GrantColumns} FROM grants ORDER BY grant_id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var fields = new List<string>();
            for (int i = 0; i < r.FieldCount; i++)
                fields.Add(r.IsDBNull(i) ? "<null>" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture) ?? "");
            rows.Add(string.Join("|", fields));
        }
        return rows;
    }

    public List<string> ExportDeletionRows()
    {
        var rows = new List<string>();
        using var cn = OpenWrite();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT memory_id, max_version, deleted_at, reason_code FROM deletions ORDER BY memory_id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var fields = new List<string>();
            for (int i = 0; i < r.FieldCount; i++)
                fields.Add(r.IsDBNull(i) ? "<null>" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture) ?? "");
            rows.Add(string.Join("|", fields));
        }
        return rows;
    }
}
