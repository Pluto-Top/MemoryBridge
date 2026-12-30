"""Regression tests for task substring matching and mixed completion clauses."""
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
import mcp_server as m

P = '青禾画册'


class TestReviewGuards(unittest.TestCase):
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
            'params': {'name': 'memory_checkpoint', 'arguments': dict(project=P, **kw)},
        })['result']

    def _state(self):
        r = b.admin({'op': 'status'})
        return r['items'], r['checkpoints']

    def test_substring_task_rejected_unbound_no_switch(self):
        with b.database() as db:
            ok, st = b.save_checkpoint(db, 'antigravity', P, task='完成青禾画册的封面排版', status='in_progress', done='已完成网格')
            self.assertEqual((ok, st), (True, 'saved'))
        before = self._state()
        for bad_task in ('封面', '排版', '封面排版导出'):
            r = self._cp(task=bad_task, done='已完成测试项', status='done')
            self.assertTrue(r['isError'], (bad_task, r))
            self.assertIn('task_mismatch', r['content'][0]['text'])
            self.assertEqual(self._state(), before)

    def test_substring_task_rejected_with_turn_key(self):
        with b.database() as db:
            ok, _ = b.save_checkpoint(
                db, 'antigravity', P, task='完成青禾画册的封面排版', status='in_progress',
                done='已完成网格', turn_seq=10, turn_key='turn-10',
            )
            self.assertTrue(ok)
            for bad_task in ('封面', '排版', '封面排版导出'):
                ok2, reason = b.save_checkpoint(
                    db, 'antigravity', P, task=bad_task, status='done',
                    done='已完成测试项', turn_seq=11, turn_key='turn-11',
                )
                self.assertEqual((ok2, reason), (False, 'task_mismatch'), bad_task)
            # Stale turn remains rejected even with exact task
            ok3, r3 = b.save_checkpoint(
                db, 'antigravity', P, task='完成青禾画册的封面排版', status='done',
                done='已完成封面排版', turn_seq=9, turn_key='turn-9',
            )
            self.assertEqual((ok3, r3), (False, 'stale_turn'))

    def test_substring_task_rejected_after_switch_require_task(self):
        b.incoming('antigravity', 'PreInvocation', {'conversationId': 'a', 'invocationNum': 0, 'lastUserInput': '继续完成青禾画册的封面排版'})
        b.incoming('antigravity', 'PreInvocation', {'conversationId': 'b', 'invocationNum': 0, 'lastUserInput': '继续完成青禾画册的内页配色'})
        before = self._state()
        for bad_task in ('配色', '内页', '内页配色定稿'):
            r = self._cp(task=bad_task, done='已完成配色测试', status='done')
            self.assertTrue(r['isError'], (bad_task, r))
            self.assertIn('task_mismatch', r['content'][0]['text'])
            self.assertEqual(self._state(), before)

    def test_same_normalized_task_and_manual_finish_still_work(self):
        with b.database() as db:
            ok, _ = b.save_checkpoint(db, 'antigravity', P, task='继续完成青禾画册的封面排版', status='in_progress', done='初稿已存')
            self.assertTrue(ok)
        r = self._cp(task='完成青禾画册的封面排版', done='已完成封面排版', status='done')
        self.assertFalse(r['isError'], r)
        self.assertFalse(self._state()[1])

        with b.database() as db:
            b.save_checkpoint(db, 'antigravity', P, task='完成青禾画册的内页排版', status='in_progress', done='内页初稿已保存')
        b.admin({'op': 'finish_checkpoint', 'project': P})
        self.assertFalse(self._state()[1])

    def test_mixed_completed_and_incomplete_clauses_rejected(self):
        mixed_cases = [
            '已完成标题，尚未完成配色',
            '已完成初稿，明天再继续',
            '已完成版心，还没完成导出',
            'Fixed header, not done with footer',
            'Completed draft, pending review',
            'Implemented UI, unfinished tests',
        ]
        for text in mixed_cases:
            with b.database() as db:
                db.execute('delete from checkpoints where project=?', (P,))
                db.execute('delete from notes')
                b.save_checkpoint(db, 'antigravity', P, task='完成青禾画册的封面排版', status='in_progress', done='已完成版心')
            before = self._state()
            r = self._cp(task='完成青禾画册的封面排版', done=text, status='done')
            self.assertTrue(r['isError'], (text, r))
            self.assertIn('incomplete_completion', r['content'][0]['text'], text)
            self.assertEqual(self._state(), before, text)

    def test_completed_with_unverified_remark_still_allowed(self):
        with b.database() as db:
            b.save_checkpoint(db, 'antigravity', P, task='完成青禾画册的封面排版', status='in_progress', done='已完成版心')
        r = self._cp(task='完成青禾画册的封面排版', done='已完成封面排版，样张尚未验证', status='done')
        self.assertFalse(r['isError'], r)
        self.assertFalse(self._state()[1])
        self.assertIn('尚未验证', self._state()[0][0]['body'])


if __name__ == '__main__':
    unittest.main(verbosity=2)
