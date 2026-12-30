using System.IO;

namespace MemoryBridge.Desktop;

internal static class L
{
    internal static string Code { get; private set; } = "zh";
    internal static bool En => Code == "en";
    static string MarkerPath => Path.Combine(Service.DataPath, "ui-language.txt");

    internal static void Load()
    {
        try
        {
            if (File.Exists(MarkerPath))
            {
                var v = File.ReadAllText(MarkerPath).Trim().ToLowerInvariant();
                Code = v is "en" ? "en" : "zh";
            }
            else Code = "zh";
        }
        catch { Code = "zh"; }
    }

    internal static void Set(string code)
    {
        Code = code == "en" ? "en" : "zh";
        try
        {
            Directory.CreateDirectory(Service.DataPath);
            File.WriteAllText(MarkerPath, Code);
        }
        catch { }
    }

    internal static string T(string zh, string en) => En ? en : zh;

    internal static string Nav(string key) => !En ? key : key switch
    {
        "关于我" => "About Me",
        "收藏夹" => "Collections",
        "待确认" => "Pending",
        "有冲突" => "Conflicts",
        "已作废" => "Archived",
        "共享与授权" => "Sharing",
        "操作历史" => "History",
        "工具与备份" => "Tools & Backup",
        "设置" => "Settings",
        "使用指南" => "Guide",
        _ => key
    };

    internal static string Filter(string key) => !En ? key : key switch
    {
        "全部" => "All",
        "已确认" => "Confirmed",
        "待确认" => "Pending",
        _ => key
    };

    internal static string Sort(string key) => !En ? key : key switch
    {
        "按更新时间" => "Newest",
        "按最早更新" => "Oldest",
        "按名称排序" => "Name",
        "按类别排序" => "Category",
        _ => key
    };
}
