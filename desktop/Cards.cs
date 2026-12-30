using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static MemoryBridge.Desktop.V;
using static MemoryBridge.Desktop.Fields;
namespace MemoryBridge.Desktop;

internal sealed partial class Desk
{
    static Border InfoBox(string text,string symbol="shield",bool warning=false)
    {
        var panel=new DockPanel();panel.Docked(V.Icon(symbol,18,warning?Amber:Purple).Gap(0,0,9),Dock.Left);
        panel.Put(T(text,13,warning?"#88511B":"#584787",false,true));
        return Box(panel,warning?"#FFF5E6":"#F5F1FF",10,Clear,13,10);
    }
    static StackPanel Field(string name,FrameworkElement editor)
    {
        System.Windows.Automation.AutomationProperties.SetName(editor,name);
        return Col(T(name,13.5,Gray,true).Gap(0,0,0,6),editor);
    }
    static TextBox TextField(string text="",bool multi=false){
        var b=new TextBox{Text=text,MaxLength=multi?100000:128,AcceptsReturn=multi,TextWrapping=multi?TextWrapping.Wrap:TextWrapping.NoWrap,
            VerticalScrollBarVisibility=multi?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden,MinHeight=multi?162:39};
        if(multi){b.Height=182;b.FontSize=16;b.VerticalContentAlignment=VerticalAlignment.Top;TextBlock.SetLineHeight(b,26);}
        return b;
    }
    static UniformGrid Split(params FrameworkElement[] panels){
        var g=new UniformGrid{Columns=panels.Length};
        for(int i=0;i<panels.Length;i++)g.Put(panels[i].Gap(i==0?0:6,0,i==panels.Length-1?0:6));
        return g;
    }
    static (string heading,string text) ReadBody(JsonObject r)
    {
        var text=r.S("body").Trim();int n=text.IndexOf('\n');
        if(n>0&&n<=29&&!r.Quote())return (text[..n].Trim(),text[(n+1)..].TrimStart());
        return (r.Quote()?"收藏原文":r.TypeName()+"  ·  "+Party(r.S("subject")),text);
    }
    void Details(JsonObject r)
    {
        var can=!r.Retired()&&!r.Disputed();bool quote=r.Quote();
        List<Button> top=[Btn("历史版本",()=>Run(()=>Versions(r,r.N("version"))),"versions","muted","查看所有版本")];
        if(can)top.Add(Btn("",()=>Edit(r,quote),"edit","flat","编辑    Ctrl + E").Gap(3));
        Button? more=null;more=Btn("",()=>More(r,more),"more","flat","更多操作").Gap(3);top.Add(more);
        var (symbol,bg,fg)=Hue(r);
        var badges=new WrapPanel();
        badges.Put(Chip(r.TypeName(),symbol,bg,fg).Gap(0,0,11,4));badges.Put(Status(r).Gap(0,0,7,4));
        badges.Put(Chip(r.Access(),r.S("sharing_scope")=="grantable"?"open":"lock",Clear,Gray).Gap(0,0,0,4));
        if(r.S("sensitivity")=="sensitive")badges.Put(Chip("敏感","shield","#FFF1DB",Amber));
        var (heading,body)=ReadBody(r);
        var headingText=T(heading,29,Ink,true,true);headingText.LineHeight=42;
        var content=T(body,17.5,Ink,false,true);content.LineHeight=31;
        var s=Col(badges,headingText.Gap(0,16,0,11),content,Rule().Gap(0,29,0,26));
        DockPanel Pair(string label,string value){
            var p=new DockPanel();var caption=T(label,15,Gray);caption.Width=69;p.Docked(caption,Dock.Left);
            var x=T(value,15,Ink,false,true);x.ToolTip=value;p.Put(x);return p;
        }
        var a=Col(Pair("来源",r.S("client")),Pair("更新",DateText(r.S("updated_at"))).Gap(0,12));
        var b=Col(Pair("归属",Party(r.S("subject"))),Pair("版本","v"+r.N("version")).Gap(0,12));
        var border=Box(b,Clear,0);border.BorderThickness=new Thickness(1,0,0,0);border.BorderBrush=B(Line);border.Padding=new Thickness(23,0,0,0);
        s.Put(Split(a,border));
        if(r.S("speaker")!=r.S("subject")||quote)s.Put(Pair("讲述者",Party(r.S("speaker"))).Gap(0,12));
        if(r.S("subject")=="unknown"&&!quote)s.Put(InfoBox("先在编辑里补上「说的是谁」，再确认内容。","edit",true).Gap(0,22));
        if(r.Has("is_expired"))s.Put(InfoBox("这张卡片已经过期，暂停提供给练习对象。","clock",true).Gap(0,18));
        if(r.Disputed())s.Put(InfoBox("有另一张卡片与它冲突。两张卡都已暂停共享。","dispute",true).Gap(0,22));
        if(quote)s.Put(InfoBox("收藏保留原文。可以从中摘一句，或整理成一张独立的待确认卡片。","collection").Gap(0,24));
        List<Button> bottom=[];
        if(can){
            if(quote)bottom.Add(Btn("摘取一句",()=>Extract(r),"note","outline"));
            else bottom.Add(Btn("编辑卡片",()=>Edit(r,false),"edit","outline"));
            if(r.State()=="待确认"){
                var c=Btn("确认内容",()=>Confirm(r),"check","purple");c.IsEnabled=r.S("subject")!="unknown";bottom.Add(c);
            }
            bottom.Add(Btn("预览与复制",()=>Run(()=>Preview(r)),"copy","primary","预览副本    Ctrl + Enter"));
        }
        else if(r.Disputed())bottom.Add(Btn("对照并处理",()=>Run(()=>Compare(r)),"dispute","primary"));
        else bottom.Add(Btn("恢复为待确认",()=>Lifecycle(r),"refresh","primary"));
        Pane("卡片详情",s,bottom.ToArray(),top.ToArray());
    }
    static Button RowAction(string name,string hint,string icon,Action action)
    {
        var b=Btn(name,action,"","outline");b.Padding=new Thickness(15,14,15,14);b.Tag="card";
        var line=new DockPanel();
        line.Docked(Box(V.Icon(icon,21,Purple),Soft,10,Clear,10,10).Gap(0,0,13),Dock.Left);
        line.Docked(T("›",23,Gray).Gap(8),Dock.Right);
        line.Put(Col(T(name,15,Ink,true),T(hint,13,Gray,false,true).Gap(0,3)));
        b.Content=line;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        return b.Gap(0,0,0,12);
    }
    void Welcome(){
        bool start=rows.Count==0 && info.N("unavailable")==0;
        if(!start) {
            var h=page switch{"待确认"=>"这里的卡片都核对过了","有冲突"=>"没有需要处理的冲突","已作废"=>"还没有作废的卡片","收藏夹"=>"把原话单独留好",_=>"从这里开始记录"};
            if(query!=""||filter!="全部")h="换一个关键词试试";
            var p=Col(T(h,25,Ink,true).Gap(0,17,0,18));
            if(query!=""||filter!="全部")p.Put(RowAction("清除搜索与筛选","重新查看这个分类中的全部卡片。","refresh",()=>Run(()=>Navigate(page))));
            if(page=="收藏夹")p.Put(RowAction("收藏原文","粘贴想保留的内容，标明说话人和出处。","collection",()=>Edit(null,true)));
            else p.Put(RowAction("新建卡片","把一件值得记住的事存到本机。","plus",()=>Edit(null,false)));
            if(info.N("unavailable")>0)p.Put(RowAction("检查卡片文件","有文件暂时无法读取，查看工具与备份。","dispute",Tools));
            Pane("卡片详情",p);return;
        }
        var content=Col(Chip("本地卡片箱","lock",Soft,Purple),T("写下第一张卡片",28,Ink,true).Gap(0,20,0,10),
            T("可以从一句偏好开始。下次聊天时，找到它、改好副本，再复制到想用的地方。",15,Gray,false,true).Gap(0,0,0,25),
            RowAction("新建卡片","记录你的偏好、计划和经历。","plus",()=>Edit(null,false)),
            RowAction("收藏一段原文","保留出处，之后再慢慢整理。","collection",()=>Edit(null,true)),
            RowAction("看看操作示例","用一个写作偏好的例子试试编辑，不会自动保存。","edit",()=>Edit(null,false,null,"我的写作偏好\n我喜欢先看到结论，再看简要说明和具体例子。")));
        Pane("开始使用",content);
    }
    static string Person(string value,bool speaker){
        var v=value.Trim();
        if(v is "我" or "我本人" or "本人")return "user:local";
        if(v is "" or "未注明")return "unknown";
        if(!speaker && v.StartsWith("项目·"))v="project:"+v[3..].Trim();
        else if(speaker&&v is "ChatGPT" or "DeepSeek" or "Gemini" or "Claude")v="assistant:"+v;
        else v="other:"+v;
        if(v.Any(char.IsWhiteSpace)||v.EndsWith(':'))throw new UserNotice("人名或项目名里请不要留空格。");
        return v;
    }
    static object Origin(string client)=>new{client,session_ref="unavailable",message_ref="unavailable",captured_at=DateTimeOffset.Now.ToString("o")};
    void Edit(JsonObject? old,bool quote,JsonObject? parent=null,string preset="")
    {
        if(!ready||working||locked)return;
        var initial=old??parent;bool fresh=old==null;
        var text=TextField(initial.S("body",preset),true);text.IsReadOnly=quote&&!fresh;
        var client=TextField(initial.S("client",quote?"未注明":"本人录入"));
        var speaker=initial.S("speaker",quote?"unknown":"user:local");var subject=initial.S("subject",quote?"unknown":"user:local");
        var who=TextField(Party(speaker));var whom=TextField(Party(subject).Replace("项目 · ","项目·"));
        string from=who.Text,about=whom.Text;
        if(parent!=null)client.IsReadOnly=who.IsReadOnly=true;
        var type=quote?"collection":old.S("category",preset!=""?"preference":"fact");
        var sensitive=new CheckBox{Content="标为敏感，不提供给练习对象",IsChecked=initial.S("sensitivity")=="sensitive"};
        var body=Col();
        if(!quote){
            var categoryBar=new WrapPanel();
            void Paint(){
                categoryBar.Children.Clear();
                foreach(var (key,label) in Types.Where(k=>k.Key is not ("inference" or "collection"))){
                    var c=Btn(label,()=>{type=key;dirty=true;Paint();},"",type==key?"purple":"outline");c.Tag="pill";
                    categoryBar.Put(c.Gap(0,0,7,6));
                }
            }
            Paint();body.Put(categoryBar.Gap(0,0,0,9));
        }
        var count=T("",12,Gray);var header=new DockPanel();
        header.Docked(count,Dock.Right);header.Put(T(quote?"原文":"正文",14,Ink,true));
        void Count()=>count.Text=text.Text.Length.ToString("N0")+" 字符";
        Count();text.TextChanged+=(_,_)=>Count();
        System.Windows.Automation.AutomationProperties.SetName(text,quote?"原文":"卡片正文");
        body.Put(header.Gap(0,0,0,7));body.Put(text);
        body.Put(T(quote?(fresh?"粘贴要收藏的内容，保存后原文不可改。":"可以更正出处和归属，保留原文。"):
            "首行可作标题，换行写正文。预览时可以删掉标题。",13,Gray,false,true).Gap(0,6,0,15));
        FrameworkElement WithChoices(string label,TextBox field,params string[] values){
            var group=new Grid();group.Put(field);
            System.Windows.Automation.AutomationProperties.SetName(field,label);
            if(!field.IsReadOnly){
                field.Padding=new Thickness(10,9,32,9);
                var arrow=Btn("",()=>Menu(label,group,values.Select(s=>Choice(s,()=>{field.Text=s;field.Focus();field.CaretIndex=field.Text.Length;},field.Text==s?"check":"note")).ToArray()),"caret","muted","选择"+label);
                arrow.HorizontalAlignment=HorizontalAlignment.Right;arrow.Padding=new Thickness(6,4,6,4);
                group.Put(arrow.Gap(0,0,2));
            }
            return Field(label,group);
        }
        body.Put(Split(WithChoices("来源",client,"本人录入","ChatGPT","Gemini","Claude","DeepSeek","未注明"),
            WithChoices("谁说的",who,"我本人","ChatGPT","Gemini","Claude","DeepSeek","未注明"),
            WithChoices("说的是谁",whom,"我本人","项目·","未注明")));
        body.Put(T("可填「我本人」、姓名或「未注明」。项目用「项目·名称」。",13,Gray,false,true).Gap(0,7,0,13));
        if(!quote)body.Put(sensitive.Gap(0,0,0,10));
        body.Put(InfoBox(quote?"收藏只在本机保存，不会自动转为个人事实。":fresh?
            "保存后仅自己可见，内容待你确认。":"保存将新增版本，重置为私有、待确认。旧版本仍可查看。"));
        foreach(var x in new[]{text,client,who,whom})x.TextChanged+=(_,_)=>dirty=true;
        sensitive.Click+=(_,_)=>dirty=true;
        async Task Save(){
            string value=text.IsReadOnly?old.S("body"):text.Text.Replace("\r\n","\n");
            if(string.IsNullOrWhiteSpace(value)){text.Focus();throw new UserNotice("请先写点内容。");}
            var sp=who.Text==from?speaker:Person(who.Text,true);var sub=whom.Text==about?subject:Person(whom.Text,false);
            string src=client.Text.Trim()==""?"未注明":client.Text.Trim(),level=sensitive.IsChecked==true?"sensitive":"normal";
            JsonObject response;
            if(old!=null){
                var args=new Dictionary<string,object>{{"ref",old.S("ref")},{"if_updated_at",old.S("updated_at")},{"body",value},{"client",src},{"subject",sub},{"speaker",sp}};
                if(!quote){args["category"]=type;args["sensitivity"]=level;}
                response=await svc.Call("local.revise",args);
            }else if(quote)response=await svc.Call("collection.create",new{body=value,speaker=sp,subject=sub,source="chat_capture",provenance=Origin(src)});
            else if(parent!=null)response=await svc.Call("memory.create",new{body=value,category=type,subject=sub,sensitivity=level,derived_from=new[]{parent.S("ref")}});
            else response=await svc.Call("memory.create",new{body=value,category=type,subject=sub,speaker=sp,source="manual",sensitivity=level,provenance=Origin(src)});
            dirty=false;await Reload(response.S("ref"));Tell(!fresh?"新版本已保存":quote?"原文已收藏":"已存为待确认卡片");
        }
        var name=fresh?(quote?"收藏原文":parent!=null?"整理成卡片":"新建卡片"):(quote?"编辑出处与归属":"编辑卡片");
        var save=Btn(fresh?(quote?"保存收藏":"保存卡片"):"保存新版本",()=>Run(Save),"save","primary","保存    Ctrl + Enter");
        Pin();Pane(name,body,[Btn("取消",Leave,"","outline"),save],null,Leave);submit=()=>Run(Save);
        Dispatcher.InvokeAsync(()=>{if(text.IsReadOnly)client.Focus();else{text.Focus();text.CaretIndex=0;}});
    }
    void More(JsonObject r,Button? trigger)
    {
        var options=new List<Button>();
        if(r.Quote()){
            options.Add(Choice("整理成独立卡片",()=>Edit(null,false,r),"note"));
            options.Add(Choice("更正来源与归属",()=>Edit(r,true),"edit"));
        }else if(!r.Disputed()){
            if(!r.Retired()){
                bool grant=r.S("sharing_scope")=="private";
                options.Add(Choice(grant?"允许授权共享":"改为仅自己可见",()=>Scope(r,grant),grant?"open":"lock"));
                options.Add(Choice("与另一张卡片对照",()=>Run(()=>Compare(r)),"dispute"));
            }
            options.Add(Choice(r.Retired()?"恢复为待确认":"移到已作废",()=>Lifecycle(r),r.Retired()?"refresh":"void"));
        }
        options.Add(Choice("查看来源与时间",()=>Attribution(r),"note"));
        if(!r.Disputed())options.Add(Choice("彻底删除所有版本",()=>Run(()=>Purge(r)),"void",true));
        Menu("更多操作",trigger,options.ToArray());
    }
    void Attribution(JsonObject r){
        var s=Col(T(r.Caption(),23,Ink,true,true),Rule().Gap(0,22,0,14));
        foreach(var (name,value) in new[]{("来源",r.S("client")),("谁说的",Party(r.S("speaker"))),("说的是谁",Party(r.S("subject"))),
          ("采集时间",DateText(r.S("captured_at"),true)),("更新时间",DateText(r.S("updated_at"),true)),("可见范围",r.Access())})
            s.Put(Col(T(name,13,Gray),T(value,15,Ink,false,true)).Gap(0,9));
        Pane("来源与时间",s,null,null,Return);
    }
    async Task Change(JsonObject r,string method,object args,string msg){
        await svc.Call(method,args);await Reload(r.S("ref"));Tell(msg);
    }
    void Confirm(JsonObject r)=>Ask("确认这张卡片的内容？","归属为「"+Party(r.S("subject"))+"」。确认后沿用原有共享范围，已获授权的练习对象可能读到它。","确认内容",
        ()=>Run(()=>Change(r,"memory.confirm",new{@ref=r.S("ref"),if_updated_at=r.S("updated_at")},"已确认内容")));
    void Scope(JsonObject r,bool grant){
        if(grant && r.S("sensitivity")=="sensitive"){Tell("敏感卡片不能共享。",true);return;}
        void Update()=>Run(()=>Change(r,"memory.set_sharing",new{@ref=r.S("ref"),if_updated_at=r.S("updated_at"),sharing_scope=grant?"grantable":"private"},
            grant?"已允许授权共享":"已改为仅自己可见"));
        if(grant)Ask("允许授权共享？","如果本机练习对象的授权范围覆盖这张卡，它将在确认后可被试查。","允许共享",Update);else Update();
    }
    void Lifecycle(JsonObject r){
        var restore=r.Retired();
        Ask(restore?"恢复这张卡片？":"移到已作废？",restore?"恢复为仅自己可见的待确认卡片。":"原文和历史版本都会保留。卡片将停止共享，可以从「已作废」找回。",restore?"恢复":"移到已作废",
          ()=>Run(()=>Change(r,"memory.set_lifecycle",new{@ref=r.S("ref"),if_updated_at=r.S("updated_at"),lifecycle=restore?"active":"voided"},restore?"已恢复为待确认":"已移到已作废")));
    }
    async Task Purge(JsonObject r){
        var meta=await svc.Call("purge.prepare",new{@ref=r.S("ref"),if_updated_at=r.S("updated_at")});
        Ask("彻底删除「"+Short(r.Caption(),13)+"」？","这会删除本机卡片及全部 "+meta.N("version_count")+" 个版本。已导出的备份和外部副本不会自动删除。","继续核对",
           ()=>Ask("删除后无法撤销","该卡不能通过这里的恢复功能找回。","永久删除",()=>Run(async()=>{
               var op=await svc.Call("purge.commit",new{@ref=r.S("ref"),confirmation_id=meta.S("confirmation_id")});
               var code=op.S("_result");if(code!="PURGED")code=(await svc.Call("status.get",new{operation_id=op.S("operation_id")}))["operation"].S("state");
               if(code=="PURGED")ClearOwnCopy(r.S("id"));
               await Reload();Tell(code=="PURGED"?"已删除卡片和所有版本":"清理尚未完成，可在工具中重试。",code!="PURGED");
           }),true),true);
    }
    async Task Versions(JsonObject r,int n){
        var v=await svc.Call("local.version",new{@ref=r.S("id")+"@v"+n});
        var prev=Btn("上一版",()=>Run(()=>Versions(r,n-1)),"left","outline");prev.IsEnabled=n>1;
        var next=Btn("下一版",()=>Run(()=>Versions(r,n+1)),"","outline");next.IsEnabled=n<r.N("version");
        var stack=Col(H(Chip("v"+n+(v.Has("current")?"  ·  当前版本":""),"versions",Soft,Purple),T(DateText(v.S("updated_at"),true),14,Gray).Gap(14)),
            T(v.S("body"),17,Ink,false,true).Gap(0,20,0,25),Rule(),T(v.S("client")+"   ·   "+Party(v.S("speaker"))+"  提供",14,Gray,false,true).Gap(0,20),
            T("归属   "+Party(v.S("subject")),14,Gray,false,true).Gap(0,8));
        Pane("历史版本",stack,[prev,next,Btn("回到当前卡片",Return,"","primary")],null,Return);
    }
    async Task Preview(JsonObject r){
        var snapshot=await svc.Call("library.preview",new{@ref=r.S("ref")});var token=snapshot.S("preview_id");
        var text=TextField(snapshot.S("body"),true);text.Height=Math.Clamp(ActualHeight-429,170,367);
        var counter=T("",13,Gray);
        void Count()=>counter.Text=text.Text.Length+" 字符";
        Count();text.TextChanged+=(_,_)=>Count();
        var reset=Btn("还原副本",()=>text.Text=snapshot.S("body"),"refresh","muted");
        var line=new DockPanel();line.Docked(reset,Dock.Right);
        int firstBreak=text.Text.IndexOf('\n');
        if(!r.Quote() && firstBreak>0 && firstBreak<=29){
            string heading=text.Text[..firstBreak].Trim();
            var strip=Btn("去掉标题",()=>{
                int i=text.Text.IndexOf('\n');
                if(i>0&&text.Text[..i].Trim()==heading)text.Text=text.Text[(i+1)..].TrimStart();
                else Tell("副本中已没有原来的标题");
            },"note","purple");
            line.Docked(strip.Gap(4,0,4),Dock.Right);
        }
        line.Put(counter);
        var content=Col(InfoBox("只修改这次复制的内容。原卡和历史版本保持不变。","copy"),
            Field("要复制的内容",text).Gap(0,20),line.Gap(0,6),T("复制后由你粘贴。系统剪贴板可能保留记录。",13,Gray,false,true).Gap(0,6));
        void Cancel()=>Run(async()=>{
            try{await svc.Call("preview.cancel",new{preview_id=token});}finally{Return();}
        });
        async Task Copy(){
            if(string.IsNullOrWhiteSpace(text.Text))throw new UserNotice("副本还是空的。");
            bool copied=false;
            try{
                await svc.Call("preview.check",new{preview_id=token,action="copy_to_clipboard"});
                try{WriteCopy(r.S("id"),text.Text);copied=true;}
                catch{await svc.Call("preview.finish",new{preview_id=token,result_code="COPY_FAILED"});throw new UserNotice("剪贴板正忙，请重新预览后再试。");}
                await svc.Call("preview.finish",new{preview_id=token,result_code="COPIED_TO_CLIPBOARD"});
                Tell("已复制副本，原卡保持不变");
            }catch when(copied){Tell("已经复制，操作历史未能更新。",true);}
            finally{Return();}
        }
        Pin();Pane("预览与复制",content,[Btn("取消",Cancel,"","outline"),Btn("复制到剪贴板",()=>Run(Copy),"copy","primary","Ctrl + Enter")],null,Cancel);
        submit=()=>Run(Copy);
    }
    void Extract(JsonObject r){
        var p=Col(InfoBox("选择原话，生成一张私有的待确认卡片。之后可以再补充归属。","note").Gap(0,0,0,15));
        foreach(var line in Regex.Split(r.S("body"),@"(?<=[。！？!?；])|[\r\n]+").Select(x=>x.Trim()).Where(x=>x!="").Distinct()){
            var b=Btn("摘取这句",()=>Run(async()=>{
                var d=await svc.Call("local.candidate",new{@ref=r.S("ref"),if_updated_at=r.S("updated_at"),body=line,category="fact",subject="unknown"});
                await Reload(d.S("ref"));Tell(d.Has("duplicate")?"这句话已经有卡片了":"已摘取，请补充归属");
            }),"","outline");
            b.Content=T(line,15,Ink,false,true);b.HorizontalContentAlignment=HorizontalAlignment.Stretch;p.Put(b.Gap(0,0,0,9));
        }
        Pane("摘取一句",p,null,null,Return);
    }
    async Task Compare(JsonObject r,JsonObject? other=null){
        var p=Col();
        if(r.Disputed())other=rows.FirstOrDefault(x=>x.S("id")==r.S("peer"))??throw new UserNotice("另一张卡片已变化，请刷新。");
        if(other==null){
            var candidates=rows.Where(x=>x.S("id")!=r.S("id")&&!x.Disputed()&&!x.Retired()&&!x.Quote()&&x.S("subject")==r.S("subject")&&x.S("subject")!="unknown");
            p.Put(InfoBox(candidates.Any()?"选择另一张卡片，对照两张卡的内容。":"还没有可对照的卡片。两张卡要有相同且明确的归属。","dispute").Gap(0,0,0,18));
            foreach(var c in candidates)p.Put(RowAction(c.Caption(),Short(c.Summary(),60),"note",()=>Run(()=>Compare(r,c))));
            Pane("选择对照卡片",p,null,null,Return);return;
        }
        var rhs=await svc.Call("library.get",new{@ref=other.S("ref")});
        Border Half(string tag,string content)=>Box(Col(T(tag,14,Purple,true),T(content,15,Ink,false,true).Gap(0,9)),V.Page,12,Line,14,14);
        p.Put(Split(Half("A  ·  当前卡片",r.S("body")),Half("B  ·  对照卡片",rhs.S("body"))).Gap(0,0,0,17));
        var args=new Dictionary<string,string>{{"ref",r.S("ref")},{"if_updated_at",r.S("updated_at")},{"other",other.S("ref")},{"other_time",other.S("updated_at")}};
        if(!r.Disputed()){
            p.Put(InfoBox("标记冲突会让两张卡片都暂停共享，需要你再次决定保留哪张。","dispute",true));
            Pane("对照卡片",p,[Btn("返回",Return,"","outline"),Btn("标记冲突",()=>Run(()=>Change(r,"local.dispute",args,"已暂停两张卡的共享")),"dispute","primary")],null,Return);
            return;
        }
        Button Keep(string label,string key)=>Btn(label,()=>Ask(label+"？","保留的卡片将变成私有、待确认。未保留的卡片移到「已作废」。","确认处理",()=>Run(async()=>{
            args["keep"]=key;await svc.Call("local.resolve",args);await Reload(key=="right"?other.S("ref"):r.S("ref"));Tell("已处理冲突");
        })),"",key=="both"?"purple":"outline");
        Pane("处理冲突",p,[Keep("只保留 A","left"),Keep("只保留 B","right"),Keep("两张都保留","both")],null,Return);
    }
}
