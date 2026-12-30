using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using static MemoryBridge.Desktop.V;
using static MemoryBridge.Desktop.Fields;

namespace MemoryBridge.Desktop;

internal sealed partial class Desk : Window
{
    readonly Service svc=new();
    readonly Grid host=new(), columns=new();
    readonly StackPanel links=new(), tabs=H(), list=new();
    readonly DockPanel right=new(), middle=new(), side=new();
    readonly TextBox search=new();
    readonly TextBlock title=T("",24,Ink,true), status=T("正在连接",13,Gray);
    TextBlock? brandLabel, addLabel, searchHint;
    Button? addBtn, minBtn, maxBtn, closeBtn, quickBtn;
    readonly Border result=Box(null,Clear,0), highlight=Box(null,Clear,0);
    readonly ScrollViewer scroller;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(175)};
    readonly DispatcherTimer feedback=new(){Interval=TimeSpan.FromSeconds(3.4)};
    readonly List<JsonObject> rows=[];
    List<JsonObject> shown=[];
    JsonObject info=new();
    string selected="", page="关于我", filter="全部", sorting="按更新时间", mode="", query="";
    bool ready,working,locked,quiet,dirty,exiting,closeAfterStart;
    Action? back,submit;
    Dictionary<string,Button> cards=[];
    static readonly Dictionary<string,string> pages=new(){
        ["关于我"]="memory",["收藏夹"]="collection",["待确认"]="clock",["有冲突"]="dispute",["已作废"]="void",
        ["共享与授权"]="group",["操作历史"]="log",["工具与备份"]="db",["设置"]="settings",["使用指南"]="book"};
    static readonly string[] filters=["全部","已确认","待确认"];
    static bool InGroup(string key,JsonObject r)=>key switch{
        "关于我"=>!r.Quote()&&!r.Retired(),"收藏夹"=>r.Quote(),"待确认"=>r.State()=="待确认",
        "有冲突"=>r.Disputed(),"已作废"=>r.Retired(),_=>false};
    public Desk()
    {
        L.Load();
        Width=Math.Min(1260,SystemParameters.WorkArea.Width*.97); Height=Math.Min(790,SystemParameters.WorkArea.Height*.95);
        MinWidth=Math.Min(984,SystemParameters.WorkArea.Width);MinHeight=Math.Min(605,SystemParameters.WorkArea.Height);
        WindowStartupLocation=WindowStartupLocation.CenterScreen; Title=L.T("记忆之桥","MemoryBridge"); Icon=Brand();
        FontFamily=Face; FontSize=14;Foreground=B(Ink);Background=B(White);UseLayoutRounding=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        WindowStyle=WindowStyle.None;
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=38,ResizeBorderThickness=new Thickness(6),
            GlassFrameThickness=new Thickness(1),UseAeroCaptionButtons=false,CornerRadius=new CornerRadius(0)});
        SourceInitialized+=(_,_)=>ApplyWindowCorners();
        if(SystemParameters.WorkArea.Width<984||SystemParameters.WorkArea.Height<605){
            host.Width=984;host.Height=605;
            Content=new Viewbox{Child=host,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly};
        }else Content=host;
        host.Put(columns);
        columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(.178,GridUnitType.Star),MinWidth=183,MaxWidth=265});
        columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(.298,GridUnitType.Star),MinWidth=315,MaxWidth=510});
        columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(.524,GridUnitType.Star)});
        void Area(FrameworkElement item,string color,int n){
            var b=Box(item,color,0);b.BorderBrush=B(Line);b.BorderThickness=new Thickness(0,0,n<2?1:0,0);
            Grid.SetColumn(b,n);columns.Put(b);
        }
        Area(side,"#F0EDFE",0);Area(middle,"#F8F7FD",1);Area(right,White,2);
        var bar=H();bar.HorizontalAlignment=HorizontalAlignment.Right;bar.VerticalAlignment=VerticalAlignment.Top;
        var caption=Box(bar,"#F9F9FD",0);caption.Height=40;caption.VerticalAlignment=VerticalAlignment.Top;
        caption.BorderBrush=B("#F3F2F9");caption.BorderThickness=new Thickness(0,0,0,1);
        Grid.SetColumn(caption,2);columns.Put(caption);
        WindowChrome.SetIsHitTestVisibleInChrome(bar,true);
        Button Sys(string sym,string name,Action fn){
            var b=Btn("",fn,sym,"flat",name);b.Width=50;b.Height=39;b.Tag=sym;b.Focusable=false;bar.Put(b);return b;
        }
        minBtn=Sys("min",L.T("最小化","Minimize"),()=>WindowState=WindowState.Minimized);
        maxBtn=Sys("max",L.T("最大化或还原","Maximize or Restore"),()=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized);
        closeBtn=Sys("close",L.T("关闭","Close"),Close);
        StateChanged+=(_,_)=>{
            bool full=WindowState==WindowState.Maximized;
            host.Margin=full?new Thickness(SystemParameters.WindowResizeBorderThickness.Left+4):new Thickness(0);
            maxBtn.Content=V.Icon(full?"restore":"max",17);
            ApplyWindowCorners();
        };
        side.Margin=new Thickness(12,44,12,16);
        brandLabel=T(L.T("记忆之桥","MemoryBridge"),22,Ink,true).Gap(9);
        side.Docked(H(new Image{Source=Brand(),Width=46,Height=27},brandLabel).Gap(8,2,0,29),Dock.Top);
        addBtn=Btn(L.T("新建卡片","New Card"),()=>Edit(null,false),"plus","primary",L.T("新建卡片    Ctrl + N","New Card    Ctrl + N"));addBtn.Height=45;
        addLabel=T(L.T("新建卡片","New Card"),16,White,true).Gap(9);
        addBtn.Content=H(V.Icon("plus",21,White),addLabel);
        side.Docked(addBtn.Gap(1,0,1,19),Dock.Top);
        var foot=new DockPanel();
        quickBtn=Btn("",()=>OpenQuick(),"quick","muted",L.T("随身浮窗    Ctrl + Shift + K","Quick Window    Ctrl + Shift + K"));
        foot.Docked(quickBtn,Dock.Right);
        foot.Put(H(highlight,T("  "),status));
        status.Text=L.T("正在连接","Connecting");
        highlight.Width=9;highlight.Height=9;highlight.CornerRadius=new CornerRadius(5);highlight.Background=B(Dim);
        side.Docked(foot.Gap(10,7),Dock.Bottom);
        var libraryScroll=Scroll(links);side.Put(libraryScroll);
        SizeChanged+=(_,_)=>{
            var compact=ActualHeight<657;
            var thickness=new Thickness(12,compact?40:44,12,compact?10:16);
            if(side.Margin!=thickness){side.Margin=thickness;DrawNav();}
            if(cards.TryGetValue(selected,out var visible))Dispatcher.InvokeAsync(()=>visible.BringIntoView());
        };
        middle.Margin=new Thickness(0,51,0,0);
        var row=new DockPanel();
        row.Docked(result,Dock.Right);row.Put(title);middle.Docked(row.Gap(17,0,17,18),Dock.Top);
        BuildSearch();middle.Docked(tabs.Gap(16,16,16,15),Dock.Top);
        scroller=Scroll(list.Gap(14,2,13,15));middle.Put(scroller);
        right.Margin=new Thickness(0,40,0,0);
        DrawNav();DrawSort();
        host.Put(veil);host.Put(toast);
        veil.MouseDown+=(_,e)=>{if(e.OriginalSource==veil)Dismiss();};
        feedback.Tick+=(_,_)=>{feedback.Stop();toast.Visibility=Visibility.Collapsed;};
        timer.Tick+=(_,_)=>{if(working||veil.IsVisible)return;timer.Stop();if(!locked && ready)Run(()=>Apply(true));};
        PreviewKeyDown+=Keys;
        Closing+=(_,e)=>{
            if(exiting)return;
            if(working){
                e.Cancel=true;
                if(!ready){closeAfterStart=true;Tell("连接完成后将自动关闭");}
                else Tell("操作进行中，请稍等。");
                return;
            }
            if(dirty){e.Cancel=true;Ask("放弃未保存的改动？","关闭窗口后，这次输入的内容不会保留。","放弃并关闭",()=>{exiting=true;Close();},true);}
        };
        Closed+=(_,_)=>{CleanupQuick();svc.Dispose();};
        Pane("本地卡片箱",Col(Chip("正在打开","db",Soft,Purple),T("正在读取你的卡片…",23,Ink,true).Gap(0,19,0,10),
            T("第一次打开时会在本机准备数据文件。",14,Gray,false,true)));
        Loaded+=async (_,_)=>{
            await Job(()=>Reload());
#if CHECK_UI
            if(Environment.GetEnvironmentVariable("MB_CHECK")!=null){await RunChecks();return;}
#endif
            if(ready&&ShouldShowTour())ShowTour();
        };
    }
    async void Run(Func<Task> fn)=>await Job(fn);
    async Task Job(Func<Task> fn)
    {
        if(working)return;
        working=true;Cursor=Cursors.AppStarting;
        try{await fn();}
        catch (Exception ex){
#if CHECK_UI
            if(Environment.GetEnvironmentVariable("MB_CHECK")!=null){CheckFailure(ex);return;}
#endif
            Tell(ex is UserNotice x?x.Message:"操作未完成，请核对卡片后重试。",true);
            if(!ready || right.Children.Count==0){
                ready=false;status.Text="未连接";highlight.Background=B(Pink);
                Pane("连接卡片箱",Col(T("暂时无法读取卡片",23,Ink,true),T("请确认已经完整解压，并关闭其他版本的记忆之桥，再试一次。",15,Gray,false,true).Gap(0,14)),
                    [Btn("重新连接",()=>Run(()=>Reload()),"refresh","primary")]);
            }
        }
        finally{working=false;Cursor=null;if(closeAfterStart)_ = Dispatcher.InvokeAsync(Close);}
    }
    void BuildSearch()
    {
        search.Background=B(Clear);search.BorderThickness=new Thickness(0);search.Padding=new Thickness(0);search.MaxLength=512;
        search.FontSize=15;search.Height=35;
        System.Windows.Automation.AutomationProperties.SetName(search,L.T("搜索当前分类","Search current category"));
        searchHint=T(L.T("搜索卡片","Search cards"),15,"#848698");searchHint.IsHitTestVisible=false;
        var key=Box(T("Ctrl K",12,Gray,true),V.Page,6,Line,6,2);key.VerticalAlignment=VerticalAlignment.Center;
        var clear=Btn("",()=>{search.Clear();search.Focus();},"close","muted",L.T("清空搜索","Clear search"));
        clear.Padding=new Thickness(3);clear.Visibility=Visibility.Collapsed;
        var grid=new Grid();grid.Put(search);grid.Put(searchHint);
        var p=new DockPanel();p.Docked(V.Icon("find",20,Gray).Gap(0,0,9),Dock.Left);
        p.Docked(key,Dock.Right);p.Docked(clear,Dock.Right);p.Put(grid);
        var field=Box(p,White,10,"#DCDCE9",11,2);
        field.MouseLeftButtonDown+=(_,_)=>search.Focus();
        search.GotKeyboardFocus+=(_,_)=>field.BorderBrush=B(Purple);
        search.LostKeyboardFocus+=(_,_)=>field.BorderBrush=B("#DCDCE9");
        search.TextChanged+=(_,_)=>{
            var empty=search.Text.Length==0;key.Visibility=searchHint.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
            clear.Visibility=empty?Visibility.Collapsed:Visibility.Visible;
            timer.Stop();if(!quiet)timer.Start();
        };
        middle.Docked(field.Gap(16,0,16),Dock.Top);
    }
    void ApplyLanguage(string code)
    {
        L.Set(code);
        Title=L.T("记忆之桥","MemoryBridge");
        if(brandLabel!=null)brandLabel.Text=L.T("记忆之桥","MemoryBridge");
        if(addLabel!=null)addLabel.Text=L.T("新建卡片","New Card");
        if(addBtn!=null){addBtn.ToolTip=L.T("新建卡片    Ctrl + N","New Card    Ctrl + N");System.Windows.Automation.AutomationProperties.SetName(addBtn,L.T("新建卡片","New Card"));}
        if(searchHint!=null)searchHint.Text=L.T("搜索卡片","Search cards");
        System.Windows.Automation.AutomationProperties.SetName(search,L.T("搜索当前分类","Search current category"));
        if(minBtn!=null){minBtn.ToolTip=L.T("最小化","Minimize");System.Windows.Automation.AutomationProperties.SetName(minBtn,L.T("最小化","Minimize"));}
        if(maxBtn!=null){maxBtn.ToolTip=L.T("最大化或还原","Maximize or Restore");System.Windows.Automation.AutomationProperties.SetName(maxBtn,L.T("最大化或还原","Maximize or Restore"));}
        if(closeBtn!=null){closeBtn.ToolTip=L.T("关闭","Close");System.Windows.Automation.AutomationProperties.SetName(closeBtn,L.T("关闭","Close"));}
        if(quickBtn!=null){quickBtn.ToolTip=L.T("随身浮窗    Ctrl + Shift + K","Quick Window    Ctrl + Shift + K");System.Windows.Automation.AutomationProperties.SetName(quickBtn,L.T("随身浮窗    Ctrl + Shift + K","Quick Window    Ctrl + Shift + K"));}
        if(ready)status.Text=info.N("unavailable")>0?L.T("部分卡片异常","Partial issue"):L.T("本地保存","Local");
        DrawNav();DrawSort();DrawTabs();
        if(mode=="设置")Settings();
        Tell(L.T("已切换为简体中文","Switched to English"));
    }
    void DrawNav()
    {
        links.Children.Clear();
        foreach(var (label,symbol) in pages){
            bool active=label==page && mode=="" || mode==label;
            var row=new DockPanel();
            if(label=="共享与授权")links.Put(Rule().Gap(4,13,4,12));
            if(pages.Keys.Take(5).Contains(label))row.Docked(T(rows.Count(x=>InGroup(label,x)).ToString(),14,active?Purple:Gray),Dock.Right);
            row.Docked(V.Icon(symbol,20,active?Purple:Ink).Gap(0,0,11),Dock.Left);row.Put(T(L.Nav(label),15.5,active?Purple:Ink,active));
            var button=Btn(L.Nav(label),()=>Run(()=>Navigate(label)));
            button.Content=row;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Height=ActualHeight>0&&ActualHeight<657?36:41;
            button.Background=B(active?"#E2D7FF":Clear);button.Padding=new Thickness(10,6,10,6);
            links.Put(button.Gap(0,0,0,ActualHeight>0&&ActualHeight<657?3:4));
        }
    }
    void DrawSort(){
        var b=Btn(L.Sort(sorting),()=>Menu(L.T("排序方式","Sort by"),result,new[]{"按更新时间","按最早更新","按名称排序","按类别排序"}.Select(k=>
            Choice(L.Sort(k),()=>{sorting=k;DrawSort();Run(()=>Apply(true));},k==sorting?"check":"sort")).ToArray()),"sort","outline");
        b.Content=H(V.Icon("sort",16),T(L.Sort(sorting),13).Gap(6,0,5),V.Icon("caret",14));b.MinHeight=30;b.Padding=new Thickness(9,5,9,5);
        result.Child=b;
    }
    void DrawTabs(){
        title.Text=L.Nav(page);tabs.Children.Clear();
        if(page!="关于我"){
            if(page=="收藏夹")tabs.Put(Btn(L.T("收藏原文","Save Quote"),()=>Edit(null,true),"plus","purple","Ctrl + Shift + M"));
            else tabs.Put(T(page switch{
                "有冲突"=>L.T("对照两张卡片，决定保留哪张。","Compare two cards and choose which to keep."),
                "已作废"=>L.T("这里的卡片已停止共享，可以恢复。","Archived cards stop sharing and can be restored."),
                _=>L.T("核对内容和归属，再确认卡片。","Review content and ownership before confirming.")},13,Gray));
            return;
        }
        foreach(var f in filters){
            var b=Btn(L.Filter(f),()=>Run(async ()=>{filter=f;await Apply(true);}),"",filter==f?"purple":"outline");
            b.Tag="pill";b.Padding=new Thickness(16,5,16,5);b.MinHeight=33;tabs.Put(b.Gap(0,0,8));
        }
    }
    async Task Navigate(string label)
    {
        if(locked)return;
        if(!ready){await Reload();if(!ready)return;}
        if(label=="共享与授权"){await Shared();return;}
        if(label=="操作历史"){await History();return;}
        if(label=="工具与备份"){Tools();return;}
        if(label=="设置"){Settings();return;}
        if(label=="使用指南"){Guide();return;}
        page=label;filter="全部";ClearQuery();await Apply(true);
    }
    void ClearQuery(){quiet=true;search.Clear();quiet=false;timer.Stop();}
    async Task<List<JsonObject>> Catalog(string term)
    {
        List<JsonObject> all=[];
        for(;;){
            var response=await svc.Call("local.catalog",new{query=term,offset=all.Count});
            if(term=="")info=response;
            var more=response.Rows();all.AddRange(more);
            if(more.Count==0||all.Count>=response.N("total"))return all;
        }
    }
    async Task Reload(string reveal="")
    {
        var current=await Catalog("");
        rows.Clear();rows.AddRange(current);ready=true;
        status.Text=info.N("unavailable")>0?L.T("部分卡片异常","Partial issue"):L.T("本地保存","Local");highlight.Background=B(info.N("unavailable")>0?Amber:"#31AA4C");
        if(reveal!="" && rows.FirstOrDefault(r=>r.S("ref")==reveal) is {} found){
            selected=reveal;
            if(!InGroup(page,found))page=found.Quote()?"收藏夹":found.Retired()?"已作废":"关于我";
            if(filter!="全部"&&filter!=found.State())filter="全部";
            ClearQuery();
        }
        Unlock();await Apply(reveal!="");
    }
    async Task Apply(bool top=false)
    {
        query=search.Text.Trim();
        var pool=rows;
        if(query!=""){
            var matches=await Catalog(query);
            var lookup=matches.ToDictionary(r=>r.S("ref"));
            pool=rows.Where(r=>lookup.ContainsKey(r.S("ref"))).Select(r=>{
                var copy=r.DeepClone().AsObject();copy["match"]=lookup[r.S("ref")].S("excerpt");return copy;
            }).ToList();
        }
        var items=pool.Where(r=>InGroup(page,r)&&(filter=="全部" || r.State()==filter));
        shown=(sorting switch{"按最早更新"=>items.Reverse(),"按名称排序"=>items.OrderBy(r=>r.Caption()),"按类别排序"=>items.OrderBy(r=>r.TypeName()),_=>items}).ToList();
        if(!shown.Any(x=>x.S("ref")==selected))selected=shown.FirstOrDefault().S("ref");
        DrawTabs();list.Children.Clear();cards.Clear();
        if(top)scroller.ScrollToHome();
        if(shown.Count==0){
            bool filtered=query!=""||filter!="全部";
            var box=Col(V.Icon(filtered?"find":pages[page],35,"#A497CA"),T(filtered?"没有匹配的卡片":"这里还没有卡片",16,Gray,true).Gap(0,12,0,10));
            box.HorizontalAlignment=HorizontalAlignment.Center;
            if(filtered)box.Put(Btn("重置筛选",()=>Run(()=>Navigate(page)),"refresh","purple"));
            list.Put(box.Gap(0,60));
        }
        foreach(var r in shown)AddCard(r);
        await ReadCard(selected);
    }
    void AddCard(JsonObject r)
    {
        var id=r.S("ref");var (symbol,bg,fg)=Hue(r);
        var contents=new DockPanel();
        var mark=Box(V.Icon(symbol,22,fg),bg,10,Clear,9,9);mark.VerticalAlignment=VerticalAlignment.Top;
        contents.Docked(mark.Gap(0,0,12),Dock.Left);
        var line=new DockPanel();line.Docked(Status(r,true).Gap(4),Dock.Right);line.Put(T(r.Caption(),16,Ink,true));
        var excerpt=T(r.Summary(),14.5,"#565872",false,true);excerpt.LineHeight=21;excerpt.MaxHeight=43;
        contents.Put(Col(line,excerpt.Gap(0,5,0,5),T(DateText(r.S("updated_at")),12.5,Gray)));
        var b=Btn(r.Caption(),()=>Run(()=>ReadCard(id)));b.Content=contents;b.Tag="card";b.Padding=new Thickness(13,12,12,11);
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.MinHeight=120;
        b.ToolTip="单击查看，右击打开快捷菜单";
        b.MouseRightButtonUp+=(_,e)=>{
            if(locked||working)return;
            e.Handled=true;
            var pt=e.GetPosition(host);
            Run(async()=>{
                await ReadCard(id);
                if(Current is {} cur && cur.S("ref")==id)CardMenu(cur,pt);
            });
        };
        cards[id]=list.Put(b.Gap(1,1,1,10));SelectStyle(id);
    }
    void SelectStyle(string id)
    {
        if(!cards.TryGetValue(id,out var b))return;
        bool active=id==selected;b.Background=B(active?"#F2ECFF":White);
        b.BorderBrush=B(active?"#8B48DD":"#E3E2EB");b.BorderThickness=new Thickness(active?1.6:1);
    }
    JsonObject? Current=>shown.FirstOrDefault(r=>r.S("ref")==selected);
    async Task ReadCard(string id)
    {
        if(locked)return;
        var before=selected;selected=id;SelectStyle(before);SelectStyle(id);
        mode="";DrawNav();
        if(Current is not {} r){Welcome();return;}
        if(cards.TryGetValue(id,out var b))_ = Dispatcher.InvokeAsync(()=>{if(selected==id)b.BringIntoView();});
        if(r["body"]==null){
            right.Children.Clear();back=submit=null;
            var full=await svc.Call("library.get",new{@ref=id});
            r["body"]=full.S("body");r["captured_at"]=full["provenance"].S("captured_at");
        }
        Details(r);
    }
    readonly Border veil=new(){Background=B("#55282045"),Visibility=Visibility.Collapsed};
    readonly Border toast=new(){Visibility=Visibility.Collapsed,HorizontalAlignment=HorizontalAlignment.Center,
        VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(14,0,14,83),MaxWidth=530,
        CornerRadius=new CornerRadius(11),Padding=new Thickness(17,11,17,11),IsHitTestVisible=false};
    public void Tell(string msg,bool error=false)
    {
        toast.Child=T(msg,14,White,true,true);toast.Background=B(error?"#AC3854":"#302842");
        toast.Visibility=Visibility.Visible;Fade(toast);feedback.Stop();feedback.Start();
    }
    void Dismiss(){veil.Visibility=Visibility.Collapsed;veil.Child=null;columns.IsEnabled=true;}
    void Overlay(UIElement child,FrameworkElement? anchor=null,Point? atPoint=null)
    {
        var b=Box(child,White,17,Line,24,21);b.Width=410;b.MaxHeight=Math.Max(330,ActualHeight-100);
        b.VerticalAlignment=VerticalAlignment.Center;b.HorizontalAlignment=HorizontalAlignment.Center;
        if(anchor!=null&&anchor.IsLoaded||atPoint!=null){
            b.Width=264;b.MaxHeight=Math.Min(480,Math.Max(250,ActualHeight-55));
            b.Padding=new Thickness(14,11,14,11);b.CornerRadius=new CornerRadius(13);
            b.Measure(new Size(b.Width,b.MaxHeight));
            var at=atPoint??anchor!.TranslatePoint(new Point(anchor.ActualWidth,anchor.ActualHeight),host);
            double x=atPoint!=null?at.X:at.X-b.Width;
            double y=atPoint!=null?at.Y:at.Y+6;
            b.HorizontalAlignment=HorizontalAlignment.Left;b.VerticalAlignment=VerticalAlignment.Top;
            b.Margin=new Thickness(Math.Max(12,Math.Min(x,host.ActualWidth-b.Width-14)),
                Math.Max(10,Math.Min(y,host.ActualHeight-b.DesiredSize.Height-14)),0,0);
            b.Effect=new System.Windows.Media.Effects.DropShadowEffect{Opacity=.14,BlurRadius=18,ShadowDepth=3};
        }
        veil.Background=B(anchor==null&&atPoint==null?"#55282045":"#10282045");
        veil.Child=b;veil.Visibility=Visibility.Visible;columns.IsEnabled=false;
        KeyboardNavigation.SetTabNavigation(b,KeyboardNavigationMode.Cycle);
        b.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));Fade(b);
    }
    void Ask(string heading,string text,string label,Action go,bool danger=false)
    {
        var actions=H(Btn("取消",Dismiss,"","outline").Gap(0,0,10),Btn(label,()=>{Dismiss();go();},"",danger?"danger":"primary"));
        actions.HorizontalAlignment=HorizontalAlignment.Right;
        Overlay(Col(T(heading,20,Ink,true),T(text,14,Gray,false,true).Gap(0,12,0,22),actions));
    }
    Button Choice(string label,Action action,string symbol,bool danger=false){
        var b=Btn(label,()=>{Dismiss();action();},symbol,danger?"danger":"flat");b.HorizontalContentAlignment=HorizontalAlignment.Left;
        b.Height=43;return b;
    }
    void Menu(string heading,FrameworkElement? anchor,params Button[] options){
        var head=new DockPanel();head.Docked(Btn("",Dismiss,"close","muted","关闭菜单"),Dock.Right);
        head.Put(T(heading,19,Ink,true));var content=Col(head,Rule().Gap(0,10,0,10));
        foreach(var o in options)content.Put(o.Gap(0,2));
        Overlay(Scroll(content),anchor);
    }
    void MenuAt(string heading,Point at,params UIElement[] options){
        var head=new DockPanel();head.Docked(Btn("",Dismiss,"close","muted","关闭菜单"),Dock.Right);
        head.Put(T(heading,17,Ink,true));var content=Col(head,Rule().Gap(0,8,0,8));
        foreach(var o in options)content.Put(o is Button b&&b.Margin==new Thickness(0)?b.Gap(0,1):o);
        Overlay(Scroll(content),null,at);
    }
    void Pin(){locked=true;side.IsEnabled=middle.IsEnabled=false;timer.Stop();}
    void Unlock(){dirty=locked=false;side.IsEnabled=middle.IsEnabled=true;back=submit=null;}
    void Return(){
        Unlock();mode="";DrawNav();
        if(Current is {} item)Details(item);else Welcome();
        if(search.Text.Trim()!=query)timer.Start();
    }
    void Leave(){
        if(dirty)Ask("放弃未保存的改动？","返回后，这次输入的内容不会保留。","放弃改动",Return,true);
        else Return();
    }
    void Pane(string name,UIElement body,Button[]? actions=null,Button[]? controls=null,Action? cancel=null,string section="")
    {
        mode=section;back=cancel;submit=null;DrawNav();right.Children.Clear();
        var head=new DockPanel{Height=61};
        if(cancel!=null)head.Docked(Btn("",cancel,"left","muted","返回    Esc").Gap(0,0,7),Dock.Left);
        if(controls!=null)head.Docked(H(controls),Dock.Right);
        head.Put(T(name,20,Ink,true));
        right.Docked(head.Gap(20,0,17),Dock.Top);right.Docked(Rule().Gap(16,0,16),Dock.Top);
        if(actions!=null && actions.Length!=0){
            var tools=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            foreach(var b in actions){b.MinHeight=46;b.MinWidth=actions.Length<=2?148:96;b.Padding=new Thickness(20,10,20,10);tools.Put(b.Gap(9,5,0,5));}
            right.Docked(tools.Gap(10,11,21,11),Dock.Bottom);right.Docked(Rule(),Dock.Bottom);
        }
        var inner=Scroll(Box(body,Clear,0,Clear,24,23));right.Put(inner);Fade(inner);
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    void ApplyWindowCorners()
    {
        try{
            var hwnd=new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if(hwnd==IntPtr.Zero)return;
            int pref=WindowState==WindowState.Maximized?1:2; // DWMWCP_DONOTROUND : DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd,33,ref pref,sizeof(int));
            int border=0x00EAE2E5; // subtle BGR #E5E2EA hairline border
            DwmSetWindowAttribute(hwnd,34,ref border,sizeof(int));
        }catch{}
    }
    void Keys(object sender,KeyEventArgs e){
        var ctrl=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
        var shift=(Keyboard.Modifiers&ModifierKeys.Shift)!=0;
        if(veil.IsVisible){if(e.Key==Key.Escape){Dismiss();e.Handled=true;}return;}
        if(working)return;
        if(e.Key==Key.Escape){
            if(back!=null)back();else if(search.Text.Length>0)search.Clear();else return;
        }else if(ctrl && e.Key==Key.Enter && submit!=null)submit();
        else if(locked)return;
        else if(e.Key==Key.F5)Run(()=>Reload());
        else if(e.Key==Key.F1)Guide();
        else if(!ready)return;
        else if(ctrl && e.Key==Key.N)Edit(null,false);
        else if(ctrl && shift && e.Key==Key.M)Edit(null,true);
        else if(ctrl && shift && e.Key==Key.K)OpenQuick();
        else if(ctrl && e.Key==Key.K){search.Focus();search.SelectAll();}
        else if(ctrl && e.Key==Key.E && Current is {} r && !r.Retired()&&!r.Disputed())Edit(r,r.Quote());
        else if((e.Key==Key.Down||e.Key==Key.Up) && shown.Count>0 && mode=="" && (search.IsKeyboardFocused || list.IsKeyboardFocusWithin)){
            int n=Math.Clamp(shown.FindIndex(x=>x.S("ref")==selected)+(e.Key==Key.Down?1:-1),0,shown.Count-1);
            var id=shown[n].S("ref");if(!search.IsKeyboardFocused)cards[id].Focus();
            Run(()=>ReadCard(id));
        }else if(e.Key==Key.Enter && search.IsKeyboardFocused){
            timer.Stop();Run(async()=>{await Apply();if(cards.TryGetValue(selected,out var c))c.Focus();});
        }else if(mode=="" && ctrl && e.Key==Key.Enter && Current is {} a && !a.Retired()&&!a.Disputed())Run(()=>Preview(a));
        else return;
        e.Handled=true;
    }
}
