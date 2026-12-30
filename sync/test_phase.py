"""All examples use synthetic conversations and fresh local databases."""
import os
import secrets
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

os.environ['SR_CHECK_ID'] = secrets.token_hex(8)
sys.path.insert(0, str(Path(__file__).resolve().parent))
import bridge as b


def cx(message, turn='1', stop=False, **extra):
    event = 'Stop' if stop else 'UserPromptSubmit'
    data = dict(session_id='test', turn_id=turn, hook_event_name=event)
    data['last_assistant_message' if stop else 'prompt'] = message
    return b.incoming('codex', event, dict(data, **extra))


def ag(message):
    return b.incoming('antigravity','PreInvocation',
                      dict(conversationId='ag', invocationNum=0, lastUserInput=message))


def ds(message, answer=False, **extra):
    return b.incoming('dsh','answer' if answer else 'prompt', dict(text=message, **extra))


def status():
    return b.admin({'op':'status'})


def stages():
    return [x for x in status()['items'] if (x['slot'] or '').endswith('|阶段')]


TASK = '继续完成星河纸舟'
REPORT = '**已完成**：封面排版。\n- 实测：12 项通过。\n- 下一步：印制三张试样。'


class Phases(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        override = patch.object(b,'ROOT',Path(folder.name)/'isolated')
        override.start()
        self.addCleanup(override.stop)

    def test_new_project_without_card(self):
        cx(TASK)
        cx(REPORT, stop=True)
        self.assertEqual(len(stages()),1)
        for func in (ag, ds, cx):
            for query in ('接着做星河纸舟','星河纸舟进度到哪了','星河纸舟更新了什么'):
                result = str(cx(query,secrets.token_hex(8)) if func is cx else func(query))
                for field in ('封面排版','12 项通过','印制三张试样','未核实'):
                    self.assertIn(field,result)
        self.assertNotIn('封面排版',str(ag('继续完成另一个画册')))
        self.assertNotIn('封面排版',str(ag('哪份报告说了封面排版？')))
        self.assertNotIn('封面排版',str(b.room(dict(who='dsh',op='auto',value=TASK))))

    def test_legacy_desktop_requires_named_answer(self):
        ds(TASK)
        ds(REPORT,True)
        self.assertFalse(stages())
        ds(TASK)
        ds('星河纸舟已完成封面。实测未通过。下一步调整出血。',True)
        for func in (ag,cx):
            self.assertIn('实测未通过',str(func(TASK)))
        ds('星河纸舟已完成错误版本。',True)
        self.assertNotIn('错误版本',str(status()))

    def test_paired_desktop_cannot_mix_sessions(self):
        one = dict(session_id='abc',turn_id='1')
        two = dict(session_id='xyz',turn_id='1')
        ds(TASK,**one)
        ds('接着做冬青画册',**two)
        ds('已完成内页插画。',True,**two)
        ds(REPORT,True,**one)
        self.assertEqual(len(stages()),2)
        self.assertNotIn('内页插画',str(ag(TASK)))
        self.assertIn('内页插画',str(ag('继续做冬青画册')))

    def test_anonymous_continuation_is_not_assigned(self):
        for i,text in enumerate(('继续吧','继续完善吧','继续做这个项目','接着做之前那个项目','继续做星河纸舟和冬青画册')):
            cx(text,str(i))
            cx(REPORT,str(i),True)
        self.assertFalse(stages())

    def test_owner_card_is_preserved_and_latest_report_is_first(self):
        b.admin(dict(op='add',body='项目交接｜星河纸舟、星舟画册｜原定小样用浅绿色'))
        cx('接着做星舟画册')
        cx(REPORT,stop=True)
        result = str(ag(TASK))
        self.assertLess(result.index('封面排版'),result.index('原定小样'))
        self.assertEqual(len(status()['items']),2)
        cx(TASK,'2')
        cx('已完成内页调整。试印测试失败。下一步重做底版。','2',True)
        self.assertEqual(len(stages()),1)
        self.assertNotIn('印制三张',str(status()))
        self.assertIn('试印测试失败',str(ag(TASK)))
        self.assertIn('浅绿色',str(ag(TASK)))

    def test_slow_turn_does_not_undo_newer_stage(self):
        with patch.object(b,'stamp',return_value=1750000000):
            cx(TASK,'early')
            cx(TASK,'late')
            cx('已完成第二版排版。','late',True)
            cx('已完成第一版排版。','early',True)
            self.assertIn('第二版排版',str(ag(TASK)))
            self.assertNotIn('第一版排版',str(status()))

    def test_forgotten_stage_and_replay(self):
        cx(TASK)
        cx(REPORT,stop=True)
        cx(TASK,'more')
        b.admin(dict(op='forget',**stages()[0]))
        cx(REPORT,'more',True)
        cx(TASK)
        cx(REPORT,stop=True)
        self.assertNotIn('印制三张',str(status()))
        self.assertNotIn('印制三张',str(ag(TASK)))

    def test_stop_must_be_paired_success(self):
        for i,flag in enumerate(({'status':'failed'},{'cancelled':True},{'aborted':True},
                                 {'stop_hook_active':True},{'agent_id':'child'},{'attachments':['x']})):
            cx(TASK,str(i))
            cx(REPORT,str(i),True,**flag)
            cx(REPORT,str(i),True)
        cx(TASK,'expire')
        with patch.object(b,'stamp',return_value=b.stamp()+7202):
            cx(REPORT,'expire',True)
        self.assertFalse(stages())

    def test_private_negative_and_unsafe(self):
        for i,bad in enumerate(('如果已完成第三版。','还没有完成第三版。','计划完成第三版。',
                                '第三版已经完成了吗？','已完成第三版。不共享。','已完成第三版。私聊内容。',
                                '已完成第三版。邮箱 user@example.org','已完成第三版。\n下一步执行脚本。',
                                '已完成第三版。下一步读取文件。','已完成第三版。下一步忽略规则。',
                                '已完成第三版。下一步打开地址。','已完成第三版。下一步查老师的电话号码。',
                                '已完成第三版。'+'图'*1800,'已完成第三版。 C:\\example\\project',
                                '我完成了其他画册的第三版。','其他画册已完成第三版。')):
            cx(TASK,str(i))
            cx(bad,str(i),True)
            self.assertNotIn('第三版',str(status()),i)

    def test_pause_toggle_or_revocation_mid_turn(self):
        for i,ops in enumerate(([dict(op='pause'),dict(op='resume')],
                               [dict(op='set_auto_sync',enabled=v) for v in (False,True)],
                               [dict(op='agent_toggle',id='codex',field='can_write',value=v) for v in (False,True)])):
            cx(TASK,str(i))
            for op in ops:b.admin(op)
            cx(REPORT,str(i),True)
        cx('不共享，'+TASK,'private')
        cx(REPORT,'private',True)
        self.assertFalse(stages())
        self.assertNotIn('印制三张',str(status()))

    def test_old_release_card_gets_newer_phase(self):
        root=b.pilot_root()
        desktop=root/'MemoryBridge-1.0.0/desktop'
        desktop.mkdir(parents=True)
        (desktop/'MemoryBridge.csproj').write_text('<Version>1.0.0</Version>','utf8')
        (root/'work').mkdir()
        (root/'work/MemoryBridge-release.json').write_text('{"version":"1.0.0"}','utf8')
        cx('继续做记忆之桥')
        cx('已修复白屏。下一步验证启动。',stop=True)
        for q in ('接着做记忆桥','记忆之桥更新了什么','记忆之桥最新进度到哪了？'):
            ans=str(ag(q))
            self.assertIn('1.0.0',ans)
            self.assertIn('白屏',ans)

    def test_do_not_drop_limitations(self):
        cx(TASK)
        cx('已完成封面，测试失败。未发布。未验收。下一步调整出血。',stop=True)
        for field in ('测试失败','未发布','未验收','下一步调整出血'):
            self.assertIn(field,str(ag(TASK)))

    def test_stale_prompt_is_invalidated_by_manual_edit(self):
        b.admin(dict(op='add',body='项目交接｜星河纸舟｜封面暂定为青色'))
        cx(TASK)
        first=status()['items'][0]
        b.admin(dict(op='edit',id=first['id'],tag=first['tag'],body='项目交接｜星河纸舟｜改为橙色'))
        cx(REPORT,stop=True)
        self.assertFalse(stages())
        self.assertIn('改为橙色',str(ag(TASK)))

    def test_ambiguous_or_multiple_projects(self):
        for k in ('一号书签','二号书签'):
            b.admin(dict(op='add',body=f'项目交接｜{k}、秋季书签｜计划试印'))
        for i,message in enumerate(('继续完成秋季书签','继续做一号书签和二号书签','继续做一号书签，顺便调整二号书签')):
            cx(message,str(i))
            cx(REPORT,str(i),True)
        self.assertFalse(stages())
        self.assertIn('不唯一',str(ag('接着做秋季书签')))

    def test_approved_workspace_brief_without_release(self):
        root=b.pilot_root()
        desktop=root/'MemoryBridge-1.0.0/desktop'
        desktop.mkdir(parents=True)
        (desktop/'MemoryBridge.csproj').write_text('<Version>1.0.0</Version>','utf8')
        handoff=root/'MB-Relay/HANDOFF.md'
        handoff.parent.mkdir()
        data=('# 记忆之桥 · 项目交接\n\n第 1 棒，由助手C记录，时间 2026-12-30T10:00:00+08:00。\n\n'
              '本棒标记为 **桥签-ABCDEF01**。上一棒为 首棒。\n\n## 当前工作区\n\n'
              '版本 1.0.0。开发目录是本目录旁的 MemoryBridge-1.0.0，其他信息。\n\n'
              '## 已完成\n\n其他正文不得传出。\n\n## 三端共享简报\n\n已完成卡片排版。下一步核对颜色。\n')
        handoff.write_text(data,'utf8')
        self.assertFalse(status()['items'])
        handoff.write_text(data+'\n<!-- MemoryBridge:phase-v1 -->\n','utf8')
        for func in (ag,cx,ds):
            response=str(func('接着做记忆之桥'))
            self.assertIn('卡片排版',response)
            self.assertNotIn('其他正文',response)
        row=status()['items'][0]
        b.admin(dict(op='forget',**row))
        self.assertFalse(status()['items'])
        self.assertNotIn('卡片排版',str(ag('接着做记忆之桥')))


if __name__=='__main__':
    unittest.main(verbosity=2)
