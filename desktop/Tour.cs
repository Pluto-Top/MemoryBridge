using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using static MemoryBridge.Desktop.V;
using static MemoryBridge.Desktop.Fields;

namespace MemoryBridge.Desktop;

internal sealed partial class Desk
{
    static string TourMarkerPath => Path.Combine(Service.DataPath, "ui-tour-done.flag");
    static bool ShouldShowTour() => !File.Exists(TourMarkerPath);
    static void MarkTourDone()
    {
        try
        {
            Directory.CreateDirectory(Service.DataPath);
            File.WriteAllText(TourMarkerPath, DateTimeOffset.Now.ToString("o"));
        }
        catch { }
    }
    void ShowTour(int step = 0)
    {
        var steps = new (string icon, string tag, string heading, string desc, string tip)[]
        {
            ("memory", "第 1 步 · 欢迎使用", "欢迎来到记忆之桥",
                "这是你的本机记忆卡片箱，同时管理多个 AI 客户端（如 Codex / Antigravity / DeepSeek）之间的自动共享记忆。所有数据都存放在你的电脑里。",
                "不用一次看完，随时点右上角「跳过教程」或按 Esc 就能直接开始用。"),
            ("edit", "第 2 步 · 快捷操作", "右击卡片，就能直接管理",
                "在任意一张卡片上点右键，会弹出小菜单：编辑卡片、预览与复制、确认内容、查看历史、移到已作废或彻底删除。",
                "「共享记录」「自动判断」和智能体卡片也都支持右键快捷操作。"),
            ("plus", "第 3 步 · 自由接入", "随时添加其他 AI 智能体",
                "点左侧「共享与授权」→ 右上角「添加智能体」，可选 Claude Code、Cursor、Gemini CLI、Cline 模板或自定义，一键复制 Hook 命令或 MCP JSON 配置。",
                "每个智能体都能独立开关启停、控制「读取 / 自动记入」权限；MCP 支持 Claude Desktop、Cursor 等直接挂载，移除不会删掉历史记忆。"),
            ("group", "第 4 步 · 自动记入", "不用特意说「帮我记下来」",
                "平时聊天提到的设计规范、决定改口、长期偏好和各项目进展，程序会在本地安静打分并自动记入；登记新版后也会自动同步版本与改动摘要。",
                "含「不共享」、密码、手机号等敏感内容会被自动拦截，且绝不留存原文。"),
            ("log", "第 5 步 · 透明可控", "随时可查，也可在设置里切换语言",
                "点「共享与授权」→「自动判断」查看明细，误记可一键「忘记」，漏记可一键「补记」。「设置」里还能检查更新和切换「简体中文 / English」。",
                "这份教程只会第一次打开时出现；之后随时点左侧「使用指南」或按 F1 查阅。")
        };
        step = Math.Clamp(step, 0, steps.Length - 1);
        var (icon, tag, heading, desc, tip) = steps[step];
        void Finish() { MarkTourDone(); Dismiss(); }

        var dots = H();
        for (int i = 0; i < steps.Length; i++)
        {
            bool cur = i == step;
            var dot = Box(null, cur ? Purple : "#DDD8EE", 4);
            dot.Width = cur ? 22 : 7; dot.Height = 7;
            dots.Put(dot.Gap(0, 0, 6));
        }

        var head = new DockPanel();
        head.Docked(Btn("跳过教程", Finish, "", "muted"), Dock.Right);
        head.Put(Chip(tag, icon, Soft, Purple, true));

        var footer = new DockPanel();
        var rightBtns = H();
        if (step > 0) rightBtns.Put(Btn("上一步", () => ShowTour(step - 1), "left", "outline").Gap(0, 0, 8));
        if (step < steps.Length - 1)
            rightBtns.Put(Btn("下一步", () => ShowTour(step + 1), "", "primary"));
        else
            rightBtns.Put(Btn("开始使用", Finish, "check", "primary"));
        footer.Docked(rightBtns, Dock.Right);
        footer.Put(dots);

        var card = Col(
            head,
            T(heading, 22, Ink, true, true).Gap(0, 18, 0, 10),
            T(desc, 14.5, Ink, false, true).Gap(0, 0, 0, 14),
            InfoBox(tip, icon).Gap(0, 0, 0, 22),
            footer);
        Overlay(card);
        if (veil.Child is Border b) b.Width = Math.Min(470, Math.Max(360, ActualWidth - 80));
    }
    void CardMenu(JsonObject r, Point at)
    {
        var options = new List<UIElement>();
        if (!r.Retired() && !r.Disputed())
        {
            if (r.Quote())
            {
                options.Add(Choice("摘取一句", () => Extract(r), "note"));
                options.Add(Choice("整理成独立卡片", () => Edit(null, false, r), "edit"));
                options.Add(Choice("预览与复制", () => Run(() => Preview(r)), "copy"));
                options.Add(Choice("更正来源与归属", () => Edit(r, true), "note"));
            }
            else
            {
                options.Add(Choice("编辑卡片", () => Edit(r, false), "edit"));
                options.Add(Choice("预览与复制", () => Run(() => Preview(r)), "copy"));
                if (r.State() == "待确认" && r.S("subject") != "unknown")
                    options.Add(Choice("确认内容", () => Confirm(r), "check"));
                options.Add(Choice("历史版本", () => Run(() => Versions(r, r.N("version"))), "versions"));
                bool grant = r.S("sharing_scope") == "private";
                options.Add(Choice(grant ? "允许授权共享" : "改为仅自己可见", () => Scope(r, grant), grant ? "open" : "lock"));
                options.Add(Rule().Gap(2, 5, 2, 5));
                options.Add(Choice("移到已作废", () => Lifecycle(r), "void", true).Gap(0, 0, 0, 4));
            }
            if (r.Quote()) options.Add(Rule().Gap(2, 5, 2, 5));
            options.Add(Choice("彻底删除所有版本", () => Run(() => Purge(r)), "void", true));
        }
        else if (r.Disputed())
        {
            options.Add(Choice("对照并处理", () => Run(() => Compare(r)), "dispute"));
            options.Add(Choice("历史版本", () => Run(() => Versions(r, r.N("version"))), "versions"));
        }
        else
        {
            options.Add(Choice("恢复为待确认", () => Lifecycle(r), "refresh"));
            options.Add(Rule().Gap(2, 5, 2, 5));
            options.Add(Choice("彻底删除所有版本", () => Run(() => Purge(r)), "void", true));
        }
        MenuAt(Short(r.Caption(), 14), at, options.ToArray());
    }
    void CopyPlain(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
#if CHECK_UI
        if (testRoot != "") { checkCopy = text; Tell("已复制内容"); return; }
#endif
        try { Clipboard.SetText(text); Tell("已复制内容"); }
        catch { Tell("剪贴板正忙，请稍后再试。", true); }
    }
}
