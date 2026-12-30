<div align="center">

# 记忆之桥（MemoryBridge）

**一款在 Windows 本地保存卡片、按权限向 AI 客户端提供共享记忆的工具。**

[English](README.md) · [简体中文](README.zh-CN.md) · [更新日志](CHANGELOG.md) · [安全说明](SECURITY.md) · [参与贡献](CONTRIBUTING.md)

</div>

---

![记忆之桥界面演示（虚构数据）](docs/MemoryBridge-UI.png)

## 为什么做记忆之桥？

在多个 AI 客户端（例如 **Codex**、**Antigravity**、**DeepSeek**）之间切换时，每次都要重复交代设计规范、个人偏好和项目最新进度，既打断思路，又容易把整段聊天都丢给云端。

**记忆之桥**在本机保存和检索资料。个人卡片箱与共享记忆分开存放。

1. **桌面个人记忆卡片箱（Windows WPF）**：简洁清晰的卡片管理界面，支持版本历史、冲突对照、副本预览复制（不改原卡）、右键快捷菜单、随身浮窗（`Ctrl + Shift + K`）、一次性引导、安静的 `F1` 使用指南和口令加密备份。
2. **跨客户端共享记忆引擎（`sync/`）** 根据授权记录偏好、决定和项目进展，并向接入的客户端返回相关片段。

> **接入前请留意**　外部客户端可能把收到的片段随对话发往模型服务商。请先检查客户端设置。仅使用个人卡片箱时，无需接入 AI 客户端。

> **独立可用**：不接任何外部 AI 客户端、不装任何配套工具，也可以完整使用本地桌面卡片箱。

## 核心特性

- **本机存储**　默认数据文件未加密，同一 Windows 用户下的其他程序可能读取。加密备份只覆盖个人卡片箱。过滤器会识别常见敏感信息，但仍可能漏检。请勿把密钥或私人资料放入共享输入。
- **更精准的检索**：支持 2 字中文实词、短缩写（如 `UI`、`PDF`、`300dpi`）、版本号、轻量同义词对齐、IDF 稀有度权重、时间新近度优先、弱相关过滤与去重。
- **全项目进展自动同步与覆盖**：聊天里提到任意项目的明确进展会自动按项目覆盖更新最新进度；`release.py --register` 会自动读取 `CHANGES.md` 同步「版本 + 改动摘要 + 测试结果」，无需手动发交接棒。
- **自动判断记录**　未存为共享记忆的普通消息也可能留下最多 150 字的本地预览。日志最多保留 200 条，打开数据库时清理超过 7 天的记录。可在「共享与授权 → 自动判断」单独清空日志。忘记已存记录无法撤回已交给外部客户端的副本。
- **中途断点接力（`memory_checkpoint`）**：开工自动记起点，遇到额度耗尽、限流、报错或取消自动封存中断现场（绝不默默清空），并在「多智能体共享」页直观显示「已做到 / 还剩 / 下一步」，支持一键标为已完成或清除。
- **本地容量与用量可视化卡片**：在「设置」页展示 100% 真实的 SQLite 占用、智能体/日志/短期记忆规则上限，以及近 24 小时自动判断分布条（不抓取外部账号账单）。
- **界面中英文实时切换（`简体中文 / English`）**：切换即生效并记住选择，不改动你的卡片正文。
- **干净顺手的桌面交互**：「检查更新」与「自动同步本机项目进度」统一收进左侧 **「设置」** 页，右上角标题栏清爽简洁；按钮框框改为悬停跟随鼠标、点完不残留焦点框，卡片则保留选中紫色边框。

## 环境要求

- **Windows 10 / 11 (x64)**
- **.NET 10 SDK / Desktop Runtime**
- **Python 3.11+（推荐 3.12）**

## 快速上手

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

所有测试均在隔离临时目录内运行，不会触碰你的个人数据：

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
python -I -B -X utf8 sync\test_review_guards.py

# 卡片存储测试（16 项）
python -B -m unittest -v cabinet.tests.test_store

# 桌面 UI 自动化校验（91 项，Windows）
.\verify-ui.ps1
```

## 可选：接入任意 AI 智能体（MCP Server & Hook）

记忆之桥可完全独立使用，也提供 **两种零依赖** 方式接入任意 AI 客户端：

### 方式一：标准 MCP Server（推荐，一键挂载 Claude Desktop / Cursor / Windsurf / Cline）

打开 **「共享与授权 → 添加智能体」**，选好预设模板和读写权限，直接点击 **「复制 JSON」** 粘进客户端 MCP 配置即可（提供 `memory_search`、`memory_save`、`memory_checkpoint`、`memory_projects`、`memory_status` 五个本地工具）。

完整图文说明：[docs/MCP接入说明.md](docs/MCP接入说明.md)。

### 方式二：通用 CLI Hook

```text
python -I -B -X utf8 sync/bridge.py agent <id> <prompt|answer>
```

无需修改任何源码，通过环境变量即可自由配置：

| 变量 | 说明 | 默认值 |
| :--- | :--- | :--- |
| `MB_PYTHON` | Python 可执行文件路径 | 自动从 `PATH` 查找 |
| `MB_HOOK_TOOLS` | 已部署的 Hook 脚本目录 | `%LOCALAPPDATA%\MemoryBridge\Hooks` |
| `MB_PROJECT_ROOT` | 本地新版检查与自动同步根目录 | `%USERPROFILE%\MemoryBridge\workspace` |
| `MB_PILOT_REL` | 交接单相对路径（相对于用户目录） | `MemoryBridge/workspace` |
| `MB_NAME_CODEX` / `MB_NAME_ANTIGRAVITY` / `MB_NAME_DSH` | 客户端显示名 | `Codex` / `Antigravity` / `DeepSeek` |

## 许可协议

本项目采用 [MIT 协议](LICENSE) 开源。敏感词与凭据扫描基础模块（`sync/core/secret_patterns.py`、`sync/core/language_resources.py`、`sync/prompts/credentials.json`）复用自 MIT 开源项目 [`scope-recall/scope-recall-hermes`](https://github.com/scope-recall/scope-recall-hermes)，完整版权与第三方组件声明见 [`sync/LICENSE-ScopeRecall`](sync/LICENSE-ScopeRecall) 与 [`notices/ThirdParty.txt`](notices/ThirdParty.txt)。

## 协作致谢

本项目由作者主导设计、测试与维护，开发过程中与 **Codex**、**Gemini (Antigravity)**、**DeepSeek** 及 **GitHub Copilot** 协作完成。
