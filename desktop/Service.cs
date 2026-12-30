using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Buffers.Binary;

namespace MemoryBridge.Desktop;

internal sealed class UserNotice(string message) : Exception(message);
internal static class Fields
{
    internal static string S(this JsonNode? item, string key, string fallback="") => item?[key]?.ToString() ?? fallback;
    internal static int N(this JsonNode? item, string key) => item?[key]?.GetValue<int>() ?? 0;
    internal static bool Has(this JsonNode? item, string key) => item?[key]?.GetValue<bool>() == true;
    internal static List<JsonObject> Rows(this JsonNode? item, string key="items") =>
        item?[key] is JsonArray rows ? rows.OfType<JsonObject>().ToList() : [];
    internal static string Short(string text,int size)
    {
        string flat=text.Replace('\r',' ').Replace('\n',' ').Trim();
        if (flat.Length<=size) return flat;
        var n=char.IsHighSurrogate(flat[size-1])?size-1:size;
        return flat[..n].TrimEnd()+"…";
    }
    internal static string DateText(string source,bool full=false)
    {
        if(!DateTimeOffset.TryParse(source,out var date))return "未注明";
        var dt=date.LocalDateTime;
        if(full)return dt.ToString("yyyy 年 M 月 d 日  HH:mm");
        return dt.Date==DateTime.Today ? "今天 "+dt.ToString("HH:mm") :
               dt.Date==DateTime.Today.AddDays(-1) ? "昨天 "+dt.ToString("HH:mm") :
               dt.ToString(dt.Year==DateTime.Today.Year?"M 月 d 日":"yyyy/M/d");
    }
    internal static readonly Dictionary<string,string> Types=new() {
        ["preference"]="偏好",["fact"]="事实",["plan"]="计划",["experience"]="经历",
        ["relationship"]="关系",["collection"]="收藏",["inference"]="推测"};
    internal static readonly Dictionary<string,string> Clients=new(){["cli_localA"]="练习甲",["cli_localB"]="练习乙"};
    internal static string TypeKey(this JsonObject row)=>row.S("kind")=="collection"?"collection":row.S("category","fact");
    internal static string TypeName(this JsonObject row)=>Types.GetValueOrDefault(row.TypeKey(),"记忆");
    internal static bool Retired(this JsonObject row)=>row.S("lifecycle")=="retracted";
    internal static bool Disputed(this JsonObject row)=>row.S("conflict_state")=="open" || row.S("peer")!="";
    internal static bool Quote(this JsonObject row)=>row.S("kind")=="collection";
    internal static string State(this JsonObject row)=>row.Retired()?"已作废":row.Disputed()?"待裁决":
        row.Quote()?"原文":row.S("confirmation")=="confirmed"?"已确认":"待确认";
    internal static string Access(this JsonObject row)
    {
        if(row.Retired()||row.Disputed())return "已暂停";
        if(row.S("sharing_scope")!="grantable")return "仅自己可见";
        if(row["covered"] is not JsonArray names || names.Count==0)return "可共享 · 未授权";
        if(row.State()!="已确认"||row.S("sensitivity")=="sensitive"||row.Has("is_expired"))return "已授权 · 暂停返回";
        return string.Join("、",names.Select(n=>Clients.GetValueOrDefault(n!.ToString(),"本机对象")))+"可读";
    }
    internal static string Party(string val)
    {
        if(val=="user:local")return "我本人";
        var parts=val.Split(':',2);
        if(parts.Length!=2)return "未注明";
        return parts[0] switch {"project"=>"项目 · "+parts[1],"assistant"=>parts[1],"user"=>"本人 · "+parts[1],_=>parts[1]};
    }
    internal static string Caption(this JsonObject row)
    {
        var body=row.S("body",row.S("excerpt")).Trim();
        var first=body.Split('\n',2)[0].Trim();
        if(first.Length>0 && first.Length<=28 && first!=body)return first;
        var i=first.IndexOfAny(['。','！','？','，','；',':','：']);
        return i is >=4 and <=24?first[..i]:Short(first,24);
    }
    internal static string Summary(this JsonObject row)
    {
        var text=row.S("match",row.S("excerpt")).Trim();
        var heading=row.Caption();
        if(text.StartsWith(heading,StringComparison.Ordinal)&&heading.Length<text.Length)
            text=text[heading.Length..].TrimStart(' ','\n','\r',':','：','，','。');
        return text.Length<3 || text==heading ? row.TypeName()+"  ·  "+Party(row.S("subject")) : Short(text,100);
    }
    internal static string Explain(string code)=>code switch {
        "BAD_BACKUP"=>"密码不正确，或备份文件已受损。","WRONG_LIBRARY"=>"这份备份不属于当前卡片箱。",
        "PASSWORD_SHORT"=>"请使用至少 10 个字符的备份口令。","BACKUP_INCOMPLETE"=>"请先处理缺失文件或未完成的清理。",
        "BACKUP_SIZE"=>"备份内容超过了 64 MiB。","PREVIEW_INVALID"=>"预览已过期，请重新打开。",
        "STATE_CONFLICT" or "STALE_ENTRY" or "NOT_FOUND"=>"卡片已经变化或缺失，请按 F5 刷新后重试。",
        "SUBJECT_REQUIRED"=>"请先补充这张卡片说的是谁。","INVALID_SCOPE"=>"请先选定要授权的卡片或类别。",
        "INVALID_PARAMS"=>"请检查正文、名称和来源。名称中不要使用空格。",
        "DENIED_NO_GRANT"=>"没有有效授权","DENIED_EXPIRED"=>"授权已过期","DENIED_PRIVATE"=>"仅自己可见",
        "DENIED_UNCONFIRMED"=>"尚未确认","DENIED_SENSITIVE"=>"敏感卡不返回","DENIED_CONFLICT"=>"冲突未处理",
        "MISS"=>"没有匹配结果","RETURNED"=>"已返回片段","NO_RESULTS"=>"无可返回内容",
        "VERSION_CREATED"=>"已保存新版本","CONFIRMED"=>"已确认事实","DRAFT_CREATED"=>"已新建候选",
        "SHARING_UPDATED"=>"已调整共享范围","GRANT_CREATED"=>"已更新授权","GRANT_REVOKED"=>"已撤销授权",
        "COLLECTION_CREATED"=>"已收藏原文","PURGED"=>"已彻底删除","PURGE_FAILED"=>"清理未完成",
        "INSERT_CANCELLED_BY_USER"=>"取消预览","COPIED_TO_CLIPBOARD"=>"已复制副本","COPY_FAILED"=>"复制未完成",
        "VOIDED"=>"已作废","RESTORED"=>"已恢复为候选","BACKED_UP"=>"已备份","RECOVERED"=>"已核对和恢复",
        "INDEX_REBUILT"=>"索引已重建","DISPUTE_OPEN"=>"标为冲突","DISPUTE_RESOLVED"=>"已裁决冲突",
        "STALE_PREVIEW"=>"预览已过期，请重新预览。","STALE_GRANT"=>"授权已变化，请重新打开授权页。",
        "LOCAL_SERVICE_UNAVAILABLE"=>"服务不可用，请检查是否重复启动了卡片箱。",
        _=>"操作未完成  ·  "+code
    };
}

// The engine retains exclusive ownership of card files, policies and the database.
internal sealed class Service : IDisposable
{
    private Process? child;
    private readonly SemaphoreSlim serial=new(1);
    private const int Limit=1048576;
    private static readonly HashSet<string> Success = new(){
        "INDEX_REBUILT","COLLECTION_CREATED","DRAFT_CREATED","SEARCHED","PREVIEW_READY","PREVIEW_VALID",
        "RECORDED","CONFIRMED","SHARING_UPDATED","VERSION_CREATED","PURGED","PURGE_FAILED","UPDATED",
        "VOIDED","RESTORED","GRANT_PREVIEW","GRANT_CREATED","GRANT_REVOKED","RETURNED","NO_RESULTS",
        "STATUS","HISTORY","PURGE_CONFIRM_REQUIRED","PURGE_PENDING","CLIENTS","ENTRY"};
    internal static readonly string DataPath=Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")!,"MemoryBridge","Cabinet");
    private Process StartChild()
    {
        var path=Path.Combine(AppContext.BaseDirectory,"runtime","MemoryBridge.Cabinet.exe");
        if(!File.Exists(path))throw new UserNotice("未发现本地服务，请完整解压后再运行。");
        return Process.Start(new ProcessStartInfo(path){
            RedirectStandardInput=true, RedirectStandardOutput=true, UseShellExecute=false,CreateNoWindow=true,
            WorkingDirectory=Path.GetDirectoryName(path)!})!;
    }
    public async Task<JsonObject> Call(string method,object? args=null)
    {
        await serial.WaitAsync();
        try {
            var id="u_"+Guid.NewGuid().ToString("N");
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new { v=1,request_id=id,method,@params=args??new{} },
                new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
            if(bytes.Length>Limit)throw new UserNotice("内容太长，请缩短后再保存。");
            if(child==null || child.HasExited) { child?.Dispose(); child=StartChild(); }
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var token=timeout.Token;
            var head=new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(head,bytes.Length);
            var send=child.StandardInput.BaseStream;
            var recv=child.StandardOutput.BaseStream;
            await send.WriteAsync(head,token);
            await send.WriteAsync(bytes,token);
            await send.FlushAsync(token);
            await recv.ReadExactlyAsync(head,token);
            int n=BinaryPrimitives.ReadInt32LittleEndian(head);
            if(n<1||n>Limit)throw new InvalidDataException();
            var raw=new byte[n];
            await recv.ReadExactlyAsync(raw,token);
            var result=JsonNode.Parse(raw)!.AsObject();
            if(result.S("request_id")!=id || result.N("v")!=1)throw new InvalidDataException();
            var code=result.S("code");
            if(!Success.Contains(code))throw new UserNotice(Fields.Explain(code));
            var data=result["data"]!.AsObject();
            data["_result"]=code;
            return data;
        }
        catch(UserNotice){throw;}
        catch { Dispose();throw new UserNotice("无法连接卡片箱。请检查是否已打开另一份，关闭后按 F5 重试。"); }
        finally { serial.Release(); }
    }
    public void Dispose()
    {
        if(child==null)return;
        try{ child.StandardInput.Close();child.WaitForExit(1500); }catch{}
        child.Dispose();child=null;
    }
}
