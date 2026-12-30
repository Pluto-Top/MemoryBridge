using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using static MemoryBridge.Desktop.V;
using static MemoryBridge.Desktop.Fields;

namespace MemoryBridge.Desktop;
internal sealed partial class Desk
{
    static string McpJson(string id)
    {
        var script=Path.Combine(AppContext.BaseDirectory,"sync","mcp_server.py");
        var config=new { mcpServers=new { memorybridge=new {
            command=FindPython(),args=new[]{"-I","-B","-X","utf8",script,"--agent",id}
        }}};
        return JsonSerializer.Serialize(config,new JsonSerializerOptions{WriteIndented=true});
    }
    static string HookCmd(string id){
        string script=Path.Combine(AppContext.BaseDirectory,"sync","bridge.py");
        return id is "codex" or "antigravity" or "dsh"
            ?$"\"{FindPython()}\" -I -B -X utf8 \"{script}\" {id} {(id=="codex"?"UserPromptSubmit":id=="antigravity"?"PreInvocation":"prompt")}"
            :$"\"{FindPython()}\" -I -B -X utf8 \"{script}\" agent {id} prompt";
    }
    static string FinishCmd(string id){
        if(id=="antigravity")return "";
        string cmd=HookCmd(id);
        return id=="codex"?cmd[..^"UserPromptSubmit".Length]+"Stop":cmd[..^"prompt".Length]+"answer";
    }
    internal static string FindPython()
    {
        static bool Valid(string p)=>File.Exists(p)&&!p.Contains("WindowsApps",StringComparison.OrdinalIgnoreCase);
        var custom=Environment.GetEnvironmentVariable("MB_PYTHON");
        if(!string.IsNullOrWhiteSpace(custom)&&Valid(custom))return custom;
        var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var pf=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach(var ver in new[]{"Python313","Python312","Python311"}){
            var c1=Path.Combine(home,@"AppData\Local\Programs\Python",ver,"python.exe");
            if(Valid(c1))return c1;
            var c2=Path.Combine(pf,ver,"python.exe");
            if(Valid(c2))return c2;
        }
        var pathEnv=Environment.GetEnvironmentVariable("PATH")??"";
        foreach(var dir in pathEnv.Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries)){
            foreach(var exe in new[]{"python.exe","python3.exe"}){
                try{var cand=Path.Combine(dir.Trim(),exe);if(Valid(cand))return cand;}catch{}
            }
        }
        return "";
    }
    static async Task<JsonObject> BridgeCall(object request)
    {
        string py=FindPython();
        string script=Path.Combine(AppContext.BaseDirectory,"sync","bridge.py");
        if(py==""||!File.Exists(script))throw new UserNotice("找不到 Python 3.11+ 或共享组件，请检查安装与环境变量 MB_PYTHON。");
        var info=new ProcessStartInfo(py){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,CreateNoWindow=true,StandardInputEncoding=new UTF8Encoding(false)};
        foreach(string arg in new[]{"-I","-B","-X","utf8",script,"admin"}) info.ArgumentList.Add(arg);
        info.Environment.Remove("SR_CHECK_ID");
#if CHECK_UI
        if(testRoot!="")info.Environment["SR_CHECK_ID"]="a041ccdee4c2aaaa";
#endif
        using var proc=Process.Start(info)??throw new UserNotice("共享组件启动失败。");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var read=proc.StandardOutput.ReadToEndAsync(timeout.Token);
        try{
            await proc.StandardInput.WriteAsync(JsonSerializer.Serialize(request));
            proc.StandardInput.Close();
            await proc.WaitForExitAsync(timeout.Token);
            string response=await read;
            if(string.IsNullOrWhiteSpace(response))throw new UserNotice("共享组件没有响应，请检查安装目录。");
            var result=JsonNode.Parse(response) as JsonObject;
            if(result==null||result["error"]!=null||proc.ExitCode!=0)throw new UserNotice("未完成操作。请检查是否含有敏感内容，或刷新后重试。");
            return result;
        }catch(OperationCanceledException){
            if(!proc.HasExited)proc.Kill();
            throw new UserNotice("共享库响应超时，请刷新后检查。");
        }
    }
    static string WhenShared(JsonNode row,string key="time")=>
        DateTimeOffset.FromUnixTimeSeconds(row[key]!.GetValue<long>()).ToLocalTime().ToString("M/d HH:mm");
    static bool HasBridgeAdapters()
    {
#if CHECK_UI
        if(testRoot!="")return true;
#endif
        try{
            string target=Environment.GetEnvironmentVariable("MB_HOOK_TOOLS")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"MemoryBridge\Hooks");
            string src=Path.Combine(AppContext.BaseDirectory,"sync");
            bool Match(string from,string to){
                string file=Path.Combine(target,to);
                if(!File.Exists(file))return false;
                var a=File.ReadAllText(file,Encoding.UTF8).Replace("\r\n","\n");
                var b=File.ReadAllText(Path.Combine(src,from),Encoding.UTF8).Replace("\r\n","\n");
                return a==b;
            }
            return Match("entry_client.py","client_sync.py")&&Match("bridge.py",@"MB4\bridge.py")&&Match("rules.py",@"MB4\rules.py");
        }catch{return false;}
    }
    string sharedTab="notes",decisionFilter="all";
    async Task Shared(object? request=null,string? switchTab=null)
    {
        if(switchTab!=null)sharedTab=switchTab;
        JsonObject result;
        try{result=await BridgeCall(request??new{op="status"});}
        catch(UserNotice err) when(request==null){
            Pane("多智能体共享",Col(InfoBox(err.Message,"shield",true)),[Btn("本机练习",()=>Run(()=>Share()),"group","outline"),Btn("重试",()=>Run(()=>Shared()),"refresh","primary")],null,Return,"共享与授权");
            return;
        }
        bool installed=result.Has("installed"),active=installed&&HasBridgeAdapters(),paused=result.Has("paused");
        var notes=result.Rows();var health=result.Rows("health");
        var agents=result.Rows("agents");
        var checkpoints=result.Rows("checkpoints");
        var decisions=result.Rows("decisions");
        var summary=result["decision_summary"] as JsonObject;
        var lastMap=result["last_decisions"] as JsonObject;
        int sumSaved=(summary?.N("saved")??0)+(summary?.N("updated")??0),sumSkipped=summary?.N("skipped")??0;
        var title=paused?L.T("自动共享已暂停","Auto-sharing paused"):
            installed&&!active?L.T("旧版共享入口需核对","Check legacy adapters"):
            active?L.T("已接入  ·  自动共享开启","Connected · Auto-sharing on"):
            L.T("本机共享可用 · MCP 与 Hook","Local sharing ready · MCP and hooks");
        var p=Col(T(title,18,paused||installed&&!active?Amber:Mint,true),
            T(paused?L.T("恢复共享后，已启用的智能体才能继续自动读写。","Resume sharing to let enabled agents read and write."):
              installed&&!active?L.T("请到设置中核对旧版共享引擎。","Check the legacy engine in Settings."):
              L.T("先保存智能体，再把配置复制到对应客户端。下方显示最近一次本机读写情况。","Save an agent and configure the client. See recent local activity below."),14,Gray,false,true).Gap(0,6,0,14));
        static string PermLabel(JsonObject a){
            if(!a.Has("enabled"))return L.T("已停用","Off");
            bool r=a.Has("can_read"),w=a.Has("can_write");
            return (r,w) switch{(true,true)=>L.T("读写","R/W"),(true,false)=>L.T("只读","Read"),(false,true)=>L.T("只写","Write"),_=>L.T("仅登记","Idle")};
        }
        if(agents.Count>0){
            p.Put(T(L.T($"已配置智能体（{agents.Count(a=>a.Has("enabled"))}/{agents.Count} 已启用）",$"Configured Agents ({agents.Count(a=>a.Has("enabled"))}/{agents.Count} enabled)"),14,Ink,true).Gap(0,4,0,6));
            Border AgentCard(JsonObject a,string suffix=""){
                string id=a.S("id"),name=a.S("name"),key=id+suffix;
                bool on=a.Has("enabled"),builtin=a.Has("builtin");
                var h=health.Find(x=>x.S("host")==key);
                var last=lastMap?[key] as JsonObject;
                var top=new DockPanel();
                if(suffix=="")top.Docked(Chip(PermLabel(a),"",on?Soft:"#EEF0F6",on?Purple:Gray,true),Dock.Right);
                top.Put(T(name,14,on?Ink:Dim,true));
                var inner=Col(top,
                    T(h==null?L.T("暂无请求","No requests"):WhenShared(h),12,Gray).Gap(0,4),
                    T(h==null?"—":L.T($"命中 {h.N("hits")} 条"+(h.N("saved")!=0?" · 已记下":""),$"{h.N("hits")} hit(s)"+(h.N("saved")!=0?" · saved":"")),12,on?Purple:Dim));
                if(last!=null){
                    var d=last.S("decision");
                    var tip=d switch{"saved"=>L.T("最近：已自动记入","Last: saved"),"updated"=>L.T("最近：已覆盖旧值","Last: updated"),_=>L.T("最近：未记 · ","Last: skipped · ")+Short(last.S("reason"),10)};
                    inner.Put(T(tip,11.5,d is "saved" or "updated"?Mint:Dim).Gap(0,3));
                }
                if(suffix==""){
                    inner.Put(H(
                        Btn(on?L.T("停用","Disable"):L.T("启用","Enable"),()=>Run(()=>Shared(new{op="agent_toggle",id,field="enabled",value=!on})),"",on?"outline":"purple").Gap(0,0,6),
                        Btn(L.T("管理","Edit"),()=>EditAgent(a),"","muted")).Gap(0,6));
                }
                var box=Box(inner,V.Page,9,Line,9,9).Gap(0,0,6,8);
                if(suffix==""){
                    box.ToolTip=L.T("右击可编辑权限、复制接入命令或移除","Right-click to edit, copy hook command, or remove");
                    box.MouseRightButtonUp+=(_,e)=>{
                        e.Handled=true;
                        var opts=new List<Button>{
                            Choice(L.T("编辑名称与权限","Edit name & permissions"),()=>EditAgent(a),"edit"),
                            Choice(L.T("复制接入命令","Copy hook command"),()=>CopyPlain(HookCmd(id)),"copy"),
                            Choice(L.T("复制 MCP 配置","Copy MCP JSON"),()=>CopyPlain(McpJson(id)),"copy"),
                            Choice(on?L.T("停用此智能体","Disable agent"):L.T("启用此智能体","Enable agent"),()=>Run(()=>Shared(new{op="agent_toggle",id,field="enabled",value=!on})),on?"lock":"open")
                        };
                        if(!builtin)opts.Add(Choice(L.T("移除智能体","Remove agent"),()=>Ask(L.T($"移除「{name}」？",$"Remove '{name}'?"),L.T("仅从接入列表移除，不会删除历史共享记忆。","Removes from the agent list only; existing shared notes are preserved."),L.T("确认移除","Remove"),()=>Run(()=>Shared(new{op="agent_remove",id})),true),"void",true));
                        MenuAt(name,e.GetPosition(host),opts.ToArray());
                    };
                }
                return box;
            }
            for(int i=0;i<agents.Count;i+=3){
                var row=new System.Windows.Controls.Primitives.UniformGrid{Columns=3};
                for(int j=0;j<3;j++){
                    if(i+j<agents.Count)row.Children.Add(AgentCard(agents[i+j]));
                    else row.Children.Add(new Border());
                }
                p.Put(row);
            }
            if(health.Any(x=>x.S("host").EndsWith("/room"))||decisions.Any(d=>d.S("channel")=="/room")){
                p.Put(T(L.T("可选工位通道","Optional Room Channel"),14,Ink,true).Gap(0,4,0,6));
                var roomRow=new System.Windows.Controls.Primitives.UniformGrid{Columns=3};
                foreach(var a in agents.Where(x=>x.Has("builtin")).Take(3))
                    roomRow.Children.Add(AgentCard(a,"/room"));
                p.Put(roomRow);
            }
            p.Put(T(L.T("显示最近一次有效请求。命中表示已找到资料，模型是否采用要看它的回答。","Shows the latest valid request. A hit means relevant notes were passed to the client."),12,Gray,false,true).Gap(0,2,0,10));
        }
        if(checkpoints.Count>0){
            p.Put(T(L.T($"中途断点接力（{checkpoints.Count} 个未收尾）",$"Mid-Task Checkpoints ({checkpoints.Count} active)"),14,Ink,true).Gap(0,4,0,6));
            foreach(var cp in checkpoints){
                string proj=cp.S("project"),who=cp.S("who"),st=cp.S("status"),rsn=cp.S("reason_label");
                string badge=st=="interrupted"?(rsn!=""?$"已中断·{rsn}":"已中断"):st=="paused"?"已暂停":"进行中";
                string bg=st=="interrupted"?"#FFF3DD":st=="paused"?"#EEF0F6":Soft;
                string fg=st=="interrupted"?Amber:st=="paused"?Gray:Purple;
                var head=new DockPanel();
                head.Docked(T($"{who} · {WhenShared(cp,"updated_at")}",12,Gray).Gap(8),Dock.Right);
                head.Docked(Chip(badge,st=="interrupted"?"clock":"refresh",bg,fg,true).Gap(0,0,8),Dock.Left);
                head.Put(T(proj,14,Ink,true));
                var body=Col(head);
                if(cp.S("task")!="")body.Put(T(L.T("任务：","Task: ")+cp.S("task"),12.5,Gray,false,true).Gap(0,5));
                if(cp.S("done")!="")body.Put(T(L.T("已做到：","Done: ")+cp.S("done"),13,Ink,false,true).Gap(0,4));
                if(cp.S("remaining")!="")body.Put(T(L.T("还缺：","Remaining: ")+cp.S("remaining"),12.5,Amber,false,true).Gap(0,3));
                if(cp.S("unverified")!="")body.Put(T(L.T("未验证：","Unverified: ")+cp.S("unverified"),12.5,Amber,false,true).Gap(0,3));
                if(cp.S("next_step")!="")body.Put(T(L.T("下一步：","Next: ")+cp.S("next_step"),12.5,Purple,false,true).Gap(0,3));
                body.Put(H(
                    Btn(L.T("标为已完成","Mark Done"),()=>Run(async()=>{await Shared(new{op="finish_checkpoint",project=proj});Tell(L.T("已转为阶段进展并清除断点","Converted to progress record"));}),"check","purple").Gap(0,0,8),
                    Btn(L.T("清除断点","Dismiss"),()=>Ask(L.T($"清除「{proj}」的断点？",$"Dismiss checkpoint for '{proj}'?"),L.T("仅移除这条中途断点记录，不影响已保存的阶段进展或正式卡片。","Removes this checkpoint only; saved progress records remain intact."),L.T("清除","Dismiss"),()=>Run(()=>Shared(new{op="clear_checkpoint",project=proj})),true),"","danger")).Gap(0,8));
                p.Put(Box(body,White,10,st=="interrupted"?"#F2D5A7":Line,13,10).Gap(0,0,1,8));
            }
            p.Put(T(L.T("额度耗尽、报错或会话中断时会自动封存现场；也可通过 MCP 工具 memory_checkpoint 边做边存。","Automatically saved on quota exhaustion, errors, or task starts; also supports MCP memory_checkpoint."),12,Gray,false,true).Gap(0,0,0,10));
        }
        {
            var banner=new DockPanel();
            banner.Docked(Btn(sharedTab=="decisions"?L.T("看共享记录","Shared Notes"):L.T("查看明细","View Details"),()=>Run(()=>Shared(switchTab:sharedTab=="decisions"?"notes":"decisions")),"","purple"),Dock.Right);
            banner.Put(Col(T(L.T($"近 24 小时自动判断：已记 {sumSaved} 条 · 未记 {sumSkipped} 条",$"Last 24h auto-decisions: {sumSaved} saved · {sumSkipped} skipped"),13,Ink,true),
                T(L.T("在这里查详情。聊天里问「刚才记了什么」只显示本入口的次数和类别。","Details stay local. Chat receipt queries return counts and categories only."),11.5,Gray,false,true).Gap(0,2)));
            p.Put(Box(banner,Soft,10,Clear,12,8).Gap(0,0,0,12));
        }
        var tabsRow=H(
            Btn($"共享记录 ({notes.Count})",()=>Run(()=>Shared(switchTab:"notes")),"note",sharedTab=="notes"?"purple":"outline").Gap(0,0,8),
            Btn($"自动判断 ({decisions.Count})",()=>Run(()=>Shared(switchTab:"decisions")),"log",sharedTab=="decisions"?"purple":"outline"));
        p.Put(tabsRow.Gap(0,0,0,12));
        if(sharedTab=="notes"){
            var filter=TextField();var cards=Col();var count=T("",14,Gray);
            p.Put(Field("搜索共享记录",filter));p.Put(count.Gap(0,9,0,5));p.Put(cards);
            void RefreshList(){
                var term=filter.Text.Trim();cards.Children.Clear();
                var matching=notes.Where(n=>(n.S("who")+n.S("kind")+n.S("body")).Contains(term,StringComparison.OrdinalIgnoreCase)).ToList();
                count.Text=$"{matching.Count} 条记录  ·  心情保留一天，闲聊保留七天";
                foreach(var n in matching){
                    string who=n.S("who"),body=n.S("body"),kind=n.S("kind");
                    var label=n.S("slot").EndsWith("|阶段",StringComparison.Ordinal)?L.T("阶段进展，未核实","Progress · Unverified"):
                        kind is "成员" or "项目"?kind+"自述，未核实":kind;
                    var meta=who+"  ·  "+label+"  ·  "+WhenShared(n,"created");
                    if(n.S("expires")!="0")meta+="  ·  "+WhenShared(n,"expires")+" 到期";
                    var card=Col(T(meta,12,Purple,false,true),T(body,14,Ink,false,true).Gap(0,7,0,4));
                    card.Put(H(Btn("修改",()=>EditShared(n),"","purple"),Btn("忘记",()=>Ask("忘记这条共享记录？","从记忆之桥的共享库中删除。旧库、已发送的内容和原对话会保留。","确认忘记",()=>Run(()=>Shared(new{op="forget",id=n.N("id"),tag=n.S("tag")})),true),"","danger")));
                    var cardBox=Box(card,White,10,Line,13,9).Gap(0,0,1,8);
                    cardBox.ToolTip="右击可快捷修改、复制或忘记";
                    cardBox.MouseRightButtonUp+=(_,e)=>{
                        e.Handled=true;
                        MenuAt("共享记录",e.GetPosition(host),
                            Choice("修改",()=>EditShared(n),"edit"),
                            Choice("复制内容",()=>CopyPlain(body),"copy"),
                            Choice("忘记（删除）",()=>Ask("忘记这条共享记录？","从记忆之桥的共享库中删除。旧库、已发送的内容和原对话会保留。","确认忘记",()=>Run(()=>Shared(new{op="forget",id=n.N("id"),tag=n.S("tag")})),true),"void",true));
                    };
                    cards.Put(cardBox);
                }
            }
            filter.TextChanged+=(_,_)=>RefreshList();RefreshList();
        }else{
            var bar=new DockPanel();
            var clearBtn=Btn("清空日志",()=>Ask("清空自动判断日志？","仅清理这里的判断记录，不会删除已经保存的共享内容。","清空",()=>Run(()=>Shared(new{op="clear_decisions"},"decisions")),true),"void","muted");
            clearBtn.IsEnabled=decisions.Count>0;
            bar.Docked(clearBtn,Dock.Right);
            Button Pick(string key,string label)=>Btn(label,()=>{decisionFilter=key;Run(()=>Shared(switchTab:"decisions"));},"",decisionFilter==key?"purple":"outline").Gap(0,0,6);
            bar.Put(H(Pick("all","全部"),Pick("kept","已记入"),Pick("skipped","未记入")));
            p.Put(bar.Gap(0,0,0,10));
            var listCol=Col();
            var shownDecisions=decisions.Where(d=>decisionFilter switch{
                "kept"=>d.S("decision") is "saved" or "updated",
                "skipped"=>d.S("decision")=="skipped",
                _=>true}).ToList();
            if(shownDecisions.Count==0)listCol.Put(InfoBox("暂时没有符合条件的自动判断记录。","clock"));
            foreach(var d in shownDecisions){
                var status=d.S("decision");
                var preview=d.S("preview");
                var blocked=preview.StartsWith("（含");
                var chip=status switch{
                    "saved"=>Chip("已记","check","#E5F7EE",Mint,true),
                    "updated"=>Chip("已更新","refresh",Soft,Purple,true),
                    _=>blocked?Chip("已拦截","shield","#FFF3DD",Amber,true):Chip("未记","clock","#EEF0F6",Gray,true)};
                var channel=d.S("channel")=="/room"?"工位":"独立端";
                var cat=d.S("kind");
                var meta=d.S("who")+" · "+channel+(cat!=""?" · "+cat:"")+" · "+WhenShared(d,"created");
                if(d.N("score")>0)meta+=$" · 重要度 {d.N("score")}";
                var head=new DockPanel();head.Docked(chip.Gap(0,0,8),Dock.Left);head.Put(T(meta,12,Gray,false,true));
                var card=Col(head,
                    T(preview!=""?preview:"（未留存原文）",14,blocked?Dim:Ink,false,true).Gap(0,7,0,3),
                    T("原因："+d.S("reason"),12,Gray,false,true));
                var rowBtns=H();
                if(status is "saved" or "updated" && d.Has("note_alive") && d.S("note_tag")!=""){
                    rowBtns.Put(Btn("忘记",()=>Ask("忘记这条自动记入的内容？","删除记忆并清除关联的判断预览。原对话和已发送的内容仍会保留。","确认忘记",()=>Run(()=>Shared(new{op="forget",id=d.N("note_id"),tag=d.S("note_tag")},"decisions")),true),"","danger"));
                }else if(status=="skipped" && d.N("can_promote")!=0 && preview!="" && !blocked){
                    rowBtns.Put(Btn("补记",()=>Run(async()=>{await Shared(new{op="promote",id=d.N("id")},"decisions");Tell("已补记到共享库");}),"plus","purple"));
                }
                if(rowBtns.Children.Count>0)card.Put(rowBtns.Gap(0,6));
                var dBox=Box(card,White,10,Line,13,10).Gap(0,0,1,8);
                var menuOpts=new List<Button>();
                if(preview!=""&&!blocked)menuOpts.Add(Choice("复制内容",()=>CopyPlain(preview),"copy"));
                if(status is "saved" or "updated" && d.Has("note_alive") && d.S("note_tag")!="")
                    menuOpts.Add(Choice("忘记（删除）",()=>Ask("忘记这条自动记入的内容？","删除记忆并清除关联的判断预览。原对话和已发送的内容仍会保留。","确认忘记",()=>Run(()=>Shared(new{op="forget",id=d.N("note_id"),tag=d.S("note_tag")},"decisions")),true),"void",true));
                else if(status=="skipped" && d.N("can_promote")!=0 && preview!="" && !blocked)
                    menuOpts.Add(Choice("补记到共享库",()=>Run(async()=>{await Shared(new{op="promote",id=d.N("id")},"decisions");Tell("已补记到共享库");}),"plus"));
                if(menuOpts.Count>0){
                    dBox.ToolTip="右击可打开快捷菜单";
                    dBox.MouseRightButtonUp+=(_,e)=>{e.Handled=true;MenuAt("判断记录",e.GetPosition(host),menuOpts.ToArray());};
                }
                listCol.Put(dBox);
            }
            p.Put(listCol);
        }
        var actions=new List<Button>{Btn("本机练习",()=>Run(()=>Share()),"group","outline")};
        {
            actions.Add(Btn(paused?"恢复共享":"暂停共享",()=>Run(()=>Shared(new{op=paused?"resume":"pause"})),"","outline"));
            actions.Add(Btn("新增共享",()=>EditShared(null),"","primary"));
        }
        Pane(L.T("多智能体共享","Multi-Agent Sharing"),p,actions.ToArray(),[Btn(L.T("添加智能体","Add Agent"),()=>EditAgent(null),"plus","purple"),Btn(L.T("刷新","Refresh"),()=>Run(()=>Shared()),"refresh","muted")],Return,"共享与授权");
    }
    void EditAgent(JsonObject? existing)
    {
        bool isNew=existing==null;
        bool builtin=existing?.Has("builtin")??false;
        string proto=existing?.S("protocol")??"generic";
        var idBox=TextField(existing?.S("id")??"");idBox.MaxLength=24;idBox.IsReadOnly=!isNew;
        var nameBox=TextField(existing?.S("name")??"");nameBox.MaxLength=24;
        var enBox=new CheckBox{Content=T(L.T("启用此智能体（关闭后完全不读不写）","Enable this agent (no read/write when off)"),14,Ink,true),IsChecked=existing?.Has("enabled")??true};
        var readBox=new CheckBox{Content=T(L.T("允许读取共享记忆","Allow reading shared memory"),14,Ink),IsChecked=existing?.Has("can_read")??true};
        var writeBox=new CheckBox{Content=T(L.T("允许自动记入对话进展","Allow auto-capturing progress"),14,Ink),IsChecked=existing?.Has("can_write")??true};
        var cmdBox=TextField("",true);cmdBox.IsReadOnly=true;cmdBox.MaxHeight=72;
        var finishBox=TextField("",true);finishBox.IsReadOnly=true;finishBox.MaxHeight=72;
        var finishRow=new DockPanel();
        var finishHint=T("",12.5,Gray,false,true);
        finishRow.Docked(Btn(L.T("复制收尾命令","Copy finish hook"),()=>CopyPlain(finishBox.Text),"copy","purple").Gap(8),Dock.Right);
        finishRow.Put(finishBox);
        var mcpBox=TextField("",true);mcpBox.IsReadOnly=true;mcpBox.MaxHeight=130;
        void UpdateCmd(){
            var id=idBox.Text.Trim().ToLowerInvariant();
            if(id=="")id="my-agent";
            if(!System.Text.RegularExpressions.Regex.IsMatch(id,"^[a-z][a-z0-9_-]{1,23}$"))id="my-agent";
            cmdBox.Text=HookCmd(id);
            finishBox.Text=FinishCmd(id);
            finishRow.Visibility=finishBox.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
            finishHint.Text=id switch {
                "antigravity"=>L.T("PreInvocation 负责读取。此接口没有最终回复，可用本机项目简报同步进展。","PreInvocation has no final reply. Use a local project brief for progress."),
                "codex"=>L.T("将上方命令绑定到 UserPromptSubmit，下方绑定到 Stop，完成本轮后提取阶段进展。","Bind the first command to UserPromptSubmit and the second to Stop."),
                _=>L.T("完成后回传最终回复。提问和回复携带相同的 session_id 和 turn_id 即可配对。","Send the final reply with the same session_id and turn_id as the prompt.")
            };
            mcpBox.Text=McpJson(id);
        }
        idBox.TextChanged+=(_,_)=>UpdateCmd();
        UpdateCmd();
        var presets=new WrapPanel();
        if(isNew){
            foreach(var (label,pid,pname,pproto) in new[]{
                ("Claude Code","claude","Claude Code","claude-hook"),
                ("GitHub Copilot","copilot","GitHub Copilot","copilot-mcp"),
                ("Cursor","cursor","Cursor","cursor-hook"),
                ("Gemini CLI","gemini-cli","Gemini CLI","gemini-cli"),
                ("Cline","cline","Cline","cline")}){
                var b=Btn(label,()=>{idBox.Text=pid;nameBox.Text=pname;proto=pproto;UpdateCmd();},"","outline");
                b.Tag="pill";b.MinHeight=30;b.Padding=new Thickness(11,4,11,4);
                presets.Put(b.Gap(0,0,6));
            }
        }
        var p=Col(InfoBox(L.T("新增的智能体同样受本机零联网与隐私拦截规则保护。未启用或关闭写入权限时不会记入任何内容。","Added agents share the same local-only and privacy guardrails. Disabled or read-only agents never store data."),"shield"));
        if(isNew)p.Put(Field(L.T("快速选择常用模板","Presets"),presets).Gap(0,12));
        p.Put(Split(Field(L.T("唯一标识（小写字母/数字/-）","Agent ID (a-z, 0-9, -, _)"),idBox),Field(L.T("显示名称","Display Name"),nameBox)).Gap(0,12));
        p.Put(Col(enBox,readBox,writeBox).Gap(0,10,0,10));
        var copyRow=new DockPanel();
        copyRow.Docked(Btn(L.T("复制命令","Copy"),()=>CopyPlain(cmdBox.Text),"copy","purple").Gap(8),Dock.Right);
        copyRow.Put(cmdBox);
        p.Put(Field(L.T("通用 Hook 接入命令（stdin 传入 {\"text\":\"...\"}）","Generic Hook Command (JSON stdin {\"text\":\"...\"})"),copyRow).Gap(0,6));
        p.Put(finishHint.Gap(0,6));
        p.Put(finishRow.Gap(0,6));
        var mcpRow=new DockPanel();
        mcpRow.Docked(Btn(L.T("复制 JSON","Copy JSON"),()=>CopyPlain(mcpBox.Text),"copy","purple").Gap(8),Dock.Right);
        mcpRow.Put(mcpBox);
        p.Put(Field(L.T("MCP Server 配置（Claude Desktop / Cursor 等直接粘贴）","MCP Server Config (Claude Desktop / Cursor / Windsurf)"),mcpRow).Gap(0,10));
        p.Put(T(L.T("提供 memory_search / memory_save / memory_projects / memory_status 四个本地工具，详见 docs/MCP接入说明.md。","Exposes memory_search, memory_save, memory_projects, and memory_status. See docs/MCP接入说明.md."),12.5,Gray,false,true).Gap(0,4));
        void Back()=>Run(()=>Shared());
        var btns=new List<Button>{Btn(L.T("取消","Cancel"),Back,"","outline")};
        if(!isNew&&!builtin){
            var aid=existing!.S("id");var aname=existing.S("name");
            btns.Add(Btn(L.T("移除智能体","Remove"),()=>Ask(L.T($"移除「{aname}」？",$"Remove '{aname}'?"),L.T("仅从接入列表移除，不会删除历史共享记忆。","Removes from list only; existing notes stay intact."),L.T("确认移除","Remove"),()=>Run(()=>Shared(new{op="agent_remove",id=aid})),true),"void","danger"));
        }
        btns.Add(Btn(L.T("保存智能体","Save Agent"),()=>Run(async()=>{
            var id=idBox.Text.Trim().ToLowerInvariant();
            var name=nameBox.Text.Trim();
            if(!System.Text.RegularExpressions.Regex.IsMatch(id,@"^[a-z][a-z0-9_-]{1,23}$"))
                throw new UserNotice(L.T("标识需以小写字母开头，仅含小写字母、数字、- 或 _（2~24 位）。","ID must start with a lowercase letter and use only a-z, 0-9, -, or _ (2-24 chars)."));
            if(name=="")throw new UserNotice(L.T("请填写显示名称。","Display name is required."));
            await Shared(new{op="agent_save",id,name,protocol=proto,enabled=enBox.IsChecked==true,can_read=readBox.IsChecked==true,can_write=writeBox.IsChecked==true});
            Tell(isNew?L.T($"已添加智能体「{name}」",$"Added agent '{name}'"):L.T($"已更新「{name}」",$"Updated '{name}'"));
        }),"save","primary"));
        Pane(isNew?L.T("添加 AI 智能体","Add AI Agent"):L.T($"管理智能体 · {existing!.S("name")}",$"Manage Agent · {existing!.S("name")}"),p,btns.ToArray(),null,Back,"共享与授权");
        mode="编辑共享";
        if(isNew)idBox.Focus();else nameBox.Focus();
    }
    void EditShared(JsonObject? row)
    {
        var input=TextField(row?.S("body")??"",true);input.MaxLength=600;
        var p=Col(InfoBox("所有已接入的 AI 客户端均可按话题读取。请勿填写私人资料。超过 250 字的记录只供手动查找。"),
            Field("内容  ·  最多 600 字",input).Gap(0,15),T("保存后标为本人手动确认。修改短期记录会保留到期时间。",13,Gray,false,true).Gap(0,9));
        void Back()=>Run(()=>Shared());
        Pane(row==null?"新增共享":"修改共享",p,[Btn("取消",Back,"","outline"),
            Btn("保存共享",()=>Run(()=>Shared(new{op=row==null?"add":"edit",id=row?.N("id"),tag=row?.S("tag"),body=input.Text.Trim()})),"","primary")],null,Back,"共享与授权");
        mode="编辑共享";
        input.Focus();
    }
}
