"""Every test spawns the published engine, in a fresh synthetic LOCALAPPDATA."""
from pathlib import Path
import os
import sqlite3
from tempfile import TemporaryDirectory
import unittest
import uuid
from unittest.mock import patch

from cabinet.client import Cabinet, PEERS, ProtocolError, phrases
A,B = PEERS

class Store(unittest.TestCase):
    def setUp(self):
        tmp=TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        env=patch.dict(os.environ,LOCALAPPDATA=tmp.name)
        env.start()
        self.addCleanup(env.stop)
        self.home=Path(tmp.name)/'MemoryBridge'/'Cabinet'
        self.c=Cabinet()
        self.addCleanup(self.c.close)
        self.tag=uuid.uuid4().hex

    def new(self,text=None,subject='user:local'):
        return self.c.create_memory(text or self.tag,'preference',subject,'user:local').data

    def set_share(self,m,area='grantable'):
        return self.c.set_sharing(m['ref'],m['updated_at'],area).data

    def confirm(self,m):
        return self.c.confirm_memory(m['ref'],m['updated_at']).data

    def grant(self,peer,refs=None):
        scope={'mode':'entries' if refs else 'categories','entry_ids':[r.split('@')[0] for r in refs or []],
               'categories':[] if refs else ['preference']}
        p=self.c.rpc('grant.preview',client_id=peer,scope=scope,capability='memory.search')
        return self.c.save_grant(p['preview_id']).data['grant_id']

    def purge(self,m):
        confirm=self.c.prepare_purge(m['ref'],m['updated_at']).data['confirmation_id']
        result=self.c.commit_purge(confirm,m['ref'])
        self.assertEqual(self.c.purge_result(result),'PURGED')

    def revise(self,m,text,**fields):
        current=self.c.get_entry(m['ref']).data
        info={k:current[k] for k in ('category','subject','speaker','sensitivity')}
        info.update(fields)
        return self.c.rpc('local.revise',ref=m['ref'],if_updated_at=m['updated_at'],
                          body=text,client='桌面测试',**info)

    def test_collect_attribute_derive_and_restart(self):
        c=self.c
        f=c.create_collection('杭州攻略。不要推定为居住地。',client='助手C').data
        f=self.revise(f,'杭州攻略。不要推定为居住地。',speaker='assistant:助手C',subject='project:旅行')
        c.close()
        self.assertEqual(len(c.catalog('助手C')['items']),1)
        self.assertEqual(c.get_entry(f['ref']).data['speaker'],'assistant:助手C')
        self.assertEqual(c.rpc('local.version',ref=f['ref'].split('@')[0]+'@v1')['speaker'],'unknown')
        m=c.create_memory('出行看天气','plan','unknown',derived_from=[f['ref']]).data
        with self.assertRaises(ProtocolError) as x: self.confirm(m)
        self.assertEqual(x.exception.code,'SUBJECT_REQUIRED')
        m=self.revise(m,'出行看天气',subject='project:旅行')
        self.assertEqual(self.confirm(m)['sharing_scope'],'private')
        self.assertEqual(len(c.catalog('杭州')['items']),1)
        self.grant(A)
        self.assertFalse(c.probe(A,'杭州'))

    def test_two_callers_private_scope_revoke(self):
        m=self.new()
        n=self.new(self.tag+'乙')
        g=self.grant(A,[m['ref']])
        m=self.confirm(m)
        self.assertFalse(self.c.probe(A,self.tag))
        m=self.set_share(m)
        self.set_share(self.confirm(n))
        self.assertTrue([x['ref'] for x in self.c.probe(A,self.tag)]==[m['ref']])
        self.assertFalse(self.c.probe(B,self.tag))
        self.grant(B)
        self.assertEqual(len(self.c.probe(B,self.tag)),2)
        self.c.revoke_grant(A,g)
        self.c.close()
        self.assertFalse(self.c.probe(A,self.tag))
        self.assertEqual(len(self.c.probe(B,self.tag)),2)
        with self.assertRaises(ProtocolError): self.c.probe('cli_unknown',self.tag)

    def test_revise_old_version_index_and_stale_requests(self):
        m=self.set_share(self.confirm(self.new()))
        self.grant(A)
        old=m.copy()
        m=self.revise(m,'新偏好')
        with self.assertRaises(ProtocolError): self.revise(old,'旧页面写入')
        c=self.c
        c.close()
        self.assertEqual(c.rpc('index.rebuild')['indexed'],1)
        self.assertFalse(c.search_library('memory',self.tag).data['items'])
        self.assertTrue(c.rpc('local.version',ref=old['ref'])['body']==self.tag)
        self.assertFalse(c.probe(A,'新偏好'))
        self.set_share(self.confirm(m))
        self.assertTrue(c.probe(A,'新偏好')[0]['ref']==m['ref'])

    def test_void_and_restore(self):
        m=self.set_share(self.confirm(self.new()))
        self.grant(A)
        v=self.c.set_lifecycle(m['ref'],m['updated_at'],'voided').data
        self.c.close()
        self.assertFalse(self.c.probe(A,self.tag))
        self.assertFalse(self.c.search_library('memory',self.tag).data['items'])
        self.assertEqual(self.c.catalog()['items'][0]['lifecycle'],'retracted')
        with self.assertRaises(ProtocolError): self.confirm(v)
        self.c.set_lifecycle(v['ref'],v['updated_at'],'active')
        f=self.c.get_entry(m['ref']).data
        self.assertEqual((f['sharing_scope'],f['confirmation']),('private','pending'))

    def test_dispute_after_restart_blocks_both(self):
        c=self.c
        x=self.set_share(self.confirm(self.new(self.tag+'加糖')))
        y=self.set_share(self.confirm(self.new(self.tag+'无糖')))
        self.grant(A)
        self.assertEqual(len(c.probe(A,self.tag)),2)
        c.pair(x,y)
        c.close()
        self.assertFalse(c.probe(A,self.tag))
        x,y=[c.get_entry(k['ref']).data for k in (x,y)]
        with self.assertRaises(ProtocolError): self.confirm(x)
        c.pair(x,y,'right')
        self.assertEqual(c.get_entry(x['ref']).data['lifecycle'],'retracted')
        self.assertEqual(c.get_entry(y['ref']).data['confirmation'],'pending')
        self.assertFalse(c.probe(A,self.tag))

    def test_purge_removes_body_history_index_and_access(self):
        m=self.new()
        initial=m['ref']
        m=self.set_share(self.confirm(self.revise(m,'更新'+self.tag)))
        self.grant(A,[m['ref']])
        self.assertTrue(self.c.probe(A,self.tag))
        self.purge(m)
        self.c.close()
        self.c.rpc('index.rebuild')
        self.assertFalse(self.c.catalog()['items'])
        self.assertFalse(self.c.probe(A,self.tag))
        with self.assertRaises(ProtocolError): self.c.rpc('local.version',ref=initial)
        for folder in ['entries','history','logs','tmp','cache','inbox']:
            for f in (self.home/folder).rglob('*'):
                if f.is_file(): self.assertFalse(self.tag.encode() in f.read_bytes())
        self.assertFalse(self.tag.encode() in (self.home/'index.db').read_bytes())

    def test_recovery_from_locked_cache(self):
        import ctypes
        from ctypes import wintypes as w
        m=self.new()
        path=self.home/'cache'/'locked.txt'
        path.write_text(self.tag)
        f=ctypes.WinDLL("kernel32",use_last_error=True)
        f.CreateFileW.restype=w.HANDLE
        f.CreateFileW.argtypes=[w.LPCWSTR,w.DWORD,w.DWORD,w.LPVOID,w.DWORD,w.DWORD,w.HANDLE]
        f.CloseHandle.argtypes=[w.HANDLE]
        h=f.CreateFileW(str(path),0x80000000,0,None,3,0,None)
        self.assertNotEqual(h,w.HANDLE(-1).value)
        try:
            token=self.c.prepare_purge(m['ref'],m['updated_at']).data['confirmation_id']
            result=self.c.commit_purge(token,m['ref'])
            self.assertEqual(result.code,'PURGE_FAILED')
            self.c.close()
            self.assertFalse(self.c.catalog()['items'])
        finally: f.CloseHandle(h)
        op=self.c.catalog()['pending'][0]
        self.assertEqual(self.c.purge_result(self.c.retry_purge(op)),'PURGED')
        self.assertFalse(path.exists())

    def test_manual_cancel_copy_and_expired_preview(self):
        c=self.c
        m=self.new()
        p=c.preview_entry(m['ref']).data
        c.rpc('preview.cancel',preview_id=p['preview_id'])
        fake=[]
        with self.assertRaises(ProtocolError): c.copy_once(p,'改动',fake.append)
        self.assertFalse(fake)
        p=c.preview_entry(m['ref']).data
        c.copy_once(p,'改动',fake.append)
        self.assertEqual(fake,['改动'])
        self.assertTrue(c.get_entry(m['ref']).data['body']==self.tag)
        p=c.preview_entry(m['ref']).data
        self.revise(m,'新版本')
        with self.assertRaises(ProtocolError): c.copy_once(p,'过期',fake.append)
        self.assertEqual(fake,['改动'])
        self.assertTrue(all(not x['active_grant'] for x in c.list_clients().data['clients']))

    def test_candidate_same_quote_deduplicated(self):
        c=self.c
        self.assertEqual(phrases('重复。重复。\n另一句！'),['重复。','另一句！'])
        f=c.create_collection('重复。重复。',client='用户选择').data
        params=dict(ref=f['ref'],if_updated_at=f['updated_at'],subject='unknown',category='fact',body='重复。')
        a=c.rpc('local.candidate',**params)
        c.close()
        b=c.rpc('local.candidate',**params)
        self.assertTrue(b['duplicate'] and b['ref']==a['ref'])
        self.assertEqual(len(c.catalog()['items']),2)
        with self.assertRaises(ProtocolError): c.rpc('local.candidate',**dict(params,body='不存在'))

    def test_backup_old_grant_survives_only_as_revoked(self):
        c=self.c
        m=self.set_share(self.confirm(self.new()))
        g=self.grant(A,[m['ref']])
        self.assertTrue(c.probe(A,self.tag))
        obsolete=self.new('将删除'+self.tag)
        changed=self.new('将更新'+self.tag)
        password=uuid.uuid4().hex
        name=c.rpc('local.backup',password=password)['file']
        f=self.home/'backups'/name
        self.assertFalse(self.tag.encode() in f.read_bytes())
        c.revoke_grant(A,g)
        self.purge(obsolete)
        self.revise(changed,'保留新版')
        args=dict(password=password,file=name)
        with self.assertRaises(ProtocolError): c.rpc('local.inspect',**dict(args,password=uuid.uuid4().hex))
        plan=c.rpc('local.inspect',**args)
        self.assertEqual((plan['deleted'],plan['changed'],plan['existing']),(1,1,1))
        c.rpc('local.restore',digest=plan['digest'],**args)
        c.close()
        self.assertTrue(c.get_entry(m['ref']).data['body']==self.tag)
        self.assertEqual(c.get_entry(m['ref']).data['sharing_scope'],'grantable')
        self.assertFalse(c.probe(A,self.tag))
        self.assertEqual(c.list_history(client_id=A).data['events'][0]['result_code'],'DENIED_NO_GRANT')
        self.assertEqual(len(c.catalog('保留新版')['items']),1)
        self.assertFalse(c.catalog('将删除')['items'])
        data=f.read_bytes()
        f.write_bytes(data[:-1]+bytes([data[-1]^1]))
        with self.assertRaises(ProtocolError): c.rpc('local.inspect',**args)

    def test_repair_missing_body_private(self):
        c=self.c
        m=self.set_share(self.confirm(self.new()))
        password=uuid.uuid4().hex
        name=c.rpc('local.backup',password=password)['file']
        c.close()
        next((self.home/'entries').rglob('*.md')).unlink()
        plan=c.rpc('local.inspect',file=name,password=password)
        self.assertEqual(plan['repair'],1)
        c.rpc('local.restore',file=name,password=password,digest=plan['digest'])
        f=c.get_entry(m['ref']).data
        self.assertTrue(f['body']==self.tag)
        self.assertEqual((f['confirmation'],f['sharing_scope']),('pending','private'))

    def test_sensitive_and_expiration(self):
        c=self.c
        row=c.create_memory(self.tag,'preference','user:local',sensitivity='sensitive').data
        self.set_share(self.confirm(row))
        self.grant(A)
        self.assertFalse(c.probe(A,self.tag))
        self.assertEqual(c.list_history(client_id=A).data['events'][0]['result_code'],'DENIED_SENSITIVE')
        self.set_share(self.confirm(self.new()))
        self.assertTrue(c.probe(A,self.tag))
        expired=c.preview_grant(A,{'mode':'categories','categories':['preference'],'entry_ids':[]},
                                expires_at='2020-01-01T00:00:00+08:00').data
        c.save_grant(expired['preview_id'])
        self.assertFalse(c.probe(A,self.tag))
        self.assertEqual(c.list_history(client_id=A).data['events'][0]['result_code'],'DENIED_EXPIRED')

    def test_inconsistent_index_cannot_override_private_card(self):
        self.confirm(self.new())
        self.grant(A)
        self.c.close()
        db=sqlite3.connect(self.home/'index.db')
        try:
            db.execute("UPDATE entries SET sharing_scope='grantable'")
            db.commit()
        finally: db.close()
        self.assertFalse(bool(self.c.probe(A,self.tag)))

    def test_short_card_purge(self):
        m=self.new('a')
        self.purge(m)
        self.assertFalse(self.c.catalog()['pending'])

    def test_missing_or_tampered_state(self):
        c=self.c
        m=self.set_share(self.confirm(self.new()))
        self.grant(A)
        c.close()
        path=next((self.home/'entries').rglob('*.md'))
        path.write_text(path.read_text(encoding='utf-8').replace(self.tag,'改动的文字'),encoding='utf-8')
        self.assertFalse(c.probe(A,'改动的文字'))
        self.assertEqual(c.catalog()['items'][0]['sharing_scope'],'private')
        self.assertEqual(c.catalog()['items'][0]['confirmation'],'pending')

    def test_invalid_input_and_second_process(self):
        self.c.get_status()
        with self.assertRaises(ProtocolError): self.new('   ')
        with self.assertRaises(ProtocolError): self.c.rpc('pairing.begin')
        c2=Cabinet()
        self.addCleanup(c2.close)
        with self.assertRaises(ProtocolError): c2.get_status()
        self.assertTrue(self.c.get_status().data['service']=='ready')
