"""MemoryBridge 桌面端 Win32 全局热键、目标窗口复核与安全填入模块。

职责边界：
1. 全局热键注册、注销、冲突检测（HOTKEY_CONFLICT）与动态改键。
2. 在唤出自有浮窗前捕获目标前台进程、窗口、输入控件快照。
3. 用户点击确认后，重新核对目标进程、窗口、控件句柄、焦点状态及受保护区域
   （密码框、提权窗口、安全桌面）。
4. 仅在核验通过且为可编辑原生输入控件时执行写入（不触发回车/发送），
   并回读核实内容确实已写入；无法核实时返回 INSERT_UNVERIFIED，不自动重试。
5. 绝不自动写剪贴板；绝不记录原始窗口标题、输入内容、剪贴板或卡片正文。
"""

from __future__ import annotations

import ctypes
import os
import sys
import threading
import time
from dataclasses import dataclass, field
from typing import Any, Callable, Dict, List, Optional, Protocol, Tuple

# Win32 常量
MOD_ALT = 0x0001
MOD_CONTROL = 0x0002
MOD_SHIFT = 0x0004
MOD_WIN = 0x0008
MOD_NOREPEAT = 0x4000

WM_HOTKEY = 0x0312
WM_QUIT = 0x0012
WM_GETTEXT = 0x000D
WM_GETTEXTLENGTH = 0x000E
EM_REPLACESEL = 0x00C2
EM_GETPASSWORDCHAR = 0x00D2
ES_PASSWORD = 0x0020
ES_READONLY = 0x0800
GWL_STYLE = -16
SMTO_ABORTIFHUNG = 0x0002
ERROR_HOTKEY_ALREADY_REGISTERED = 1409
PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
TOKEN_QUERY = 0x0008
TOKEN_ELEVATION = 20

# 已知常见客户端显示名（仅用于界面展示，绝不能替代窗口/进程核验或授权）
KNOWN_APP_NAMES: Dict[str, str] = {
    "notepad.exe": "记事本",
    "claude.exe": "Claude 桌面版",
    "chatgpt.exe": "ChatGPT 桌面版",
    "deepseek.exe": "DeepSeek 桌面版",
    "code.exe": "VS Code",
    "cursor.exe": "Cursor",
    "chrome.exe": "Chrome 浏览器",
    "msedge.exe": "Edge 浏览器",
    "firefox.exe": "Firefox 浏览器",
    "python.exe": "Python 测试窗口",
    "pythonw.exe": "Python 测试窗口",
}

# 支持安全写入与回读核验的原生输入控件类名（小写）
NATIVE_EDIT_CLASSES = frozenset({
    "edit",
    "richedit",
    "richedit20a",
    "richedit20w",
    "richedit50w",
    "richeditd2dpt",
})

# 可选全局热键推荐列表（供设置页快速选择和冲突改键）
SUGGESTED_HOTKEYS: List[str] = [
    "Alt+Space",
    "Ctrl+Shift+Space",
    "Ctrl+Alt+K",
    "Ctrl+Shift+K",
    "Ctrl+Alt+M",
    "Alt+Shift+Space",
]

# 虚拟键码表
_VK_MAP: Dict[str, int] = {
    "SPACE": 0x20,
    "TAB": 0x09,
    "ENTER": 0x0D,
    "ESC": 0x1B,
    "ESCAPE": 0x1B,
}
for _c in "ABCDEFGHIJKLMNOPQRSTUVWXYZ":
    _VK_MAP[_c] = ord(_c)
for _d in "0123456789":
    _VK_MAP[_d] = ord(_d)
for _n in range(1, 13):
    _VK_MAP[f"F{_n}"] = 0x70 + (_n - 1)


def parse_hotkey(hotkey: str) -> Tuple[int, int, str]:
    """解析快捷键字符串（如 'Alt+Space'）为 (modifiers, vk, normalized_text)。"""
    raw_parts = [p.strip() for p in (hotkey or "").split("+") if p.strip()]
    if not raw_parts:
        raise ValueError("快捷键不能为空")

    modifiers = 0
    mod_names: List[str] = []
    key_token: Optional[str] = None

    for part in raw_parts:
        up = part.upper()
        if up in ("CTRL", "CONTROL"):
            if not (modifiers & MOD_CONTROL):
                modifiers |= MOD_CONTROL
                mod_names.append("Ctrl")
        elif up == "ALT":
            if not (modifiers & MOD_ALT):
                modifiers |= MOD_ALT
                mod_names.append("Alt")
        elif up == "SHIFT":
            if not (modifiers & MOD_SHIFT):
                modifiers |= MOD_SHIFT
                mod_names.append("Shift")
        elif up in ("WIN", "META", "SUPER"):
            if not (modifiers & MOD_WIN):
                modifiers |= MOD_WIN
                mod_names.append("Win")
        else:
            if key_token is not None:
                raise ValueError(f"快捷键只能包含一个主键：{hotkey}")
            key_token = up

    if key_token is None or key_token not in _VK_MAP:
        raise ValueError(f"不支持的快捷键主键：{hotkey}")
    if modifiers == 0:
        raise ValueError("全局快捷键至少需要包含一个修饰键（Ctrl / Alt / Shift）")

    vk = _VK_MAP[key_token]
    pretty_key = "Space" if key_token == "SPACE" else (key_token.title() if len(key_token) > 1 and not key_token.startswith("F") else key_token)
    normalized = "+".join(mod_names + [pretty_key])
    return modifiers | MOD_NOREPEAT, vk, normalized


def friendly_app_name(process_name: str) -> str:
    if not process_name:
        return "未注明应用"
    return KNOWN_APP_NAMES.get(process_name.lower(), process_name)


@dataclass(frozen=True)
class TargetSnapshot:
    """唤出浮窗前捕获的目标窗口与输入控件快照（不含窗口标题与正文）。"""

    hwnd: int = 0
    control_hwnd: int = 0
    pid: int = 0
    process_name: str = ""
    process_path: str = ""
    window_class: str = ""
    control_class: str = ""
    control_role: str = "Unknown"
    app_display: str = "未注明应用"
    is_elevated: bool = False
    is_secure_desktop: bool = False
    is_password: bool = False
    is_readonly: bool = False
    is_editable_input: bool = False
    recognized: bool = False
    captured_at_mono: float = field(default_factory=time.monotonic)

    @property
    def is_protected(self) -> bool:
        return self.is_secure_desktop or self.is_elevated or self.is_password

    def to_audit_target(self) -> Dict[str, str]:
        """仅输出脱敏的目标元数据（供 preview.finish 使用，绝不包含标题或正文）。"""
        return {
            "app": self.app_display or "未注明应用",
            "process": self.process_name or "unknown",
            "role": self.control_role or "Unknown",
        }


@dataclass(frozen=True)
class SafeWriteResult:
    """确认填入后的严格核验结果。"""

    # rpc_code 仅使用 Contracts.cs 允许的 ManualResultCodes
    rpc_code: str
    # ui_code 用于界面细分提示（如 TARGET_PROTECTED / TARGET_CHANGED / HOTKEY_CONFLICT）
    ui_code: str
    message: str
    did_write: bool = False
    did_verify: bool = False
    did_copy: bool = False
    did_send: bool = False
    keep_preview: bool = False
    target: Optional[TargetSnapshot] = None


class TargetBackend(Protocol):
    """目标窗口检查与安全写入后端接口（支持真实 Win32 与自动化测试替身）。"""

    def get_foreground_target(self, own_hwnd: int = 0) -> TargetSnapshot:
        ...

    def is_window_alive(self, hwnd: int) -> bool:
        ...

    def focus_target(self, snapshot: TargetSnapshot) -> bool:
        ...

    def allows_insert(self, control_hwnd: int) -> bool:
        ...

    def selection_and_limit(self, control_hwnd: int) -> Optional[Tuple[int, int, int]]:
        ...

    def read_control_text(self, control_hwnd: int) -> Optional[str]:
        ...

    def write_control_text(self, control_hwnd: int, text: str) -> bool:
        ...


def _matches_target(expected: TargetSnapshot, current: TargetSnapshot) -> Tuple[bool, str]:
    """严格比对目标进程、顶层窗口、输入控件句柄与类型。"""
    if current.hwnd != expected.hwnd:
        return False, "目标窗口已切换"
    if current.pid != expected.pid:
        return False, "目标进程已变化"
    if (current.process_name or "").lower() != (expected.process_name or "").lower():
        return False, "目标进程名已变化"
    if expected.process_path and current.process_path:
        if os.path.normcase(current.process_path) != os.path.normcase(expected.process_path):
            return False, "目标程序路径已变化"
    if current.control_hwnd != expected.control_hwnd:
        return False, "目标输入控件已切换"
    if (current.control_class or "").lower() != (expected.control_class or "").lower():
        return False, "目标输入控件类型已变化"
    return True, ""


def verify_and_write(
    snapshot: Optional[TargetSnapshot],
    text: str,
    backend: TargetBackend,
    own_hwnd: int = 0,
    switched_away_target: Optional[TargetSnapshot] = None,
) -> SafeWriteResult:
    """确认后的严格核验与安全写入流程。

    保证：
    - 绝不触发发送（Enter / Ctrl+Enter 等）；
    - 绝不自动写剪贴板；
    - 仅当回读核实 text 已写入目标输入控件时，才返回 INSERTED_TO_INPUT（“曾填入”）。
    """
    if not text:
        return SafeWriteResult(
            rpc_code="INSERT_FAILED",
            ui_code="INSERT_FAILED",
            message="预览内容为空，未执行写入。",
            keep_preview=True,
            target=snapshot,
        )

    if snapshot is None or not snapshot.recognized or snapshot.hwnd == 0 or snapshot.control_hwnd == 0:
        return SafeWriteResult(
            rpc_code="TARGET_UNRECOGNIZED",
            ui_code="TARGET_UNRECOGNIZED",
            message="无法识别目标窗口或输入控件，已停止自动填入（未自动复制）。可重新定位、主动复制或取消。",
            keep_preview=True,
            target=snapshot,
        )

    # 若在唤出浮窗期间用户曾切换焦点到另一个外部窗口，直接停止
    if switched_away_target is not None and switched_away_target.hwnd != 0:
        same, reason = _matches_target(snapshot, switched_away_target)
        if not same:
            return SafeWriteResult(
                rpc_code="TARGET_UNRECOGNIZED",
                ui_code="TARGET_CHANGED",
                message=f"焦点已切换到其他窗口（{reason}），已停止自动填入（未自动复制）。",
                keep_preview=True,
                target=snapshot,
            )

    # 1) 检查目标窗口与控件是否仍存在
    if not backend.is_window_alive(snapshot.hwnd) or not backend.is_window_alive(snapshot.control_hwnd):
        return SafeWriteResult(
            rpc_code="TARGET_UNRECOGNIZED",
            ui_code="TARGET_CLOSED",
            message="目标窗口或输入框已关闭，已停止自动填入（未自动复制）。",
            keep_preview=True,
            target=snapshot,
        )

    # 2) 受保护区域（先于聚焦和写入拒绝）
    if snapshot.is_protected:
        reason = _protected_reason(snapshot)
        return SafeWriteResult(
            rpc_code="INSERT_FAILED",
            ui_code="TARGET_PROTECTED",
            message=f"目标属于受保护输入区域（{reason}），已拒绝自动写入（未自动复制）。",
            keep_preview=False,
            target=snapshot,
        )

    if (snapshot.is_readonly or not snapshot.is_editable_input
            or not getattr(backend, "allows_insert", None) or not backend.allows_insert(snapshot.control_hwnd)):
        return SafeWriteResult(
            rpc_code="TARGET_UNRECOGNIZED",
            ui_code="TARGET_UNRECOGNIZED",
            message="目标不是可安全写入的输入控件，已停止自动填入（未自动复制）。可主动复制后手动粘贴。",
            keep_preview=True,
            target=snapshot,
        )

    # 3) 检查当前前台：若是另一个外部窗口（既不是自有浮窗也不是原目标），立刻停止
    pre_fg = backend.get_foreground_target(own_hwnd=0)
    if pre_fg.hwnd != 0 and pre_fg.hwnd != own_hwnd and pre_fg.hwnd != snapshot.hwnd:
        return SafeWriteResult(
            rpc_code="TARGET_UNRECOGNIZED",
            ui_code="TARGET_CHANGED",
            message="当前前台已切换到其他窗口，已停止自动填入（未自动复制）。",
            keep_preview=True,
            target=snapshot,
        )

    # 4) 切回目标窗口并重新核对进程、窗口、控件和受保护标记
    if not backend.focus_target(snapshot):
        return SafeWriteResult(
            rpc_code="TARGET_UNRECOGNIZED",
            ui_code="TARGET_CHANGED",
            message="无法切回原目标输入框，已停止自动填入（未自动复制）。",
            keep_preview=True,
            target=snapshot,
        )

    live = backend.get_foreground_target(own_hwnd=0)
    if not live.recognized or live.hwnd == 0 or live.control_hwnd == 0:
        return SafeWriteResult(
            rpc_code="TARGET_UNRECOGNIZED",
            ui_code="TARGET_UNRECOGNIZED",
            message="重新核验时无法识别当前目标控件，已停止自动填入（未自动复制）。",
            keep_preview=True,
            target=snapshot,
        )

    if live.is_protected:
        reason = _protected_reason(live)
        return SafeWriteResult(
            rpc_code="INSERT_FAILED",
            ui_code="TARGET_PROTECTED",
            message=f"重新核验发现目标属于受保护输入区域（{reason}），已拒绝自动写入（未自动复制）。",
            keep_preview=False,
            target=live,
        )

    same, reason = _matches_target(snapshot, live)
    if not same:
        return SafeWriteResult(
            rpc_code="TARGET_UNRECOGNIZED",
            ui_code="TARGET_CHANGED",
            message=f"目标核验未通过（{reason}），已停止自动填入（未自动复制）。",
            keep_preview=True,
            target=snapshot,
        )

    if (live.is_readonly or not live.is_editable_input
            or not backend.allows_insert(live.control_hwnd)):
        return SafeWriteResult(
            rpc_code="TARGET_UNRECOGNIZED",
            ui_code="TARGET_UNRECOGNIZED",
            message="目标控件当前不可编辑，已停止自动填入（未自动复制）。",
            keep_preview=True,
            target=live,
        )

    # 5) 写入前读取原内容用于事后比对（仅在内存中比较，绝不记录或回显）
    try:
        original = backend.read_control_text(live.control_hwnd)
        selection = backend.selection_and_limit(live.control_hwnd)
        if original is None or selection is None or "\0" in text:
            raise ValueError
        start, end, limit = selection
        # Win32 的位置与容量按 UTF-16 码元计算，拒绝切开代理对的选区。
        raw = original.encode("utf-16-le")
        if not 0 <= start <= end <= len(raw) // 2:
            raise ValueError
        expected = raw[:start * 2].decode("utf-16-le") + text + raw[end * 2:].decode("utf-16-le")
        if expected == original or len(expected.encode("utf-16-le")) > limit * 2:
            raise ValueError
    except Exception:
        return SafeWriteResult(
            rpc_code="TARGET_UNRECOGNIZED", ui_code="INSERT_FAILED", target=live,
            message="无法确认草稿、选区或剩余容量足以完整填入，未写入。可主动复制或取消。",
            keep_preview=True,
        )

    # 6) 仅执行文本填入，绝不触发发送键
    try:
        write_ok = bool(backend.write_control_text(live.control_hwnd, text))
    except Exception:
        return SafeWriteResult(
            rpc_code="INSERT_FAILED",
            ui_code="INSERT_FAILED",
            message="自动填入失败，已停止（未自动复制）。可改选主动复制或取消。",
            did_write=False,
            keep_preview=True,
            target=live,
        )

    if not write_ok:
        return SafeWriteResult(
            rpc_code="INSERT_FAILED",
            ui_code="INSERT_FAILED",
            message="目标控件拒绝写入，已停止（未自动复制）。可改选主动复制或取消。",
            did_write=False,
            keep_preview=True,
            target=live,
        )

    # 7) 回读核实：只有确实核实内容已写入，才返回 INSERTED_TO_INPUT（“曾填入”）
    try:
        after_text = backend.read_control_text(live.control_hwnd)
    except Exception:
        after_text = None
    if after_text != expected:
        return SafeWriteResult(
            rpc_code="INSERT_UNVERIFIED",
            ui_code="INSERT_UNVERIFIED",
            message="填入结果无法核实，请先检查目标输入框。系统未记为成功，也未自动重试或触发发送。",
            did_write=True,
            did_verify=False,
            keep_preview=False,
            target=live,
        )

    return SafeWriteResult(
        rpc_code="INSERTED_TO_INPUT",
        ui_code="INSERTED_TO_INPUT",
        message="曾填入（仅本次，未触发发送，由你决定是否发送）。",
        did_write=True,
        did_verify=True,
        did_copy=False,
        did_send=False,
        keep_preview=False,
        target=live,
    )


def _protected_reason(snap: TargetSnapshot) -> str:
    reasons: List[str] = []
    if snap.is_secure_desktop:
        reasons.append("安全桌面")
    if snap.is_elevated:
        reasons.append("管理员提权窗口")
    if snap.is_password:
        reasons.append("密码输入框")
    return "、".join(reasons) if reasons else "受保护区域"


# ---------------------------------------------------------------------------
# 真实 Win32 实现（Windows 10/11，64 位句柄安全）
# ---------------------------------------------------------------------------


class _GUITHREADINFO(ctypes.Structure):
    _fields_ = [
        ("cbSize", ctypes.c_uint32),
        ("flags", ctypes.c_uint32),
        ("hwndActive", ctypes.c_void_p),
        ("hwndFocus", ctypes.c_void_p),
        ("hwndCapture", ctypes.c_void_p),
        ("hwndMenuOwner", ctypes.c_void_p),
        ("hwndMoveSize", ctypes.c_void_p),
        ("hwndCaret", ctypes.c_void_p),
        ("rcCaret", ctypes.c_long * 4),
    ]


class _MSG(ctypes.Structure):
    _fields_ = [
        ("hwnd", ctypes.c_void_p),
        ("message", ctypes.c_uint32),
        ("wParam", ctypes.c_size_t),
        ("lParam", ctypes.c_ssize_t),
        ("time", ctypes.c_uint32),
        ("pt_x", ctypes.c_long),
        ("pt_y", ctypes.c_long),
    ]


class _TOKEN_ELEVATION(ctypes.Structure):
    _fields_ = [("TokenIsElevated", ctypes.c_uint32)]


class Win32TargetBackend:
    """基于 Win32 API 的真实前台窗口检查与原生 Edit/RichEdit 安全填入后端。"""

    def __init__(self) -> None:
        self._available = sys.platform == "win32"
        if not self._available:
            return
        self._user32 = ctypes.windll.user32
        self._kernel32 = ctypes.windll.kernel32
        self._advapi32 = ctypes.windll.advapi32
        self._configure_prototypes()

    def allows_insert(self, control_hwnd: int) -> bool:
        # 目前没有通过版本与控件验证的外部客户端。
        return False

    def selection_and_limit(self, control_hwnd: int) -> Optional[Tuple[int, int, int]]:
        if not self.allows_insert(control_hwnd):
            return None
        start, end = ctypes.c_uint32(0xFFFFFFFF), ctypes.c_uint32(0xFFFFFFFF)
        result = ctypes.c_size_t()
        send = self._user32.SendMessageTimeoutW
        if not send(control_hwnd, 0xB0, ctypes.addressof(start), ctypes.byref(end),
                    SMTO_ABORTIFHUNG, 500, ctypes.byref(result)):  # EM_GETSEL
            return None
        if not send(control_hwnd, 0xD5, 0, None,
                    SMTO_ABORTIFHUNG, 500, ctypes.byref(result)):  # EM_GETLIMITTEXT
            return None
        return start.value, end.value, result.value

    def _configure_prototypes(self) -> None:
        u = self._user32
        k = self._kernel32
        a = self._advapi32

        u.GetForegroundWindow.restype = ctypes.c_void_p
        u.IsWindow.argtypes = [ctypes.c_void_p]
        u.IsWindow.restype = ctypes.c_int
        u.IsWindowEnabled.argtypes = [ctypes.c_void_p]
        u.IsWindowEnabled.restype = ctypes.c_int
        u.IsWindowVisible.argtypes = [ctypes.c_void_p]
        u.IsWindowVisible.restype = ctypes.c_int
        u.GetWindowThreadProcessId.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_uint32)]
        u.GetWindowThreadProcessId.restype = ctypes.c_uint32
        u.GetGUIThreadInfo.argtypes = [ctypes.c_uint32, ctypes.POINTER(_GUITHREADINFO)]
        u.GetGUIThreadInfo.restype = ctypes.c_int
        u.GetClassNameW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p, ctypes.c_int]
        u.GetClassNameW.restype = ctypes.c_int
        u.GetWindowLongW.argtypes = [ctypes.c_void_p, ctypes.c_int]
        u.GetWindowLongW.restype = ctypes.c_long
        u.SetForegroundWindow.argtypes = [ctypes.c_void_p]
        u.SetForegroundWindow.restype = ctypes.c_int
        u.GetAncestor.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
        u.GetAncestor.restype = ctypes.c_void_p
        u.SendMessageTimeoutW.argtypes = [
            ctypes.c_void_p,
            ctypes.c_uint32,
            ctypes.c_size_t,
            ctypes.c_void_p,
            ctypes.c_uint32,
            ctypes.c_uint32,
            ctypes.POINTER(ctypes.c_size_t),
        ]
        u.SendMessageTimeoutW.restype = ctypes.c_ssize_t
        u.OpenInputDesktop.argtypes = [ctypes.c_uint32, ctypes.c_int, ctypes.c_uint32]
        u.OpenInputDesktop.restype = ctypes.c_void_p
        u.CloseDesktop.argtypes = [ctypes.c_void_p]
        u.CloseDesktop.restype = ctypes.c_int
        u.GetUserObjectInformationW.argtypes = [
            ctypes.c_void_p,
            ctypes.c_int,
            ctypes.c_void_p,
            ctypes.c_uint32,
            ctypes.POINTER(ctypes.c_uint32),
        ]
        u.GetUserObjectInformationW.restype = ctypes.c_int

        k.OpenProcess.argtypes = [ctypes.c_uint32, ctypes.c_int, ctypes.c_uint32]
        k.OpenProcess.restype = ctypes.c_void_p
        k.CloseHandle.argtypes = [ctypes.c_void_p]
        k.CloseHandle.restype = ctypes.c_int
        k.QueryFullProcessImageNameW.argtypes = [
            ctypes.c_void_p,
            ctypes.c_uint32,
            ctypes.c_wchar_p,
            ctypes.POINTER(ctypes.c_uint32),
        ]
        k.QueryFullProcessImageNameW.restype = ctypes.c_int

        a.OpenProcessToken.argtypes = [ctypes.c_void_p, ctypes.c_uint32, ctypes.POINTER(ctypes.c_void_p)]
        a.OpenProcessToken.restype = ctypes.c_int
        a.GetTokenInformation.argtypes = [
            ctypes.c_void_p,
            ctypes.c_int,
            ctypes.c_void_p,
            ctypes.c_uint32,
            ctypes.POINTER(ctypes.c_uint32),
        ]
        a.GetTokenInformation.restype = ctypes.c_int

    def _get_class_name(self, hwnd: int) -> str:
        if not hwnd:
            return ""
        buf = ctypes.create_unicode_buffer(128)
        n = self._user32.GetClassNameW(ctypes.c_void_p(hwnd), buf, 128)
        return buf.value if n > 0 else ""

    def _is_secure_desktop(self) -> bool:
        try:
            # DESKTOP_SWITCHDESKTOP = 0x0100, UOI_NAME = 2
            hdesk = self._user32.OpenInputDesktop(0, 0, 0x0001)
            if not hdesk:
                return True
            try:
                buf = ctypes.create_unicode_buffer(128)
                needed = ctypes.c_uint32(0)
                ok = self._user32.GetUserObjectInformationW(
                    hdesk, 2, buf, ctypes.sizeof(buf), ctypes.byref(needed)
                )
                if not ok:
                    return True
                return buf.value.lower() != "default"
            finally:
                self._user32.CloseDesktop(hdesk)
        except Exception:
            return True

    def _inspect_process(self, pid: int) -> Tuple[str, str, bool]:
        """返回 (process_name, process_path, is_elevated)。无法访问则视为可能提权。"""
        if not pid:
            return "", "", False
        hproc = self._kernel32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid)
        if not hproc:
            return "", "", True
        try:
            buf_len = ctypes.c_uint32(1024)
            buf = ctypes.create_unicode_buffer(1024)
            path = ""
            if self._kernel32.QueryFullProcessImageNameW(hproc, 0, buf, ctypes.byref(buf_len)):
                path = buf.value
            name = os.path.basename(path) if path else ""

            elevated = True
            htok = ctypes.c_void_p()
            if self._advapi32.OpenProcessToken(hproc, TOKEN_QUERY, ctypes.byref(htok)):
                try:
                    info = _TOKEN_ELEVATION()
                    ret_len = ctypes.c_uint32(0)
                    if self._advapi32.GetTokenInformation(
                        htok, TOKEN_ELEVATION, ctypes.byref(info), ctypes.sizeof(info), ctypes.byref(ret_len)
                    ):
                        elevated = bool(info.TokenIsElevated)
                finally:
                    self._kernel32.CloseHandle(htok)
            else:
                # 无法读取令牌且不是本进程时按保守原则标为可能提权
                if pid != os.getpid():
                    elevated = True
            return name, path, elevated
        finally:
            self._kernel32.CloseHandle(hproc)

    def _is_password_control(self, control_hwnd: int, control_class: str) -> bool:
        if not control_hwnd:
            return False
        style = self._user32.GetWindowLongW(ctypes.c_void_p(control_hwnd), GWL_STYLE)
        if style & ES_PASSWORD:
            return True
        if control_class.lower() in NATIVE_EDIT_CLASSES:
            res = ctypes.c_size_t(0)
            ok = self._user32.SendMessageTimeoutW(
                ctypes.c_void_p(control_hwnd),
                EM_GETPASSWORDCHAR,
                0,
                None,
                SMTO_ABORTIFHUNG,
                300,
                ctypes.byref(res),
            )
            if not ok or res.value != 0:
                return True
        return False

    def inspect_hwnd(self, hwnd: int, control_hwnd: Optional[int] = None) -> TargetSnapshot:
        """检查指定顶层窗口与输入控件，构造脱敏快照。"""
        if not self._available or not hwnd or not self.is_window_alive(hwnd):
            return TargetSnapshot(is_secure_desktop=self._is_secure_desktop() if self._available else False)

        is_secure = self._is_secure_desktop()
        pid = ctypes.c_uint32(0)
        tid = self._user32.GetWindowThreadProcessId(ctypes.c_void_p(hwnd), ctypes.byref(pid))
        proc_name, proc_path, is_elevated = self._inspect_process(pid.value)
        win_class = self._get_class_name(hwnd)

        focus_hwnd = control_hwnd or 0
        if not focus_hwnd and tid:
            gui = _GUITHREADINFO()
            gui.cbSize = ctypes.sizeof(_GUITHREADINFO)
            if self._user32.GetGUIThreadInfo(tid, ctypes.byref(gui)):
                focus_hwnd = int(gui.hwndFocus or 0)

        ctrl_class = self._get_class_name(focus_hwnd) if focus_hwnd else ""
        ctrl_lower = ctrl_class.lower()
        is_native_edit = ctrl_lower in NATIVE_EDIT_CLASSES
        style = self._user32.GetWindowLongW(ctypes.c_void_p(focus_hwnd), GWL_STYLE) if focus_hwnd else 0
        is_password = self._is_password_control(focus_hwnd, ctrl_class) if focus_hwnd else False
        is_readonly = bool(style & ES_READONLY) if is_native_edit else False
        ctrl_enabled = bool(self._user32.IsWindowEnabled(ctypes.c_void_p(focus_hwnd))) if focus_hwnd else False
        ctrl_visible = bool(self._user32.IsWindowVisible(ctypes.c_void_p(focus_hwnd))) if focus_hwnd else False

        if is_password:
            role = "Password"
        elif is_native_edit:
            role = "RichEdit" if "rich" in ctrl_lower else "Edit"
        elif ctrl_class:
            role = ctrl_class
        else:
            role = "Unknown"

        is_editable = bool(focus_hwnd and is_native_edit and ctrl_enabled and ctrl_visible and not is_readonly and not is_password
                           and self.allows_insert(focus_hwnd))
        recognized = bool(hwnd and pid.value and proc_name)

        return TargetSnapshot(
            hwnd=int(hwnd),
            control_hwnd=int(focus_hwnd),
            pid=int(pid.value),
            process_name=proc_name,
            process_path=proc_path,
            window_class=win_class,
            control_class=ctrl_class,
            control_role=role,
            app_display=friendly_app_name(proc_name),
            is_elevated=is_elevated,
            is_secure_desktop=is_secure,
            is_password=is_password,
            is_readonly=is_readonly,
            is_editable_input=is_editable,
            recognized=recognized,
        )

    def get_foreground_target(self, own_hwnd: int = 0) -> TargetSnapshot:
        if not self._available:
            return TargetSnapshot()
        if self._is_secure_desktop():
            return TargetSnapshot(is_secure_desktop=True)
        fg = int(self._user32.GetForegroundWindow() or 0)
        if not fg:
            return TargetSnapshot()
        if own_hwnd and fg == own_hwnd:
            return TargetSnapshot(hwnd=fg, recognized=False)
        return self.inspect_hwnd(fg)

    def is_window_alive(self, hwnd: int) -> bool:
        if not self._available or not hwnd:
            return False
        return bool(self._user32.IsWindow(ctypes.c_void_p(hwnd)))

    def focus_target(self, snapshot: TargetSnapshot) -> bool:
        if not self._available or not self.is_window_alive(snapshot.hwnd):
            return False
        self._user32.SetForegroundWindow(ctypes.c_void_p(snapshot.hwnd))
        deadline = time.monotonic() + 0.6
        while time.monotonic() < deadline:
            fg = int(self._user32.GetForegroundWindow() or 0)
            if fg == snapshot.hwnd:
                return True
            time.sleep(0.03)
        return int(self._user32.GetForegroundWindow() or 0) == snapshot.hwnd

    def read_control_text(self, control_hwnd: int) -> Optional[str]:
        if not self._available or not self.is_window_alive(control_hwnd):
            return None
        length_res = ctypes.c_size_t(0)
        ok = self._user32.SendMessageTimeoutW(
            ctypes.c_void_p(control_hwnd),
            WM_GETTEXTLENGTH,
            0,
            None,
            SMTO_ABORTIFHUNG,
            500,
            ctypes.byref(length_res),
        )
        if not ok:
            return None
        buf_size = int(length_res.value) + 2
        if buf_size > 2 * 1024 * 1024:
            return None
        buf = ctypes.create_unicode_buffer(buf_size)
        got_res = ctypes.c_size_t(0)
        ok2 = self._user32.SendMessageTimeoutW(
            ctypes.c_void_p(control_hwnd),
            WM_GETTEXT,
            buf_size,
            ctypes.cast(buf, ctypes.c_void_p),
            SMTO_ABORTIFHUNG,
            800,
            ctypes.byref(got_res),
        )
        if not ok2 or got_res.value != length_res.value:
            return None
        return buf.value

    def write_control_text(self, control_hwnd: int, text: str) -> bool:
        if not self._available or not self.is_window_alive(control_hwnd):
            return False
        ctrl_class = self._get_class_name(control_hwnd)
        if not self.allows_insert(control_hwnd) or ctrl_class.lower() not in NATIVE_EDIT_CLASSES:
            return False
        if self._is_password_control(control_hwnd, ctrl_class):
            return False
        buf = ctypes.create_unicode_buffer(text)
        res = ctypes.c_size_t(0)
        ok = self._user32.SendMessageTimeoutW(
            ctypes.c_void_p(control_hwnd),
            EM_REPLACESEL,
            1,  # 允许撤销
            ctypes.cast(buf, ctypes.c_void_p),
            SMTO_ABORTIFHUNG,
            1000,
            ctypes.byref(res),
        )
        return bool(ok)


# ---------------------------------------------------------------------------
# 全局热键管理器（支持真实 Win32 RegisterHotKey 与可注入测试后端）
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class HotkeyStatus:
    """全局热键注册状态。"""

    registered: bool
    hotkey: str
    code: str  # "OK" | "HOTKEY_CONFLICT" | "INVALID_PARAMS" | "UNAVAILABLE"
    message: str


class GlobalHotkeyManager:
    """在独立消息循环线程中注册并监听 Windows 全局热键。"""

    def __init__(self, on_trigger: Callable[[], None], hotkey_id: int = 0x4D42) -> None:
        self._on_trigger = on_trigger
        self._hotkey_id = hotkey_id
        self._lock = threading.Lock()
        self._thread: Optional[threading.Thread] = None
        self._thread_id: int = 0
        self._current_hotkey: str = ""
        self._status: HotkeyStatus = HotkeyStatus(False, "", "UNAVAILABLE", "尚未注册全局热键")

    @property
    def status(self) -> HotkeyStatus:
        with self._lock:
            return self._status

    @property
    def current_hotkey(self) -> str:
        with self._lock:
            return self._current_hotkey

    def register(self, hotkey: str) -> HotkeyStatus:
        """注册（或更换）全局热键；冲突时保留原有有效热键并返回 HOTKEY_CONFLICT。"""
        try:
            modifiers, vk, normalized = parse_hotkey(hotkey)
        except ValueError as exc:
            return HotkeyStatus(False, hotkey, "INVALID_PARAMS", str(exc))

        if sys.platform != "win32":
            st = HotkeyStatus(False, normalized, "UNAVAILABLE", "当前系统不支持 Windows 全局热键")
            with self._lock:
                self._status = st
            return st

        old_hotkey = self.current_hotkey
        self.unregister()

        ready = threading.Event()
        result_holder: List[HotkeyStatus] = []

        def _worker() -> None:
            user32 = ctypes.windll.user32
            kernel32 = ctypes.windll.kernel32
            tid = kernel32.GetCurrentThreadId()
            # 强制创建线程消息队列
            msg = _MSG()
            user32.PeekMessageW(ctypes.byref(msg), None, 0, 0, 0)

            ok = bool(user32.RegisterHotKey(None, self._hotkey_id, modifiers, vk))
            if not ok:
                err = kernel32.GetLastError()
                if err == ERROR_HOTKEY_ALREADY_REGISTERED:
                    st = HotkeyStatus(
                        False,
                        normalized,
                        "HOTKEY_CONFLICT",
                        f"全局热键 {normalized} 已被占用，请在设置中更换快捷键。",
                    )
                else:
                    st = HotkeyStatus(
                        False,
                        normalized,
                        "UNAVAILABLE",
                        (f"系统拒绝注册全局热键 {normalized}（错误码 5），请使用窗口内快捷键。"
                         if err == 5 else f"无法注册全局热键 {normalized}（错误码 {err}）。"),
                    )
                result_holder.append(st)
                ready.set()
                return

            with self._lock:
                self._thread_id = int(tid)
                self._current_hotkey = normalized
                st_ok = HotkeyStatus(True, normalized, "OK", f"全局热键 {normalized} 已就绪。")
                self._status = st_ok
            result_holder.append(st_ok)
            ready.set()

            try:
                while True:
                    ret = user32.GetMessageW(ctypes.byref(msg), None, 0, 0)
                    if ret <= 0:
                        break
                    if msg.message == WM_HOTKEY and msg.wParam == self._hotkey_id:
                        try:
                            self._on_trigger()
                        except Exception:
                            pass
            finally:
                user32.UnregisterHotKey(None, self._hotkey_id)
                with self._lock:
                    if self._thread_id == int(tid):
                        self._thread_id = 0

        thread = threading.Thread(target=_worker, name="MemoryBridgeHotkey", daemon=True)
        with self._lock:
            self._thread = thread
        thread.start()
        ready.wait(timeout=3.0)

        st = result_holder[0] if result_holder else HotkeyStatus(
            False, normalized, "UNAVAILABLE", f"注册全局热键 {normalized} 超时。"
        )
        if not st.registered:
            with self._lock:
                self._thread = None
                self._status = st
            # 若原先有可用热键且这次是改键冲突，尝试恢复原热键（仍把冲突提示返回给用户）
            if old_hotkey and old_hotkey != normalized:
                self.register(old_hotkey)
                with self._lock:
                    self._status = HotkeyStatus(
                        self._status.registered,
                        self._status.hotkey if self._status.registered else normalized,
                        st.code,
                        st.message + (f" 已保留原热键 {old_hotkey}。" if self._status.registered else " 原热键未能恢复。"),
                    )
                    return self._status
        return st

    def unregister(self) -> None:
        with self._lock:
            tid = self._thread_id
            thread = self._thread
            self._thread = None
            self._thread_id = 0
        if sys.platform == "win32" and tid:
            try:
                ctypes.windll.user32.PostThreadMessageW(tid, WM_QUIT, 0, 0)
            except Exception:
                pass
        if thread is not None and thread.is_alive():
            thread.join(timeout=1.5)
        with self._lock:
            self._current_hotkey = ""
            if self._status.registered:
                self._status = HotkeyStatus(False, "", "UNAVAILABLE", "全局热键已注销")
