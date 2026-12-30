"""Regression tests for MemoryBridge 0.5.10 cross-version ordering, turn closure, and prompt ID validation."""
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

P = '浅湾纸舟'


def ds(ev, tid, text, **kw):
    return b.incoming('dsh', ev, dict(text=text, session_id='desk', turn_id=tid, **kw))


def cps():
    return b.admin(dict(op='status'))['checkpoints']


def stages():
    with b.database() as db:
        return [r[0] for r in db.execute('select body from notes where slot=?', ('proj|' + P + '|阶段',))]


class TestReview0510(unittest.TestCase):
    def setUp(self):
        td = tempfile.TemporaryDirectory()
        self.addCleanup(td.cleanup)
        root = Path(td.name)
        for p in (
            patch.object(b, 'ROOT', root / 'shared'),
            patch.dict(os.environ, MB_PROJECT_ROOT=str(root / 'sandbox'), MB_LEGACY_ROOT=str(root / 'legacy')),
        ):
            p.start()
            self.addCleanup(p.stop)

    def test_legacy_turn_finishing_first_never_blocks_newer_turn(self):
        with b.database() as db:
            tk_a = b.safe('["dsh", "desk", "A"]')
            legacy_base = b._phase_base_legacy(db, P)
            db.execute('insert into phase_turns values(?,?,?,?,?)', (tk_a, 'dsh', P, legacy_base, b.stamp()))
            db.execute('insert into turns values(?,?)', (tk_a, b.stamp()))
            db.execute(
                'insert into checkpoints(project,host,status,reason,task,done,remaining,next_step,base,started_at,updated_at,expires) values(?,?,?,?,?,?,?,?,?,?,?,?)',
                (P, 'dsh', 'in_progress', '', '完成浅湾纸舟的草图', '', '', '', legacy_base, b.stamp(), b.stamp(), b.stamp() + 3600),
            )
        ds('prompt', 'B', '继续完成浅湾纸舟的配色')
        self.assertIn('配色', cps()[0]['task'])
        # Legacy A finishes first: must yield to newer active turn B
        ds('answer', 'A', '已完成旧草图。')
        self.assertFalse(stages())
        self.assertIn('配色', cps()[0]['task'])
        # Newer turn B finishes cleanly and becomes the recorded stage
        ds('answer', 'B', '已完成新版配色。')
        self.assertIn('新版配色', str(stages()))
        self.assertFalse(cps())

    def test_explicit_done_closes_turn_and_blocks_late_progress_or_interrupt(self):
        ds('prompt', 'A', '继续完成浅湾纸舟的草图')
        res = ds('progress', 'A', '已完成草图定稿。', status='done')
        self.assertEqual(res.get('state'), 'completed')
        self.assertFalse(cps())
        self.assertIn('草图定稿', str(stages()))
        # Late progress or quota interruption from the same closed turn A must be rejected
        late = ds('progress', 'A', '已完成早期草稿。')
        self.assertFalse(late.get('saved'))
        self.assertFalse(cps())
        ds('answer', 'A', '已完成早期草稿。', status='quota_exceeded')
        self.assertFalse(cps())
        self.assertIn('草图定稿', str(stages()))
        # A genuine new turn B still starts and finishes normally
        ds('prompt', 'B', '继续完成浅湾纸舟的配色')
        self.assertIn('配色', cps()[0]['task'])
        ds('answer', 'B', '已完成新版配色。')
        self.assertIn('新版配色', str(stages()))
        self.assertFalse(cps())

    def test_malformed_prompt_id_never_downgrades_to_unpaired_turn(self):
        b.incoming('dsh', 'prompt', dict(text='继续完成浅湾纸舟的草图', session_id='desk', request_id=42))
        b.incoming('dsh', 'answer', dict(text='浅湾纸舟已完成无关作品。'))
        self.assertFalse(stages())
        # Partial string session_id without turn_id must also not bind as unpaired
        b.incoming('dsh', 'prompt', dict(text='继续完成浅湾纸舟的封面', session_id='desk'))
        b.incoming('dsh', 'answer', dict(text='浅湾纸舟已完成错误封面。'))
        self.assertFalse(stages())
        # Truly unpaired plain-text pair still works
        b.incoming('dsh', 'prompt', dict(text='继续完成浅湾纸舟的草图'))
        b.incoming('dsh', 'answer', dict(text='浅湾纸舟已完成草图。'))
        self.assertIn('已完成草图', str(stages()))
        self.assertFalse(cps())

    def test_blocked_done_does_not_close_active_turn(self):
        ds('prompt', 'A', '继续完成浅湾纸舟的封面')
        before = cps()
        bad = ds('progress', 'A', '已完成橙色装帧' + '，检查版心' * 34 + '，不共享', status='done')
        self.assertFalse(bad.get('saved'))
        self.assertEqual(bad.get('state'), 'blocked')
        self.assertEqual(cps(), before)
        # Active turn A was NOT prematurely closed and can still finish cleanly
        ds('answer', 'A', '已完成封面终稿。')
        self.assertIn('封面终稿', str(stages()))
        self.assertFalse(cps())


if __name__ == '__main__':
    unittest.main(verbosity=2)
