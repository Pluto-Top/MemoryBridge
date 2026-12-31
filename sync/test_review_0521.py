"""Offline regressions for task attribution and resumed completion."""
import os, secrets, sys, tempfile, unittest
from pathlib import Path
from unittest.mock import patch

os.environ['SR_CHECK_ID']=secrets.token_hex(8)
sys.path.insert(0,str(Path(__file__).resolve().parent))
import bridge as b
import deploy

P='松风展板'
START='助手A，你继续完成松风展板的排版和配色'
SHORT='继续做松风展板'
DONE='已完成封面排版和导出。实测：印刷色差通过。'

def cx(text,t='a',answer=False,**kw):
    ev='Stop' if answer else 'UserPromptSubmit'
    d=dict(session_id='session'+t,turn_id=t,hook_event_name=ev,**kw)
    d['last_assistant_message' if answer else 'prompt']=text
    return b.incoming('codex',ev,d)

def cp():
    return b.admin({'op':'status'})['checkpoints']

def ds(ev,text,t='b',**kw):
    return b.incoming('dsh',ev,dict(text=text,session_id='fish',turn_id=t,**kw))

class Review0521(unittest.TestCase):
    def setUp(self):
        folder=tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        override=patch.object(b,'ROOT',Path(folder.name)/'share')
        override.start()
        self.addCleanup(override.stop)

    def interrupt(self):
        cx(START)
        cx('已完成封面排版。还剩导出。印刷色差未验证。下一步导出样张。',answer=True,status='quota_exceeded')
        self.assertEqual(cp()[0]['status'],'interrupted')

    def test_spoken_tasks(self):
        with b.database() as db:
            for q in (START,'助手C，继续完成松风展板的文字识别','帮我把松风展板的排版和配色做完',
                      '继续完成松风展板的排版、配色和导出','松风展板：请完成排版和配色'):
                self.assertEqual(b._task_project(db,q),P,q)
            self.assertEqual(b._task_project(db,'AtlasDemo: 请测试一下文字识别'),'atlasdemo')
            self.assertEqual(b._task_project(db,'助手A，你测试一下记忆之桥的识别和接力功能'),'记忆之桥')

    def test_version_needs_workspace_and_matching_project(self):
        root=b.pilot_root()
        folder=root/'MemoryBridge-0.5.20'/'desktop'
        folder.mkdir(parents=True)
        q='助手A,你测试一下0.5.20的识别和接力功能'
        cx(q,'a',cwd=str(root))
        (folder/'MemoryBridge.csproj').write_text('<Version>0.5.20</Version>','utf8')
        cx(q,'b',cwd=str(root/'elsewhere'))
        cx(q,'c')
        self.assertFalse(cp())
        cx(q,'d',cwd=str(root))
        self.assertEqual(cp()[0]['project'],'记忆之桥')

    def test_guards(self):
        for i,q in enumerate(('松风展板项目：谢谢','AtlasDemo: 今天天气很好','松风展板：先别测试文字识别',
                            '助手A，你不要继续完成松风展板的任务识别','不共享，'+START,
                            '松风展板项目：这个配色怎么样？','继续做松风展板和青杉画册',
                            '继续做松风展板的排版和青杉画册的封面','继续完善记忆之桥，顺便调整青杉画册',
                            '继续完善记忆之桥的排版和青杉画册项目')):
            cx(q,str(i))
            cx('已完成青杉画册封面。',str(i),True,status='quota_exceeded')
            self.assertFalse(cp(),q)

    def test_partial_foreign_progress(self):
        cx('继续完善记忆之桥的设置')
        cx('已完成青杉画册封面。',answer=True,status='quota_exceeded')
        row=cp()[0]
        self.assertEqual(row['status'],'interrupted')
        self.assertNotIn('青杉',str(row))

    def test_existing_second_project(self):
        cx('继续做蓝月计划')
        before=cp()
        cx('继续完善记忆之桥的布局和蓝月计划','b')
        self.assertEqual(cp(),before)
        ds('prompt',SHORT)
        self.assertFalse(ds('progress','已完成蓝月计划初稿。')['saved'])

    def test_resume_and_finish(self):
        self.interrupt()
        self.assertIn('印刷色差',str(cx(SHORT,'b')))
        cx(DONE,'b',True,status='completed')
        self.assertFalse(cp())
        self.assertIn('印刷色差通过',str(cx('松风展板做到哪了？','c')))
        lookup=str(cx('我让助手A干了什么？','d'))
        self.assertIn('已委托，已完成',lookup)
        self.assertNotIn('已中断',lookup)

    def test_resume_done_other_client(self):
        self.interrupt()
        self.assertIn('导出样张',str(ds('prompt',SHORT)))
        self.assertTrue(ds('progress',DONE,status='done')['saved'])
        self.assertFalse(cp())
        self.assertIn('实际汇报者',str(cx('我让助手A干了什么？','d')))

    def test_stale_resume_cannot_consume_new_task(self):
        self.interrupt()
        cx(SHORT,'b')
        cx('继续完成松风展板的内页调色','c')
        newer=cp()
        cx(DONE,'b',True)
        self.assertEqual(cp(),newer)
        self.assertIn('内页调色',str(cp()))

    def test_quota_reason_without_status(self):
        cx(START)
        cx('已完成封面排版。',answer=True,stop_reason='quota_exceeded')
        self.assertEqual(cp()[0]['reason'],'quota_exhausted')
        self.assertIn('排版',cp()[0]['done'])

    def test_0520_upgrade(self):
        self.assertEqual(b.ENGINE_VERSION,'0.5.21')
        self.assertEqual(deploy.TARGET,b.ENGINE_VERSION)
        self.assertLessEqual(Path(b.__file__).stat().st_size,131072)
        self.assertEqual(deploy.BASE520,'91a1be5c42266f6c6e62a41fdd2d44de541360de515ba426fa5b67b680cfda9a')

if __name__=='__main__':unittest.main(verbosity=2)
