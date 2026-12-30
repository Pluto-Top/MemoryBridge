using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Text.Json.Nodes;
using static MemoryBridge.Desktop.V;
using static MemoryBridge.Desktop.Fields;

namespace MemoryBridge.Desktop;
internal sealed partial class Desk
{
    async Task Share(string client="cli_localA",bool? categoryMode=null)
    {
        var status=await svc.Call("status.get",new{client_id=client});
        var grant=status["active_grant"] as JsonObject;var scope=grant?["scope"];
        bool groups=categoryMode??(scope.S("mode")=="categories");
        Button Selector(string id)=>Btn(Clients[id],()=>Run(()=>Share(id)),"memory",client==id?"purple":"outline").Gap(0,0,8);
        var stack=Col(InfoBox("仅供本机练习。试查只返回已确认、允许共享且符合授权条件的片段。不会连接外部 AI。"),
            H(Selector("cli_localA"),Selector("cli_localB")).Gap(0,17,0,8),
            T(grant==null?"当前没有有效授权":"有效至  "+DateText(grant.S("expires_at"),true),13,Gray));
        var q=TextField();q.MaxLength=512;
        var matches=Col();
        async Task Probe(){
            if(q.Text.Trim()=="")throw new UserNotice("请先输入要试查的关键词。");
            var data=await svc.Call("local.probe",new{client_id=client,query=q.Text.Trim()});
            var events=await svc.Call("history.list",new{client_id=client,limit=1});
            matches.Children.Clear();
            var reason=events.Rows("events").FirstOrDefault().S("result_code");
            matches.Put(T(data.Rows().Count==0?"没有返回正文  ·  "+Explain(reason):"可读片段",13,Purple,true,true));
            foreach(var row in data.Rows())matches.Put(T(row.S("snippet"),14,Ink,false,true).Gap(0,6));
        }
        var test=new DockPanel();
        test.Docked(Btn("试查",()=>Run(Probe),"find","purple").Gap(8),Dock.Right);test.Put(q);
        q.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter){Run(Probe);e.Handled=true;}};
        stack.Put(Field("用当前授权试查",test).Gap(0,18));stack.Put(matches.Gap(0,8));
        stack.Put(Rule().Gap(0,13,0,15));
        stack.Put(H(Btn("按卡片",()=>Run(()=>Share(client,false)),"note",!groups?"purple":"outline").Gap(0,0,7),
            Btn("按类别",()=>Run(()=>Share(client,true)),"versions",groups?"purple":"outline")).Gap(0,0,0,9));
        var selectedKeys=(scope?[groups?"categories":"entry_ids"] as JsonArray)?.Select(k=>k!.ToString()).ToHashSet()??[];
        List<(string key,CheckBox pick)> choices=[];
        void Add(string id,string name,string hint){
            var toggle=new CheckBox{Content=Col(T(name,14,Ink,true),T(hint,12,Gray,false,true)),IsChecked=selectedKeys.Contains(id)};
            choices.Add((id,toggle));stack.Put(toggle.Gap(1,3,0,5));stack.Put(Rule());
        }
        if(groups){
            foreach(var (key,tag) in Types.Where(o=>o.Key is not ("inference" or "collection")))
                Add(key,tag,"包括此类别中未来符合条件的卡片");
        }else foreach(var r in rows.Where(r=>!r.Quote()&&!r.Retired()))
            Add(r.S("id"),r.Caption(),r.State()+"  ·  "+r.Access());
        if(choices.Count==0)stack.Put(T("请先新建卡片，或切换到按类别授权。",14,Gray,false,true).Gap(0,12));
        async Task RefreshAccess(){await Reload();await Share(client,groups);}
        async Task Verify(){
            var keys=choices.Where(p=>p.pick.IsChecked==true).Select(p=>p.key).ToArray();
            if(keys.Length==0)throw new UserNotice("请先勾选卡片或类别。");
            var preview=await svc.Call("grant.preview",new{client_id=client,capability="memory.search",
                scope=new{mode=groups?"categories":"entries",categories=groups?keys:[],entry_ids=groups?Array.Empty<string>():keys}});
            int CountRows(string k)=>(preview[k] as JsonArray)?.Count??0;
            Ask("授权给"+Clients[client]+"？","选中 "+keys.Length+" 项，当前可读 "+CountRows("eligible_refs")+" 张。新增 "+CountRows("added_refs")+" 张，移出 "+CountRows("removed_refs")+" 张。\n保存会替换原授权。所选范围内未来符合条件的卡也会可读。","保存授权",
              ()=>Run(async()=>{await svc.Call("grant.save",new{preview_id=preview.S("preview_id")});await RefreshAccess();Tell("已更新本机练习授权");}));
        }
        var revoke=Btn("撤销授权",()=>Ask("撤销授权？","停止"+Clients[client]+"的后续读取。","撤销",()=>Run(async()=>{
            await svc.Call("grant.revoke",new{client_id=client,capability="memory.search",grant_id=grant.S("grant_id")});await RefreshAccess();Tell("授权已撤销");
        }),true),"lock","danger");revoke.IsEnabled=grant!=null;
        Pane("共享与授权",stack,[revoke,Btn("核对授权范围",()=>Run(Verify),"shield","primary")],null,Return,"共享与授权");
    }
    async Task History()
    {
        var data=await svc.Call("history.list",new{limit=100});
        var body=Col(T("最近 100 条本机记录",13,Gray).Gap(0,0,0,12));
        if(data.Rows("events").Count==0)body.Put(InfoBox("暂时没有操作记录。","clock"));
        foreach(var e in data.Rows("events")){
            var actor=e.S("actor");var person=Clients.GetValueOrDefault(actor.Replace("adapter:",""),actor=="desktop"?"本人":"本机服务");
            var verb=e.S("action") switch{
                "save"=>"保存","confirm"=>"确认内容","sharing"=>"共享范围","grant"=>"授权","revoke"=>"撤销授权",
                "return"=>"返回结果","search"=>"试查","deny"=>"拦截查询","purge"=>"删除","backup"=>"备份","restore"=>"恢复",
                "index"=>"重建索引","lifecycle"=>"更改状态","dispute"=>"处理冲突","preview" or "insert" or "copy"=>"预览与复制",_=>"卡片操作"};
            var line=new DockPanel();
            line.Docked(T(DateText(e.S("occurred_at")),13,Gray).Gap(14),Dock.Right);
            line.Docked(Box(V.Icon("log",18,Purple),Soft,9,Clear,9,9).Gap(0,0,12),Dock.Left);
            var code=e.S("result_code");
            line.Put(Col(T(verb+"  ·  "+person,15,Ink,true),T(Explain(code).Replace("操作未完成  ·  ","记录  ·  "),13,Gray,false,true).Gap(0,4)));
            body.Put(line.Gap(2,11,2,11));body.Put(Rule());
        }
        Pane("操作历史",body,null,[Btn("刷新",()=>Run(History),"refresh","muted")],Return,"操作历史");
    }
    void Tools()
    {
        var p=Col(T(L.T("数据管理","Data Management"),17,Ink,true).Gap(0,0,0,14),
            RowAction(L.T("多智能体共享","Multi-Agent Sharing"),L.T("查看最近命中、管理智能体、断点接力或暂停自动共享。","Inspect recent hits, agents, checkpoints, or pause auto-sharing."),"group",()=>Run(()=>Shared())),
            RowAction(L.T("备份与恢复","Backup & Restore"),L.T("设置口令加密备份，恢复前先核对文件。","Create password-encrypted backups and verify before restoring."),"db",Backup),
            RowAction(L.T("检查并重建索引","Verify & Rebuild Index"),L.T("重新检查卡片文件，更新搜索结果。","Rescan local cards and refresh search results."),"refresh",()=>Ask(L.T("重建本机索引？","Rebuild local index?"),L.T("重新扫描现有卡片和历史版本。","Rescan existing cards and version history."),L.T("开始检查","Start"),()=>Run(async()=>{
                var d=await svc.Call("index.rebuild");await Reload();Tools();Tell(L.T("重建 "+d.N("indexed")+" 张，校验 "+d.N("history_validated")+" 个旧版本，跳过 "+d.N("skipped")+" 项。",$"Indexed {d.N("indexed")}, validated {d.N("history_validated")} versions, skipped {d.N("skipped")}."));
            }))),
            RowAction(L.T("使用指南","Guide"),L.T("平时安静待着，想查操作、自动记入配方或快捷键时再翻。","Quiet handbook for shortcuts, privacy rules, and capture tips."),"book",()=>Guide()));
        if(info["pending"] is JsonArray pending&&pending.Count>0)
            p.Put(RowAction(L.T("重试清理","Retry Cleanup"),L.T("有 "+pending.Count+" 个删除任务未完成。",$"{pending.Count} purge task(s) pending."),"void",()=>Ask(L.T("重试未完成的删除？","Retry pending purges?"),L.T("将继续清理此前已确认删除的卡片。","Continue purging previously confirmed deletions."),L.T("重试","Retry"),()=>Run(async()=>{
                foreach(var id in pending)await svc.Call("purge.retry",new{operation_id=id!.ToString()});await Reload();Tools();Tell(L.T("已刷新清理状态","Cleanup status refreshed"));
            }),true)));
        if(info.N("unavailable")>0)p.Put(InfoBox(L.T("有 "+info.N("unavailable")+" 张卡片无法读取，请核对文件或从备份补回。",$"{info.N("unavailable")} card(s) could not be read. Check files or restore from backup."),"dispute",true));
        p.Put(Rule().Gap(0,12,0,15));
        p.Put(T(L.T("卡片正文保存在本机的普通文件里。只有单独创建的备份使用口令加密。","Cards are stored locally as plain files. Only manual backups use password encryption."),14,Gray,false,true));
        p.Put(T(L.T("需要检查更新或调整快捷键时，请打开左侧「设置」。","To check updates, switch language, or change shortcuts, open Settings."),13,Gray,false,true).Gap(0,7));
        Pane(L.T("工具与备份","Tools & Backup"),p,null,null,Return,"工具与备份");
    }
    void Settings()
    {
        var zhBtn=Btn("简体中文",()=>{if(L.En)ApplyLanguage("zh");},"",!L.En?"purple":"outline");
        var enBtn=Btn("English",()=>{if(!L.En)ApplyLanguage("en");},"",L.En?"purple":"outline");
        zhBtn.Tag="pill";enBtn.Tag="pill";
        var langCard=Box(Col(
            T(L.T("界面语言","Language"),15,Ink,true),
            T(L.T("切换后立即生效，并记住你的选择。","Changes take effect immediately and are saved locally."),13,Gray,false,true).Gap(0,6,0,10),
            H(zhBtn.Gap(0,0,8),enBtn)),White,11,Line,15,13).Gap(0,0,0,16);
        var syncStatus=T(L.T("正在读取自动同步状态…","Loading auto-sync status…"),13,Gray,false,true);
        var syncToggle=Btn(L.T("暂停自动同步","Disable Auto-Sync"),()=>{},"","outline");
        var syncNow=Btn(L.T("立即同步","Sync Now"),()=>{},"refresh","purple");
        syncToggle.IsEnabled=false;syncNow.IsEnabled=false;
        var usageBadgeText=T("—",12,Purple,true);
        var usageBadge=Box(usageBadgeText,Soft,11,Clear,9,3);
        usageBadge.VerticalAlignment=VerticalAlignment.Center;
        var usageBody=Col(T(L.T("正在读取本地容量与用量…","Loading local usage & quotas…"),13,Gray,false,true));
        var usageHead=new DockPanel();
        usageHead.Docked(usageBadge,Dock.Right);
        usageHead.Put(T(L.T("本地容量与用量","Local Usage & Quotas"),15,Ink,true));
        var usageCard=Box(Col(
            usageHead.Gap(0,0,0,12),
            usageBody,
            T(L.T("仅统计本机共享库容量与规则上限，不包含外部 AI 账号账单或 Token 余额。","Counts local store capacity and rule limits only — not external AI account billing or token balances."),12,Gray,false,true).Gap(0,11)),White,11,Line,15,13).Gap(0,0,0,16);
        static int UInt(JsonObject? o,string k,int fallback=0){
            if(o==null||!o.TryGetPropertyValue(k,out var n)||n==null)return fallback;
            try{return n.GetValue<int>();}catch{return int.TryParse(n.ToString(),out var v)?v:fallback;}
        }
        static long ULong(JsonObject? o,string k){
            if(o==null||!o.TryGetPropertyValue(k,out var n)||n==null)return 0;
            try{return n.GetValue<long>();}catch{return long.TryParse(n.ToString(),out var v)?v:0;}
        }
        static string FmtBytes(long bytes)=>bytes<1024?$"{bytes} B":bytes<1024*1024?$"{bytes/1024.0:0.#} KB":$"{bytes/(1024.0*1024.0):0.0#} MB";
        void RenderUsage(JsonObject? u){
            usageBody.Children.Clear();
            if(u==null){usageBadgeText.Text="—";usageBody.Put(T(L.T("暂无用量数据，请点击「立即同步」或稍后重试。","No usage data yet. Try syncing or refreshing."),13,Gray,false,true));return;}
            long dbBytes=ULong(u,"db_bytes");
            int notes=UInt(u,"notes_count");
            int agentsUsed=UInt(u,"agents_count"),agentsMax=Math.Max(1,UInt(u,"agents_max",24));
            int decUsed=UInt(u,"decisions_count"),decMax=Math.Max(1,UInt(u,"decisions_max",200));
            int dailyUsed=UInt(u,"daily_count"),dailyMax=Math.Max(1,UInt(u,"daily_max",48));
            int saved=UInt(u,"saved_24h"),updated=UInt(u,"updated_24h"),skipped=UInt(u,"skipped_24h");
            usageBadgeText.Text=L.T($"{notes} 条 · {FmtBytes(dbBytes)}",$"{notes} notes · {FmtBytes(dbBytes)}");
            void AddBar(string label,int used,int max){
                double ratio=Math.Clamp((double)used/max,0,1);
                int pct=(int)Math.Round(ratio*100);
                string fillHex=ratio>=0.9?Pink:ratio>=0.75?"#D4820E":Purple;
                var row=new DockPanel();
                var metric=H(
                    T(used.ToString(),12.5,ratio>=0.75?fillHex:Ink,true),
                    T($" / {max}  ·  {pct}%",12,Gray));
                row.Docked(metric,Dock.Right);
                row.Put(T(label,13,Ink));
                var trackGrid=new Grid{Height=8};
                if(used>0){
                    double visual=Math.Max(used,max*0.018);
                    trackGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Math.Min(visual,max),GridUnitType.Star)});
                    var fill=new Border{Background=B(fillHex),CornerRadius=new CornerRadius(4),Height=8};
                    Grid.SetColumn(fill,0);
                    trackGrid.Children.Add(fill);
                    if(visual<max){
                        trackGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Math.Max(0,max-visual),GridUnitType.Star)});
                    }
                }
                var track=new Border{Background=B("#EAE8F2"),CornerRadius=new CornerRadius(4),Height=8,Child=trackGrid};
                usageBody.Put(Col(row.Gap(0,0,0,5),track).Gap(0,0,0,10));
            }
            AddBar(L.T("已接入智能体","Connected agents"),agentsUsed,agentsMax);
            AddBar(L.T("自动判断日志","Auto-decision log"),decUsed,decMax);
            AddBar(L.T("短期闲聊与心情","Short-term mood & chat"),dailyUsed,dailyMax);
            usageBody.Put(Rule().Gap(0,2,0,11));
            int total=saved+updated+skipped;
            var dHead=new DockPanel();
            dHead.Docked(T(L.T($"共 {total} 次",$"{total} total"),12,Gray),Dock.Right);
            dHead.Put(T(L.T("近 24 小时自动判断分布","Last 24h auto-decisions"),13,Ink,true));
            usageBody.Put(dHead.Gap(0,0,0,7));
            if(total==0){
                usageBody.Put(new Border{Background=B("#EAE8F2"),CornerRadius=new CornerRadius(5),Height=10}.Gap(0,0,0,7));
                usageBody.Put(T(L.T("近 24 小时暂无自动判断记录。","No auto-decisions in the last 24h."),12,Gray));
            }else{
                var segs=new List<(int val,string color)>();
                if(saved>0)segs.Add((saved,"#17A46B"));
                if(updated>0)segs.Add((updated,Purple));
                if(skipped>0)segs.Add((skipped,"#C8C7D6"));
                var segGrid=new Grid{Height=10};
                for(int i=0;i<segs.Count;i++){
                    segGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(segs[i].val,GridUnitType.Star)});
                    var cr=segs.Count==1?new CornerRadius(5):i==0?new CornerRadius(5,0,0,5):i==segs.Count-1?new CornerRadius(0,5,5,0):new CornerRadius(0);
                    var seg=new Border{Background=B(segs[i].color),CornerRadius=cr,Height=10,Margin=new Thickness(i>0?1.5:0,0,0,0)};
                    Grid.SetColumn(seg,i);
                    segGrid.Children.Add(seg);
                }
                usageBody.Put(segGrid.Gap(0,0,0,8));
                UIElement Dot(string color,string text)=>H(
                    new Border{Width=8,Height=8,CornerRadius=new CornerRadius(4),Background=B(color),Margin=new Thickness(0,0,5,0),VerticalAlignment=VerticalAlignment.Center},
                    T(text,12,Gray)).Gap(0,0,14,2);
                var legend=new WrapPanel();
                legend.Children.Add(Dot("#17A46B",L.T($"已记入 {saved}",$"Saved {saved}")));
                legend.Children.Add(Dot(Purple,L.T($"已更新 {updated}",$"Updated {updated}")));
                legend.Children.Add(Dot("#C8C7D6",L.T($"未记入 {skipped}",$"Skipped {skipped}")));
                usageBody.Put(legend);
            }
        }
        async Task RefreshSync(object? req=null){
            try{
                var st=await BridgeCall(req??new{op="status"});
                bool on=st.Has("auto_sync");
                bool paused=st.Has("paused");
                var map=st["auto_sync_state"] as JsonObject;
                var names=map?.Select(kv=>{
                    var v=kv.Value?["version"]?.ToString();
                    return string.IsNullOrEmpty(v)?kv.Key:$"{kv.Key} {v}";
                }).ToList()??[];
                var stages=st["items"]?.AsArray().Count(x=>x?["slot"]?.ToString().EndsWith("|阶段",StringComparison.Ordinal)==true)??0;
                syncStatus.Text=paused?L.T("共享已暂停，暂不自动同步本机项目进度。","Sharing is paused; auto-sync is suspended."):
                    !on?L.T("已关闭自动同步。开启后会自动感应新版与交接单变更。","Auto-sync is off. Turn it on to detect new releases and status updates."):
                    names.Count>0?L.T("已开启 · 已同步 ","Enabled · Synced ")+string.Join("、",names):L.T("已开启 · 等待项目更新","Enabled · Waiting for project updates");
                if(on&&!paused&&stages>0)syncStatus.Text+=L.T($" · 已有 {stages} 个项目留有阶段记录",$" · {stages} projects with progress reports");
                syncToggle.Content=H(T(on?L.T("关闭自动同步","Turn Off"):L.T("开启自动同步","Turn On"),14,on?Gray:Purple,true));
                System.Windows.Automation.AutomationProperties.SetName(syncToggle,on?L.T("关闭自动同步","Turn Off"):L.T("开启自动同步","Turn On"));
                syncToggle.IsEnabled=true;syncNow.IsEnabled=!paused&&on;
                syncToggle.Tag=on?"1":"0";
                RenderUsage(st["usage"] as JsonObject);
            }catch(UserNotice e){syncStatus.Text=e.Message;RenderUsage(null);}
        }
        syncToggle.Click+=(_,_)=>{
            bool currentlyOn=(syncToggle.Tag as string)=="1";
            Run(async()=>{await RefreshSync(new{op="set_auto_sync",enabled=!currentlyOn});Tell(currentlyOn?L.T("已关闭自动同步","Auto-sync turned off"):L.T("已开启自动同步","Auto-sync turned on"));});
        };
        syncNow.Click+=(_,_)=>Run(async()=>{await RefreshSync(new{op="sync_now"});Tell(L.T("已完成本机项目进度同步","Local project progress synced"));});
        var syncCard=Box(Col(
            T(L.T("自动同步本机项目进度","Auto-Sync Local Project Progress"),15,Ink,true),
            syncStatus.Gap(0,6,0,10),
            T(L.T("支持回传回复的客户端可记录完成项、测试和下一步。其他客户端可从项目简报接手。详情见「共享与授权」。","Compatible clients save progress, tests and next steps. Other clients can use project briefs. See Sharing for details."),13,Gray,false,true).Gap(0,0,0,10),
            H(syncNow.Gap(0,0,8),syncToggle)),White,11,Line,15,13).Gap(0,0,0,16);
        var p=Col(
            T(L.T("外观与语言","Appearance & Language"),17,Ink,true).Gap(0,0,0,12),
            langCard,
            T(L.T("软件与更新","Software & Updates"),17,Ink,true).Gap(0,0,0,12),
            RowAction(L.T("检查更新","Check Updates"),L.T("查看本机新版桌面程序和共享引擎的更新。","Check local desktop releases and shared engine updates."),"refresh",OpenUpdates),
            T(L.T($"当前桌面版本：{DesktopVersion}   ·   配套共享引擎：{EngineVersion}",$"Desktop: {DesktopVersion}   ·   Shared Engine: {EngineVersion}"),13,Gray,false,true).Gap(2,4,0,14),
            syncCard,
            usageCard,
            Rule().Gap(0,2,0,18),
            T(L.T("快捷键与偏好","Shortcuts & Preferences"),17,Ink,true).Gap(0,0,0,12),
            RowAction(L.T("快捷键与随身浮窗","Shortcuts & Quick Window"),L.T("设置本次运行期间的全局快捷键。","Configure the global hotkey for this session."),"quick",Shortcuts),
            Rule().Gap(0,12,0,18),
            T(L.T("关于记忆之桥","About MemoryBridge"),17,Ink,true).Gap(0,0,0,10),
            T(L.T("记忆之桥","MemoryBridge")+"   ·   "+DesktopVersion,15,Ink,true),
            T(L.T("卡片正文保存在本机的普通文件里。只有单独创建的备份使用口令加密。","Cards are stored locally as plain files. Only manual backups use password encryption."),14,Gray,false,true).Gap(0,7),
            T(Service.DataPath,13,Gray,false,true).Gap(0,7));
        var path=Btn(L.T("打开数据文件夹","Open Data Folder"),()=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Service.DataPath){UseShellExecute=true}),"db","purple");
        path.HorizontalAlignment=HorizontalAlignment.Left;p.Put(path.Gap(0,14));
        Pane(L.T("设置","Settings"),p,null,null,Return,"设置");
        _=Dispatcher.InvokeAsync(()=>RefreshSync());
    }
    void Backup()
    {
        PasswordBox Secret()=>new(){FontSize=16,Padding=new Thickness(10,8,10,8),BorderBrush=B("#DCDCE9"),BorderThickness=new Thickness(1),MaxLength=256};
        var first=Secret();var repeat=Secret();
        var p=Col(InfoBox("仅备份私人卡片箱，不含多智能体共享记录。口令至少 10 个字符，请自行保管。文件存放在 backups 文件夹。","lock"),
            Split(Field("备份口令",first),Field("再次输入（新建时）",repeat)).Gap(0,21,0,16));
        var create=Btn("创建加密备份",()=>Run(async()=>{
            if(first.Password.Length<10)throw new UserNotice("口令至少 10 个字符。");
            if(repeat.Password!=first.Password)throw new UserNotice("两次输入的口令不一致。");
            var d=await svc.Call("local.backup",new{password=first.Password});first.Clear();repeat.Clear();Backup();Tell("已加密备份 "+d.N("versions")+" 个版本");
        }),"save","primary");create.HorizontalAlignment=HorizontalAlignment.Left;p.Put(create);
        p.Put(Rule().Gap(0,23,0,20));p.Put(T("从本机备份补回文件",17,Ink,true));
        p.Put(T("在上方输入备份口令，再选择一份备份核对内容。只补回同一资料库缺失的文件，跳过已删除或变化的记录。",14,Gray,false,true).Gap(0,9,0,13));
        var dir=Path.Combine(Service.DataPath,"backups");
        var files=Directory.Exists(dir)?Directory.GetFiles(dir,"*.mbx").OrderByDescending(File.GetLastWriteTime).ToArray():[];
        if(files.Length==0)p.Put(T("还没有本机备份",14,Gray));
        foreach(var filename in files){
            string file=Path.GetFileName(filename);
            p.Put(RowAction("核对  ·  "+File.GetLastWriteTime(filename).ToString("yyyy/M/d  HH:mm"),file,"db",()=>Run(async()=>{
                string password=first.Password;
                var r=await svc.Call("local.inspect",new{password,file});
                Ask("核对恢复范围","将补回 "+r.N("repair")+" 个文件，跳过已有 "+r.N("existing")+" 个、已删除 "+r.N("deleted")+" 个和版本不同 "+r.N("changed")+" 个。\n补回的当前卡片仅自己可见。","补回并重建索引",()=>Run(async()=>{
                    var d=await svc.Call("local.restore",new{password,file,digest=r.S("digest")});first.Clear();repeat.Clear();
                    await Reload();Backup();Tell("已补回 "+d.N("repair")+" 个文件");
                }));
            })));
        }
        Pane("备份与恢复",p,null,null,Tools,"工具与备份");
    }
}
