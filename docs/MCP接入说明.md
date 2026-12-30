# 记忆之桥 · 主流 AI 智能体接入说明书（MCP & Hook）

记忆之桥内置零依赖的标准 **MCP Server**（`sync/mcp_server.py`，JSON-RPC 2.0 over stdio），无需额外 `pip install`，只要本机装有 Python 3.11+ 即可挂载到绝大多数本地 AI 客户端。

> 下列配置路径与键名已按各客户端官方格式核对。**使用前请把 `<路径>` 换成你本机 `sync/mcp_server.py` 的实际路径（JSON 中建议使用正斜杠 `/` 或双反斜杠 `\\`）。**

---

## 第一步：先在记忆之桥里登记智能体并设权限

1. 打开 **记忆之桥** → 左侧 **「共享与授权」** → 右上角 **「添加智能体」**。
2. 点击常用模板（`Claude Code` / `GitHub Copilot` / `Cursor` / `Gemini CLI` / `Cline`）或自定义唯一标识与名称。
3. 勾选权限（随时可改，立刻生效）：
   - **启用此智能体**：关闭后彻底不读不写。
   - **允许读取共享记忆**：能否查询记忆与项目进度。
   - **允许自动记入对话进展**：能否保存新记忆。
4. 点 **「保存智能体」**，之后在卡片的 **「管理」** 或右键菜单里即可一键复制 Hook 命令 / MCP JSON。

---

## 第二步：各主流智能体精确接入方式速查

| 智能体 | 配置文件 / 命令 | 根键名 / 格式 |
| :--- | :--- | :--- |
| **Claude Desktop** | `%APPDATA%\Claude\claude_desktop_config.json` | JSON `"mcpServers"` |
| **Claude Code (CLI)** | `claude mcp add ...`（或项目根 `.mcp.json`） | CLI / JSON `"mcpServers"` |
| **GitHub Copilot** | `%USERPROFILE%\.copilot\mcp-config.json`（或项目根 `.mcp.json`） | JSON `"mcpServers"` |
| **VS Code 旧版工作区** | `.vscode/mcp.json` | JSON `"servers"`（带 `"type":"stdio"`） |
| **Cursor** | `%USERPROFILE%\.cursor\mcp.json`（或项目 `.cursor/mcp.json`） | JSON `"mcpServers"` |
| **Windsurf** | `%USERPROFILE%\.codeium\windsurf\mcp_config.json` | JSON `"mcpServers"` |
| **Gemini CLI** | `%USERPROFILE%\.gemini\settings.json`（或项目 `.gemini/settings.json`） | JSON `"mcpServers"` |
| **OpenAI Codex CLI** | `%USERPROFILE%\.codex\config.toml`（或 `codex mcp add`） | TOML `[mcp_servers.memorybridge]` |
| **Cline / Roo Code** | 扩展内 MCP Servers Settings JSON | JSON `"mcpServers"` |
| **任意自定义脚本** | `sync/bridge.py agent <id> <prompt\|answer>` | JSON stdin/stdout |

---

### 1. Claude Desktop
打开 **`%APPDATA%\Claude\claude_desktop_config.json`**（按 `Win + R` 输入 `%APPDATA%\Claude` 回车；macOS 为 `~/Library/Application Support/Claude/claude_desktop_config.json`）：

```json
{
  "mcpServers": {
    "memorybridge": {
      "command": "python",
      "args": ["-I", "-B", "-X", "utf8", "<路径>/sync/mcp_server.py", "--agent", "claude"]
    }
  }
}
```
保存后完全重启 Claude Desktop 即可。

---

### 2. Claude Code（CLI）
在终端直接运行一行命令（或写入项目根 `.mcp.json`，或用户级 `~/.claude.json`）：

```powershell
claude mcp add memorybridge -- python -I -B -X utf8 "<路径>/sync/mcp_server.py" --agent claude
```

---

### 3. GitHub Copilot（VS Code / Copilot CLI 本机版）
> 注：仅支持**本机版** GitHub Copilot；github.com 网页端云端智能体因安全与离线边界无法访问你电脑上的本地数据库。

**推荐方式（Copilot 全局或便携工作区配置）**：
写入 **`%USERPROFILE%\.copilot\mcp-config.json`** 或项目根目录 **`.mcp.json`**：

```json
{
  "mcpServers": {
    "memorybridge": {
      "command": "python",
      "args": ["-I", "-B", "-X", "utf8", "<路径>/sync/mcp_server.py", "--agent", "copilot"]
    }
  }
}
```

**兼容方式（VS Code 本地 `.vscode/mcp.json`）**：
VS Code 旧版/本地 `.vscode/mcp.json` 使用 **`"servers"`** 根键并注明 `"type": "stdio"`：

```json
{
  "servers": {
    "memorybridge": {
      "type": "stdio",
      "command": "python",
      "args": ["-I", "-B", "-X", "utf8", "<路径>/sync/mcp_server.py", "--agent", "copilot"]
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
      "command": "python",
      "args": ["-I", "-B", "-X", "utf8", "<路径>/sync/mcp_server.py", "--agent", "cursor"]
    }
  }
}
```

---

### 5. Windsurf
写入 **`%USERPROFILE%\.codeium\windsurf\mcp_config.json`**（macOS/Linux：`~/.codeium/windsurf/mcp_config.json`），或在命令面板搜索 `Windsurf: Configure MCP Servers`：

```json
{
  "mcpServers": {
    "memorybridge": {
      "command": "python",
      "args": ["-I", "-B", "-X", "utf8", "<路径>/sync/mcp_server.py", "--agent", "windsurf"]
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
      "command": "python",
      "args": ["-I", "-B", "-X", "utf8", "<路径>/sync/mcp_server.py", "--agent", "gemini-cli"]
    }
  }
}
```

---

### 7. OpenAI Codex CLI
Codex 使用 **TOML** 格式（不是 JSON！）。可直接执行命令：

```powershell
codex mcp add memorybridge -- python -I -B -X utf8 "<路径>/sync/mcp_server.py" --agent codex
```

或手动编辑 **`%USERPROFILE%\.codex\config.toml`**（macOS/Linux：`~/.codex/config.toml`）：

```toml
[mcp_servers.memorybridge]
command = "python"
args = ["-I", "-B", "-X", "utf8", "<路径>/sync/mcp_server.py", "--agent", "codex"]
```

---

### 8. Cline / Roo Code
在 VS Code 中打开 Cline 或 Roo Code 的 MCP Servers 配置（JSON 格式），将下列节点并入 `"mcpServers"`：

```json
{
  "mcpServers": {
    "memorybridge": {
      "command": "python",
      "args": ["-I", "-B", "-X", "utf8", "<路径>/sync/mcp_server.py", "--agent", "cline"]
    }
  }
}
```

---

### 9. 任意自定义脚本 / 本地机器人（通用 Hook 模式）
如果你用自己写的脚本、本地 Ollama 包装器或自动化工具，可直接通过标准输入输出调用 `bridge.py`：

```powershell
echo '{"text":"晴枫纸鸢已完成草图，下一步调配色"}' | python -I -B -X utf8 "<路径>/sync/bridge.py" agent my-agent prompt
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
| `memory_projects` | 列出所有已同步项目的最新进度摘要（不含私密内容） | 启用 + 允许读取 |
| `memory_status` | 查看当前智能体权限及近 24 小时判断次数（不含原文预览） | 启用 |

### Antigravity（仅接收 PreInvocation 时的主动补存示例）

Antigravity 当前仅自动触发 `PreInvocation`（委托开工时自动记录进行中任务），没有自动结束回调。完成任务或抵达关键节点后，可主动调用 MCP 工具 `memory_checkpoint` 补存真实结果（未调用工具前保持“尚未收到完成汇报”，绝不读取私聊或把历史跳过日志转存）：

**1. 中途进度断点（进行中）**
```json
{
  "name": "memory_checkpoint",
  "arguments": {
    "project": "晴枫画册",
    "done": "已完成网格与主标题排版",
    "remaining": "还差封底配色",
    "unverified": "导出分辨率尚未实测",
    "next_step": "调整对比度并导出样张",
    "status": "in_progress"
  }
}
```

**2. 明确完成汇报（须有实际成果；同项目换任务后，上报进度和完成结果都须带上本次工作对应的完整 `task`。只填项目名或部分任务名会被拒收。遇到 `task_required` 或 `task_mismatch` 时先核对成果归属，不能把旧成果改挂到新任务）**
```json
{
  "name": "memory_checkpoint",
  "arguments": {
    "project": "晴枫画册",
    "task": "完成晴枫画册的封面排版",
    "done": "已完成蓝色封面定稿",
    "unverified": "真机打印色差未核对",
    "next_step": "交付印厂前再核对出血线",
    "status": "done"
  }
}
```

---

## 安全边界与常见问题

- **接入前检查**　MCP 服务在本机运行。客户端收到记忆片段后，可能随请求把它发给外部模型。请查看客户端的隐私设置，按需授权。
- **共享内容**　过滤器会尝试拦截明确拒绝共享的内容、密钥和常见敏感信息。请勿在共享输入中提供私人资料。普通未记入内容也可能留下本地判断预览，可在「自动判断」中清空日志。
- **提示 `Unknown agent`**：先在记忆之桥「共享与授权 → 添加智能体」中添加与 `--agent` 参数一致的小写标识。
- **提示 `read-only` / `disabled` / `paused`**：在记忆之桥对应智能体的「管理」面板或底栏打开开关即可。
- **Windows 下找不到 `python`**：把配置中的 `"command"` 改为你的 `python.exe` 完整路径（JSON 中用 `/` 或 `\\`）。
