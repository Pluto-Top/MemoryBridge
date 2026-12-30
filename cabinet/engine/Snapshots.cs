using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;

namespace MemoryBridge.Service;

// Only repair verified missing files. Never replace the local policy database or roll it back.
public sealed partial class MemoryService
{
    private const int ArchiveLimit = 64 * 1024 * 1024;
    private static readonly byte[] Magic = "MBX1"u8.ToArray();
    private sealed record Snapshot(string Library, List<string> Documents, List<string> Deletions, List<string> Grants);
    private static byte[] Key(JsonObject p, ReadOnlySpan<byte> salt)
    {
        var password = JsonHelp.RequiredString(p,"password",256);
        if (password.Trim().Length<10) throw new ProtocolException("PASSWORD_SHORT");
        return Rfc2898DeriveBytes.Pbkdf2(password, salt, 600000, HashAlgorithmName.SHA256, 32);
    }

    private JsonObject SaveBackup(string id, JsonObject p)
    {
        JsonHelp.CheckKeys(p,"password");
        if (Policy.ListBlockedPurgeIdsReadOnly().Count>0) throw new ProtocolException("BACKUP_INCOMPLETE");
        var files = new List<string>();
        long size = 0;
        foreach (var st in Policy.ListAllEntryStates())
        {
            if (st.State!="ok" || Policy.GetDeletion(st.MemoryId)!=null ||
                !TryReadVersionDocument(st.MemoryId,st.Version,out var doc) || doc==null ||
                !MetaJson.Same(doc.Meta,st.Meta()) || Hashing.Sha256Hex(doc.Body)!=st.BodySha256)
                throw new ProtocolException("BACKUP_INCOMPLETE");
            var s = MarkdownFormat.Serialize(doc);
            size+=Utf8NoBom.GetByteCount(s);
            if (size>ArchiveLimit) throw new ProtocolException("BACKUP_SIZE");
            files.Add(s);
        }
        var payload = new Snapshot(Policy.MetaGet("cabinet_id")!,files,Policy.ExportDeletionRows(),Policy.ExportGrantRows());
        var clear = JsonSerializer.SerializeToUtf8Bytes(payload,MetaJson.Options);
        if (clear.Length>ArchiveLimit) throw new ProtocolException("BACKUP_SIZE");
        var salt=RandomNumberGenerator.GetBytes(16);
        var nonce=RandomNumberGenerator.GetBytes(12);
        var tag=new byte[16];
        var key=Key(p,salt);
        var cipher=new byte[clear.Length];
        try
        {
            using var aes = new AesGcm(key,tag.Length);
            aes.Encrypt(nonce,clear,cipher,tag,Magic);
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(clear); }
        var name=DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]+".mbx";
        var path=Path.Combine(BackupsDir,name);
        using(var f=new FileStream(path+".tmp",FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            f.Write(Magic); f.Write(salt); f.Write(nonce); f.Write(tag); f.Write(cipher); f.Flush(true);
        }
        File.Move(path+".tmp",path);
        AuditEvent("desktop",id,"backup","BACKED_UP",_clockNow(),count:files.Count);
        return Data(id,new JsonObject { ["file"]=name, ["versions"]=files.Count });
    }

    private JsonObject RestoreBackup(string id, JsonObject p, bool commit)
    {
        JsonHelp.CheckKeys(p,"password","file","digest");
        var name=JsonHelp.RequiredString(p,"file",64);
        if (!System.Text.RegularExpressions.Regex.IsMatch(name,@"\A[0-9]{8}-[0-9]{6}-[a-f0-9]{8}\.mbx\z"))
            throw new ProtocolException(ResultCodes.InvalidParams);
        var file=new FileInfo(Path.Combine(BackupsDir,name));
        if(!file.Exists || file.LinkTarget!=null || file.Length is < 49 or > ArchiveLimit+48)
            throw new ProtocolException("BAD_BACKUP");
        var bin=File.ReadAllBytes(file.FullName);
        var digest=Convert.ToHexString(SHA256.HashData(bin));
        if(commit && JsonHelp.RequiredString(p,"digest",64)!=digest) throw new ProtocolException(ResultCodes.StalePreview);
        if(!bin.AsSpan(0,4).SequenceEqual(Magic)) throw new ProtocolException("BAD_BACKUP");
        var key=Key(p,bin.AsSpan(4,16));
        var clear=new byte[bin.Length-48];
        Snapshot snap;
        try
        {
            using var aes=new AesGcm(key,16);
            aes.Decrypt(bin.AsSpan(20,12),bin.AsSpan(48),bin.AsSpan(32,16),clear,Magic);
            snap=JsonSerializer.Deserialize<Snapshot>(clear,MetaJson.Options) ?? throw new ProtocolException("BAD_BACKUP");
        }
        catch(CryptographicException) { throw new ProtocolException("BAD_BACKUP"); }
        catch(JsonException) { throw new ProtocolException("BAD_BACKUP"); }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(clear); }
        if(snap.Library!=Policy.MetaGet("cabinet_id")) throw new ProtocolException("WRONG_LIBRARY");
        var blocked=Policy.ListDeletions().Select(x=>x.MemoryId).Concat(Policy.ListBlockedPurgeIdsReadOnly())
            .Concat(snap.Deletions.Select(x=>x.Split('|')[0])).ToHashSet();
        var plan=new List<(EntryDocument doc,EntryStateRecord state,string path)>();
        int deleted=0,existing=0,changed=0;
        foreach(var text in snap.Documents)
        {
            if(!MarkdownFormat.TryParse(text,out var doc,out _) || doc==null) throw new ProtocolException("BAD_BACKUP");
            var m=doc.Meta;
            if(blocked.Contains(m.Id)) { deleted++; continue; }
            var st=Policy.GetEntryState(m.Id,m.Version);
            if(st==null || !MetaJson.Same(m,st.Meta()) || Hashing.Sha256Hex(doc.Body)!=st.BodySha256 ||
                (st.State!="ok" && st.State!="external_pending")) { changed++; continue; }
            var path=st.IsCurrent? CurrentFilePath(m) : HistoryFilePath(m.Id,m.Version);
            if(File.Exists(path)) { existing++; continue; }
            plan.Add((doc,st,path));
        }
        if(commit)
        {
            foreach(var (doc,st,path) in plan)
            {
                if(File.Exists(path)) throw new ProtocolException(ResultCodes.StalePreview);
                var m=doc.Meta;
                if(st.IsCurrent)
                {
                    m.SharingScope="private";
                    m.ConfirmedAt=m.ConfirmedBy=null;
                    if(m.Kind=="memory") m.Confirmation="pending";
                    m.UpdatedAt=NextUpdatedAt(m.UpdatedAt);
                    PersistMetadataUpdate(doc);
                }
                else WriteFileAtomic(path,MarkdownFormat.Serialize(doc));
            }
            RecoverDisputes();
            var rebuilt=HandleIndexRebuild(new ConnectionContext{Role=ConnectionRole.Desktop},id,new JsonObject());
            if(rebuilt["code"]!.GetValue<string>()!=ResultCodes.IndexRebuilt) return rebuilt;
            AuditEvent("desktop",id,"restore","RECOVERED",_clockNow(),count:plan.Count);
        }
        return Data(id,new JsonObject { ["repair"]=plan.Count,["existing"]=existing,["deleted"]=deleted,
            ["changed"]=changed,["digest"]=digest,["versions"]=snap.Documents.Count });
    }
}
