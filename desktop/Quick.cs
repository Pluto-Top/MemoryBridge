using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using static MemoryBridge.Desktop.V;
using static MemoryBridge.Desktop.Fields;

namespace MemoryBridge.Desktop;
internal sealed partial class Desk
{
    [DllImport("user32.dll")]static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr hWnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hWnd,int id);
    string clipId="";uint clipSequence;
    void WriteCopy(string id,string value)
    {
#if CHECK_UI
        if(Environment.GetEnvironmentVariable("MB_CHECK")!=null){checkCopy=value;return;}
#endif
        Clipboard.SetText(value);clipId=id;clipSequence=GetClipboardSequenceNumber();
    }
    void ClearOwnCopy(string id)
    {
        if(clipId==id&&clipSequence!=0&&clipSequence==GetClipboardSequenceNumber()){
            try{Clipboard.Clear();}catch{Tell("请手动检查系统剪贴板。",true);}
            clipId="";clipSequence=0;
        }
    }
    Window? quick;
    HwndSource? source;
    int registered;
    string binding="";
    IntPtr OnMessage(IntPtr hwnd,int msg,IntPtr arg,IntPtr param,ref bool handled)
    {
        if(msg==0x312&&registered!=0&&(int)arg==registered){
            handled=true;Dispatcher.InvokeAsync(OpenQuick);
        }
        return IntPtr.Zero;
    }
    void Unregister(){
        if(registered!=0&&source!=null)UnregisterHotKey(source.Handle,registered);
        binding="";registered=0;
    }
    void CleanupQuick(){Unregister();source?.RemoveHook(OnMessage);quick?.Close();}
    void Shortcuts()
    {
        var key=TextField(binding==""?"Ctrl+Alt+M":binding);
        void SetShortcut(){
            string combo=key.Text.Trim().Replace(" ","").ToUpperInvariant();
            if(binding==combo)return;
            var parts=combo.Split('+');uint mods=0;
            foreach(var word in parts.SkipLast(1))mods|=word switch{"CTRL"=>2u,"ALT"=>1u,"SHIFT"=>4u,_=>0x80u};
            if((mods&3)==0||mods>7||parts[^1].Length!=1||!char.IsAsciiLetterOrDigit(parts[^1][0])){Tell("请用 Ctrl 或 Alt 组合一个字母或数字。",true);return;}
            if(source==null){source=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);source?.AddHook(OnMessage);}
            var id=registered==114?115:114;
            if(source==null||!RegisterHotKey(source.Handle,id,mods|0x4000,parts[^1][0])){Tell("这个快捷键不可用，请换一个组合。",true);return;}
            Unregister();binding=combo;registered=id;Shortcuts();Tell("全局键已启用，本次运行有效");
        }
        var p=Col(T("窗口内快捷键",17,Ink,true).Gap(0,0,0,12));
        foreach(var (label,combo) in new[]{("搜索","Ctrl + K"),("新建卡片","Ctrl + N"),("收藏原文","Ctrl + Shift + M"),("编辑当前卡片","Ctrl + E"),("预览、保存或复制","Ctrl + Enter"),("随身浮窗","Ctrl + Shift + K"),("返回或取消","Esc"),("刷新","F5")}){
            var pair=new DockPanel();pair.Docked(Chip(combo,"",V.Page,Gray),Dock.Right);pair.Put(T(label,14));p.Put(pair.Gap(0,4,0,4));
        }
        p.Put(Rule().Gap(0,16,0,16));p.Put(Field("全局键   ·   "+(registered==0?"当前未启用":binding),key));
        p.Put(T("只负责唤起浮窗。关闭程序时自动注销。",13,Gray,false,true).Gap(0,8,0,13));
        var off=Btn("停用",()=>{Unregister();Shortcuts();},"","outline");off.IsEnabled=registered!=0;
        p.Put(H(Btn("启用或改键",SetShortcut,"check","purple").Gap(0,0,8),off));
        Pane("快捷键与浮窗",p,[Btn("打开随身浮窗",OpenQuick,"quick","primary")],null,Tools,"工具与备份");
    }
    void OpenQuick(){
        if(!ready||locked||working||veil.IsVisible)return;
        if(quick!=null){quick.Activate();return;}
        var w=quick=new Window{Title="记忆之桥  ·  随身浮窗",Icon=Brand(),Topmost=true,Width=432,Height=496,MinHeight=320,MinWidth=360,
            Background=B(V.Page),FontFamily=Face,WindowStartupLocation=WindowStartupLocation.CenterScreen};
        var panel=new DockPanel{Margin=new Thickness(17)};
        var prompt=TextField();prompt.MaxLength=512;
        panel.Docked(Field("搜索卡片，选中后预览",prompt).Gap(0,0,0,15),Dock.Top);
        var results=Col();panel.Put(Scroll(results));w.Content=panel;
        var delay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(170)};
        int refresh=0;Action? first=null;
        async Task Find(){
            int tick=++refresh;var term=prompt.Text.Trim();
            var choices=term==""?rows:await Catalog(term);
            if(tick!=refresh||quick!=w)return;
            results.Children.Clear();first=null;
            foreach(var o in choices.Where(o=>!o.Retired()&&!o.Disputed()).Take(40)){
                void Choose(){
                    if(locked||working||veil.IsVisible){w.Close();Activate();return;}
                    w.Close();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();
                    Run(async()=>{await Reload(o.S("ref"));if(Current?.S("ref")==o.S("ref"))await Preview(Current);});
                }
                first??=Choose;results.Put(RowAction(o.Caption(),o.State()+"  ·  "+o.TypeName(),Hue(o).icon,Choose));
            }
            if(first==null)results.Put(T("没有可预览的卡片",14,Gray));
        }
        delay.Tick+=async (_,_)=>{delay.Stop();await Find();};prompt.TextChanged+=(_,_)=>{refresh++;first=null;delay.Stop();delay.Start();};
        w.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)w.Close();else if(e.Key==Key.Enter&&prompt.IsFocused)first?.Invoke();};
        w.Closed+=(_,_)=>{delay.Stop();quick=null;};
        w.Loaded+=async (_,_)=>{prompt.Focus();await Find();};
        w.Show();
    }
}
