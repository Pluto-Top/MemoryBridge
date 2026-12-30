"""Regression tests for MemoryBridge 0.5.9 privacy, turn guards, and 0.5.5 compatibility."""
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
import mcp_server as m

P = '浅湾纸舟'


def ds(ev, tid, text, **kw):
    return b.incoming('dsh', ev, dict(text=text, session_id='desk', turn_id=tid, **kw))


def cps():
    return b.admin(dict(op='status'))['checkpoints']


def stages():
    with b.database() as db:
        return [r[0] for r in db.execute('select body from notes where slot=?', ('proj|' + P + '|阶段',))]


def mcp_cp(**kw):
    args = dict(project=P)
    args.update(kw)
    return m.handle_message('dsh', dict(jsonrpc='2.0', id=1, method='tools/call',
        params=dict(name='memory_checkpoint', arguments=args)))['result']


class TestReview059(unittest.TestCase):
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

    def test_raw_privacy_check_before_truncation_all_fields_and_entries(self):
        # Seed an existing clean checkpoint first; rejected updates must leave it intact.
        self.assertFalse(mcp_cp(done='已完成初稿排版')['isError'])
        before = cps()
        tail_optout = '已完成草图。' + '已核对页码及颜色。' * 18 + '不共享'
        # MCP long trailing opt-out on done, remaining, next_step, unverified, task
        for field in ('done', 'remaining', 'next_step', 'unverified', 'task'):
            self.assertTrue(mcp_cp(**{field: tail_optout})['isError'])
            self.assertEqual(cps(), before)
        # MCP status=done with trailing opt-out must NOT promote to stage or remove checkpoint
        self.assertTrue(mcp_cp(done=tail_optout, status='done')['isError'])
        self.assertEqual(cps(), before)
        self.assertFalse(stages())
        # CLI entry rejects trailing opt-out
        cli_res = b.checkpoint_cli('dsh', dict(project=P, done=tail_optout))
        self.assertEqual(cli_res.get('code'), 'blocked')
        self.assertEqual(cps(), before)
        # Admin entry rejects trailing opt-out
        with self.assertRaisesRegex(ValueError, 'blocked'):
            b.admin(dict(op='save_checkpoint', project=P, next_step=tail_optout))
        self.assertEqual(cps(), before)

    def test_stale_done_progress_and_interrupt_never_override_newer_turn(self):
        ds('prompt', 'A', '继续完成浅湾纸舟的草图')
        ds('prompt', 'B', '继续完成浅湾纸舟的配色')
        before = cps()
        # Stale done from A must be rejected and keep B's checkpoint intact
        r = ds('progress', 'A', '已完成旧草图。', status='done')
        self.assertFalse(r.get('saved'))
        self.assertEqual(r.get('state'), 'stale_turn')
        self.assertEqual(cps(), before)
        self.assertFalse(stages())
        # B finishes normally
        ds('answer', 'B', '已完成新版配色。')
        self.assertIn('新版配色', str(stages()))
        self.assertFalse(cps())
        # Late progress or interruption from A must NOT revive a checkpoint
        r2 = ds('progress', 'A', '已完成旧草图。')
        self.assertFalse(r2.get('saved'))
        self.assertEqual(r2.get('state'), 'stale_turn')
        self.assertFalse(cps())
        ds('answer', 'A', '已完成旧草图。', status='quota_exceeded')
        self.assertFalse(cps())

    def test_manual_edit_invalidates_paired_progress_and_new_turn_still_works(self):
        first = b.admin(dict(op='add', body='项目交接｜浅湾纸舟｜封面暂定为蓝色'))['items'][0]
        ds('prompt', 'A', '继续完成浅湾纸舟的配色')
        b.admin(dict(op='edit', id=first['id'], tag=first['tag'], body='项目交接｜浅湾纸舟｜封面改为橙色'))
        before = cps()
        r = ds('progress', 'A', '已完成蓝色配色。')
        self.assertFalse(r.get('saved'))
        self.assertEqual(r.get('state'), 'stale_base')
        self.assertEqual(cps(), before)
        # New turn picks up the edited card and finishes cleanly
        ds('prompt', 'B', '继续完成浅湾纸舟的配色')
        ds('progress', 'B', '已完成橙色配色。')
        self.assertIn('橙色配色', cps()[0]['done'])
        ds('answer', 'B', '已完成橙色配色定稿。')
        self.assertIn('橙色配色定稿', str(stages()))

    def test_partial_mixed_and_numeric_ids_never_downgrade_to_unpaired(self):
        b.incoming('dsh', 'prompt', dict(text='继续完成浅湾纸舟的草图'))
        for bad_ids in (
            dict(request_id=42),
            dict(request_id=0),
            dict(session_id='desk', request_id=42),
            dict(session_id='desk', turn_id='A', request_id=42),
            dict(turn_id='   '),
        ):
            b.incoming('dsh', 'answer', dict(text='浅湾纸舟已完成错误回合。', **bad_ids))
            self.assertFalse(stages(), f'unexpected match for {bad_ids}')
        # Truly unpaired plain-text answer still works
        b.incoming('dsh', 'answer', dict(text='浅湾纸舟已完成草图确认。'))
        self.assertIn('草图确认', str(stages()))

    def test_phase_turns_keeps_five_columns_and_legacy_055_row_finishes(self):
        with b.database() as db:
            cols = [r[1] for r in db.execute('pragma table_info(phase_turns)')]
            self.assertEqual(cols, ['k', 'host', 'project', 'base', 'time'])
            # Simulate a 0.5.5 paired in-flight turn (no phase_turn_meta entry, legacy base hash)
            note_id = db.execute("insert into notes(origin,kind,body,created,expires,slot,tag) values('owner','手动','项目交接｜浅湾纸舟｜初版方案',1,0,'','t1')").lastrowid
            legacy_base = b._phase_base_legacy(db, P)
            tk = b.safe('["dsh", "desk", "A"]')
            db.execute('insert into phase_turns values(?,?,?,?,?)', (tk, 'dsh', P, legacy_base, b.stamp()))
            db.execute('insert into turns values(?,?)', (tk, b.stamp()))
            db.execute(
                'insert into checkpoints(project,host,status,reason,task,done,remaining,next_step,base,started_at,updated_at,expires) values(?,?,?,?,?,?,?,?,?,?,?,?)',
                (P, 'dsh', 'in_progress', '', '完成浅湾纸舟的封面排版', '', '', '', legacy_base, b.stamp(), b.stamp(), b.stamp() + 3600),
            )
            self.assertTrue(note_id)
        # An unpaired plain-text answer must NOT consume the 0.5.5 paired turn
        b.incoming('dsh', 'answer', dict(text='浅湾纸舟已完成误配结果。'))
        self.assertFalse(stages())
        self.assertEqual(len(cps()), 1)
        # Paired answer completes the 0.5.5 turn cleanly and clears its legacy checkpoint
        ds('answer', 'A', '已完成封面排版。')
        self.assertIn('封面排版', str(stages()))
        self.assertFalse(cps())


if __name__ == '__main__':
    unittest.main(verbosity=2)
