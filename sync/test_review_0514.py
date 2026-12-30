"""Regression tests for MemoryBridge 0.5.14 colloquial delegation and post-completion attribution."""
import os
import secrets
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

os.environ.update(SR_CHECK_ID=secrets.token_hex(8), MB_NAME_ANTIGRAVITY='助手C')
sys.path.insert(0, str(Path(__file__).resolve().parent))
import bridge as b
import mcp_server as m

P = '晴枫画册'


def cat(text, sid='a'):
    return b.incoming('antigravity', 'PreInvocation', dict(conversationId=sid, invocationNum=0, lastUserInput=text))


def cx(text):
    return str(b.incoming('codex', 'UserPromptSubmit', dict(hook_event_name='UserPromptSubmit', session_id='s', turn_id='t', prompt=text)))


def state():
    r = b.admin(dict(op='status'))
    return r['items'], r['checkpoints']


def complete(host, project, done):
    r = m.handle_message(host, dict(jsonrpc='2.0', id=1, method='tools/call', params=dict(
        name='memory_checkpoint', arguments=dict(project=project, done=done, status='done'))))
    assert not r['result']['isError'], r


class TestReview0514(unittest.TestCase):
    def setUp(self):
        td = tempfile.TemporaryDirectory()
        self.addCleanup(td.cleanup)
        root = Path(td.name)
        for p in (
            patch.object(b, 'ROOT', root / 'share'),
            patch.dict(os.environ, MB_LEGACY_ROOT=str(root / 'legacy'), MB_PROJECT_ROOT=str(root / 'workspace')),
        ):
            p.start()
            self.addCleanup(p.stop)

    def test_colloquial_question_and_preface_split(self):
        cat('那看看D盘能不能瘦一点，还有根目录的文件能不能收纳')
        self.assertIn('D盘', cx('我让助手C干了什么？'))
        cat('帮我看看E盘可以怎么清理？')
        self.assertIn('E盘', cx('我让助手C干了什么？'))
        cat('完成了，再帮我看看磁盘可以怎么清理，删除前让我决定')
        self.assertTrue(any('让我决定' in r['task'] and not r['done'] and '完成了' not in r['task'] for r in state()[1]))

    def test_handoff_preserves_delegation_and_forget_clears_it(self):
        cat('继续完成晴枫画册的封面排版')
        self.assertIn('封面排版', cx('我让助手C干了什么？'))
        complete('dsh', P, '已完成封面定稿')
        self.assertIn('封面定稿', cx('助手B最近完成了什么？'))
        deleg = cx('我让助手C干了什么？')
        self.assertIn('封面排版', deleg)
        self.assertIn('DeepSeek', deleg)
        stage = [n for n in state()[0] if (n['slot'] or '') == f'proj|{P}|阶段'][0]
        b.admin(dict(op='forget', id=stage['id'], tag=stage['tag']))
        self.assertNotIn('封面排版', cx('我让助手C干了什么？'))

    def test_bare_completion_never_invents_delegation(self):
        complete('dsh', '白露折页', '已完成橙色插画')
        self.assertIn('橙色插画', cx('助手B最近完成了什么？'))
        self.assertIn('没有', cx('我让助手B干了什么？'))


if __name__ == '__main__':
    unittest.main(verbosity=2)
