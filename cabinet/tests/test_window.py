import tempfile
import os
from unittest.mock import patch
import tkinter as tk
from tkinter import ttk
import unittest
from pathlib import Path
import uuid
from cabinet.main import Window
from cabinet import tools
from cabinet.editor import editor, dispute, extract
from cabinet.client import ProtocolError
from cabinet.win32_bridge import GlobalHotkeyManager

def descendants(parent):
    for w in parent.winfo_children():
        yield w
        yield from descendants(w)

class Desktop(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        for context in (patch.dict(os.environ,LOCALAPPDATA=tmp.name),
                        patch.object(tools,'DATA',Path(tmp.name)/'MemoryBridge'/'Cabinet'),
                        patch('tkinter.messagebox.askyesno',return_value=True),
                        patch('tkinter.messagebox.askokcancel',return_value=True)):
            context.start()
            self.addCleanup(context.stop)
        self.app=Window()
        self.addCleanup(self.app.close)
        self.errors=[]
        self.app.report_callback_exception=lambda tp,val,tb:self.errors.append((tp.__name__,getattr(val,'code','')))
        self.app.update()

    def tearDown(self):
        self.assertEqual(self.errors,[])

    def click(self,caption):
        self.app.update()
        owner=self.app.grab_current() or self.app
        buttons=[w for w in descendants(owner) if isinstance(w,tk.Button) and w['text']==caption and w.winfo_ismapped()]
        self.assertTrue(buttons,caption)
        buttons[0].invoke()
        self.app.update()
        self.assertEqual(self.errors,[])

    def dismiss(self):
        self.app.grab_current().destroy()
        self.app.update()

    def test_real_editor_history_and_purge(self):
        a=self.app
        self.click('新建第一张卡片')
        body=next(w for w in descendants(a.grab_current()) if isinstance(w,tk.Text))
        body.insert('end','首版样例🍎')
        self.click('保存待确认卡片')
        self.click('确认事实')
        self.click('允许共享')
        self.assertEqual(a.detail['sharing_scope'],'grantable')
        self.click('更正')
        body=next(w for w in descendants(a.grab_current()) if isinstance(w,tk.Text))
        body.delete('1.0','end')
        body.insert('end','只显示第二版')
        self.click('保存新版本')
        self.assertEqual((a.detail['version'],a.detail['sharing_scope']),(2,'private'))
        combo,view=tools.versions(a,a.row)
        combo.current(1)
        combo.event_generate('<<ComboboxSelected>>')
        a.update()
        self.assertTrue(view.get('1.0','end-1c')=='首版样例🍎')
        self.dismiss()
        self.click('作废')
        self.click('恢复为私有候选')
        self.click('彻底删除')
        self.assertFalse(a.rows)

    def test_real_collection_and_quote(self):
        a=self.app
        body,save=editor(a,'collection')
        body.insert('end','杭州路线。只选择这句！')
        save()
        a.update()
        self.click('选句')
        self.click('存为待确认候选')
        self.assertEqual(a.detail['subject'],'unknown')
        self.assertEqual(a.detail['body'],'杭州路线。')
        self.click('确认事实')
        self.assertIsNotNone(a.grab_current())
        self.dismiss()
        a.navigate('collection')
        self.click('另建卡片')
        self.click('保存待确认卡片')
        self.assertTrue(len(a.rows)==3)
        a.search.set('只选择')
        a.filter()
        self.assertEqual(len(a.list.get_children()),2)

    def test_permissions_and_log(self):
        a=self.app
        m=a.c.create_memory('合成样例','fact','user:local').data
        a.show_item(m['ref'],'')
        self.click('确认事实')
        self.click('允许共享')
        peer,ls,query,probe,out=tools.permissions(a)
        a.update()
        ls.selection_set(0)
        self.click('预览授权范围')
        query.insert(0,'样例')
        probe()
        self.assertTrue('合成样例' in out.get('1.0','end'))
        peer.current(1)
        peer.event_generate('<<ComboboxSelected>>')
        a.update()
        probe()
        self.assertFalse('合成样例' in out.get('1.0','end'))
        peer.current(0)
        peer.event_generate('<<ComboboxSelected>>')
        a.update()
        self.click('撤销授权')
        self.click('完成')
        self.click('操作历史')
        self.click('关闭')

    def test_conflict_dialog(self):
        a=self.app
        for text in ['早上喝茶','早上不喝茶']:
            m=a.c.create_memory(text,'fact','user:local').data
        a.show_item(m['ref'],'')
        self.click('标记冲突')
        self.click('标为冲突，暂停双方共享')
        self.assertEqual(a.mode,'dispute')
        self.click('并排裁决')
        self.click('保留左侧')
        self.assertEqual(a.detail['confirmation'],'pending')
        self.assertEqual(len([x for x in a.rows if x['lifecycle']=='retracted']),1)

    def test_preview_no_system_clipboard(self):
        a=self.app
        m=a.c.create_memory('只在本机','fact','user:local').data
        a.show_item(m['ref'],'')
        copies=[]
        a.write_copy=lambda k,t:copies.append(t)
        self.click('预览与复制')
        self.click('取消')
        self.assertFalse(copies)
        text,_,deliver=a.use()
        a.update()
        text.insert('end','临时改')
        with patch.object(a,'focus_displayof',return_value=text):
            deliver()
        self.assertEqual(copies,['只在本机临时改'])
        self.assertEqual(a.c.get_entry(m['ref']).data['body'],'只在本机')

    def test_settings_and_backup(self):
        a=self.app
        self.click('工具与备份')
        self.click('重建索引')
        with patch('tkinter.simpledialog.askstring',return_value=uuid.uuid4().hex):
            self.click('创建备份')
            self.click('核对与恢复')
        self.assertEqual(len(list((tools.DATA/'backups').glob('*.mbx'))),1)
        self.click('完成')

    def test_layout_and_keyboard(self):
        a=self.app
        m=a.c.create_memory('本机排版','fact','user:local').data
        a.show_item(m['ref'],'')
        a.geometry('900x615+12+12')
        a.update()
        for target in [a,editor(a,'collection')[0].winfo_toplevel()]:
            a.update()
            for w in descendants(target):
                if isinstance(w,tk.Button) and w.winfo_ismapped():
                    self.assertGreaterEqual(w.winfo_width()+2,w.winfo_reqwidth(),w['text'])
        self.dismiss()
        a.find()
        self.assertTrue(a.q.winfo_ismapped())

    def test_sample_and_quick_search(self):
        a=self.app
        self.click('试试虚构样例')
        self.assertEqual(a.detail['subject'],'project:虚构样例')
        q,ls,search,show=tools.quick(a)
        q.insert(0,'乌龙茶')
        search()
        self.assertEqual(ls.size(),1)
        show()
        self.click('取消')
        self.click('作废')
        q,ls,search,show=tools.quick(a)
        self.assertEqual(ls.size(),0)
        self.click('取消')
        self.click('彻底删除')
        self.assertFalse(a.rows)

    def test_hotkey_results_distinguished(self):
        h=GlobalHotkeyManager(lambda:None)
        self.addCleanup(h.unregister)
        result=h.register('Ctrl+Alt+Shift+K')
        if not result.registered:
            if '错误码 5' in result.message:
                self.assertEqual(result.code,'UNAVAILABLE')
                self.assertFalse('占用' in result.message)
            else: self.assertEqual(result.code,'HOTKEY_CONFLICT')
        else:
            other=GlobalHotkeyManager(lambda:None)
            self.addCleanup(other.unregister)
            self.assertEqual(other.register('Ctrl+Alt+Shift+K').code,'HOTKEY_CONFLICT')
