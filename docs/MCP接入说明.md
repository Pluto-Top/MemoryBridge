# 记忆之桥 · 主流 AI 智能体接入说明书（MCP & Hook）

[English guide](MCP.md) · [兼容性与验证范围](../README.zh-CN.md#智能体兼容性) · [Windows 免安装版](https://github.com/Pluto-Top/MemoryBridge/releases/tag/v0.5.21)

记忆之桥提供本机 MCP 服务（`sync/mcp_server.py`），通过标准输入输出交换 JSON 消息。只用个人卡片箱时不需要接入客户端。

免安装版已内置 Python。建议先在应用中复制配置，保留实际的 Python 和脚本路径，再按客户端要求调整格式。以下示例假设你将免安装版解压在 `D:/Apps/MemoryBridge`，手动配置时请替换为你的实际解压目录（源码版可使用 Python 3.11 或更高版本）。请合并已有配置，避免覆盖其他服务。移动目录后需重新设置路径。

## 第一步：先在记忆之桥里登记智能体并设权限

1. 打开 **记忆之桥** → 左侧 **「共享与授权」** → 右上角 **「添加智能体」**。
2. 点击常用模板（`Claude Code` / `GitHub Copilot` / `Cursor` / `Gemini CLI` / `Cline`）或自定义唯一标识与名称。
3. 勾选权限（随时可改，立刻生效）：
   - **启用此智能体**：关闭后彻底不读不写。
   - **允许读取共享记忆**：能否查询记忆与项目进度。
   - **允许自动记入对话进展**：能否保存新记忆。
4. 点 **「保存智能体」**，之后在卡片的 **「管理」** 或右键菜单里即可一键复制 Hook 命令 / MCP JSON。

---

## 第二步：核对连接

配置后重新加载 MCP 服务，调用 `memory_status`，核对 `agent`、`engine_version`、`can_read` 和 `can_write`。这一步无需写入示例记忆。每个客户端应使用单独的标识，便于独立控制权限。`--agent` 用于选择本机权限配置，不能阻止同一 Windows 用户下的其他程序直接访问本地文件。

### 客户端配置速查

不同版本的配置格式可能变化。下表列出配置入口，实测范围请查看[兼容性表](../README.zh-CN.md#智能体兼容性)。

| 智能体 | 配置文件 / 命令 | 根键名 / 格式 |
| :--- | :--- | :--- |
| **Claude Desktop** | `%APPDATA%\Claude\claude_desktop_config.json` | JSON `"mcpServers"` |
| **Claude Code (CLI)** | `claude mcp add ...`（或项目根 `.mcp.json`） | CLI / JSON `"mcpServers"` |
| **GitHub Copilot** | `%USERPROFILE%\.copilot\mcp-config.json` | JSON `"mcpServers"` |
| **VS Code 工作区** | `.vscode/mcp.json` | JSON `"servers"`（带 `"type":"stdio"`） |
| **Cursor** | `%USERPROFILE%\.cursor\mcp.json`（或项目 `.cursor/mcp.json`） | JSON `"mcpServers"` |
| **Windsurf** | `%USERPROFILE%\.codeium\windsurf\mcp_config.json` | JSON `"mcpServers"` |
| **Gemini CLI** | `%USERPROFILE%\.gemini\settings.json`（或项目 `.gemini/settings.json`） | JSON `"mcpServers"` |
| **OpenAI Codex CLI** | `%USERPROFILE%\.codex\config.toml`（或 `codex mcp add`） | TOML `[mcp_servers.memorybridge]` |
| **Cline / Roo Code** | 扩展内 MCP Servers Settings JSON | JSON `"mcpServers"` |
| **任意自定义脚本** | `sync/bridge.py agent <id> <prompt\|answer>` | JSON stdin/stdout |

---

### 1. Claude Desktop
在 Windows 上打开 `%APPDATA%\Claude\claude_desktop_config.json`，把服务配置合并到现有文件中。

```json
{
  "mcpServers": {
    "memorybridge": {
      "command": "D:/Apps/MemoryBridge/python/python.exe",
      "args": ["-I", "-B", "-X", "utf8", "D:/Apps/MemoryBridge/sync/mcp_server.py", "--agent", "claude"]
    }
  }
}
```
保存后完全重启 Claude Desktop 即可。

---

### 2. Claude Code（CLI）
在终端注册本机 MCP 服务，路径指向实际的 Python 和脚本。

```powershell
claude mcp add memorybridge -- "D:/Apps/MemoryBridge/python/python.exe" -I -B -X utf8 "D:/Apps/MemoryBridge/sync/mcp_server.py" --agent claude
```

---

### 3. GitHub Copilot（VS Code / Copilot CLI 本机版）
> 注：仅支持**本机版** GitHub Copilot；github.com 网页端云端智能体因安全与离线边界无法访问你电脑上的本地数据库。

**Copilot CLI**：
写入 **`%USERPROFILE%\.copilot\mcp-config.json`**：

```json
{
  "mcpServers": {
    "memorybridge": {
      "command": "D:/Apps/MemoryBridge/python/python.exe",
      "args": ["-I", "-B", "-X", "utf8", "D:/Apps/MemoryBridge/sync/mcp_server.py", "--agent", "copilot"]
    }
  }
}
```

**VS Code 工作区（本地 `.vscode/mcp.json`）**：
VS Code 本地 `.vscode/mcp.json` 使用 **`"servers"`** 根键并注明 `"type": "stdio"`：

```json
{
  "servers": {
    "memorybridge": {
      "type": "stdio",
      "command": "D:/Apps/MemoryBridge/python/python.exe",
      "args": ["-I", "-B", "-X", "utf8", "D:/Apps/MemoryBridge/sync/mcp_server.py", "--agent", "copilot"]
    }
  }
}
```

---

### 4. Cursor
写入 **`%USERPROFILE%\.cursor\mcp.json`**（全局）或 `<项目目录>\.cursor\mcp.json`（仅当前项目）；也可用 `Win + R` 输入 `%USERPROFILE%\.cursor` 打开：

```json
{
  "mcpServers": {
    "memorybridge": {
      "command": "D:/Apps/MemoryBridge/python/python.exe",
      "args": ["-I", "-B", "-X", "utf8", "D:/Apps/MemoryBridge/sync/mcp_server.py", "--agent", "cursor"]
    }
  }
}
```

---

### 5. Windsurf
在命令面板搜索 `Windsurf: Configure MCP Servers`，或编辑 `%USERPROFILE%\.codeium\windsurf\mcp_config.json`。

```json
{
  "mcpServers": {
    "memorybridge": {
      "command": "D:/Apps/MemoryBridge/python/python.exe",
      "args": ["-I", "-B", "-X", "utf8", "D:/Apps/MemoryBridge/sync/mcp_server.py", "--agent", "windsurf"]
    }
  }
}
```

---

### 6. Gemini CLI
写入 **`%USERPROFILE%\.gemini\settings.json`**（全局）或 `<项目目录>\.gemini\settings.json`（项目级），保存后在 Gemini CLI 内输入 `/mcp list` 即可验证：

```json
{
  "mcpServers": {
    "memorybridge": {
      "command": "D:/Apps/MemoryBridge/python/python.exe",
      "args": ["-I", "-B", "-X", "utf8", "D:/Apps/MemoryBridge/sync/mcp_server.py", "--agent", "gemini-cli"]
    }
  }
}
```

---

### 7. OpenAI Codex CLI
Codex 使用 **TOML** 格式（不是 JSON！）。可直接执行命令：

```powershell
codex mcp add memorybridge -- "D:/Apps/MemoryBridge/python/python.exe" -I -B -X utf8 "D:/Apps/MemoryBridge/sync/mcp_server.py" --agent codex
```

也可以在 `%USERPROFILE%\.codex\config.toml` 中配置同一服务。两种方法选择其一。

```toml
[mcp_servers.memorybridge]
command = "D:/Apps/MemoryBridge/python/python.exe"
args = ["-I", "-B", "-X", "utf8", "D:/Apps/MemoryBridge/sync/mcp_server.py", "--agent", "codex"]
```

---

### 8. Cline / Roo Code
在 VS Code 中打开 Cline 或 Roo Code 的 MCP Servers 配置（JSON 格式），将下列节点并入 `"mcpServers"`：

```json
{
  "mcpServers": {
    "memorybridge": {
      "command": "D:/Apps/MemoryBridge/python/python.exe",
      "args": ["-I", "-B", "-X", "utf8", "D:/Apps/MemoryBridge/sync/mcp_server.py", "--agent", "cline"]
    }
  }
}
```

---

### 9. 任意自定义脚本 / 本地机器人（通用 Hook 模式）
如果你用自己写的脚本、本地 Ollama 包装器或自动化工具，可直接通过标准输入输出调用 `bridge.py`：

```powershell
echo '{"text":"晴枫纸鸢已完成草图，下一步调配色"}' | & "D:/Apps/MemoryBridge/python/python.exe" -I -B -X utf8 "D:/Apps/MemoryBridge/sync/bridge.py" agent my-agent prompt
```

- 读取/记录用户发言：最后一个参数用 `prompt`
- 仅记录助手答复：最后一个参数用 `answer`
- 输入 JSON 兼容 `text` / `prompt` / `lastUserInput` / `message` / `content` 字段。

---

## 第三步：提供的 5 个本地工具

| 工具名 | 作用 | 所需权限 |
| :--- | :--- | :--- |
| `memory_search` | 按关键词、项目名或自然问法精准查找共享记忆 | 启用 + 允许读取 |
| `memory_save` | 显式保存一条简短、非敏感的决定、偏好或项目进展 | 启用 + 允许写入 |
| `memory_checkpoint` | 显式保存中途断点或完成汇报（区分进行中、中断与已完成） | 启用 + 允许写入 |
| `memory_projects` | 读取近期项目摘要和活动断点，可能包含共享内容 | 启用 + 允许读取 |
| `memory_status` | 查看当前智能体权限及近 24 小时判断次数（不含原文预览） | 启用 |

### 示例：换端后找回断点

在第二个客户端调用 `memory_projects`，参数为 `{}`。查看返回的 `checkpoints`，核对项目、记录者和当前任务。`count` 只统计项目摘要，即使为 0 也可能存在断点。仅用 `memory_search` 搜索项目名可能找不到活动断点。

下面是独立测试库中的 Windows 共享面板。示例用三个本地身份依次写入 Atlas 海报的排版、配色和核对事项，未调用外部模型。可以在源码根目录运行 `python -I -B -X utf8 examples\handoff.py` [复现断点读写](../examples/handoff.py)。

![Windows 实机共享面板中的三次断点更新](windows-zh.gif)

### Antigravity 主动补存示例

本项目的 Antigravity 适配器只处理 `PreInvocation`，无法从该事件获取最终回复。客户端接入 MCP 后，可在关键节点主动调用 `memory_checkpoint`。突然退出且未发出事件时，只能找回已保存的进度。以下调用会写入当前共享库，试用前请确认项目名没有冲突。

**1. 中途进度断点（进行中）**
```json
{
  "name": "memory_checkpoint",
  "arguments": {
    "project": "晴枫画册",
    "task": "完成晴枫画册的封面排版",
    "done": "已完成网格与主标题排版",
    "remaining": "还差封面配色",
    "unverified": "导出分辨率尚未实测",
    "next_step": "调整对比度并导出样张",
    "status": "in_progress"
  }
}
```

**2. 明确完成汇报（须有实际成果）**
```json
{
  "name": "memory_checkpoint",
  "arguments": {
    "project": "晴枫画册",
    "task": "完成晴枫画册的封面排版",
    "done": "已完成蓝色封面排版并导出样张",
    "unverified": "真机打印色差未核对",
    "next_step": "交付印厂前再核对出血线",
    "status": "done"
  }
}
```

> 同项目换任务后，上报进度和完成结果都须带上本次工作对应的完整 `task`；只填项目名或部分任务名会被拒收。遇到 `task_required` 或 `task_mismatch` 时先核对成果归属，不能把旧成果改挂到新任务。

---

## 安全边界与常见问题

- **接入前检查**　MCP 服务在本机运行。客户端收到记忆片段后，可能随请求把它发给外部模型。请查看客户端的隐私设置，按需授权。
- **共享内容**　过滤器会尝试拦截明确拒绝共享的内容、密钥和常见敏感信息。请勿在共享输入中提供私人资料。普通未记入内容也可能留下本地判断预览，可在「自动判断」中清空日志。
- **提示 `Unknown agent`**：先在记忆之桥「共享与授权 → 添加智能体」中添加与 `--agent` 参数一致的小写标识。
- **提示 `read-only` / `disabled` / `paused`**：检查智能体权限和全局暂停状态，保留有意设置的限制。
- **Codex 配置了 `hooks.json` 却不触发**　新版默认开启钩子。检查 `%USERPROFILE%\.codex\config.toml` 的 `[features]` 下有无 `hooks = false`。`codex_hooks` 是已弃用的别名。在命令行用 [`/hooks`](https://learn.chatgpt.com/docs/hooks) 核对命令，只信任来源明确的钩子。纯云端聊天无法运行这些本地钩子。若额度耗尽时没有触发 `Stop`，可以从此前用 `memory_checkpoint` 主动保存的断点接着做。
- **Windows 下找不到 `python`**：把配置中的 `"command"` 改为你的 `python.exe` 完整路径（JSON 中用 `/` 或 `\\`）。
