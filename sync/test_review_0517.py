"""Regression tests for MemoryBridge 0.5.17 stabilization fixes."""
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


def state():
    r = b.admin(dict(op='status'))
    return r['items'], r['checkpoints']


class TestReview0517(unittest.TestCase):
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

    def test_stale_progress_with_mismatched_task_does_not_overwrite_newer_task(self):
        cat('继续完成晴枫画册的封面排版', 'a')
        cat('继续完成晴枫画册的内页配色', 'b')
        before = state()[1]
        r = m.handle_message('antigravity', dict(jsonrpc='2.0', id=1, method='tools/call', params=dict(
            name='memory_checkpoint', arguments=dict(project=P, task='完成晴枫画册的封面排版', done='旧封面草稿', status='in_progress'))))
        self.assertTrue(r['result']['isError'])
        self.assertEqual(state()[1], before)

    def test_finish_checkpoint_admin_button_works_without_done_text(self):
        cat('继续完成晴枫画册的封面排版', 'a')
        b.admin(dict(op='finish_checkpoint', project=P))
        self.assertFalse(state()[1])
        self.assertTrue(any('封面排版' in n['body'] for n in state()[0]))


if __name__ == '__main__':
    unittest.main(verbosity=2)
