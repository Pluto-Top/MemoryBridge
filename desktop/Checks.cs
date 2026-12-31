#if CHECK_UI
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using static MemoryBridge.Desktop.Fields;
using System.Text.Json.Nodes;
namespace MemoryBridge.Desktop;
internal sealed partial class Desk
{
    static readonly string testRoot=Environment.GetEnvironmentVariable("MB_CHECK")??"";
    string checkCopy="";
    static void Log(string msg)=>File.AppendAllText(Path.Combine(testRoot,"checks.txt"),msg+"\n");
    public void CheckFailure(Exception ex){if(testRoot=="")return;Log("ERROR "+ex);exiting=true;Application.Current.Shutdown(5);}
    static IEnumerable<T> Elements<T>(DependencyObject source) where T:DependencyObject{
        if(source is T t)yield return t;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(source);i++)
            foreach(var child in Elements<T>(VisualTreeHelper.GetChild(source,i)))yield return child;
    }
    static void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);Log("PASS "+name);}
    async Task Click(string name,FrameworkElement? owner=null){
        host.UpdateLayout();
        var controls=Elements<Button>(owner??(veil.IsVisible?veil:host)).Where(b=>b.IsEnabled&&b.Visibility==Visibility.Visible);
        var b=controls.FirstOrDefault(b=>AutomationProperties.GetName(b)==name)??throw new InvalidOperationException("control "+name+" unavailable ("+string.Join(",",controls.Select(AutomationProperties.GetName))+")");
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Idle();
    }
    async Task Idle(){
        for(int i=0;working&&i<350;i++)await Task.Delay(40);
        if(working)throw new TimeoutException();
        await Task.Delay(45);host.UpdateLayout();
    }
    async Task Snap(string name){
        await Task.Delay(260);host.UpdateLayout();
        int w=(int)Math.Round(host.ActualWidth),h=(int)Math.Round(host.ActualHeight);
        var img=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);img.Render(host);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));
        using var f=File.Create(Path.Combine(testRoot,name+".png"));png.Save(f);
        Log("RENDER "+name+" "+w+"x"+h);
    }
    // Render the same vector mark used in the header for Windows Explorer.
    void ExportIcon(){
        var sizes=new[]{16,24,32,48,64,128,256};
        List<byte[]> blobs=[];
        foreach(var px in sizes){
            var canvas=new DrawingVisual();
            using(var ctx=canvas.RenderOpen()){
                ctx.DrawRoundedRectangle(V.B("#F1EAFE"),null,new Rect(0,0,px,px),px*.24,px*.24);
                ctx.DrawImage(V.Brand(),new Rect(px*.105,px*.28,px*.79,px*.44));
            }
            var bmp=new RenderTargetBitmap(px,px,96,96,PixelFormats.Pbgra32);bmp.Render(canvas);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using var buffer=new MemoryStream();
            png.Save(buffer);blobs.Add(buffer.ToArray());
        }
        using var writer=new BinaryWriter(File.Create(Path.Combine(testRoot,"Bridge.ico")));
        writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)sizes.Length);
        int pos=6+16*sizes.Length;
        for(int i=0;i<sizes.Length;i++){
            writer.Write((byte)sizes[i]);writer.Write((byte)sizes[i]);writer.Write((ushort)0);
            writer.Write((ushort)1);writer.Write((ushort)32);writer.Write(blobs[i].Length);writer.Write(pos);
            pos+=blobs[i].Length;
        }
        foreach(var blob in blobs)writer.Write(blob);
    }
    async Task RunChecks(){
        try{
            if(!Path.GetFullPath(Service.DataPath).StartsWith(Path.GetFullPath(testRoot)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||rows.Count!=0)
                throw new InvalidOperationException("Needs an empty temporary data directory under MB_CHECK");
            Width=1260;Height=790;ExportIcon();
            await Idle();Check(ready&&rows.Count==0,"offline service + empty library");
            await Snap("Welcome");
            await Click("看看操作示例");Check(locked&&!dirty,"editable unsaved example");await Click("取消",right);
            Check(rows.Count==0,"cancel leaves no sample data");
            async Task<JsonObject> Seed(string text,string tag,bool confirm=false){
                var r=await svc.Call("memory.create",new{body=text,category=tag,subject="user:local",speaker="user:local",source="manual",sensitivity="normal",provenance=Origin("本人录入")});
                if(confirm)await svc.Call("memory.confirm",new{@ref=r.S("ref"),if_updated_at=r.S("updated_at")});return r;
            }
            await Seed("设计灵感\n界面设计更喜欢简洁、留白充足的风格，注重信息层级和可读性。","fact");
            await Seed("咖啡偏好\n我更喜欢中深烘焙的咖啡，偏好拿铁或澳白，少糖或不加糖。","preference",true);
            await Seed("周末出行计划\n本周末想去城市周边徒步，优先考虑交通方便、路线 3–5 公里的地方。","plan");
            var old=await Seed("我的写作偏好\n短句优先。","preference");
            await Reload(old.S("ref"));await Idle();
            const string example="我的写作偏好\n我喜欢先看到结论，再看简要说明和具体例子。写作时尽量用短句，避免堆砌专业术语。";
            await Click("编辑卡片",right);var editor=Elements<TextBox>(right).First(t=>t.AcceptsReturn);
            editor.Text=example;
            Check(!Elements<Button>(columns).Any(b=>AutomationProperties.GetName(b)=="检查更新"),"no update button in main window header");
            Check(Elements<Button>(columns).Where(b=>b.Tag is "min" or "max" or "close").All(b=>!b.Focusable),"caption buttons do not keep sticky focus ring");
            toast.Visibility=Visibility.Collapsed;
            await Snap("Editor");await Click("保存新版本",right);
            Check(Current?.N("version")==2&&Current.State()=="待确认","edit creates private v2");
            await Click("确认内容",right);await Click("确认内容",veil);
            Check(Current?.State()=="已确认","explicit confirmation");
            toast.Visibility=Visibility.Collapsed;await Snap("MemoryBridge-UI");
            await Click("历史版本",right);await Click("上一版",right);
            Check(Elements<TextBlock>(right).Any(t=>t.Text.Contains("短句优先")),"read v1");
            await Click("回到当前卡片",right);
            await Click("预览与复制",right);
            var copy=Elements<TextBox>(right).First(t=>t.AcceptsReturn);
            copy.Text="我喜欢先看结论，再看解释和例子。";
            await Snap("Copy");
            await Click("复制到剪贴板",right);
            Check(checkCopy.Contains("先看结论")&&Current.S("body").Replace("\r","")==example,"preview check + simulated clipboard + original unchanged");
            toast.Visibility=Visibility.Collapsed;
            await Click("待确认",tabs);Check(shown.Count==2,"pending filter");
            await Click("已确认",tabs);Check(shown.Count==2,"confirmed filter");
            await Click("全部",tabs);search.Text="咖啡";await Task.Delay(360);await Idle();
            Check(shown.Count==1&&Current?.Caption()=="咖啡偏好","search debounce");
            await Click("清空搜索",middle);await Task.Delay(340);await Idle();
            Check(shown.Count==4&&Current?.Caption()=="咖啡偏好","clear search retains selection");
            await Click("我的写作偏好",list);await Click("按更新时间",middle);await Click("按最早更新",veil);
            Check(shown[0].Caption()=="设计灵感","sort");
            Width=995;Height=622;await Snap("Narrow");Width=1260;Height=790;
            await Click("操作历史",side);await Snap("Log");
            await Click("工具与备份",side);await Snap("Tools");
            await Click("共享与授权",side);await Snap("Share");await Click("关于我",side);
            await OtherChecks();
            Log("DONE");exiting=true;Application.Current.Shutdown(0);
        }catch(Exception e){CheckFailure(e);}
    }
    async Task OtherChecks(){
        var tag="我的写作偏好";
        await Click(tag,list);await Click("预览与复制",right);await Click("去掉标题",right);
        var copy=Elements<TextBox>(right).First(t=>t.AcceptsReturn);
        Check(!copy.Text.Contains(tag)&&copy.Text.Contains("先看到结论"),"strip heading in preview");
        await Click("还原副本",right);Check(copy.Text.Contains(tag),"reset preview");
        await Click("取消",right);Check(!locked&&Current.S("body").Contains(tag),"cancel preview");
        await Click("新建卡片",side);
        Elements<TextBox>(right).First(t=>t.AcceptsReturn).Text="草稿内容";
        await Click("取消",right);await Click("取消",veil);
        Check(locked&&Elements<TextBox>(right).First(t=>t.AcceptsReturn).Text=="草稿内容","keep unsaved changes");
        await Click("取消",right);await Click("放弃改动",veil);Check(!locked&&rows.Count==4,"discard explicitly");
        await Click("新建卡片",side);
        await Click("计划",right);
        Elements<TextBox>(right).First(t=>t.AcceptsReturn).Text="假日读书\n把剩下的章节读完。";
        await Click("保存卡片",right);Check(Current?.TypeKey()=="plan"&&rows.Count==5&&Current.S("sharing_scope")=="private","create private plan");
        await Click("更多操作",right);await Click("移到已作废",veil);await Click("移到已作废",veil);
        Check(Current?.Retired()==true&&page=="已作废","move to void");
        await Click("恢复为待确认",right);await Click("恢复",veil);Check(Current?.State()=="待确认","restore as pending");
        await Click("更多操作",right);await Click("与另一张卡片对照",veil);
        await Click("周末出行计划",right);toast.Visibility=Visibility.Collapsed;
        await Click("标记冲突",right);Check(rows.Count(m=>m.Disputed())==2,"two entries disputed");
        await Click("有冲突",side);await Click("对照并处理",right);
        toast.Visibility=Visibility.Collapsed;await Snap("Compare");
        await Click("两张都保留",right);await Click("确认处理",veil);
        Check(!rows.Any(m=>m.Disputed())&&Current?.State()=="待确认","resolve both");
        await Click("关于我",side);await Click("假日读书",list);await Click("更多操作",right);
        await Click("彻底删除所有版本",veil);await Click("继续核对",veil);await Click("取消",veil);
        Check(rows.Count==5&&Current?.Caption()=="假日读书","cancel final purge");
        await Click("更多操作",right);await Click("彻底删除所有版本",veil);await Click("继续核对",veil);await Click("永久删除",veil);
        Check(rows.Count==4&&!rows.Any(m=>m.Caption()=="假日读书"),"confirmed purge removes test entry");
        await Click("收藏夹",side);await Click("收藏原文",middle);
        Elements<TextBox>(right).First(t=>t.AcceptsReturn).Text="这是一段虚构原文。第二句也是假资料。";
        await Click("选择谁说的",right);await Click("Gemini",veil);
        await Click("保存收藏",right);Check(Current?.Quote()==true&&Current.S("speaker")=="assistant:Gemini","capture with explicit speaker");
        await Click("编辑    Ctrl + E",right);Check(Elements<TextBox>(right).First(t=>t.AcceptsReturn).IsReadOnly,"quote read-only");
        await Click("选择来源",right);await Click("Gemini",veil);await Click("保存新版本",right);
        Check(Current?.N("version")==2&&Current.S("client")=="Gemini","correct provenance");
        await Click("摘取一句",right);await Click("摘取这句",right);
        Check(Current?.State()=="待确认"&&Current.S("subject")=="unknown"&&Current.S("body")=="这是一段虚构原文。","extract pending without inventing subject");
        await Click("收藏夹",side);await Click("摘取一句",right);await Click("摘取这句",right);
        Check(rows.Count==6,"deduplicate extracted sentence");
        await Click("收藏夹",side);await Click("更多操作",right);await Click("整理成独立卡片",veil);
        Elements<TextBox>(right).First(t=>t.AcceptsReturn).Text="这是重新整理过的句子。";
        await Click("保存卡片",right);Check(rows.Count==7&&Current.S("speaker")=="assistant:Gemini","derive and preserve provenance");
        await Click("关于我",side);await Click(tag,list);
        await Click("更多操作",right);await Click("允许授权共享",veil);await Click("允许共享",veil);
        Check(Current.S("sharing_scope")=="grantable","per-card sharing");
            // Simulate an older desktop looking at this folder's published files.
            var appRoot=Path.Combine(LocalProject,"MemoryBridge-"+DesktopVersion);
            var dataRoot=Path.Combine(LocalProject,"work");
            Directory.CreateDirectory(dataRoot);
            var manifest=Path.Combine(dataRoot,"MemoryBridge-release.json");
            var items=new JsonObject();
            foreach(var file in new[]{"记忆之桥.exe","记忆之桥.dll","记忆之桥.deps.json","记忆之桥.runtimeconfig.json",
                "runtime/MemoryBridge.Cabinet.exe","runtime/MemoryBridge.Cabinet.dll","sync/bridge.py","sync/deploy.py"}){
                var dest=Path.Combine(appRoot,file);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(Path.Combine(AppContext.BaseDirectory,file),dest);
                items[file]=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(dest)));
            }
            File.WriteAllText(manifest,new JsonObject{["version"]=DesktopVersion.ToString(),["files"]=items}.ToJsonString());
            var older=new Version(0,4,7);
            var newer=CheckRelease(older);
            Check(newer?.Version==DesktopVersion&&CheckRelease(DesktopVersion)==null,"verified newer desktop only, no downgrade");
            ConfirmSwitch(newer!);await Idle();await Click("取消",veil);
            Check(ready&&IsVisible&&!veil.IsVisible,"cancel desktop switch keeps existing window");
            File.AppendAllText(Path.Combine(appRoot,"sync","deploy.py"),"# changed");
            bool stopped=false;
            try{CheckRelease(older);}catch(InvalidDataException){stopped=true;}
            Check(stopped,"modified desktop build rejected before launch");
            // Use only the temporary engine fixture, never the installed hooks.
            bool OnUpdate(string text)=>Elements<TextBlock>(right).Any(x=>x.Text.Contains(text));
            string install=Path.Combine(testRoot,"test-install","tools");
            string enginePath=Path.Combine(install,"MB4","bridge.py");
            string rulesPath=Path.Combine(install,"MB4","rules.py");
            string backupPath=Path.Combine(install,"MemoryBridge-backup-043","bridge.py");
            string rulesBackupPath=Path.Combine(install,"MemoryBridge-backup-043","rules.py");
            await Click("设置",side);
            await Idle();
            Check(Elements<TextBlock>(right).Any(x=>x.Text.Contains("自动同步本机项目进度")),"settings shows auto sync section");
            for(int i=0;i<25&&!Elements<TextBlock>(right).Any(x=>x.Text.Contains("已接入智能体"));i++)await Task.Delay(100);
            Check(Elements<TextBlock>(right).Any(x=>x.Text.Contains("本地容量与用量"))&&Elements<TextBlock>(right).Any(x=>x.Text.Contains("已接入智能体")),"settings shows local usage quota card");
            await Click("English",right);
            Check(L.En&&Elements<Button>(side).Any(b=>AutomationProperties.GetName(b)=="Settings")&&Elements<Button>(side).Any(b=>AutomationProperties.GetName(b)=="New Card"),"switch UI language to English");
            await Click("简体中文",right);
            for(int i=0;i<25&&!Elements<TextBlock>(right).Any(x=>x.Text.Contains("已接入智能体"));i++)await Task.Delay(100);
            Check(!L.En&&Elements<Button>(side).Any(b=>AutomationProperties.GetName(b)=="设置")&&Elements<Button>(side).Any(b=>AutomationProperties.GetName(b)=="新建卡片"),"switch UI language back to Chinese");
            await Snap("Settings");
            toast.Visibility=Visibility.Collapsed;
            var sv=Elements<ScrollViewer>(right).FirstOrDefault();
            sv?.ScrollToEnd();
            await Idle();
            await Snap("SettingsUsage");
            await Click("检查更新",right);
            Check(OnUpdate("共享引擎可以更新")&&OnUpdate("0.4.3  →  0.5.20"),"settings detects an older engine");
            toast.Visibility=Visibility.Collapsed;await Snap("UpdateAvailable");
            await Click("备份并更新",right);
            Check(veil.IsVisible&&File.Exists(enginePath)&&!File.Exists(backupPath),"update confirmation has no writes");
            await Click("取消",veil);
            Check(!File.Exists(backupPath)&&File.ReadAllText(enginePath)=="# fixture 043","cancelling preserves original engine");
            await Click("备份并更新",right);await Click("确认更新",veil);
            Check(OnUpdate("共享引擎已更新")&&File.ReadAllText(backupPath)=="# fixture 043"&&File.ReadAllText(rulesBackupPath)=="# fixture rules 044","in-app upgrade creates exact backup");
            Check(File.ReadAllBytes(enginePath).SequenceEqual(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"sync","bridge.py")))&&File.ReadAllBytes(rulesPath).SequenceEqual(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"sync","rules.py"))),"in-app upgrade verifies installed bytes");
            await Click("重新检查",right);
            Check(OnUpdate("已是本机最新版本")&&!OnUpdate("备份并更新"),"current engine does not offer repeat install");
            await Snap("UpdateCurrent");
            Width=984;Height=605;await Idle();await Snap("UpdateCompact");
            Width=1260;Height=790;await Idle();
            File.WriteAllText(enginePath,"# unexpected");
            await Click("重新检查",right);
            Check(OnUpdate("停止更新")&&!OnUpdate("备份并更新")&&File.ReadAllText(enginePath)=="# unexpected","unknown component not overwritten");
            File.Copy(Path.Combine(AppContext.BaseDirectory,"sync","bridge.py"),enginePath,true);
            await Click("设置",side);await Click("检查更新",right);
            Check(OnUpdate("已是本机最新版本"),"settings update entry");
            await Click("工具与备份",side);
            Check(!Elements<Button>(right).Any(b=>AutomationProperties.GetName(b)=="检查更新"),"tools menu no longer duplicates update entry");
            await Click("关于我",side);
        await Click("共享与授权",side);
        await Click("添加智能体",right);
        await Click("Claude Code",right);
        var mcpConfig=System.Text.Json.Nodes.JsonNode.Parse(McpJson("claude"))!["mcpServers"]!["memorybridge"]!;
        Check(mcpConfig["command"]!.ToString()==FindPython()&&mcpConfig["args"]![6]!.ToString()=="claude","MCP configuration uses detected Python and agent");
        Check(HookCmd("claude").Contains("agent claude prompt")&&HookCmd("codex").Contains("codex UserPromptSubmit"),"agent command matches protocol");
        Check(FinishCmd("codex").EndsWith("codex Stop")&&FinishCmd("dsh").EndsWith("dsh answer")&&FinishCmd("claude").EndsWith("agent claude answer")&&FinishCmd("antigravity")=="","matching completion hooks only");
        await Click("保存智能体",right);
        Check(Elements<TextBlock>(right).Any(x=>x.Text=="Claude Code"),"add custom AI agent from preset");
        await Click("管理",right);
        var claudeCard=Elements<Button>(right).FirstOrDefault(b=>AutomationProperties.GetName(b)=="保存智能体");
        Check(claudeCard!=null,"open agent management form");
        await Click("取消",right);
        await Click("刷新",right);
        Check(Elements<TextBlock>(right).Any(x=>x.Text=="命中 1 条"),"show recalled row even when no new write");
        Check(Elements<TextBlock>(right).Any(x=>x.Text=="命中 0 条 · 已记下"),"show successful capture without recall");
        Check((await BridgeCall(new{op="status"})).Rows().Count==0,"shared store excludes cabinet");
        await Click("新增共享",right);
        Elements<TextBox>(right).First(t=>t.AcceptsReturn).Text="我决定星河试验台的配色用淡紫";
        OpenUpdates();await Idle();
        Check(mode=="编辑共享"&&Elements<TextBox>(right).Any(t=>t.AcceptsReturn&&t.Text.Contains("星河试验台")),"update guard preserves shared draft");
        toast.Visibility=Visibility.Collapsed;
        await Click("保存共享",right);
        Check((await BridgeCall(new{op="status"})).Rows().Count==1,"manual shared record");
        await Click("修改",right);
        Elements<TextBox>(right).First(t=>t.AcceptsReturn).Text="星河试验台配色改成浅蓝";
        OpenUpdates();await Idle();
        Check(mode=="编辑共享"&&Elements<TextBox>(right).Any(t=>t.AcceptsReturn&&t.Text.Contains("星河试验台")),"update guard preserves shared edit draft");
        toast.Visibility=Visibility.Collapsed;
        await Click("保存共享",right);
        Check((await BridgeCall(new{op="status"})).Rows().Single().S("body").EndsWith("浅蓝"),"shared edit");
        await Click("暂停共享",right);Check((await BridgeCall(new{op="status"})).Has("paused"),"pause capture and recall");
        await Click("恢复共享",right);Check(!(await BridgeCall(new{op="status"})).Has("paused"),"resume capture and recall");
        await BridgeCall(new{op="save_checkpoint",project="月光展板",done="已完成布局",remaining="待调色",next_step="调整主视觉配色",status="interrupted",reason="quota_exhausted"});
        await Click("刷新",right);
        Check(Elements<TextBlock>(right).Any(x=>x.Text.Contains("中途断点接力"))&&Elements<TextBlock>(right).Any(x=>x.Text.Contains("已中断·额度耗尽")),"sharing shows interrupted checkpoint card");
        await Click("标为已完成",right);
        Check((await BridgeCall(new{op="status"})).Rows("checkpoints").Count==0,"mark checkpoint done clears active checkpoint");
        await Click("忘记",right);await Click("确认忘记",veil);
        await Click("新增共享",right);
        Elements<TextBox>(right).First(t=>t.AcceptsReturn).Text="星河试验台配色改成浅蓝";
        await Click("保存共享",right);
        await Snap("Shared");
        await Click("忘记",right);await Click("确认忘记",veil);
        Check((await BridgeCall(new{op="status"})).Rows().Count==0,"shared forget");
        await Click("查看明细",right);
        Check(Elements<TextBlock>(right).Any(x=>x.Text.Contains("待补记示例句")),"decision log lists safe skipped item");
        Check(Elements<TextBlock>(right).Any(x=>x.Text.Contains("隐私或安全规则拦截")),"decision log shows blocked reason without raw text");
        await Click("未记入",right);
        await Click("补记",right);
        Check((await BridgeCall(new{op="status"})).Rows().Count==1,"promote skipped item to shared store");
        await Click("已记入",right);
        await Snap("Decisions");
        await Click("清空日志",right);await Click("清空",veil);
        Check((await BridgeCall(new{op="status"})).Rows("decisions").Count==0&&(await BridgeCall(new{op="status"})).Rows().Count==1,"clear decisions preserves notes");
        await Click("本机练习",right);
        var pick=Elements<CheckBox>(right).Single(box=>Elements<TextBlock>(box).Any(t=>t.Text==tag));pick.IsChecked=true;
        await Click("核对授权范围",right);await Click("保存授权",veil);Check(rows.Single(o=>o.Caption()==tag).Access().Contains("练习甲"),"save grant to A");
        async Task<bool> TestRead(){
            var query=Elements<TextBox>(right).First();query.Text="写作偏好";await Click("试查",right);
            return Elements<TextBlock>(right).Any(t=>t.Text=="可读片段");
        }
        Check(await TestRead(),"A sees confirmed permitted entry");
        await Click("练习乙",right);Check(!await TestRead(),"B has separate permissions");
        await Click("练习甲",right);await Click("撤销授权",right);await Click("撤销",veil);Check(!await TestRead(),"revoke stops A");
        await Click("工具与备份",side);await Click("备份与恢复",right);
        var pwd=Guid.NewGuid().ToString("N");foreach(var c in Elements<PasswordBox>(right))c.Password=pwd;
        await Click("创建加密备份",right);Check(Directory.GetFiles(Path.Combine(Service.DataPath,"backups"),"*.mbx").Length==1,"encrypted backup");
        Elements<PasswordBox>(right).First().Password=pwd;
        var check=Elements<Button>(right).Select(b=>AutomationProperties.GetName(b)).First(n=>n.StartsWith("核对  ·"));
        await Click(check,right);await Click("补回并重建索引",veil);Check(rows.Count==7,"restore skips existing entries");
        await Click("工具与备份",side);await Click("检查并重建索引",right);await Click("开始检查",veil);Check(rows.Count==7,"reindex");
        await Click("设置",side);await Click("快捷键与随身浮窗",right);await Click("打开随身浮窗",right);
        await Task.Delay(200);Check(quick?.IsVisible==true,"floating search window");
        var q=Elements<TextBox>(quick!).First();q.Text="咖啡";await Task.Delay(420);
        Check(Elements<Button>(quick!).Any(b=>AutomationProperties.GetName(b)=="咖啡偏好"),"floating search results");
        await Click("咖啡偏好",quick!);Check(locked&&Current?.Caption()=="咖啡偏好","open preview from floating window");
        await Click("取消",right);
        // One-time onboarding tour checks (never re-shown after skip/finish)
        Check(ShouldShowTour(),"tour eligible before first run");
        ShowTour();await Idle();
        Check(veil.IsVisible&&Elements<TextBlock>(veil).Any(t=>t.Text.Contains("欢迎来到记忆之桥")),"tour opens on step 1");
        await Snap("Tour");
        await Click("下一步",veil);
        Check(Elements<TextBlock>(veil).Any(t=>t.Text.Contains("右击卡片")),"tour advances to step 2");
        await Click("上一步",veil);
        Check(Elements<TextBlock>(veil).Any(t=>t.Text.Contains("欢迎来到记忆之桥")),"tour returns to step 1");
        await Click("跳过教程",veil);
        Check(!veil.IsVisible&&File.Exists(TourMarkerPath)&&!ShouldShowTour(),"tour skip persists done marker and suppresses future opens");
        // Quiet reference guide ("manual") checks
        await Click("使用指南",side);
        Check(Elements<TextBlock>(right).Any(t=>t.Text.Contains("哪些话会自动安静记入")),"guide shows auto-capture recipe");
        Check(Elements<TextBlock>(right).Any(t=>t.Text.Contains("添加与管理其他 AI 智能体"))&&Elements<TextBlock>(right).Any(t=>t.Text.Contains("简体中文 / English")),"guide documents custom agents and language switcher");
        await Snap("Guide");
        await Click("快捷键",right);
        Check(Elements<TextBlock>(right).Any(t=>t.Text.Contains("Ctrl + Shift + K"))&&!Elements<TextBlock>(right).Any(t=>t.Text.Contains("改口会自动覆盖旧值")),"guide category filter works");
        await Click("工具与备份",side);
        Check(!Elements<Button>(right).Any(b=>AutomationProperties.GetName(b)=="新手引导")&&Elements<Button>(right).Any(b=>AutomationProperties.GetName(b)=="使用指南"),"tools menu replaces tour replay with quiet guide");
        // Right-click card context menu checks
        await Click("关于我",side);
        var cardTarget=rows.First(r=>r.Caption()=="咖啡偏好");
        await ReadCard(cardTarget.S("ref"));
        CardMenu(cardTarget,new Point(320,260));
        await Idle();
        Check(veil.IsVisible&&Elements<Button>(veil).Any(b=>AutomationProperties.GetName(b)=="编辑卡片")&&Elements<Button>(veil).Any(b=>AutomationProperties.GetName(b)=="彻底删除所有版本"),"card right-click menu shows edit and delete actions");
        await Snap("ContextMenu");
        Dismiss();await Idle();
        svc.Dispose();await Reload();Check(rows.Count==7,"restart persistence");
    }
}
#endif
