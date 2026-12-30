"""Regression tests for MemoryBridge 0.5.13 delegation, follow-ups, agent lookup, relay filtering, and 0.5.12 upgrade."""
import os
import secrets
import shutil
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

os.environ.update(SR_CHECK_ID=secrets.token_hex(8), MB_NAME_ANTIGRAVITY='助手C')
sys.path.insert(0, str(Path(__file__).resolve().parent))
import bridge as b
import deploy as d
import mcp_server as m
import rules as R

P = '晴枫画册'


def cat(text, sid='a'):
    return b.incoming('antigravity', 'PreInvocation', dict(conversationId=sid, invocationNum=0, lastUserInput=text))


def cx(text):
    return str(b.incoming('codex', 'UserPromptSubmit', dict(hook_event_name='UserPromptSubmit', session_id='s', turn_id='t', prompt=text)))


def cps():
    return b.admin(dict(op='status'))['checkpoints']


def notes():
    return b.admin(dict(op='status'))['items']


class TestReview0513(unittest.TestCase):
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

    def test_same_session_followup_updates_instruction_and_keeps_constraints(self):
        cat('帮我看看D盘怎么清理，先分类整理旧版本，删除前让我决定。', 'sess1')
        before = cps()
        self.assertEqual(len(before), 1)
        self.assertIn('删除前让我决定', before[0]['task'])
        cat('那按助手C的来', 'sess1')
        after = cps()[0]
        self.assertEqual(after['status'], 'in_progress')
        self.assertEqual(after['done'], '')
        self.assertIn('删除前让我决定', after['task'])
        self.assertIn('未确认执行/完成', after['next_step'])

    def test_ambiguous_same_session_followup_does_not_guess(self):
        cat('继续完成晴枫画册的封面排版', 'sess2')
        cat('帮我看看D盘怎么清理，先分类整理旧版本，删除前让我决定。', 'sess2')
        before = cps()
        self.assertEqual(len(before), 2)
        cat('那按助手C的来', 'sess2')
        self.assertEqual(cps(), before)

    def test_agent_lookup_empty_never_falls_back_to_other_agents(self):
        r = m.handle_message('dsh', dict(jsonrpc='2.0', id=1, method='tools/call', params=dict(
            name='memory_checkpoint', arguments=dict(project='白露折页', done='已完成橙色插画', status='done'))))
        self.assertFalse(r['result']['isError'])
        ans = cx('助手C最近完成了什么？')
        self.assertIn('没有', ans)
        self.assertNotIn('橙色插画', ans)

    def test_mixed_relay_keeps_own_progress_and_skips_quoted_work(self):
        text = '工作窗口**：0.5.12 已登记，修复了提及记忆之桥时误判其他项目冲突的问题。\n我已完成晴枫画册封底配色定稿。'
        ev = R.evaluate(text, answer=True)
        self.assertEqual(ev['action'], 'save')
        self.assertIn('封底配色定稿', ev['text'])
        self.assertNotIn('误判其他项目', ev['text'])
        parts = b._parse_phase_parts(P, text, allow_partial=True)
        self.assertIn('封底配色定稿', parts['done'])
        self.assertNotIn('误判其他项目', parts['done'])

    def test_upgrade_from_0512_creates_backup_and_rolls_back_on_verify_failure(self):
        env_p = os.environ.get('MB_PRIOR_0512_SYNC', '')
        prior12 = Path(env_p) if env_p else None
        if not prior12 or not (prior12 / 'bridge.py').is_file():
            self.skipTest('0.5.12 baseline directory unavailable')
        with tempfile.TemporaryDirectory() as td:
            tools = Path(td) / 'tools'
            mb4 = tools / 'MB4'
            mb4.mkdir(parents=True)
            for fname in ('entry_client.py', 'entry_room.py'):
                dst_name = 'client_sync.py' if fname == 'entry_client.py' else 'sr_three.py'
                shutil.copy2(prior12 / fname, tools / dst_name)
            for rel in d.FILES:
                dest = mb4 / rel
                dest.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(prior12 / rel, dest)
            self.assertEqual(d.installed_version(tools), '0.5.12')
            # Simulate verification failure after writing: must roll back to 0.5.12 bytes
            orig_b = (mb4 / 'bridge.py').read_bytes()
            orig_r = (mb4 / 'rules.py').read_bytes()
            real_iv = d.installed_version
            calls = {'n': 0}
            def fake_iv(t):
                calls['n'] += 1
                return 'unknown' if calls['n'] >= 2 else real_iv(t)
            with patch.object(d, 'installed_version', side_effect=fake_iv):
                with self.assertRaises(ValueError):
                    d.update_engine(tools, '0.5.12')
            self.assertEqual((mb4 / 'bridge.py').read_bytes(), orig_b)
            self.assertEqual((mb4 / 'rules.py').read_bytes(), orig_r)
            # Clean upgrade succeeds and preserves exact 0.5.12 backup
            res = d.update_engine(tools, '0.5.12')
            self.assertTrue(res['updated'])
            self.assertEqual(d.installed_version(tools), d.TARGET)
            self.assertEqual((tools / 'MemoryBridge-backup-0512' / 'bridge.py').read_bytes(), orig_b)


if __name__ == '__main__':
    unittest.main(verbosity=2)
