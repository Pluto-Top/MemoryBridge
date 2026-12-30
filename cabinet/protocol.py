"""MemoryBridge 第一阶段本机 RPC 协议客户端与常量定义。

严格遵循 docs/第一阶段接口约定.md：
- 帧格式：4 字节小端无符号长度 + UTF-8 JSON 对象，单帧上限 1 MiB。
- 管道名：\\\\.\\pipe\\MemoryBridge.<用户SID>.<配置名>.v1
- 连接首帧认证：{"v":1,"auth":{"principal":"desktop","token":"<凭据>"}}
- 桌面端不直接读写 Markdown、SQLite 或正文缓存，所有操作均经本客户端调用本地服务。
- 本模块不记录令牌、配对码、正文、查询原文或剪贴板内容到日志。
"""

from __future__ import annotations

import json
import os
import re
import struct
import subprocess
from datetime import datetime
import sys
import threading
import uuid
from dataclasses import dataclass, field
from typing import Any, Callable, Dict, List, Optional, Protocol, Tuple

PROTOCOL_VERSION = 1
MAX_FRAME_BYTES = 1024 * 1024  # 1 MiB

PROFILE_PATTERN = re.compile(r"^test-\d{8}$")
ENTRY_ID_PATTERN = re.compile(r"^mem_[0-9A-HJKMNP-TV-Z]{26}$")
REF_PATTERN = re.compile(r"^(mem_[0-9A-HJKMNP-TV-Z]{26})@v([1-9]\d*)$")

# ---------------------------------------------------------------------------
# 展示文案映射（遵循产品交互设计方案 §4 与 §7.5 诚实文案规范）
# ---------------------------------------------------------------------------

CATEGORY_LABELS: Dict[str, str] = {
    "fact": "基本信息",
    "preference": "偏好习惯",
    "experience": "经历经验",
    "relationship": "人际关系",
    "plan": "工作与计划",
    "inference": "推测待核实",
}

SOURCE_LABELS: Dict[str, str] = {
    "manual": "手动录入",
    "chat_capture": "选文收藏",
    "import": "导入资料",
    "inference": "整理推断",
    "system": "系统记录",
}

CONFIRMATION_BADGES: Dict[str, Tuple[str, str, str, str]] = {
    # key -> (显示文字, 背景色, 边框色, 前景色)
    "confirmed": ("● 已确认", "#E6F4EC", "#B8DFC6", "#1E603A"),
    "pending": ("◐ 待确认", "#FEF3DC", "#F2D28B", "#8A5600"),
    "voided": ("⊘ 已作废", "#EFEFED", "#D3D1CC", "#666660"),
    "collection": ("▤ 收藏原文", "#F3EEE5", "#D9CEBC", "#5D4B32"),
    "purge_pending": ("⧗ 删除处理中", "#FDECEB", "#EAB9B5", "#8B2C28"),
    "purge_failed": ("⚠ 清理失败，已停用", "#FBE4E2", "#DF9E98", "#8B1F1B"),
}

VISIBILITY_BADGES: Dict[str, Tuple[str, str, str, str]] = {
    "private": ("🛡 仅自己可见", "#EDF1F5", "#C7D2DE", "#384B5F"),
    "grantable_no_grant": ("🔓 可共享 · 暂无授权", "#EEF4F6", "#BDD1DA", "#2B5B78"),
    "granted": ("🔒 已授权共享", "#EAEAF8", "#B9BCE8", "#33388A"),
    "granted_paused": ("🔒 已授权（暂停返回）", "#F4F1EA", "#D7CEBE", "#6E5A36"),
    "no_longer_shared": ("○ 不再共享", "#EFEFED", "#D3D1CC", "#666660"),
}

RESULT_CODE_LABELS: Dict[str, str] = {
    "COLLECTION_CREATED": "已存入收藏夹，未改变「关于我」",
    "DRAFT_CREATED": "已新建待确认卡片，仅自己可见",
    "CONFIRMED": "已确认为有效事实（仍保持原共享设置）",
    "SHARING_UPDATED": "共享记忆已更新",
    "VERSION_CREATED": "已生成新版本，等待确认",
    "UPDATED": "共享记忆已更新（已生成新版本）",
    "VOIDED": "已作废，不再参与共享",
    "RESTORED": "已恢复为待确认，仅自己可见",
    "GRANT_CREATED": "共享记忆已更新",
    "GRANT_REVOKED": "已撤销授权，后续不再共享",
    "RETURNED": "已返回",
    "MISS": "已执行检索，未命中",
    "NO_RESULTS": "未返回结果",
    "INSERTED_TO_INPUT": "曾填入",
    "COPIED_TO_CLIPBOARD": "已复制，请手动粘贴",
    "INSERT_CANCELLED_BY_USER": "预览取消（未插入）",
    "TARGET_UNRECOGNIZED": "无法核验目标，已停止自动填入",
    "TARGET_CHANGED": "目标窗口或输入框已变化，已停止自动写入",
    "TARGET_CLOSED": "目标窗口或输入框已关闭，已停止自动写入",
    "TARGET_PROTECTED": "目标属于受保护输入区域，已拒绝自动写入",
    "INSERT_UNVERIFIED": "填入结果无法核实，请先检查输入框（未自动重试）",
    "INSERT_FAILED": "填入失败",
    "COPY_FAILED": "复制失败，请重试或取消",
    "HOTKEY_CONFLICT": "全局热键已被占用，请在设置中更换快捷键",
    "PURGE_PENDING": "删除处理中",
    "PURGED": "已从共享记忆删除",
    "PURGE_FAILED": "清理失败，卡片已停用",
    "DENIED_NO_GRANT": "拒绝：无有效授权",
    "DENIED_EXPIRED": "拒绝：授权或卡片已过期",
    "DENIED_CAPABILITY": "拒绝：无此操作权限",
    "DENIED_PRIVATE": "拒绝：卡片仅自己可见",
    "DENIED_UNCONFIRMED": "拒绝：卡片待确认",
    "DENIED_CONFLICT": "拒绝：卡片存在未决冲突",
    "DENIED_SENSITIVE": "拒绝：敏感卡片默认不共享",
    "DENIED_SCOPE": "拒绝：超出授权范围",
    "SUBJECT_REQUIRED": "请先明确主体归属再确认",
    "STALE_ENTRY": "卡片已更新，请刷新后重试",
    "STALE_PREVIEW": "预览已过期或范围已变化，请重新预览",
    "STALE_GRANT": "授权状态已变化，请刷新后再撤销",
    "INVALID_SCOPE": "授权范围无效，请检查分类与卡片选择",
    "LOCAL_SERVICE_UNAVAILABLE": "本地记忆服务不可用",
    "INDEX_MAINTENANCE": "索引维护中",
    "AUTH_FAILED": "身份验证失败",
    "INVALID_PARAMS": "请求参数不符合约定",
    "UNSUPPORTED_VERSION": "协议版本不兼容",
    "NOT_FOUND": "条目不存在或已删除",
}

ACTION_LABELS: Dict[str, str] = {
    "collection_create": "收藏原文",
    "memory_create": "新建卡片",
    "memory_confirm": "确认事实",
    "memory_set_sharing": "调整共享范围",
    "memory_update": "更正卡片",
    "memory_void": "设为作废",
    "memory_restore": "恢复待确认",
    "preview_insert": "手动插入",
    "preview_copy": "手动复制",
    "preview_cancel": "预览取消",
    "preview_check": "预览核验",
    "hotkey_conflict": "热键注册",
    "grant_save": "更新授权",
    "grant_revoke": "撤销授权",
    "query": "客户端查询",
    "deny": "拦截请求",
    "purge_prepare": "申请彻底删除",
    "purge_commit": "开始彻底删除",
    "purge_done": "完成彻底删除",
    "purge_failed": "清理失败",
    "purge_retry": "重试清理",
}


def format_subject(subject: Optional[str]) -> str:
    if not subject or subject == "unknown":
        return "待你确认（未注明）"
    if subject == "user:local":
        return "我本人"
    if subject.startswith("user:"):
        return f"我本人（{subject[5:]}）"
    if subject.startswith("project:"):
        return f"项目·{subject[8:]}"
    if subject.startswith("other:"):
        return f"其他·{subject[6:]}"
    return subject


def format_speaker(speaker: Optional[str]) -> str:
    if not speaker or speaker == "unknown":
        return "未注明"
    if speaker == "user:local":
        return "我本人"
    if speaker.startswith("user:"):
        return f"本人（{speaker[5:]}）"
    if speaker.startswith("assistant:"):
        return f"AI 助手（{speaker[10:]}）"
    if speaker.startswith("other:"):
        return f"他人（{speaker[6:]}）"
    return speaker


def format_category(category: Optional[str]) -> str:
    if not category:
        return "收藏原文"
    return CATEGORY_LABELS.get(category, category)


def format_source(source: Optional[str]) -> str:
    if not source:
        return "未知来源"
    return SOURCE_LABELS.get(source, source)


def format_result_code(code: Optional[str]) -> str:
    if not code:
        return ""
    return RESULT_CODE_LABELS.get(code, code)


def format_action(action: Optional[str]) -> str:
    if not action:
        return ""
    return ACTION_LABELS.get(action, action)


def parse_ref(ref: str) -> Optional[Tuple[str, int]]:
    match = REF_PATTERN.match(ref or "")
    if not match:
        return None
    return match.group(1), int(match.group(2))


def make_ref(entry_id: str, version: int) -> str:
    return f"{entry_id}@v{version}"


def resolve_visibility_badge_key(item: Dict[str, Any]) -> str:
    """根据卡片状态与有效授权集合决定独立的可见范围锁头徽章。"""
    if item.get("kind") == "collection":
        return "private"
    lifecycle = item.get("lifecycle", "active")
    if lifecycle == "voided":
        return "no_longer_shared"
    if item.get("purge_state") in ("PURGE_PENDING", "PURGE_FAILED", "PURGED"):
        return "no_longer_shared"
    sharing_scope = item.get("sharing_scope", "private")
    if sharing_scope != "grantable":
        return "private"
    covered_clients = item.get("covered_clients") or []
    has_ever_granted = bool(item.get("was_granted"))
    if covered_clients:
        eligible_for_query = (
            item.get("confirmation") == "confirmed"
            and item.get("sensitivity", "normal") == "normal"
            and item.get("conflict_state", "none") == "none"
            and lifecycle == "active"
            and not item.get("is_expired")
        )
        return "granted" if eligible_for_query else "granted_paused"
    if has_ever_granted:
        return "no_longer_shared"
    return "grantable_no_grant"


def resolve_status_badge_key(item: Dict[str, Any]) -> str:
    """决定独立的卡片状态徽章。"""
    if item.get("kind") == "collection":
        return "collection"
    purge_state = item.get("purge_state")
    if purge_state == "PURGE_PENDING":
        return "purge_pending"
    if purge_state == "PURGE_FAILED":
        return "purge_failed"
    if item.get("lifecycle") == "voided":
        return "voided"
    confirmation = item.get("confirmation", "pending")
    return "confirmed" if confirmation == "confirmed" else "pending"


# ---------------------------------------------------------------------------
# 4 字节小端长度前缀 + UTF-8 JSON 帧编解码
# ---------------------------------------------------------------------------


class ProtocolError(Exception):
    """帧编解码或协议格式错误。"""

    def __init__(self, code: str, message: str = "") -> None:
        super().__init__(message or code)
        self.code = code
        self.message = message or code


class ServiceUnavailableError(ProtocolError):
    """本地记忆服务未启动、断开或超时。"""

    def __init__(self, message: str = "本地记忆服务不可用") -> None:
        super().__init__("LOCAL_SERVICE_UNAVAILABLE", message)


class RpcError(ProtocolError):
    """服务端返回了业务错误码。"""

    def __init__(self, code: str, message: str = "", data: Optional[Dict[str, Any]] = None) -> None:
        super().__init__(code, message or format_result_code(code))
        self.data = data if data is not None else {}


def encode_frame(payload: Dict[str, Any]) -> bytes:
    """将 JSON 对象编码为 4 字节小端无符号长度 + UTF-8 字节帧。"""
    raw = json.dumps(payload, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    if len(raw) > MAX_FRAME_BYTES:
        raise ProtocolError("INVALID_PARAMS", "消息帧超过 1 MiB 上限")
    return struct.pack("<I", len(raw)) + raw


def decode_frame_header(header: bytes) -> int:
    if len(header) != 4:
        raise ProtocolError("LOCAL_SERVICE_UNAVAILABLE", "消息帧头不完整")
    (length,) = struct.unpack("<I", header)
    if length == 0 or length > MAX_FRAME_BYTES:
        raise ProtocolError("INVALID_PARAMS", "消息帧长度非法")
    return length


def decode_frame_body(body: bytes) -> Dict[str, Any]:
    try:
        obj = json.loads(body.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise ProtocolError("INVALID_PARAMS", "消息帧不是有效 UTF-8 JSON") from exc
    if not isinstance(obj, dict):
        raise ProtocolError("INVALID_PARAMS", "消息帧必须是 JSON 对象")
    return obj


# ---------------------------------------------------------------------------
# 管道路径解析与传输层抽象
# ---------------------------------------------------------------------------


def get_current_windows_sid() -> str:
    """获取当前系统用户 SID（仅用于构造本地命名管道路径）。"""
    if sys.platform != "win32":
        return str(os.getuid()) if hasattr(os, "getuid") else "local"
    try:
        proc = subprocess.run(
            ["whoami", "/user", "/fo", "csv", "/nh"],
            capture_output=True,
            text=False,
            timeout=5,
            check=False,
        )
        if proc.returncode == 0 and proc.stdout.strip():
            sid = re.search(rb'"(S-1-[0-9-]+)"', proc.stdout)
            if sid:
                return sid.group(1).decode("ascii")
    except Exception:
        pass
    return "unknown-sid"


def build_pipe_name(profile: str, sid: Optional[str] = None) -> str:
    if not PROFILE_PATTERN.match(profile or ""):
        raise ValueError("配置名必须符合 test- 加八位数字，例如 test-47392016")
    resolved_sid = sid or get_current_windows_sid()
    return rf"\\.\pipe\MemoryBridge.{resolved_sid}.{profile}.v1"


class FramedTransport(Protocol):
    """双向帧传输接口（便于在命名管道与进程内协议替身之间切换）。"""

    def send_and_receive(self, frame: bytes) -> bytes:
        ...

    def close(self) -> None:
        ...


class WindowsNamedPipeTransport:
    """通过 Windows 命名管道发送/接收 4 字节小端长度前缀帧。"""

    def __init__(self, pipe_name: str, timeout_sec: float = 3.0) -> None:
        self.pipe_name = pipe_name
        self.timeout_sec = timeout_sec
        self._handle: Any = None
        self._lock = threading.Lock()

    def _ensure_open(self) -> Any:
        if self._handle is not None:
            return self._handle
        try:
            self._handle = open(self.pipe_name, "r+b", buffering=0)
            return self._handle
        except OSError as exc:
            raise ServiceUnavailableError(f"无法连接到本地管道：{self.pipe_name}") from exc

    def _read_exact(self, handle: Any, size: int) -> bytes:
        chunks: List[bytes] = []
        remaining = size
        while remaining > 0:
            chunk = handle.read(remaining)
            if not chunk:
                raise ServiceUnavailableError("本地记忆服务连接已断开")
            chunks.append(chunk)
            remaining -= len(chunk)
        return b"".join(chunks)

    def send_and_receive(self, frame: bytes) -> bytes:
        with self._lock:
            try:
                handle = self._ensure_open()
                handle.write(frame)
                handle.flush()
                header = self._read_exact(handle, 4)
                length = decode_frame_header(header)
                return self._read_exact(handle, length)
            except ServiceUnavailableError:
                self.close()
                raise
            except OSError as exc:
                self.close()
                raise ServiceUnavailableError("与本地记忆服务通信失败") from exc

    def close(self) -> None:
        handle = self._handle
        self._handle = None
        if handle is not None:
            try:
                handle.close()
            except OSError:
                pass


# ---------------------------------------------------------------------------
# 桌面 RPC 客户端（无本地持久化，不缓存正文）
# ---------------------------------------------------------------------------

READ_ONLY_METHODS = frozenset({"status.get", "library.search", "library.preview", "history.list", "clients.list", "library.get"})

SUCCESS_CODES = frozenset(
    {
        "INDEX_REBUILT",
        "AUTHENTICATED",
        "COLLECTION_CREATED",
        "DRAFT_CREATED",
        "SEARCHED",
        "PREVIEW_READY",
        "PREVIEW_VALID",
        "RECORDED",
        "CONFIRMED",
        "SHARING_UPDATED",
        "VERSION_CREATED",
        "PAIRING_APPROVED",
        "PURGED",
        "PURGE_FAILED",
        "UPDATED",
        "VOIDED",
        "RESTORED",
        "GRANT_PREVIEW",
        "GRANT_CREATED",
        "GRANT_REVOKED",
        "RETURNED",
        "NO_RESULTS",
        "STATUS",
        "HISTORY",
        "PURGE_CONFIRM_REQUIRED",
        "PURGE_PENDING",
        "CLIENTS",
        "ENTRY",
    }
)


@dataclass
class RpcResponse:
    code: str
    data: Dict[str, Any] = field(default_factory=dict)
    request_id: str = ""


class MemoryBridgeClient:
    """面向桌面主窗口的本地服务客户端。

    约束：
    - 每次连接先完成 auth 握手。
    - 只读请求遇到通信中断最多自动重试 1 次；写请求绝不自动重放。
    - 令牌仅保存在内存中，绝不写入日志、错误消息或参数。
    """

    def __init__(
        self,
        transport_factory: Callable[[], FramedTransport],
        principal: str = "desktop",
        token: str = "",
        mode_label: str = "本地服务",
    ) -> None:
        self._transport_factory = transport_factory
        self._principal = principal
        self._token = token
        self.mode_label = mode_label
        self._transport: Optional[FramedTransport] = None
        self._authenticated = False
        self._lock = threading.Lock()
        self.last_error_code: Optional[str] = None
        self.last_error_message: str = ""

    def _connect_and_auth(self) -> FramedTransport:
        if self._transport is not None and self._authenticated:
            return self._transport
        self.close()
        transport = self._transport_factory()
        try:
            auth_frame = encode_frame(
                {
                    "v": PROTOCOL_VERSION,
                    "auth": {
                        "principal": self._principal,
                        "token": self._token,
                    },
                }
            )
            resp_body = transport.send_and_receive(auth_frame)
            resp = decode_frame_body(resp_body)
            if resp.get("v") != PROTOCOL_VERSION:
                raise RpcError("UNSUPPORTED_VERSION", "协议版本不兼容")
            if resp.get("code") != "AUTHENTICATED":
                raise RpcError("AUTH_FAILED", "身份验证失败，请检查配对凭据")
            self._transport = transport
            self._authenticated = True
            return transport
        except Exception:
            try:
                transport.close()
            except Exception:
                pass
            raise

    def close(self) -> None:
        transport = self._transport
        self._transport = None
        self._authenticated = False
        if transport is not None:
            try:
                transport.close()
            except Exception:
                pass

    def call(self, method: str, params: Optional[Dict[str, Any]] = None) -> RpcResponse:
        req_id = f"r_{uuid.uuid4().hex[:12]}"
        payload = {
            "v": PROTOCOL_VERSION,
            "request_id": req_id,
            "method": method,
            "params": params if params is not None else {},
        }
        frame = encode_frame(payload)
        max_attempts = 2 if method in READ_ONLY_METHODS else 1
        last_exc: Optional[Exception] = None

        with self._lock:
            for attempt in range(max_attempts):
                try:
                    transport = self._connect_and_auth()
                    resp_body = transport.send_and_receive(frame)
                    resp = decode_frame_body(resp_body)
                    if resp.get("v") != PROTOCOL_VERSION:
                        raise RpcError("UNSUPPORTED_VERSION")
                    code = str(resp.get("code", ""))
                    data = resp.get("data")
                    if not isinstance(data, dict):
                        data = {}
                    if code == "LOCAL_SERVICE_UNAVAILABLE":
                        self.last_error_code = code
                        self.last_error_message = "本地记忆服务不可用"
                        raise ServiceUnavailableError("本地记忆服务不可用")
                    if code not in SUCCESS_CODES:
                        self.last_error_code = code
                        self.last_error_message = format_result_code(code)
                        raise RpcError(code, format_result_code(code), data)
                    self.last_error_code = None
                    self.last_error_message = ""
                    return RpcResponse(code=code, data=data, request_id=str(resp.get("request_id", req_id)))
                except ServiceUnavailableError as exc:
                    self.close()
                    last_exc = exc
                    self.last_error_code = "LOCAL_SERVICE_UNAVAILABLE"
                    self.last_error_message = exc.message
                    if attempt + 1 < max_attempts:
                        continue
                    raise
                except RpcError:
                    raise
                except ProtocolError as exc:
                    self.close()
                    self.last_error_code = exc.code
                    self.last_error_message = exc.message
                    raise ServiceUnavailableError(exc.message) from exc

        assert last_exc is not None
        raise last_exc

    # --- 便捷包装：全部严格映射到第一阶段接口约定 ---

    def get_status(self, client_id: Optional[str] = None, operation_id: Optional[str] = None) -> RpcResponse:
        params: Dict[str, Any] = {}
        if client_id:
            params["client_id"] = client_id
        elif operation_id:
            params["operation_id"] = operation_id
        return self.call("status.get", params)

    def create_collection(
        self,
        body: str,
        source: str = "chat_capture",
        client: str = "unknown",
        speaker: str = "unknown",
        subject: str = "unknown",
        session_ref: str = "unavailable",
        message_ref: str = "unavailable",
        captured_at: Optional[str] = None,
    ) -> RpcResponse:
        prov: Dict[str, Any] = {
            "client": client or "unknown",
            "session_ref": session_ref or "unavailable",
            "message_ref": message_ref or "unavailable",
        }
        prov["captured_at"] = captured_at or datetime.now().astimezone().isoformat()
        return self.call(
            "collection.create",
            {
                "body": body,
                "source": source,
                "provenance": prov,
                "speaker": speaker or "unknown",
                "subject": subject or "unknown",
            },
        )

    def create_memory(
        self,
        body: str,
        category: str,
        subject: str = "unknown",
        speaker: str = "unknown",
        source: str = "manual",
        client: str = "desktop",
        derived_from: Optional[List[str]] = None,
        sensitivity: str = "normal",
        session_ref: str = "unavailable",
        message_ref: str = "unavailable",
        captured_at: Optional[str] = None,
    ) -> RpcResponse:
        params: Dict[str, Any] = {
            "body": body,
            "category": category,
            "subject": subject or "unknown",
            "derived_from": list(derived_from or []),
            "sensitivity": sensitivity,
        }
        if not derived_from:
            params["speaker"] = speaker or "unknown"
            params["source"] = source
            prov: Dict[str, Any] = {
                "client": client or "desktop",
                "session_ref": session_ref or "unavailable",
                "message_ref": message_ref or "unavailable",
            }
            prov["captured_at"] = captured_at or datetime.now().astimezone().isoformat()
            params["provenance"] = prov
        return self.call("memory.create", params)

    def search_library(
        self,
        kind: str,
        query: str = "",
        speaker: Optional[str] = None,
        subject: Optional[str] = None,
        limit: int = 50,
    ) -> RpcResponse:
        params: Dict[str, Any] = {"kind": kind, "limit": limit}
        if query.strip():
            params["query"] = query
        if speaker:
            params["speaker"] = speaker
        if subject:
            params["subject"] = subject
        return self.call("library.search", params)

    def get_entry(self, ref: str) -> RpcResponse:
        return self.call("library.get", {"ref": ref})

    def preview_entry(self, ref: str) -> RpcResponse:
        return self.call("library.preview", {"ref": ref})

    def check_preview(self, preview_id: str, action: str) -> RpcResponse:
        return self.call("preview.check", {"preview_id": preview_id, "action": action})

    def finish_preview(
        self,
        preview_id: str,
        result_code: str,
        target: Optional[Dict[str, str]] = None,
    ) -> RpcResponse:
        params: Dict[str, Any] = {"preview_id": preview_id, "result_code": result_code}
        if target:
            params["target"] = target
        return self.call("preview.finish", params)

    def confirm_memory(self, ref: str, if_updated_at: str) -> RpcResponse:
        return self.call("memory.confirm", {"ref": ref, "if_updated_at": if_updated_at})

    def set_sharing(self, ref: str, if_updated_at: str, sharing_scope: str) -> RpcResponse:
        return self.call(
            "memory.set_sharing",
            {"ref": ref, "if_updated_at": if_updated_at, "sharing_scope": sharing_scope},
        )

    def update_memory(
        self,
        ref: str,
        if_updated_at: str,
        body: str,
        category: str,
        subject: str,
        speaker: str = "unknown",
        sensitivity: str = "normal",
    ) -> RpcResponse:
        return self.call(
            "memory.update",
            {
                "ref": ref,
                "if_updated_at": if_updated_at,
                "body": body,
                "category": category,
                "subject": subject or "unknown",
                "speaker": speaker or "unknown",
                "sensitivity": sensitivity,
            },
        )

    def set_lifecycle(self, ref: str, if_updated_at: str, lifecycle: str) -> RpcResponse:
        return self.call(
            "memory.set_lifecycle",
            {"ref": ref, "if_updated_at": if_updated_at, "lifecycle": lifecycle},
        )

    def list_clients(self) -> RpcResponse:
        return self.call("clients.list", {})

    def preview_grant(
        self,
        client_id: str,
        scope: Dict[str, Any],
        max_results: int = 3,
        allow_sensitive: bool = False,
        expires_at: Optional[str] = None,
    ) -> RpcResponse:
        return self.call(
            "grant.preview",
            {
                "client_id": client_id,
                "capability": "memory.search",
                "scope": scope,
                "max_results": max_results,
                "allow_sensitive": allow_sensitive,
                "expires_at": expires_at,
            },
        )

    def save_grant(self, preview_id: str) -> RpcResponse:
        return self.call("grant.save", {"preview_id": preview_id})

    def revoke_grant(self, client_id: str, grant_id: str) -> RpcResponse:
        return self.call(
            "grant.revoke",
            {"client_id": client_id, "capability": "memory.search", "grant_id": grant_id},
        )

    def list_history(self, client_id: Optional[str] = None, limit: int = 50) -> RpcResponse:
        params: Dict[str, Any] = {"limit": limit}
        if client_id:
            params["client_id"] = client_id
        return self.call("history.list", params)

    def prepare_purge(self, ref: str, if_updated_at: str) -> RpcResponse:
        return self.call("purge.prepare", {"ref": ref, "if_updated_at": if_updated_at})

    def commit_purge(self, confirmation_id: str, ref: str) -> RpcResponse:
        return self.call("purge.commit", {"confirmation_id": confirmation_id, "ref": ref})

    def retry_purge(self, operation_id: str) -> RpcResponse:
        return self.call("purge.retry", {"operation_id": operation_id})
