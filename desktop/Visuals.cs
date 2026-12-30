using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Media.Animation;
using System.Text.Json.Nodes;
using static MemoryBridge.Desktop.Fields;

namespace MemoryBridge.Desktop;
internal static class V
{
    public const string Ink="#1C1B30",Gray="#676981",Dim="#87879F",Purple="#712ACB",Mint="#138457",Amber="#A45C0C",
        Pink="#BE3B51",Soft="#F1EAFE",Line="#E7E5F0",Page="#F8F8FC",White="#FFFFFF",Clear="Transparent";
    static readonly Dictionary<string,Brush> cache=[];
    internal static Brush B(string hex)
    {
        if(cache.TryGetValue(hex,out var b))return b;
        var brush=(SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;brush.Freeze();
        return cache[hex]=brush;
    }
    internal static readonly FontFamily Face=new("Microsoft YaHei UI, Segoe UI, Microsoft YaHei");
    internal static string PathCode(string key)=>key switch{
        "memory"=>"M16 7 A4 4 0 1 1 8 7 A4 4 0 1 1 16 7 M4 21 V19 C4 13 20 13 20 19 V21",
        "collection"=>"M12 2 L15.1 8.5 22 9.3 17 14.1 18.2 21 12 17.7 5.8 21 7 14.1 2 9.3 8.9 8.5 Z",
        "clock"=>"M21.5 12 A9.5 9.5 0 1 1 2.5 12 A9.5 9.5 0 1 1 21.5 12 M12 6 V12 L16 14",
        "dispute"=>"M10.2 4 Q12 1 13.8 4 L22 18 Q23 21 20 21 H4 Q1 21 2 18 Z M12 9 V13 M12 17 V17.2",
        "void"=>"M3 6 H21 M9 6 V3 H15 V6 M5 6 L6.3 21 H17.7 L19 6 M10 10 V17 M14 10 V17",
        "group"=>"M13 8 A3.6 3.6 0 1 1 5.8 8 A3.6 3.6 0 1 1 13 8 M2.4 20 V18 Q2.4 14 9.5 14 Q16.5 14 16.5 18 V20 M16.5 4.5 C21 5.5 21 10.5 16.5 11.5 M18.5 14 Q22 15 22 18 V20",
        "log"=>"M3 5 V10 H8 M3.5 10 A9 9 0 1 1 4.2 17 M12 7 V12 L15 14",
        "db"=>"M3.5 6 C3.5 1 20.5 1 20.5 6 C20.5 11 3.5 11 3.5 6 V18 C3.5 23 20.5 23 20.5 18 V6 M3.5 12 C3.5 17 20.5 17 20.5 12",
        "sort"=>"M7 21 V3 M3 7 L7 3 11 7 M17 3 V21 M13 17 L17 21 21 17",
        "caret"=>"M6 9 L12 15 18 9",
        "left"=>"M10 5 L3 12 10 19 M3 12 H21",
        "find"=>"M18.2 10.3 A7.9 7.9 0 1 1 2.4 10.3 A7.9 7.9 0 1 1 18.2 10.3 M16 16 L22 22",
        "plus"=>"M3 12 H21 M12 3 V21",
        "edit"=>"M4 16 L16 4 Q18 2 20 4 Q22 6 20 8 L8 20 3 21 Z M14 6 L18 10",
        "more"=>"M4 12 V12.1 M12 12 V12.1 M20 12 V12.1",
        "lock"=>"M6 10 H18 Q20 10 20 12 V19 Q20 21 18 21 H6 Q4 21 4 19 V12 Q4 10 6 10 M7.5 10 V7 A4.5 4.5 0 1 1 16.5 7 V10 M12 14 V17",
        "open"=>"M6 10 H18 Q20 10 20 12 V19 Q20 21 18 21 H6 Q4 21 4 19 V12 Q4 10 6 10 M7.5 10 V7 A4.5 4.5 0 1 1 16.5 7 M12 14 V17",
        "check"=>"M4 12 L9 17 20 6",
        "close"=>"M5 5 L19 19 M19 5 L5 19",
        "min"=>"M4 12 H20",
        "max"=>"M4 4 H20 V20 H4 Z",
        "restore"=>"M4 8 H16 V20 H4 Z M8 8 V4 H20 V16 H16",
        "plan"=>"M20.2 10 C20.2 15 12 22 12 22 C12 22 3.8 15 3.8 10 A8.2 8.2 0 1 1 20.2 10 M15 10 A3 3 0 1 1 9 10 A3 3 0 1 1 15 10",
        "copy"=>"M10 8 H19 Q21 8 21 10 V19 Q21 21 19 21 H10 Q8 21 8 19 V10 Q8 8 10 8 M15 5 V4.5 Q15 3 13 3 H5 Q3 3 3 5 V13 Q3 15 5 15 H5.5",
        "quick"=>"M4 4 H20 Q22 4 22 6 V18 Q22 20 20 20 H4 Q2 20 2 18 V6 Q2 4 4 4 M12 11 H19 V17 H12 Z M5 7 H6 M9 7 H10",
        "coffee"=>"M3 9 H17 V15 Q17 21 10 21 Q3 21 3 15 Z M17 10 H19 A3 3 0 1 1 19 16 H17 M6 3 V6 M10 3 V6 M14 3 V6",
        "fact"=>"M9 18 C9 14 5 14 5 9 A7 7 0 1 1 19 9 C19 14 15 14 15 18 Z M10 21 H14",
        "refresh"=>"M21 4 V10 H15 M20 10 A8.5 8.5 0 1 0 19 17",
        "versions"=>"M8 4 H18 Q20 4 20 6 V19 Q20 21 18 21 H8 Q6 21 6 19 V6 Q6 4 8 4 M3 7 V17 M9 9 H16 M9 13 H16 M9 17 H13",
        "settings"=>"M15 12 A3 3 0 1 1 9 12 A3 3 0 1 1 15 12 M12 2.5 L14 4.8 L17 4.2 L17.6 7.2 L20.5 8.5 L19.8 11.5 L21.5 14 L19.2 16 L19.6 19 L16.6 19.6 L15 22 L12 20.8 L9 22 L7.4 19.6 L4.4 19 L4.8 16 L2.5 14 L4.2 11.5 L3.5 8.5 L6.4 7.2 L7 4.2 L10 4.8 Z",
        "shield"=>"M12 2 L21 6 V11 Q21 17 12 22 Q3 17 3 11 V6 Z M8 12 L11 15 16 9",
        "save"=>"M4 3 H16 L21 8 V21 H3 V3 Z M8 3 V9 H15 V3 M8 21 V14 H16 V21",
        "note"=>"M6 3 H18 Q20 3 20 5 V19 Q20 21 18 21 H6 Q4 21 4 19 V5 Q4 3 6 3 M8 8 H16 M8 12 H16 M8 16 H13",
        "book"=>"M4 4.5 Q4 3 6 3 H12 V21 H6 Q4 21 4 19.5 Z M20 4.5 Q20 3 18 3 H12 V21 H18 Q20 21 20 19.5 Z M7 8 H9.5 M14.5 8 H17",
        "pending"=>"M21.5 12 A9.5 9.5 0 1 1 2.5 12 A9.5 9.5 0 1 1 21.5 12 M12 6 V12 L16 14",
        "relationship"=>"M13 8 A3.6 3.6 0 1 1 5.8 8 A3.6 3.6 0 1 1 13 8 M2.4 20 V18 Q2.4 14 9.5 14 Q16.5 14 16.5 18 V20 M16.5 4.5 C21 5.5 21 10.5 16.5 11.5 M18.5 14 Q22 15 22 18 V20",
        "inference"=>"M9 18 C9 14 5 14 5 9 A7 7 0 1 1 19 9 C19 14 15 14 15 18 Z M10 21 H14",
        _=>PathCode("note")
    };
    internal static FrameworkElement Icon(string key,double size=18,string color=Ink)
    {
        var c=new Canvas { Width=24, Height=24 };
        c.Children.Add(new System.Windows.Shapes.Path {Data=Geometry.Parse(PathCode(key)),Stroke=B(color),
            StrokeThickness=key=="more"?4:key=="check"?2.4:1.85,StrokeStartLineCap=PenLineCap.Round,
            StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round});
        return new Viewbox{Width=size,Height=size,Child=c,VerticalAlignment=VerticalAlignment.Center};
    }
    internal static DrawingImage Brand()
    {
        var grp=new DrawingGroup();
        grp.Children.Add(new GeometryDrawing(new LinearGradientBrush(Color.FromRgb(161,92,255),Color.FromRgb(100,31,196),30),null,
            Geometry.Parse("M0 30 L8 9 C12 -1 22 -1 26 9 L35 30 H24 L18 14 Q17 11 16 14 L10 30 Z")));
        grp.Children.Add(new GeometryDrawing(new LinearGradientBrush(Color.FromRgb(88,25,179),Color.FromRgb(145,58,241),-30),null,
            Geometry.Parse("M21 22 L27 8 C31 -1 42 -1 46 9 L54 30 H43 L37 14 Q36 11 35 14 L29 30 H24 Z")));
        grp.Children.Add(new GeometryDrawing(B("#4E1AAF"),null,Geometry.Parse("M21 22 L25 12 30 25 28.6 30 H24 Z")));
        return new DrawingImage(grp);
    }
    internal static TextBlock T(string value,double size=14,string color=Ink,bool strong=false,bool wrap=false)
    {
        var t=new TextBlock{Text=value,FontSize=size,Foreground=B(color),FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,
            VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,
            TextWrapping=wrap?TextWrapping.Wrap:TextWrapping.NoWrap};
        if(wrap)t.LineHeight=size*1.72;
        return t;
    }
    internal static TEl Gap<TEl>(this TEl e,double l=0,double t=0,double r=0,double b=0) where TEl : FrameworkElement
    {e.Margin=new Thickness(l,t,r,b);return e;}
    internal static TEl Put<TEl>(this Panel p,TEl elem) where TEl : UIElement {p.Children.Add(elem);return elem;}
    internal static TEl Docked<TEl>(this DockPanel p,TEl elem,Dock edge) where TEl:UIElement
    { DockPanel.SetDock(elem,edge);p.Children.Add(elem);return elem; }
    internal static StackPanel H(params UIElement[] items)
    {
        var x=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        foreach(var i in items)x.Children.Add(i);return x;
    }
    internal static StackPanel Col(params UIElement[] items)
    {
        var x=new StackPanel();foreach(var i in items)x.Children.Add(i);return x;
    }
    internal static Border Box(UIElement? item,string bg=White,double radius=10,string border=Clear,double px=0,double py=0)
        =>new(){Background=B(bg), CornerRadius=new CornerRadius(radius),BorderBrush=B(border),BorderThickness=new Thickness(border==Clear?0:1),Child=item,Padding=new Thickness(px,py,px,py)};
    internal static Border Rule()=>new(){Height=1, Background=B(Line)};
    internal static ScrollViewer Scroll(UIElement inner)=>new(){Content=inner,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,PanningMode=PanningMode.VerticalOnly,Focusable=false};
    internal static Button Btn(string text,Action click,string icon="",string style="flat",string? tooltip=null)
    {
        var ink=style switch{"primary"=>White,"purple"=>Purple,"danger"=>Pink,"muted"=>Gray,_=>Ink};
        var b=new Button{MinHeight=34,Padding=new Thickness(11,7,11,7),Background=B(style switch{
            "purple"=>"#F1EAFE","outline"=>White,"danger"=>"#FFF0F2",_=>Clear}),
            BorderBrush=B(style=="outline"?"#D6D5E1":Clear),FontFamily=Face};
        if(style=="primary")b.Background=new LinearGradientBrush(Color.FromRgb(129,59,220),Color.FromRgb(103,37,193),12);
        var s=H();
        if(icon.Length>0)s.Put(Icon(icon,text.Length>0?17:18,ink).Gap(0,0,text.Length>0?7:0));
        if(text.Length>0)s.Put(T(text,14.5,ink,style is "primary" or "purple" or "outline"));
        if(text.Length==0)b.Padding=new Thickness(8,6,8,6);
        b.Content=s;
        if(tooltip!=null)b.ToolTip=tooltip;
        AutomationProperties.SetName(b,text.Length>0?text:tooltip??icon);
        b.Click+=(_,_)=>click();
        return b;
    }
    internal static Border Chip(string name,string icon,string bg,string fg,bool small=false)
    {
        var p=H();
        if(icon!="")p.Put(Icon(icon,small?13:15,fg).Gap(0,0,4));
        p.Put(T(name,small?12:13.5,fg,true));
        var b=Box(p,bg,14,Clear,small?7:10,small?3:4);
        b.VerticalAlignment=VerticalAlignment.Center;
        b.HorizontalAlignment=HorizontalAlignment.Left;
        return b;
    }
    internal static Border Status(JsonObject r,bool small=false)=>r.State() switch {
        "已确认"=>Chip("已确认","check","#E5F7EE",Mint,small),
        "待确认"=>Chip("待确认","clock","#FFF3DD",Amber,small),
        "待裁决"=>Chip("待裁决","dispute","#FFE9EB",Pink,small),
        _=>Chip(r.State(),r.Quote()?"collection":"void","#EEF0F6",Gray,small)};
    internal static (string icon,string bg,string fg) Hue(JsonObject row)
    {
        string symbol=row.TypeKey();
        if(row.S("excerpt").Contains("咖啡"))symbol="coffee";
        return symbol switch{
            "plan"=>(symbol,"#DCF7EF","#0A9278"),"fact" or "inference"=>(symbol,"#FFF2DF","#BD6709"),
            "experience"=>(symbol,"#E6EEFF","#3070D2"),"relationship"=>(symbol,"#FFE9F3","#AE3C74"),
            "collection"=>(symbol,"#FFF2D7","#AC6207"),_=>(symbol,"#EBE1FF",Purple)};
    }
    internal static void Fade(FrameworkElement e)
    {
        if(SystemParameters.ClientAreaAnimation)
            e.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.40,1,TimeSpan.FromMilliseconds(145)));
    }
}
