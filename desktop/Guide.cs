using System.Windows;
using System.Windows.Controls;
using static MemoryBridge.Desktop.V;
using static MemoryBridge.Desktop.Fields;

namespace MemoryBridge.Desktop;

internal sealed partial class Desk
{
    string guideTab = "all";
    void Guide(string? tab = null)
    {
        if (tab != null) guideTab = tab;
        var entries = new (string group, string icon, string title, string body, string sample)[]
        {
            ("ops", "refresh", "在设置里检查更新",
                "打开左侧「设置 → 检查更新」，不再占用主窗口右上角。这里分别显示桌面程序和共享引擎的版本。本机发布的新桌面版可单独切换，原目录会保留。",
                "引擎更新前先结束相关对话并退出已接入的 AI 客户端。点击「备份并更新」，确认后会备份旧引擎，再检查更新结果。"),
            ("ops", "plus", "添加与管理其他 AI 智能体",
                "打开左侧「共享与授权」→ 右上角「添加智能体」，可选常用模板（Claude Code、GitHub Copilot、Cursor、Gemini CLI、Cline）或自定义标识与显示名，并生成一键复制的通用 Hook 命令与 MCP JSON 配置。",
                "每个智能体都有独立总开关及「允许读取」「允许自动记入」权限。右击智能体卡片可编辑、复制命令/MCP配置、启停或移除；移除自定义智能体不会删除它之前贡献的历史记忆。"),
            ("ops", "group", "MCP 一键挂载（Claude / Copilot / Cursor 等）",
                "记忆之桥自带零依赖的本地 MCP Server（sync/mcp_server.py），支持 Claude Desktop、Claude Code、GitHub Copilot（本机版）、Cursor、Windsurf、Gemini CLI、Codex CLI（TOML）、Cline 等。",
                "各客户端配置文件路径与键名均已核对（如 VS Code 旧版 .vscode/mcp.json 用 servers，Codex 用 config.toml），完整速查见 docs/MCP接入说明.md。"),
            ("ops", "settings", "切换界面语言（简体中文 / English）",
                "打开左侧「设置 → 外观与语言」，点击「简体中文」或「English」即可实时切换主窗口与设置页语言，无需重启，选择会自动保存在本机。",
                "卡片正文和共享记录内容保持原文，不会被自动翻译改动。"),
            ("ops", "edit", "右键卡片，快捷管理",
                "在任意卡片上点右键，会弹出贴近鼠标的小菜单：编辑、预览与复制、确认内容、查看历史、调整共享范围；下方分隔线后是「移到已作废」（可恢复）和「彻底删除所有版本」（二次确认，防误删）。",
                "多智能体共享页里的「共享记录」和「自动判断」卡片也都支持右键。"),
            ("ops", "copy", "预览与复制（不改原卡）",
                "点「预览与复制」会在副本里修改文字（还能一键去掉标题），复制后原卡片和历史版本完全不变，适合发给不同聊天窗口前微调。",
                "快捷键：Ctrl + Enter 打开当前卡片的预览。"),
            ("ops", "void", "已作废 vs 彻底删除",
                "「移到已作废」只是收起并停止共享，随时能恢复为待确认；「彻底删除所有版本」会抹掉本机所有版本，需要两次确认且无法找回。",
                "不确定以后还要不要用时，先移到已作废最稳。"),
            ("ops", "dispute", "冲突对照与历史版本",
                "发现两条说法打架时，点「更多操作 → 与另一张卡片对照」标为冲突，两张卡都会先暂停共享，等你决定保留哪一张。右上角「历史版本」能翻看每次修改前的旧内容。",
                ""),
            ("auto", "group", "哪些话会自动安静记入？",
                "不用刻意喊「帮我记住」。在已接入的 AI 客户端（如 Codex、Antigravity、DeepSeek）的正常对话里，本地规则会给每句话打分，自动记下值得复用的信息，且不会打断对话：",
                "• 设计规范：主视觉字体统一用思源黑体，背景保持暖米白 #FAF7F2\n• 决定/改口：晴枫纸鸢的配色改成青竹绿\n• 长期偏好：我平时画插画习惯先铺大色块\n• 计划/截止：下周二交展板初稿\n• 明确进度：我已经完成了主视觉第一版排版"),
            ("auto", "group", "中途断点接力（额度耗尽也不丢现场）",
                "开始明确项目任务时会自动留一份轻量「进行中」断点；如果遇到额度耗尽、报错或取消，会自动封存为「已中断」断点，绝不默默清空现场。智能体还可通过 MCP 工具 memory_checkpoint（或命令行 bridge.py checkpoint）边做边存：已做到、还剩什么、下一步做什么。",
                "换个智能体问「继续做某项目」时，断点接力会置顶显示；在「共享与授权」里可一键「标为已完成」（转为正式阶段进展）或「清除断点」。"),
            ("auto", "group", "换个客户端继续做项目",
                "说「接着做星夜海报」。如果客户端能回传这一轮的最终回复，明确的完成项、实测结果和下一步会记为成员自述。下次按项目名接手就能看到。只提供提问的客户端可同步已配置的项目简报。",
                "在「共享与授权 → 自动判断」查看记录。关闭「设置 → 自动同步本机项目进度」可停止保存阶段报告和同步简报。要暂停所有自动共享，请使用「暂停共享」。"),
            ("auto", "clock", "哪些话会自动跳过？",
                "提问（包括没有问号的「知不知道」「有没有」）、日常寒暄（好的/收到/谢谢）、不确定或假设语气、和已有内容重复的句子，以及太短的内容都会自动跳过，不往共享库里塞垃圾。",
                "心情类记录保留 24 小时，闲聊趣事保留 7 天，过期自动清理。"),
            ("auto", "refresh", "改口会自动覆盖旧值",
                "当你用同一对象和属性明确改口（例如从「配色用月白蓝」改成「配色改成青竹绿」），程序会自动替换旧值，并在判断日志里标成「已更新」。",
                ""),
            ("check", "log", "随时查「记了什么 / 没记什么」",
                "平时完全安静运行，但有两条随时可查的路：\n1. 桌面端点左侧「共享与授权」→ 切到「自动判断」，能按「全部 / 已记入 / 未记入」看每条结果、原因和重要度。\n2. 聊天里直接问「刚才记了什么？」或「什么没记？」，仅汇总本入口近 24 小时的判断次数和有效类别，聊天回执不含原文。",
                "自动判断日志只保留最近 7 天、最多 200 条。"),
            ("check", "plus", "误记一键忘记，漏记一键补记",
                "在「自动判断」列表里：觉得不该记的，直接点「忘记」从共享库删除，并隐藏对应判断记录的原文。没记但你觉得重要的（只要没触发隐私拦截），直接点「补记」存为本人确认的共享记忆。",
                "点「清空日志」只清理判断记录，不会删掉已经保存的共享内容。"),
            ("safe", "shield", "隐私与「不共享」拦截",
                "句子里带上「不共享」「别记录」「仅本地」，或者包含密码、验证码、手机号、网址、邮箱等敏感特征时，程序会直接拦截：既不写入、也不查找、更不会在判断日志里留存原文。",
                "含隐私拦截的条目不能点「补记」，防止误存。"),
            ("safe", "lock", "私人卡片箱 vs 多智能体共享",
                "「关于我 / 收藏夹」里的私人卡片箱和「多智能体共享」是两套独立存储。私人卡片默认仅自己可见；只有你在「共享与授权 → 本机练习」里手动授权过的练习对象才会试查。暂停共享会停掉后续自动读写，不影响手动查看和修改。",
                "工具与备份里的加密备份仅含私人卡片箱，不含多智能体共享库。"),
            ("keys", "quick", "常用快捷键一览",
                "Ctrl + N：新建卡片\nCtrl + Shift + M：收藏原文\nCtrl + K：搜索当前分类\nCtrl + E：编辑当前卡片\nCtrl + Enter：预览复制 / 保存编辑\nCtrl + Shift + K：打开或收起随身浮窗\nF5：刷新卡片列表\nF1：翻开这本使用指南\nEsc：返回或关闭小弹窗",
                "快捷键只在记忆之桥窗口内生效（随身浮窗快捷键可在工具页设置）。")
        };
        var cats = new (string key, string label)[]
        {
            ("all", "全部"), ("ops", "卡片操作"), ("auto", "自动记入配方"), ("check", "查询与修正"), ("safe", "隐私与安全"), ("keys", "快捷键")
        };

        var searchBox = TextField();
        var cardsCol = Col();
        var pills = H();
        var hintCount = T("", 12.5, Gray);

        void Paint()
        {
            pills.Children.Clear();
            foreach (var (key, label) in cats)
            {
                var b = Btn(label, () => { guideTab = key; Paint(); }, "", guideTab == key ? "purple" : "outline");
                b.Tag = "pill"; b.MinHeight = 32; b.Padding = new Thickness(13, 4, 13, 4);
                pills.Put(b.Gap(0, 0, 7));
            }
            var q = searchBox.Text.Trim();
            cardsCol.Children.Clear();
            var shownList = entries.Where(e =>
                (guideTab == "all" || e.group == guideTab) &&
                (q == "" || (e.title + e.body + e.sample).Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
            hintCount.Text = q == "" ? $"共 {shownList.Count} 条说明 · 平时安静待在这里，需要时再翻" : $"找到 {shownList.Count} 条与「{q}」相关的说明";
            if (shownList.Count == 0)
            {
                cardsCol.Put(InfoBox("没找到匹配的词，换个简单关键词试试（比如：删除、右键、配色、不共享、快捷键）。", "find"));
                return;
            }
            foreach (var e in shownList)
            {
                var catLabel = cats.First(c => c.key == e.group).label;
                var top = new DockPanel();
                top.Docked(Chip(catLabel, e.icon, Soft, Purple, true).Gap(0, 0, 9), Dock.Left);
                top.Put(T(e.title, 15.5, Ink, true, true));
                var card = Col(top, T(e.body, 14, Ink, false, true).Gap(0, 9));
                if (e.sample != "")
                    card.Put(Box(T(e.sample, 13, "#564587", false, true), V.Page, 8, Line, 12, 8).Gap(0, 10));
                cardsCol.Put(Box(card, White, 11, Line, 15, 13).Gap(0, 0, 1, 10));
            }
        }

        searchBox.TextChanged += (_, _) => Paint();
        var body = Col(
            InfoBox("像游戏说明书一样，平时安安静静躺在这里不弹通知。想查「配方」、右键操作或快捷键时再点开看。", "book").Gap(0, 0, 0, 14),
            Field("搜索指南（比如：删除、自动、配色、不共享、快捷键）", searchBox).Gap(0, 0, 0, 12),
            new ScrollViewer { Content = pills, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }.Gap(0, 0, 0, 8),
            hintCount.Gap(0, 2, 0, 10),
            cardsCol);
        Paint();
        Pane("使用指南", body, null, [Btn("清空搜索", () => { searchBox.Clear(); guideTab = "all"; Paint(); }, "refresh", "muted")], Return, "使用指南");
    }
}
