<div align="center">

# 记忆之桥（MemoryBridge）

**换个 AI，从上次保存的进度接着做。**

[![下载 Windows x64 免安装版 v0.5.20](docs/windows-x64.svg)](https://github.com/Pluto-Top/MemoryBridge/releases/download/v0.5.20/MemoryBridge-v0.5.20-Windows-x64.zip)

[发行说明与校验文件](https://github.com/Pluto-Top/MemoryBridge/releases/tag/v0.5.20) · [更新日志](CHANGELOG.md) · [English](README.md) · [接入智能体](docs/MCP接入说明.md) · [开发路线图](#开发路线图) · [MIT 许可](LICENSE)

</div>

记忆之桥在 Windows 本机保存项目决定和进度。你能分别指定哪些智能体可以读取或更新共享记录。个人卡片独立存放。记忆之桥无需云端数据库或 API 密钥，接入的 AI 客户端可能另有要求。

## 直接使用免安装版

1. [下载 Windows x64 压缩包](https://github.com/Pluto-Top/MemoryBridge/releases/download/v0.5.20/MemoryBridge-v0.5.20-Windows-x64.zip)（约 83.8 MiB）。程序尚未签名，运行前请按 [SHA256SUMS.txt](https://github.com/Pluto-Top/MemoryBridge/releases/download/v0.5.20/SHA256SUMS.txt) 核对压缩包的 SHA-256。
2. 选择「全部解压」，保留所有子文件夹，双击 **`记忆之桥.exe`**。压缩包已包含 Python 和 .NET。
3. 可以直接使用个人卡片箱。需要共享时，再按[接入说明](docs/MCP接入说明.md)配置智能体。先核对读写权限，外部客户端可能将收到的片段发送给模型服务商。

移动解压目录后，请更新客户端里的路径。删除程序文件夹后，数据仍保留在 `%LOCALAPPDATA%\MemoryBridge`。详见[隐私与存储](#隐私与存储)。

## 一张海报，三个智能体接力

![Atlas 海报接力示意。Codex 保存排版进度，Antigravity 更新配色，DeepSeek 读到仍需核对的印刷尺寸。](docs/handoff-zh.gif)

Codex 记录排版已完成。Antigravity 接着配色，把「A3 印刷尺寸尚未核实」留在断点里。动图最后一帧由 DeepSeek 读到这条记录；展开下方实机面板，可以看到它进一步把下一步更新为「索取打印样张」。它们交接的是几行进度，海报源文件仍留在项目目录。

<details>
<summary><strong>查看 Windows 实机面板与本地复现步骤</strong></summary>

![Windows 实机共享面板依次显示三个智能体写入的断点，保留未验证事项和下一步。](docs/windows-zh.gif)

Atlas 海报是虚构示例。这里展示的是 Windows 上 v0.5.19 测试构建的真实 WPF 面板。脚本在独立测试库中用三个智能体标识调用本地 MCP 服务，未登录第三方客户端，也没有调用模型。

下载仓库源码后，在根目录使用 Python 3.11 或更高版本运行[接力示例](examples/handoff.py)。脚本使用临时目录，逐次核对读回的下一步，无需打开桌面程序。

```powershell
python -I -B -X utf8 examples\handoff.py
```

</details>

**突然中断能恢复到哪一步？** 断点可以记录已完成、剩余、未验证和下一步。支持中断回调的客户端可以报告中断。如果客户端直接退出，没有发出事件，就只能接续已保存的内容。建议在关键节点调用 `memory_checkpoint`，换端后用 `memory_projects` 查看 `checkpoints`。

## 智能体兼容性

| 客户端 | Windows 上的核验范围 | 何时记录进度 |
| --- | --- | --- |
| Codex | 已用样例事件测试提问和结束处理 | `UserPromptSubmit` 可记录开工，配对的 `Stop` 可回传最终答复。 |
| Antigravity | 已测试 `PreInvocation` 处理 | 这个回调只发生在调用前。若已配置 MCP，可主动补存成果。 |
| DeepSeek Harness | 已用样例输入测试本地 `dsh` 适配器 | 集成端需要回传 `prompt` 和 `answer` 事件。 |
| GitHub Copilot CLI | 已按 Copilot 配置验证 MCP 服务握手 | 客户端调用写入工具后才会保存。 |
| Claude Code、Cursor、Gemini CLI、Cline | 已提供桌面预设，尚未逐一验证客户端会话 | 配置后先调用 `memory_status` 检查权限。 |
| Claude Desktop、Windsurf | 接入说明含配置示例，尚未逐一验证客户端会话 | 配置后先调用 `memory_status` 检查权限。 |

以上核验针对记忆之桥一侧。不同客户端版本提供的事件可能不同。配置和排错方法见 [MCP 与 Hook 接入说明](docs/MCP接入说明.md)。

## 个人记忆卡片箱

![使用虚构卡片的记忆之桥桌面界面](docs/MemoryBridge-UI.png)

个人卡片与共享记录分开存放。可以查看历史版本、对照冲突、预览副本，也可以为个人卡片箱创建加密备份。

## 项目进度如何更新

- **检索**支持中文短词、技术缩写和版本号。引擎在本机按相关性排序、去重，再提供命中的片段。
- **项目更新**可以覆盖上一次进度，同时保留独立记录的设计决定。自动识别受客户端事件限制，目前更适合明确写出项目名的中文汇报。
- **版本简报**可通过 `release.py --register` 登记。开启本机自动同步后，接入端在下次查询时可读取摘要。
- **记录管理**支持查看保存和跳过的原因、暂停共享，以及单独修改每个智能体的读写权限。

## 开发路线图

以下是待评估的方向，顺序会根据测试和反馈调整，暂未包含在 v0.5.20 中。

- **客户端实测**。从 Codex 和 Copilot CLI 开始，记录客户端版本和保存、中断、接续的完整验证结果。
- **中英文断点**。补齐英文状态标签，增加英文完成句式的识别测试。
- **免安装体验**。在第二台全新 Windows 电脑上复测，改进移动目录后的路径修复提示。

欢迎用虚构数据和客户端版本[反馈可复现的问题](https://github.com/Pluto-Top/MemoryBridge/issues)。敏感问题请参阅[安全说明](SECURITY.md)。

## 从源码构建

开发环境为 Windows 10 或 11 x64、.NET 10 SDK 和 Python 3.11 以上版本（推荐 3.12）。如需复现免安装包，请查看[免安装版源码包](https://github.com/Pluto-Top/MemoryBridge/releases/download/v0.5.20/MemoryBridge-v0.5.20-portable-source.zip)内的 `BUILD-Portable.md`。

```powershell
# 1. 克隆仓库
git clone https://github.com/Pluto-Top/MemoryBridge.git
cd MemoryBridge

# 2. 构建卡片箱服务与桌面端
.\build.ps1

# 3. 启动桌面端
.\记忆之桥.exe
```

## 自动化测试

构建后可在仓库根目录运行以下检查。完整回归列表见 [Windows CI](.github/workflows/ci.yml)。

```powershell
# 共享引擎测试（30 项）
python -I -B -X utf8 sync\test_bridge.py

# 阶段接力与中途断点测试（15 + 11 项）
python -I -B -X utf8 sync\test_phase.py
python -I -B -X utf8 sync\test_checkpoint.py

# MCP 服务与首次使用集成测试（2 + 7 项）
python -I -B -X utf8 sync\test_mcp.py
python -I -B -X utf8 sync\test_first_run.py

# 专项与结案保护回归测试
python -I -B -X utf8 sync\test_review_0519.py
python -I -B -X utf8 sync\test_review_0520.py
python -I -B -X utf8 sync\test_review_guards.py

# 卡片存储测试（16 项）
python -B -m unittest -v cabinet.tests.test_store

# 桌面 UI 自动化校验（91 项，Windows）
.\verify-ui.ps1
```

## 接入与配置

[中文接入说明](docs/MCP接入说明.md) · [English guide](docs/MCP.md)

| 变量 | 说明 | 默认值 |
| :--- | :--- | :--- |
| `MB_PYTHON` | Python 可执行文件路径 | 由桌面程序自动查找 |
| `MB_HOOK_TOOLS` | 已部署的 Hook 脚本目录 | `%LOCALAPPDATA%\MemoryBridge\Hooks` |
| `MB_PROJECT_ROOT` | 本地新版检查与自动同步根目录 | `%USERPROFILE%\MemoryBridge\workspace` |
| `MB_PILOT_REL` | 交接单相对路径（相对于用户目录） | `MemoryBridge/workspace` |
| `MB_NAME_CODEX` / `MB_NAME_ANTIGRAVITY` / `MB_NAME_DSH` | 客户端显示名 | `Codex` / `Antigravity` / `DeepSeek` |

## 隐私与存储

- **双库隔离**：个人卡片箱（`%LOCALAPPDATA%\MemoryBridge\Cabinet`）与共享记忆库（`%LOCALAPPDATA%\MemoryBridge\Shared\share.sqlite3`）分开存放。默认数据文件不加密，同一 Windows 用户下的其他程序可能读取它们。加密备份（`.mbx`）仅覆盖个人卡片箱。
- **过滤与日志**：过滤器可能漏检，请勿输入密钥或私人资料。被跳过的消息也可能留下最多 150 字的本地判断预览。日志最多保留 200 条，打开数据库时清理超过 7 天的记录。可在「自动判断」中单独清空。
- **暂停与遗忘**：暂停会停止自动记录和召回。忘记已存记录无法撤回其他客户端已经收到的副本。

完整边界与漏洞反馈方式见 [SECURITY.md](SECURITY.md)。

## 项目结构

```text
MemoryBridge/
├── desktop/          # Windows WPF 桌面端界面（卡片箱、共享与授权、设置、更新、指南与引导）
├── cabinet/          # 本地卡片箱引擎（.NET 10）+ Python 客户端与存储测试
├── sync/             # 本机跨客户端共享记忆引擎、规则、部署与测试
├── docs/             # 中英文接入说明、示意图与 Windows 实机面板截图
├── examples/         # 使用临时数据库的可复现三身份 MCP 接力示例
├── notices/          # 第三方许可声明（Apache-2.0、MIT）
├── .github/          # CI 工作流与 Issue 模板
├── build.ps1         # 发行构建脚本（卡片箱 + 桌面端）
├── verify-ui.ps1     # 桌面端 UI 自动化校验脚本（91 项）
└── release.py        # 本地版本登记与更新摘要自动同步脚本
```

## 许可协议

本项目采用 [MIT 协议](LICENSE) 开源。敏感词与凭据扫描基础模块（`sync/core/secret_patterns.py`、`sync/core/language_resources.py`、`sync/prompts/credentials.json`）复用自 MIT 开源项目 [`scope-recall/scope-recall-hermes`](https://github.com/scope-recall/scope-recall-hermes)，完整版权与第三方组件声明见 [`sync/LICENSE-ScopeRecall`](sync/LICENSE-ScopeRecall) 与 [`notices/ThirdParty.txt`](notices/ThirdParty.txt)。

## 协作致谢

本项目由作者主导设计、测试与维护，开发过程中与 **Codex**、**Gemini (Antigravity)**、**DeepSeek** 及 **GitHub Copilot** 协作完成。
