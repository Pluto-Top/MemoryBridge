using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

internal static class Launcher
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int MessageBox(IntPtr window,string message,string title,uint options);
    private static IEnumerable<string> Interpreters()
    {
        var custom=Environment.GetEnvironmentVariable("MB_PYTHON");
        if(!string.IsNullOrWhiteSpace(custom)) yield return custom;
        var pathEnv=Environment.GetEnvironmentVariable("PATH")??"";
        foreach(var dir in pathEnv.Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries))
            yield return Path.Combine(dir.Trim(),"pythonw.exe");
        var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var dir in new[]{Path.Combine(home, @"AppData\Local\Programs\Python\Python312"),
                                   Path.Combine(home, @"AppData\Local\Programs\Python\Python313"),
                                   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Python312")})
            yield return Path.Combine(dir,"pythonw.exe");
        if (!OperatingSystem.IsWindows()) yield break;
        foreach (var hive in new[]{Registry.CurrentUser,Registry.LocalMachine})
        {
            using var key=hive.OpenSubKey(@"SOFTWARE\Python\PythonCore\3.12\InstallPath");
            if(key?.GetValue(null) is string path && Path.IsPathFullyQualified(path))
                yield return Path.Combine(path,"pythonw.exe");
        }
    }

    public static int Main()
    {
        try
        {
            var dir=AppContext.BaseDirectory;
            var main=Path.Combine(dir,"start.py");
            if (!File.Exists(main) || !File.Exists(Path.Combine(dir,"runtime","MemoryBridge.Cabinet.exe")))
                throw new FileNotFoundException();
            var python=Interpreters().FirstOrDefault(File.Exists);
            if(python == null)
            {
                MessageBox(IntPtr.Zero,"请先安装 64 位 Python 3.12 并勾选 Tcl/Tk。","记忆之桥",16);
                return 2;
            }
            var options=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=dir};
            foreach(var arg in new[]{"-I","-B","-X","utf8",main}) options.ArgumentList.Add(arg);
            using var child=Process.Start(options)!;
            if(child.WaitForExit(3000) && child.ExitCode!=0 && child.ExitCode!=12)
                throw new InvalidOperationException();
            return 0;
        }
        catch
        {
            MessageBox(IntPtr.Zero,"无法启动。请完整解压文件夹，并检查 Python 3.12 和 Tcl/Tk。","记忆之桥",16);
            return 1;
        }
    }
}
