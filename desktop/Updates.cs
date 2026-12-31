using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using static MemoryBridge.Desktop.V;
using static MemoryBridge.Desktop.Fields;

namespace MemoryBridge.Desktop;
internal sealed partial class Desk
{
    static readonly Version DesktopVersion=Version.Parse(typeof(Desk).Assembly.GetName().Version!.ToString(3));
    const string EngineVersion="0.5.21";
    sealed record Release(Version Version,string Folder,string ManifestHash);
    static string LocalProject {
        get {
#if CHECK_UI
            return Path.Combine(testRoot,"release-test");
#else
            var envRoot=Environment.GetEnvironmentVariable("MB_PROJECT_ROOT");
            if(!string.IsNullOrWhiteSpace(envRoot))return envRoot;
            var envRel=Environment.GetEnvironmentVariable("MB_PILOT_REL");
            var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if(!string.IsNullOrWhiteSpace(envRel))return Path.Combine(home,envRel);
            return Path.Combine(home,@"MemoryBridge\workspace");
#endif
        }
    }
    // An offline release is an existing build from this workspace, never a path from chat or a downloaded archive.
    static Release? CheckRelease(Version running)
    {
        var root=LocalProject;
        var index=Path.Combine(root,"work","MemoryBridge-release.json");
        if(!File.Exists(index))return null;
        static void Require(bool ok){if(!ok)throw new InvalidDataException();}
        static void Plain(string path){
            for(string? p=path;p!=null;p=Path.GetDirectoryName(p))
                Require(!File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint));
        }
        Plain(index);
        Require(new FileInfo(index).Length<=65536);
        var raw=File.ReadAllBytes(index);
        var data=JsonNode.Parse(raw)!.AsObject();
        var version=Version.Parse(data.S("version"));
        Require(version.Build>=0&&version.Revision==-1);
        if(version<=running)return null;
        var dir=Path.Combine(root,"MemoryBridge-"+version);
        Plain(dir);
        var files=data["files"]!.AsObject();
        Require(files.Count is >0 and <128);
        foreach(string file in new[]{"记忆之桥.exe","记忆之桥.dll","记忆之桥.deps.json","记忆之桥.runtimeconfig.json",
            "runtime/MemoryBridge.Cabinet.exe","runtime/MemoryBridge.Cabinet.dll","sync/bridge.py","sync/deploy.py"})
            Require(files.ContainsKey(file));
        foreach(var (file,hash) in files){
            Require(!Path.IsPathRooted(file)&&file.IndexOfAny(['\\',':'])<0&&!file.Split('/').Any(s=>s is "." or ".." or ""));
            var full=Path.Combine(dir,file);
            Plain(full);
            Require(new FileInfo(full).Length<=64*1024*1024);
            using var input=File.OpenRead(full);
            Require(Convert.ToHexString(SHA256.HashData(input)).Equals(hash!.ToString(),StringComparison.OrdinalIgnoreCase));
        }
        Require(System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(dir,"记忆之桥.dll")).Version!.ToString(3)==version.ToString());
        return new(version,dir,Convert.ToHexString(SHA256.HashData(raw)));
    }
    static async Task<JsonObject> EngineCheck(string action)
    {
        var python=FindPython();
        var sync=Path.Combine(AppContext.BaseDirectory,"sync");
        if(python==""||!File.Exists(Path.Combine(sync,"deploy.py")))
            throw new UserNotice("缺少 Python 3.11+ 或共享组件，请检查安装目录与环境变量 MB_PYTHON。");
        var info=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=sync,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        foreach(var arg in new[]{"-I","-B","-X","utf8"})info.ArgumentList.Add(arg);
#if CHECK_UI
        if(testRoot.Length==0)throw new InvalidOperationException();
        info.ArgumentList.Add(Path.Combine(sync,"ui_fixture.py"));
        info.ArgumentList.Add(Path.Combine(testRoot,"test-install"));
#else
        info.ArgumentList.Add(Path.Combine(sync,"deploy.py"));
#endif
        info.ArgumentList.Add(action);
        using var proc=Process.Start(info)??throw new UserNotice("更新检查未能启动。");
        var output=proc.StandardOutput.ReadToEndAsync();
        var error=proc.StandardError.ReadToEndAsync();
        using var wait=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try{await proc.WaitForExitAsync(wait.Token);}
        catch(OperationCanceledException){
            if(!proc.HasExited)proc.Kill();
            throw new UserNotice("操作超时，请重新检查版本。");
        }
        var detail=(await error).Trim().Replace("未完成切换。","");
        if(proc.ExitCode!=0)throw new UserNotice(detail.Length is >0 and <90 && !detail.Contains('\n')?detail:"组件校验未完成，请重新检查。");
        var result=JsonNode.Parse(await output)!.AsObject();
        if(result.S("target")!=EngineVersion)throw new UserNotice("桌面程序和更新组件不配套，请使用同一版本的完整目录。");
        return result;
    }
    void OpenUpdates(){
        if(locked||dirty||submit!=null||mode=="编辑共享"){Tell("请先保存或取消当前编辑。");return;}
        if(!ready||working||veil.IsVisible)return;
        Run(()=>Updates());
    }
    async Task Updates(string? from=null)
    {
        if(locked||dirty||!ready)return;
        timer.Stop();feedback.Stop();toast.Visibility=Visibility.Collapsed;
        Pane(L.T("检查更新","Check Updates"),Col(Chip(from==null?L.T("正在检查本机版本","Checking local versions"):L.T("正在备份并更新","Backing up & updating"),"refresh",Soft,Purple)),null,null,null,"设置");
        right.IsEnabled=middle.IsEnabled=side.IsEnabled=false;
        string current="",issue="",desktopIssue="";
        bool success=false,canRestore=false,restoring=from=="restore-0.5.2";
        Release? release=null;
        try{
            try{release=await Task.Run(()=>CheckRelease(DesktopVersion));}
            catch{desktopIssue="本机新版文件校验未通过，已停止切换。";}
            try{
                if(from!=null){
                    var result=await EngineCheck(restoring?from:"upgrade-"+from);
                    if(!result.Has("updated"))throw new UserNotice("没有收到更新回执，请重新检查。");
                }
                var check=await EngineCheck("inspect");current=check.S("current");canRestore=check.Has("restorable");
                success=from!=null&&current==(restoring?"0.5.2":EngineVersion);
                if(from!=null&&!success)issue="未确认更新结果，请重新检查。";
            }catch(UserNotice e){issue=e.Message;}
            catch{issue="检查未完成，请确认共享组件完整后重试。";}
        }finally{right.IsEnabled=middle.IsEnabled=side.IsEnabled=true;}
        bool available=current is "0.4.2" or "0.4.3" or "0.4.4" or "0.4.6" or "0.4.7a" or "0.5.2" or "0.5.3" or "0.5.3a" or "0.5.4" or "0.5.5" or "0.5.11" or "0.5.12" or "0.5.13" or "0.5.14" or "0.5.15" or "0.5.16" or "0.5.17" or "0.5.18" or "0.5.19" or "0.5.20";
        if(issue=="")issue=current switch{
            "previous"=>"正在使用旧共享。首次切换请用随附的共享设置工具。",
            "missing"=>"未检测到旧版适配器。新用户可直接在「共享与授权」配置 MCP 或 Hook。",
            "backup"=>"原入口备份缺失或变化，已停止更新。",
            "unknown" or ""=>"组件来自其他版本或有改动，为避免覆盖，已停止更新。",
            _=>""};
        bool warn=issue!=""||desktopIssue!="";
        string color=warn?Amber:available||release!=null?Purple:Mint;
        string heading=success&&restoring?L.T("共享引擎已还原","Shared Engine Restored"):success?L.T("共享引擎已更新","Shared Engine Updated"):release!=null?L.T("发现新版记忆之桥","New Version Available"):available?L.T("共享引擎可以更新","Engine Update Available"):warn?L.T("有组件需要核对","Verification Needed"):L.T("已是本机最新版本","Up to Date");
        var banner=new DockPanel();
        banner.Docked(Box(V.Icon(warn?"shield":available||release!=null?"refresh":"check",24,color),White,22,Clear,10,10).Gap(0,0,13),Dock.Left);
        banner.Put(Col(T(heading,18,Ink,true,true),T(L.T("本机检查   ·   ","Local check   ·   ")+DateTime.Now.ToString("HH:mm"),12.5,Gray).Gap(0,4)));
        var p=Col(Box(banner,warn?"#FFF5E5":available||release!=null?Soft:"#E9F8F2",14,Clear,17,17).Gap(0,0,0,21));
        void Card(string name,string version,string detail,Button? button=null){
            var title=new DockPanel();
            title.Docked(T(version,14,Purple,true),Dock.Right);
            title.Put(T(name,16,Ink,true));
            var body=Col(title,T(detail,13.5,Gray,false,true).Gap(0,8));
            if(button!=null){button.HorizontalAlignment=HorizontalAlignment.Left;body.Put(button.Gap(0,14));}
            p.Put(Box(body,White,12,Line,17,15).Gap(0,0,0,12));
        }
        Card("桌面程序",DesktopVersion.ToString(),desktopIssue!=""?desktopIssue:release==null?
            "当前使用的记忆之桥界面。未发现更高版本的本机发布包。":
            "本机已准备好 "+release.Version+"。切换后会关闭当前窗口，保留旧版目录和卡片。",
            release==null?null:Btn("切换到 "+release.Version,()=>ConfirmSwitch(release),"refresh","primary"));
        Card("共享引擎",available?current+"  →  "+EngineVersion:current==EngineVersion?current:"待核对",
            issue!=""?issue:success&&restoring?"已还原 0.5.2，记忆库保持不变。":success?"已备份 "+from+" 并核对新版本。重新打开相关 AI 客户端即可生效。":
            available?"更新前请退出相关 AI 客户端。只替换共享引擎，保留现有记忆和原入口。":
            "已与当前桌面版配套，支持精准检索与本机项目进度自动同步。",available&&issue==""?
            Btn("备份并更新",()=>Ask("更新共享引擎？","请先退出相关 AI 客户端。将备份 "+current+"，再更新至 "+EngineVersion+"。记忆库和共享开关保持原样。","确认更新",()=>Run(()=>Updates(current))),"refresh","primary"):null);
        if(canRestore&&issue=="")p.Put(Btn(L.T("还原 0.5.2","Restore 0.5.2"),()=>Ask("还原共享引擎？","仅还原共享引擎，保留现有记忆、暂停状态及客户端入口。","确认还原",()=>Run(()=>Updates("restore-0.5.2"))),"","outline").Gap(0,0,0,12));
        p.Put(T(L.T("只检查本机准备好的版本，不联网。桌面程序和共享引擎分别更新，版本号可以不同。","Checks local builds only—no network calls. Desktop and engine update independently."),13,Gray,false,true).Gap(2,6));
        Pane(L.T("检查更新","Check Updates"),p,null,[Btn(L.T("重新检查","Recheck"),OpenUpdates,"refresh","purple")],Settings,"设置");
    }
    void ConfirmSwitch(Release target){
        Ask("切换到 "+target.Version+"？","仅在信任此本机项目时继续。将关闭当前窗口并打开新版，原目录保留。新版位置\n"+target.Folder,
            "打开新版",()=>Run(async()=>{
                Release? next;
                try{next=await Task.Run(()=>CheckRelease(DesktopVersion));}
                catch{Tell("新版文件已变化，已取消切换。请重新检查。",true);return;}
                if(next!=target||dirty||locked){Tell("版本或编辑状态已变化，请重新检查。",true);return;}
#if CHECK_UI
                throw new InvalidOperationException("Test cannot launch another installation");
#else
                svc.Dispose();
                try{
                    using var app=Process.Start(new ProcessStartInfo(Path.Combine(next.Folder,"记忆之桥.exe")){WorkingDirectory=next.Folder,UseShellExecute=false});
                    if(app==null)throw new InvalidOperationException();
                    exiting=true;Close();
                }catch{Tell("新版未能启动，已保留当前窗口。",true);}
#endif
            }));
    }
}
