"""Regression tests for MemoryBridge 0.5.11 read-only recall on malformed prompt IDs."""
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

FACT = '我决定晴枫纸鸢的配色用月白蓝'
BAD = dict(session_id='desk', request_id=42)
FULL = dict(session_id='desk', turn_id='A')


def prompt(text, **fields):
    return b.incoming('dsh', 'prompt', dict(text=text, **fields))


def other_client():
    return str(b.incoming('antigravity', 'PreInvocation', dict(
        conversationId='other', invocationNum=0, lastUserInput='晴枫纸鸢配色是什么？')))


def items():
    return [r['body'] for r in b.admin({'op': 'status'})['items']]


class TestReview0511(unittest.TestCase):
    def setUp(self):
        td = tempfile.TemporaryDirectory()
        self.addCleanup(td.cleanup)
        tmp = Path(td.name)
        for p in (
            patch.object(b, 'ROOT', tmp / 'share'),
            patch.dict(os.environ, MB_PROJECT_ROOT=str(tmp / 'projects'), MB_LEGACY_ROOT=str(tmp / 'legacy')),
        ):
            p.start()
            self.addCleanup(p.stop)

    def test_invalid_prompt_never_writes_or_overwrites_notes_and_keeps_allow_false(self):
        # Numeric partial ID cannot create a new ordinary shared note
        r1 = prompt(FACT, **BAD)
        self.assertFalse(r1.get('allow'))
        self.assertEqual(items(), [])
        self.assertNotIn('月白蓝', other_client())
        # Save validly, then send partial ID update — existing preference must stay intact
        prompt(FACT, **FULL)
        before = items()
        self.assertIn(FACT, before)
        r2 = prompt('我决定晴枫纸鸢的配色用松石绿', session_id='desk')
        self.assertFalse(r2.get('allow'))
        self.assertEqual(items(), before)
        self.assertNotIn('松石绿', other_client())

    def test_invalid_query_returns_context_with_allow_false_and_respects_read_disable(self):
        prompt('继续完成浅湾纸舟的封面', **FULL)
        b.incoming('dsh', 'answer', dict(text='已完成封面定稿。', **FULL))
        r = prompt('继续做浅湾纸舟', **BAD)
        self.assertIn('封面定稿', r.get('context', ''))
        self.assertFalse(r.get('allow'))
        self.assertFalse(b.admin({'op': 'status'})['checkpoints'])
        # Disabled read permission blocks recall even for invalid IDs
        b.admin(dict(op='agent_toggle', id='dsh', field='can_read', value=False))
        r_ro = prompt('浅湾纸舟做到哪了', **BAD)
        self.assertNotIn('封面定稿', str(r_ro))
        self.assertFalse(r_ro.get('allow'))

    def test_valid_paired_plain_and_antigravity_prompts_still_save(self):
        prompt(FACT, **FULL)
        self.assertIn(FACT, items())
        b.incoming('antigravity', 'PreInvocation', dict(
            conversationId='ag1', invocationNum=0, lastUserInput='我决定青禾海报字体用思源黑体'))
        self.assertIn('思源黑体', str(prompt('青禾海报字体是什么？')))
        prompt('我决定松岚折页用米白色纸张')
        self.assertIn('米白色纸张', str(items()))


if __name__ == '__main__':
    unittest.main(verbosity=2)
