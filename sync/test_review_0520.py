"""Regression tests for MemoryBridge 0.5.20 checkpoint recognition & quota interruption fixes."""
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
import deploy as d


class Review0520Tests(unittest.TestCase):
    def setUp(self):
        td = tempfile.TemporaryDirectory(prefix='mb-0520-')
        self.addCleanup(td.cleanup)
        p = patch.object(b, 'ROOT', Path(td.name) / 'share')
        p.start()
        self.addCleanup(p.stop)

    def _cx(self, text, sid, tid, stop=False, status='', error=''):
        payload = {
            'hook_event_name': 'Stop' if stop else 'UserPromptSubmit',
            'session_id': sid,
            'turn_id': tid,
        }
        if stop:
            payload['last_assistant_message'] = text
            if status:
                payload['status'] = status
            if error:
                payload['error'] = error
        else:
            payload['prompt'] = text
        return b.incoming('codex', 'Stop' if stop else 'UserPromptSubmit', payload)

    def _cps(self):
        return b.admin({'op': 'status'})['checkpoints']

    def test_compound_design_phrase_and_quota_exhausted_partial_output(self):
        self._cx('继续完成松风展板的排版和配色', 's1', 't1')
        self.assertEqual(len(self._cps()), 1)
        self.assertEqual(self._cps()[0]['project'], '松风展板')
        partial = (
            '## 已完成\n- 网格排版与靛蓝珊瑚橙配色\n'
            '## 还剩\n- A3 印刷尺寸核对\n'
            '## 下一步\n- 索取打印样张\n'
        )
        self._cx(partial, 's1', 't1', stop=True, status='quota_exceeded', error='usage limit reached')
        cps = self._cps()
        self.assertEqual(len(cps), 1)
        cp = cps[0]
        self.assertEqual(cp['status'], 'interrupted')
        self.assertEqual(cp['reason'], 'quota_exhausted')
        self.assertIn('网格排版', cp['done'])
        self.assertIn('A3', cp['remaining'])
        self.assertIn('索取打印样张', cp['next_step'])

    def test_english_project_header_and_zero_output_quota_exhausted(self):
        self._cx('AtlasDemo 项目：请帮我完成海报排版和配色', 's2', 't2')
        cps = self._cps()
        self.assertEqual(len(cps), 1)
        self.assertEqual(cps[0]['project'], 'atlasdemo')
        self._cx('', 's2', 't2', stop=True, status='quota_exceeded', error='usage limit reached')
        cp = self._cps()[0]
        self.assertEqual(cp['status'], 'interrupted')
        self.assertEqual(cp['reason'], 'quota_exhausted')

    def test_multi_project_guards_still_reject_ambiguous_prompts(self):
        bad = (
            '继续做星河纸舟和冬青画册',
            '继续做一号书签和二号书签',
            '继续做一号书签，顺便调整二号书签',
            '继续做松风展板的排版和青杉画册项目',
            'AtlasDemo 项目：帮我检查一下和暮云海报项目',
            'AtlasDemo 项目：这个配色怎么样？',
        )
        for i, text in enumerate(bad):
            self._cx(text, f'sb{i}', f'tb{i}')
        self.assertEqual(self._cps(), [])

    def test_silent_quit_preserves_in_progress_start_point(self):
        self._cx('继续完成暮云海报的字体与留白调整', 's3', 't3')
        cps = self._cps()
        self.assertEqual(len(cps), 1)
        self.assertEqual(cps[0]['status'], 'in_progress')
        self.assertEqual(cps[0]['project'], '暮云海报')

    def test_version_and_base519_fingerprint(self):
        self.assertEqual(b.ENGINE_VERSION, '0.5.21')
        self.assertEqual(d.TARGET, '0.5.21')
        self.assertEqual(d.BASE519, '4cb0a81dbfb5e3ac4ed2732155c8559d6c1a1eea0daeebab4fcf7823ccc8d39d')
        self.assertEqual(d.RULES519, '88da07846954cd617285d77cc7775cfdb58e297192d865c165f3ee93375d8e98')


if __name__ == '__main__':
    unittest.main(verbosity=2)
