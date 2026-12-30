"""Transport over inherited process handles. The named-pipe prototype runs separately."""
import os
from pathlib import Path
import subprocess
import re
import unicodedata
from cabinet.protocol import (
    MemoryBridgeClient, ServiceUnavailableError, ProtocolError, decode_frame_header,
    format_result_code, resolve_visibility_badge_key,
)

APP = Path(__file__).resolve().parents[1]
DATA = Path(os.environ['LOCALAPPDATA']) / 'MemoryBridge' / 'Cabinet'
PEERS = {'cli_localA': '练习甲', 'cli_localB': '练习乙'}
CATEGORIES = {'fact': '事实', 'preference': '偏好', 'experience': '经历', 'relationship': '关系', 'plan': '计划'}
MESSAGES = {
    'BAD_BACKUP': '口令错误，或备份文件已损坏。',
    'WRONG_LIBRARY': '不是这个卡片箱的备份。为保护删除记录，已取消恢复。',
    'PASSWORD_SHORT': '请使用至少 10 个字符的备份口令。',
    'BACKUP_INCOMPLETE': '有文件缺失、待清理或待复核。请先处理，旧备份仍可用。',
    'BACKUP_SIZE': '本次备份超出 64 MiB 限制。',
    'STATE_CONFLICT': '卡片有冲突、已变化或版本不完整，请刷新后核对。',
    'PREVIEW_INVALID': '预览已失效，请重新选择卡片。',
    'INTERNAL_ERROR': '本机操作未完成，请刷新后核对磁盘和文件状态。',
    'LOCAL_SERVICE_UNAVAILABLE': '卡片箱未连接。请确认没有重复打开，并检查 .NET 10 运行环境。',
    'INVALID_PARAMS': '请检查正文、名称和来源。名称不能有空格，正文最多 10 万字符。',
    'DISPUTE_OPEN': '已暂停两张卡的共享', 'DISPUTE_RESOLVED': '已处理冲突',
    'BACKED_UP': '已创建加密备份', 'RECOVERED': '已核对备份并重建索引',
    'INDEX_REBUILT': '索引已重建', 'DRAFT_CREATED': '已新建私有候选',
}

def label(code):
    return MESSAGES.get(code, format_result_code(code))

def visibility(row):
    if row['lifecycle']=='retracted':
        return '已停用'
    if row.get('peer'):
        return '暂停共享'
    state=resolve_visibility_badge_key(dict(row,covered_clients=row['covered']))
    return {'private':'仅自己可见','grantable_no_grant':'可共享 · 未授权',
            'granted':'可读 · '+'、'.join(PEERS.get(x,'未知') for x in row['covered']),
            'granted_paused':'有授权 · 暂停返回','no_longer_shared':'已停用'}[state]

def phrases(text):
    """On-demand quote selection only, no inferred identity or remote model."""
    out, seen = [], set()
    for part in re.split(r'(?<=[。！？!?；])|[\r\n]+', text):
        value=part.strip()
        key=' '.join(unicodedata.normalize('NFKC', value).casefold().split())
        if key and key not in seen:
            out.append(value)
            seen.add(key)
    return out

class Child:
    def __init__(self):
        exe=APP / 'runtime' / 'MemoryBridge.Cabinet.exe'
        try:
            self.p=subprocess.Popen([str(exe)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,
                                    cwd=exe.parent,creationflags=subprocess.CREATE_NO_WINDOW,close_fds=True)
        except OSError as e:
            raise ServiceUnavailableError() from e

    def send_and_receive(self,frame):
        try:
            self.p.stdin.write(frame)
            self.p.stdin.flush()
            head=self.p.stdout.read(4)
            if len(head)!=4:
                raise ServiceUnavailableError()
            length=decode_frame_header(head)
            data=self.p.stdout.read(length)
            if len(data)!=length:
                raise ServiceUnavailableError()
            return data
        except (ValueError,OSError) as exc:
            raise ServiceUnavailableError() from exc

    def close(self):
        try:
            self.p.stdin.close()
        except OSError:
            pass
        self.p.stdout.close()
        try:
            self.p.wait(timeout=5)
        except subprocess.TimeoutExpired:
            self.p.terminate()
            self.p.wait(timeout=3)

class Cabinet(MemoryBridgeClient):
    def __init__(self):
        super().__init__(Child, mode_label='独立离线库')

    def _connect_and_auth(self):
        # The offline engine has no named pipe, listener, account or adapter login.
        # It exists only for the lifetime of the two inherited anonymous pipes.
        if self._transport is None:
            self._transport=Child()
        return self._transport

    def rpc(self,method,**kw):
        return self.call(method,kw).data

    def catalog(self,query=''):
        batch=[]
        while True:
            page=self.rpc('local.catalog',offset=len(batch),query=query.strip())
            batch.extend(page['items'])
            if len(batch)>=page['total'] or not page['items']:
                return dict(page,items=batch)

    def pair(self,one,two,keep=None):
        params=dict(ref=one['ref'],if_updated_at=one['updated_at'],other=two['ref'],other_time=two['updated_at'])
        if keep is not None:
            return self.rpc('local.resolve',keep=keep,**params)
        return self.rpc('local.dispute',**params)

    def probe(self,peer,query):
        return self.rpc('local.probe',client_id=peer,query=query)['items']

    def purge_result(self,reply):
        if reply.code=='PURGED':
            return 'PURGED'
        return self.get_status(operation_id=reply.data['operation_id']).data['operation']['state']

    def copy_once(self,preview,text,writer):
        if not text.strip():
            raise ValueError("副本为空。")
        token=preview['preview_id']
        self.check_preview(token,'copy_to_clipboard')
        try:
            writer(text)
        except Exception:
            self.finish_preview(token,'COPY_FAILED')
            raise ValueError('系统未允许复制，请重新预览。') from None
        try:
            self.finish_preview(token,'COPIED_TO_CLIPBOARD')
        except ProtocolError:
            return '已复制，记录未完成。请手动粘贴，不要重复复制。'
        return '已复制，请自行粘贴。未发送消息。'
