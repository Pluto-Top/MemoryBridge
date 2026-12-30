using System.Windows;
using System.Windows.Threading;
namespace MemoryBridge.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException+=OnFailure;
        var window=new Desk();
        MainWindow=window;
        window.Show();
    }
    void OnFailure(object sender,DispatcherUnhandledExceptionEventArgs args)
    {
        if(MainWindow is not Desk view)return;
        args.Handled=true;
        view.Tell(args.Exception is UserNotice note ? note.Message : "操作未完成，请按 F5 刷新后再试。",true);
#if CHECK_UI
        view.CheckFailure(args.Exception);
#endif
    }
}
