"""Regression tests for MemoryBridge 0.5.12 project_context tool-reference disambiguation."""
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


class TestProjectDisambiguation0512(unittest.TestCase):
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
        with b.database() as db:
            b.save_checkpoint(
                db, 'dsh', '测试折页',
                done='完成封面网格', remaining='还差封底配色', next_step='导出样张',
                status='in_progress',
            )
            db.execute(
                "insert into notes(origin,kind,body,created,expires,slot,tag) values('work','项目','记忆之桥最新进度。测试项目卡。',1,0,'','mb-card')"
            )

    def test_tool_location_phrase_does_not_cause_ambiguity(self):
        with b.database() as db:
            for q in (
                '继续做测试折页，你先告诉我目前做到哪一步了？只复述记忆之桥里看到的记录，不要猜。',
                '在记忆之桥上查一下测试折页做到哪了',
                '从记忆之桥中读到测试折页进度是什么',
            ):
                rows = b.project_context(db, q)
                self.assertTrue(rows, f'empty for {q}')
                self.assertIn('完成封面网格', str(rows), f'missing detail for {q}')
                self.assertNotIn('项目名称不唯一', str(rows), f'false ambiguity for {q}')

    def test_true_dual_project_mention_stays_ambiguous(self):
        with b.database() as db:
            rows = b.project_context(db, '继续做测试折页和记忆之桥')
            self.assertIn('项目名称不唯一', str(rows))

    def test_querying_memorybridge_itself_still_matches(self):
        with b.database() as db:
            for q in (
                '记忆之桥最新进度到哪了？',
                '继续做记忆之桥里的桌面版优化',
                '在记忆之桥里还有什么进度',
            ):
                rows = b.project_context(db, q)
                self.assertTrue(rows, f'empty for {q}')
                self.assertNotIn('项目名称不唯一', str(rows))
                self.assertNotIn('完成封面网格', str(rows))


if __name__ == '__main__':
    unittest.main(verbosity=2)
