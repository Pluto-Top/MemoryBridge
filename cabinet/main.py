"""MemoryBridge desktop. One window per personal cabinet."""
from pathlib import Path
import ctypes
import queue
import sys
import tkinter as tk
from tkinter import messagebox, ttk
from . import widgets as ui, tools
from .widgets import (btn, frame,txt,font,field,clear,area,short,stamp,badge,logo,
                      DARK,SLATE,TEAL,INK,MUTED,CARD,PAPER,AQUA,HONEY,RUST,RED,EDGE)
from .editor import editor,extract,dispute
from .client import Cabinet,label,visibility,CATEGORIES,ProtocolError
from cabinet.protocol import format_subject,format_speaker
from cabinet.win32_bridge import GlobalHotkeyManager, Win32TargetBackend

class Window(tk.Tk):
    def __init__(self):
        super().__init__()
        self.withdraw()
        self.title('记忆之桥  ·  本地卡片箱')
        sw,sh=self.winfo_screenwidth(),self.winfo_screenheight()
        ui.S=min(1.28,max(1.0,min(sw/1500,sh/940)))
        width=min(sw-30,round(ui.S*1140))
        height=min(sh-85,round(ui.S*730))
        self.geometry(f'{width}x{height}+{max(0,(sw-width)//2)}+{max(0,(sh-height)//2-18)}')
        self.minsize(min(width,round(980*ui.S)),min(height,round(620*ui.S)))
        self.configure(bg=PAPER)
        style=ttk.Style(self)
        style.theme_use('clam')
        style.configure('Treeview',background=CARD,foreground=INK,fieldbackground=CARD,font=font(14),
                        borderwidth=0,rowheight=round(34*ui.S))
        style.map('Treeview',background=[('selected',AQUA)],foreground=[('selected',TEAL)])
        style.configure('Treeview.Heading',font=font(13,True),background=PAPER,foreground=MUTED,relief='flat')
        style.configure('TCombobox',padding=3)
        self.option_add('*TCombobox*Listbox.font',font(14))
        self.c=Cabinet()
        self.meta={}
        self.rows=[]
        self.selected=None
        self.mode='memory'
        self.clip=None
        self.summon=queue.SimpleQueue()
        self.hotkey=GlobalHotkeyManager(self.on_hotkey)
        self.banner=tk.StringVar(value='本机保存   /   不联网   /   仅手动复制')
        self.search=tk.StringVar()
        self.timer=None
        self.protocol('WM_DELETE_WINDOW',self.close)
        self.layout()
        self.bind('<Control-k>',self.find)
        self.bind('<Control-Shift-K>',lambda e:tools.quick(self))
        self.bind('<Control-f>',self.find)
        self.bind('<Control-Shift-M>',lambda e:self.compose('collection'))
        self.bind('<Control-n>',lambda e:self.compose('memory'))
        self.bind('<Control-Return>',lambda e:self.use())
        self.bind('<F5>',lambda e:self.refresh())
        try:
            self.refresh()
        except BaseException:
            self.c.close()
            self.destroy()
            raise
        self.listener=self.after(140,self.listen)
        self.deiconify()

    def report_callback_exception(self,t,error,tb):
        if isinstance(error,ProtocolError): msg=label(error.code)
        elif isinstance(error,ValueError) and type(error) is ValueError and len(str(error))<80 and any('\u4e00'<=x<='\u9fff' for x in str(error)):
            msg=str(error)
        else: msg='操作未完成。请刷新检查当前状态。'
        self.note(msg)
        messagebox.showerror('请检查',msg,parent=self.grab_current() or self)

    def note(self,text):
        self.banner.set(text)

    def close(self):
        self.after_cancel(self.listener)
        if self.timer: self.after_cancel(self.timer)
        self.hotkey.unregister()
        self.c.close()
        self.destroy()

    def write_copy(self,key,text):
        self.clipboard_clear()
        self.clipboard_append(text)
        self.update_idletasks()
        seq=ctypes.windll.user32.GetClipboardSequenceNumber()
        self.clip=(key,seq) if seq else None

    def on_hotkey(self):
        try: self.summon.put(not Win32TargetBackend().get_foreground_target().is_protected)
        except Exception: self.summon.put(False)

    def listen(self):
        while not self.summon.empty():
            if self.summon.get() and not self.grab_current():
                self.deiconify()
                self.lift()
                self.focus_force()
                tools.quick(self)
        self.listener=self.after(140,self.listen)

    def layout(self):
        foot=frame(self,'#EBF0EC')
        foot.pack(side='bottom',fill='x')
        txt(foot,'',13,TEAL,True,textvariable=self.banner).pack(side='left',padx=20,pady=9)
        txt(foot,'MemoryBridge    /    0.2.0',12,MUTED).pack(side='right',padx=20)
        nav=frame(self,DARK,width=round(194*ui.S))
        nav.pack(side='left',fill='y')
        nav.pack_propagate(False)
        logo(nav).pack(anchor='w',padx=23,pady=(24,6))
        txt(nav,'记忆之桥',24,'white',True).pack(anchor='w',padx=23)
        txt(nav,'个人卡片箱    ·    离线',13,'#B0D0C8').pack(anchor='w',padx=23,pady=(4,22))
        self.nav={}
        for k,n in [('memory','关于我'),('collection','收藏夹'),('pending','待确认'),('dispute','有冲突'),('void','已作废')]:
            if k=='pending': frame(nav,SLATE,height=1).pack(fill='x',pady=12,padx=21)
            b=btn(nav,n,lambda key=k:self.navigate(key),'dark',anchor='w',padx=13,pady=9)
            b.pack(fill='x',padx=11,pady=1)
            self.nav[k]=(b,n)
        for name,fn in [('工具与备份',tools.settings),('操作历史',tools.history),('共享与授权',tools.permissions)]:
            b=btn(nav,name,lambda f=fn:f(self),'dark',anchor='w',padx=13,pady=9)
            b.config(bg=DARK,fg='#D2E7DE')
            b.pack(side='bottom',fill='x',padx=11,pady=(0,10 if fn==tools.settings else 2))
        main=frame(self)
        main.pack(fill='both',expand=True,padx=20,pady=(18,20))
        top=frame(main)
        top.pack(fill='x',pady=(0,16))
        self.heading=txt(top,'关于我',24,INK,True)
        self.heading.pack(side='left')
        btn(top,'＋  新建卡片',lambda:self.compose('memory'),'solid').pack(side='right')
        btn(top,'收藏原文',lambda:self.compose('collection')).pack(side='right',padx=8)
        btn(top,'随身浮窗',lambda:tools.quick(self),'flat').pack(side='right')
        btn(top,'刷新',self.refresh,'flat').pack(side='right')
        left=frame(main,CARD,width=round(296*ui.S),highlightbackground=EDGE,highlightthickness=1)
        left.pack(side='left',fill='y',padx=(0,14))
        left.pack_propagate(False)
        searchrow=frame(left)
        searchrow.pack(fill='x',padx=13,pady=(16,7))
        self.q=field(searchrow,textvariable=self.search,width=10)
        self.q.pack(side='left',fill='x',expand=True,ipady=8)
        self.q.bind('<Return>',lambda e:self.filter())
        self.q.bind('<Escape>',lambda e:self.clear_query())
        self.q.bind('<KeyRelease>',self.delay)
        btn(searchrow,'清空',self.clear_query,'flat',padx=5).pack(side='left',padx=(4,0))
        txt(left,'搜索正文、说话人或来源   Ctrl + K',12,MUTED).pack(anchor='w',padx=15,pady=(0,12))
        self.list=ttk.Treeview(left,show='tree',columns=(),selectmode='browse',style='Cards.Treeview')
        style=ttk.Style(self)
        style.configure('Cards.Treeview',font=font(14),rowheight=round(61*ui.S))
        y=ttk.Scrollbar(left,orient='vertical',command=self.list.yview)
        self.list.configure(yscrollcommand=y.set)
        self.list.column('#0',width=100,minwidth=60,stretch=True)
        y.pack(side='right',fill='y')
        self.list.pack(fill='both',expand=True)
        self.list.bind('<<TreeviewSelect>>',self.pick)
        self.list.bind('<Double-1>',lambda e:self.use())
        self.right=frame(main,CARD,highlightbackground=EDGE,highlightthickness=1)
        self.right.pack(fill='both',expand=True)

    def compose(self,kind):
        return editor(self,kind)

    def find(self,event=None):
        self.q.focus_set()
        self.q.selection_range(0,'end')
        self.note('输入关键词搜索整个卡片箱，按 Esc 返回当前分类。')
        return 'break'

    def refresh(self):
        self.meta=self.c.catalog()
        self.rows=self.meta['items']
        self.filter()
        if self.meta['pending']: self.note('清理未完成，已停止读取相关卡片。请到「工具与备份」重试清理。')
        elif self.meta['unavailable']: self.note(f"有 {self.meta['unavailable']} 个文件缺失或异常，已隔离。可在工具中核对备份。")

    def matches(self,x,mode):
        if x['lifecycle']=='retracted': return mode=='void'
        if x['peer'] or x['conflict_state']=='open': return mode=='dispute'
        if mode=='pending': return x['kind']=='memory' and x['confirmation']!='confirmed'
        return mode==x['kind']

    @staticmethod
    def state_text(x):
        if x['lifecycle']=='retracted': return '已作废'
        if x.get('peer') or x.get('conflict_state')=='open': return '待裁决'
        if x['kind']=='collection': return '收藏原文'
        return '已确认' if x.get('confirmation')=='confirmed' else '待确认'

    def navigate(self,mode):
        self.mode=mode
        self.search.set('')
        self.selected=None
        self.filter()

    def clear_query(self):
        self.search.set('')
        self.filter()

    def delay(self,e):
        if e.keysym in ('Return','Escape'): return
        if self.timer: self.after_cancel(self.timer)
        self.timer=self.after(260,self.filter)

    def filter(self):
        if self.timer:
            self.after_cancel(self.timer)
            self.timer=None
        for mode,(b,name) in self.nav.items():
            n=sum(self.matches(x,mode) for x in self.rows)
            active=mode==self.mode
            b.config(text=f'{name}     {n}',bg=SLATE if active else DARK,fg='white' if active else '#C7DED6')
        term=self.search.get().strip()
        if term:
            if len(term)>512: raise ValueError('关键词过长，请缩短。')
            hits={r['id'] for r in self.c.catalog(term)['items']}
            items=[r for r in self.rows if r['id'] in hits and (self.mode=='void')==(r['lifecycle']=='retracted')]
        else: items=[r for r in self.rows if self.matches(r,self.mode)]
        self.heading.config(text=('搜索结果' if term else self.nav[self.mode][1])+f'   {len(items)}')
        self.list.delete(*self.list.get_children())
        for x in items:
            name=short(x['excerpt'],15) or '无标题'
            self.list.insert('','end',iid=x['id'],text=name+'\n'+self.state_text(x)+'   ·   '+short(x['client'],9))
        if items:
            if not self.list.exists(self.selected or 'none'): self.selected=items[0]['id']
            self.list.selection_set(self.selected)
            self.list.focus(self.selected)
            self.list.see(self.selected)
        else: self.selected=None
        self.display()

    def pick(self,event=None):
        values=self.list.selection()
        if values and values[0]!=self.selected:
            self.selected=values[0]
            self.display()

    def show_item(self,ref,message):
        self.selected=ref.split('@')[0]
        self.search.set('')
        self.meta=self.c.catalog()
        self.rows=self.meta['items']
        row=next((x for x in self.rows if x['id']==self.selected),None)
        if row: self.mode=next(m for m in ('void','dispute',row['kind']) if self.matches(row,m))
        self.filter()
        self.note(message)

    def use(self):
        if self.detail and self.detail['lifecycle']=='active' and self.detail['conflict_state']=='none':
            return tools.preview(self,self.detail)
        self.note('请先选择一张可用的卡片。')

    def display(self):
        clear(self.right)
        self.detail=None
        self.row=next((x for x in self.rows if x['id']==self.selected),None)
        r=self.row
        p=frame(self.right)
        p.pack(fill='both',expand=True,padx=21,pady=18)
        if not r:
            mid=frame(p)
            mid.place(relx=.5,rely=.45,anchor='center')
            if self.search.get():
                headline='没有找到相符的卡片'
                text='试试更短的关键词，或者清空搜索。'
            elif self.mode=='collection':
                headline='留住一段原话'
                text='把喜欢的回答粘贴进来，同时记下谁说了这段话。'
            elif self.mode=='memory':
                headline='先写一张属于你的卡片'
                text='写下常用偏好，新卡只有你能看见。'
            else:
                headline='这里暂时没有卡片'
                text='有需要处理的内容时，会在这里显示。'
            txt(mid,headline,20,INK,True).pack(anchor='center')
            txt(mid,text,14,MUTED,wraplength=340).pack(anchor='center',pady=12)
            if self.search.get(): btn(mid,'清空搜索',self.clear_query).pack()
            elif self.mode=='collection': btn(mid,'收藏原文',lambda:self.compose('collection'),'solid').pack()
            elif self.mode=='memory':
                btn(mid,'新建第一张卡片',lambda:self.compose('memory'),'solid').pack()
                btn(mid,'试试虚构样例',lambda:tools.sample(self),'flat').pack(pady=6)
            return
        item=self.c.get_entry(r['ref']).data
        self.detail=item
        badges=frame(p)
        badges.pack(fill='x')
        state=self.state_text(r)
        badge(badges,state,HONEY if state in ('待确认','待裁决') else AQUA,RUST if state in ('待确认','待裁决') else TEAL)
        badge(badges,visibility(r),'#E8EEF5','#35516A')
        if r['sensitivity']=='sensitive': badge(badges,'敏感',HONEY,RUST)
        txt(badges,'v'+str(r['version']),14,MUTED,True).pack(side='right')
        quote=r['kind']=='collection'
        heading='收藏原文' if quote else CATEGORIES.get(r['category'],'记忆')
        who=short(format_subject(r['subject']),15)
        txt(p,heading+'    /    '+who,20,INK,True).pack(fill='x',pady=(14,4))
        txt(p,'来自 '+short(r['client'],13)+'    ·    '+short(format_speaker(r['speaker']),17),14,MUTED).pack(fill='x')
        txt(p,'采集于 '+stamp(item['provenance']['captured_at'])+'     更新于 '+stamp(r['updated_at']),12,MUTED).pack(fill='x',pady=(4,0))
        lower=frame(p)
        lower.pack(side='bottom',fill='x')
        primary=frame(p)
        primary.pack(side='bottom',fill='x',pady=(4,10))
        area(p,item['body'],True)
        def action(bar,title,fn,style='soft',side='left'):
            btn(bar,title,fn,style,padx=9).pack(side=side,padx=(0,6))
        if r['peer']:
            action(primary,'并排裁决',lambda:dispute(self,r),'solid')
        elif r['lifecycle']=='retracted':
            action(primary,'恢复为私有候选',lambda:self.lifecycle(item,'active'),'solid')
        else:
            action(primary,'预览与复制',self.use,'solid')
            action(primary,'补录来源' if quote else '更正',lambda:editor(self,r['kind'],old=item))
            if quote:
                action(primary,'另建卡片',lambda:editor(self,'memory',source=item))
                action(primary,'选句',lambda:extract(self,item))
            else:
                if r['confirmation']!='confirmed': action(primary,'确认事实',lambda:self.confirm(item))
                action(primary,'设为私有' if r['sharing_scope']=='grantable' else '允许共享',lambda:self.sharing(item))
                action(lower,'标记冲突',lambda:dispute(self,r),'flat')
                action(lower,'作废',lambda:self.lifecycle(item,'voided'),'flat')
        action(lower,'版本回看',lambda:tools.versions(self,r),'flat')
        action(lower,'彻底删除',lambda:self.remove(item),'red','right')

    def confirm(self,item):
        if item['subject']=='unknown':
            self.note('请先在更正页明确“说的是谁”。')
            return editor(self,'memory',old=item)
        if messagebox.askyesno('确认事实','已核对主体和正文？确认不会更改共享设置。已有授权覆盖的可共享卡可能开始返回。',parent=self):
            self.c.confirm_memory(item['ref'],item['updated_at'])
            self.show_item(item['ref'],'已确认，原有可见范围不变。')

    def sharing(self,item):
        scope='grantable' if item['sharing_scope']=='private' else 'private'
        if scope=='grantable':
            if item['sensitivity']=='sensitive': raise ValueError('敏感卡不允许共享。')
            if not messagebox.askyesno('允许共享','满足条件且有对应授权时，练习对象才能读到这张卡。继续？',parent=self): return
        self.c.set_sharing(item['ref'],item['updated_at'],scope)
        self.show_item(item['ref'],'共享范围已更新。')

    def lifecycle(self,item,mode):
        if mode=='voided' and not messagebox.askyesno('作废卡片','停止共享并移入已作废？之后可以恢复。',parent=self): return
        self.c.set_lifecycle(item['ref'],item['updated_at'],mode)
        self.show_item(item['ref'],'已停止共享。' if mode=='voided' else '已恢复，请重新核对。')

    def remove(self,item):
        if not messagebox.askyesno('彻底删除','永久删除所选卡片和所有旧版？若想保留历史，请改用作废。',parent=self,default='no'): return
        p=self.c.prepare_purge(item['ref'],item['updated_at']).data
        if not messagebox.askyesno('最后确认',f"将删除 {p['version_count']} 个版本。独立备份、另建的卡片及外部副本不受影响。此操作无法撤销。",parent=self,default='no'): return
        status=self.c.purge_result(self.c.commit_purge(p['confirmation_id'],item['ref']))
        cleared=''
        if self.clip and self.clip[0]==item['id']:
            if self.clip[1]==ctypes.windll.user32.GetClipboardSequenceNumber():
                try: self.clipboard_clear()
                except tk.TclError: cleared='剪贴板未清理。'
            self.clip=None
        self.refresh()
        self.note(('本机卡片和历史版本已删除。'+cleared) if status=='PURGED' else '清理未完成，请到工具与备份重试。')

def run():
    try:
        app=Window()
    except Exception as e:
        parent=tk.Tk()
        parent.withdraw()
        messagebox.showerror('记忆之桥启动失败',label(e.code) if isinstance(e,ProtocolError) else '请检查程序文件和本机运行环境。',parent=parent)
        parent.destroy()
        return 12
    app.mainloop()
    return 0
