"""Regression tests for MemoryBridge 0.5.19 real-world Copilot done UX fixes."""
import os
import secrets
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import bridge as b
import deploy as d
import mcp_server as m


class TestReview0519(unittest.TestCase):
    def setUp(self):
        t = tempfile.TemporaryDirectory()
        self.addCleanup(t.cleanup)
        root = Path(t.name)
        for p in (
            patch.object(b, 'ROOT', root / 'share'),
            patch.dict(os.environ, {
                'SR_CHECK_ID': secrets.token_hex(8),
                'MB_LEGACY_ROOT': str(root / 'legacy'),
                'MB_PROJECT_ROOT': str(root / 'workspace'),
            }),
        ):
            p.start()
            self.addCleanup(p.stop)

    def _cp(self, **kw):
        return m.handle_message('antigravity', {
            'jsonrpc': '2.0', 'id': 1, 'method': 'tools/call',
            'params': {'name': 'memory_checkpoint', 'arguments': kw},
        })['result']

    def _status(self):
        return b.admin({'op': 'status'})

    def test_empty_placeholders_allow_completion_without_noise(self):
        r1 = self._cp(project='收尾测试', task='测试封面排版', status='in_progress',
                      done='完成标题布局', remaining='还差配色核对', next_step='核对配色')
        self.assertFalse(r1['isError'], r1)
        r2 = self._cp(project='收尾测试', task='测试封面排版', status='done',
                      done='已完成标题布局；用户确认配色核对已完成。',
                      remaining='无', next_step='无', unverified='暂无')
        self.assertFalse(r2['isError'], r2)
        st = self._status()
        self.assertFalse(st['checkpoints'])
        body = st['items'][0]['body']
        self.assertIn('已完成标题布局', body)
        self.assertNotIn('还缺：无', body)
        self.assertNotIn('下一步：无', body)
        self.assertNotIn('未验证：暂无', body)

    def test_english_and_dash_placeholders_allowed(self):
        r = self._cp(project='测试折页', status='done',
                     done='已完成折页定稿', remaining='none', next_step='N/A', unverified='-')
        self.assertFalse(r['isError'], r)
        self.assertFalse(self._status()['checkpoints'])

    def test_placeholder_with_optout_still_blocked(self):
        r = self._cp(project='测试折页', status='done',
                     done='已完成折页定稿', remaining='无，不共享')
        self.assertTrue(r['isError'])
        self.assertIn('blocked', r['content'][0]['text'])

    def test_bare_plan_still_rejected_with_clear_message(self):
        r = self._cp(project='收尾测试', task='测试封面排版', status='done',
                     done='完成标题布局；完成配色核对')
        self.assertTrue(r['isError'])
        msg = r['content'][0]['text']
        self.assertIn('no_completion_evidence', msg)
        self.assertIn('已完成', msg)
        self.assertNotIn('sensitive data', msg)

    def test_done_placeholder_does_not_bypass_completion_check(self):
        r = self._cp(project='收尾测试', status='done', done='无')
        self.assertTrue(r['isError'])
        self.assertIn('blocked', r['content'][0]['text'])

    def test_placeholder_preserves_existing_remaining_while_in_progress(self):
        r1 = self._cp(project='测试折页', status='in_progress',
                      done='已完成初稿', remaining='还差导出样张')
        self.assertFalse(r1['isError'], r1)
        r2 = self._cp(project='测试折页', status='in_progress',
                      done='已完成字体调整', remaining='无')
        self.assertFalse(r2['isError'], r2)
        self.assertEqual(self._status()['checkpoints'][0]['remaining'], '还差导出样张')

    def test_upgrade_target_and_base518(self):
        self.assertEqual(b.ENGINE_VERSION, '0.5.20')
        self.assertEqual(d.TARGET, '0.5.20')
        self.assertEqual(d.BASE518, 'c2d084b6491ec5e33ca814e6ba1e0fc77e731fe950b701375a49205a80b37401')


if __name__ == '__main__':
    unittest.main(verbosity=2)
