import tkinter as tk
from tkinter import messagebox
from .widgets import (frame,txt,field,btn,area,select,popup,short,MUTED,TEAL,RED,CARD,font)
from .client import CATEGORIES,phrases
from cabinet.protocol import format_speaker,format_subject

def party(raw,who):
    if raw in ('我','我本人','本人'): return 'user:local'
    if raw in ('未注明','待你确认（未注明）',''): return 'unknown'
    if who:
        if raw.startswith('AI 助手（') and raw.endswith('）'): return 'assistant:'+raw[6:-1]
        if raw.startswith('他人（') and raw.endswith('）'): return 'other:'+raw[3:-1]
        if raw in ('ChatGPT','Gemini','Claude','DeepSeek'): return 'assistant:'+raw
    elif raw.startswith('项目·'): return 'project:'+raw[3:]
    elif raw.startswith('其他·'): return 'other:'+raw[3:]
    return 'other:'+raw

def editor(app,kind,old=None,source=None,preset=''):
    quote=kind=='collection'
    title=('补录收藏来源' if quote else '更正卡片') if old else ('从原文提炼候选' if source else ('收藏原文' if quote else '新建卡片'))
    box,main,foot=popup(app,title,645,570)
    initial=old or source or {}
    who=initial.get('speaker','unknown' if quote else 'user:local')
    about=initial.get('subject','unknown' if quote else 'user:local')
    who_label=format_speaker(who)
    about_label=format_subject(about) if about!='unknown' else '未注明'
    top=frame(main)
    top.pack(fill='x')
    def control(j,name,widget):
        top.grid_columnconfigure(j,weight=1,uniform='field')
        txt(top,name,13,MUTED).grid(row=0,column=j,sticky='w')
        widget.grid(row=1,column=j,sticky='ew',ipady=5,padx=(0,7),pady=(4,6))
        return widget
    origin=control(0,'来源应用',field(top,initial.get('provenance',{}).get('client','未注明' if quote else '本人录入'),width=12))
    speaker=control(1,'谁说的',select(top,['未注明','我本人','ChatGPT','Gemini','Claude','DeepSeek'],who_label,edit=True))
    subject=control(2,'说的是谁',select(top,['未注明','我本人','项目·旅行','其他·朋友'],about_label,edit=True))
    if source:
        origin.config(state='disabled')
        speaker.config(state='disabled')
    if quote:
        hint='原文会保留，只更正归属和出处。' if old else '请主动粘贴想保留的段落。收藏仅自己可见，不会成为个人事实。'
    else:
        mid=frame(main)
        mid.pack(fill='x',pady=(6,0))
        txt(mid,'类别  ',13,MUTED).pack(side='left')
        cat=select(mid,CATEGORIES.values(),CATEGORIES.get(initial.get('category'),'事实'))
        cat.pack(side='left',ipady=4)
        private=tk.BooleanVar(value=initial.get('sensitivity')=='sensitive')
        tk.Checkbutton(mid,text='标记敏感，不允许查询',font=font(13),fg=TEAL,bg=mid['bg'],variable=private).pack(side='right')
        hint='新内容先存为私有、待确认卡片。项目名可填「项目·名称」，人物可直接填名字。'
        if source: hint='保留原收藏与说话人。请核对内容与主体，再决定是否确认为事实。'
    txt(main,hint,13,MUTED,wraplength=530).pack(anchor='w',pady=(10,0))
    body=area(main,preset or initial.get('body',''),bool(old and quote))
    if old and quote: origin.focus_set()
    else: body.focus_set()
    def submit():
        text=body.get('1.0','end-1c')
        if not text.strip(): raise ValueError('请填写正文。')
        client=origin.get().strip() or '未注明'
        s=speaker.get().strip()
        t=subject.get().strip()
        sp=who if s==who_label else party(s,True)
        sub=about if t==about_label else party(t,False)
        if any(any(ch.isspace() for ch in k) or not k.split(':')[-1] for k in (sp,sub)):
            raise ValueError('名称请不要包含空格，项目名和人名不能为空。')
        fields=dict(body=text,subject=sub,speaker=sp,client=client)
        if not quote:
            category=next(k for k,v in CATEGORIES.items() if v==cat.get())
            fields.update(category=category,sensitivity='sensitive' if private.get() else 'normal')
        if old:
            result=app.c.rpc('local.revise',ref=old['ref'],if_updated_at=old['updated_at'],**fields)
        elif quote: result=app.c.create_collection(**fields).data
        elif source:
            result=app.c.create_memory(**fields,derived_from=[source['ref']]).data
        else: result=app.c.create_memory(**fields).data
        box.destroy()
        app.show_item(result['ref'],'已保存新版本' if old else ('已收藏原文' if quote else '已保存为私有候选'))
    btn(foot,'保存新版本' if old else ('保存收藏' if quote else '保存待确认卡片'),submit,'solid').pack(side='right')
    btn(foot,'取消',box.destroy,'flat').pack(side='right',padx=6)
    box.bind('<Control-Return>',lambda e:submit())
    return body,submit

def extract(app,old):
    options=phrases(old['body'])
    box,p,b=popup(app,'从原文选一句',620,470)
    txt(p,'只拆分这条收藏，重复的句子只列一次。不会自动判断是谁的事实。',13,MUTED).pack(anchor='w')
    ls=tk.Listbox(p,bg=CARD,bd=0,highlightthickness=0,font=font(),selectbackground=TEAL,exportselection=False,height=5)
    ls.pack(fill='both',expand=True,pady=8)
    for i,s in enumerate(options): ls.insert('end',f'{i+1:02}   {short(s,32)}')
    view=area(p,'',True,4)
    def show(e=None):
        if ls.curselection():
            view.config(state='normal')
            view.delete('1.0','end')
            view.insert('1.0',options[ls.curselection()[0]])
            view.config(state='disabled')
    ls.bind('<<ListboxSelect>>',show)
    if options: ls.selection_set(0);show()
    def save():
        if not ls.curselection(): return
        result=app.c.rpc('local.candidate',ref=old['ref'],if_updated_at=old['updated_at'],category='fact',
                         subject='unknown',body=options[ls.curselection()[0]])
        box.destroy()
        app.show_item(result['ref'],'这段原文已有候选，未重复保存' if result.get('duplicate') else '已保存私有候选，请补录主体')
    btn(b,'存为待确认候选',save,'solid').pack(side='right')
    btn(b,'取消',box.destroy,'flat').pack(side='right',padx=8)

def dispute(app,item):
    if item.get('peer'):
        peer=next((x for x in app.rows if x['id']==item['peer']),None)
        if not peer: raise ValueError('另一张卡已变化，请刷新。')
    else:
        options=[x for x in app.rows if x['kind']=='memory' and x['id']!=item['id'] and x['lifecycle']=='active'
                 and x['subject']==item['subject'] and x['subject']!='unknown' and not x.get('peer')]
        if not options: raise ValueError('请先准备两张主体相同、归属明确的有效卡片。')
    box,p,b=popup(app,'处理冲突' if item.get('peer') else '对照两张卡片',780,470)
    if not item.get('peer'):
        pick=select(p,[f'{i+1}   {short(x["excerpt"],35)}' for i,x in enumerate(options)],width=39)
        pick.pack(fill='x',pady=5,ipady=3)
        pick.current(0)
    txt(p,'双方都先暂停共享。保留的卡片回到私有、待确认状态，另一张转入已作废。',13,MUTED,wraplength=600).pack(anchor='w',pady=6)
    panes=frame(p)
    panes.pack(fill='both',expand=True)
    for i in [0,1]:
        panes.columnconfigure(i,weight=1,uniform='half')
    panes.rowconfigure(0,weight=1)
    def panel(i,x):
        col=frame(panes)
        col.grid(column=i,row=0,sticky='nsew',padx=4)
        detail=app.c.get_entry(x['ref']).data
        txt(col,('左侧  ' if not i else '右侧  ')+short(format_speaker(detail['speaker']),17),14,TEAL,True).pack(anchor='w')
        area(col,detail['body'],True)
        return col
    panel(0,item)
    def set_right(event=None):
        nonlocal peer
        if not item.get('peer'): peer=options[pick.current()]
        for w in panes.grid_slaves(row=0,column=1): w.destroy()
        panel(1,peer)
    set_right()
    def change(keep=None):
        app.c.pair(item,peer,keep)
        box.destroy()
        app.show_item(peer['ref'] if keep=='right' else item['ref'],'已处理，请再次核对后确认' if keep else '两张卡已停止共享')
    if item.get('peer'):
        for key,name in [('left','保留左侧'),('right','保留右侧'),('both','均保留，分开修订')]:
            btn(b,name,lambda k=key:change(k)).pack(side='left',padx=4)
    else:
        pick.bind('<<ComboboxSelected>>',set_right)
        btn(b,'标为冲突，暂停双方共享',change,'solid').pack(side='right')
    btn(b,'取消',box.destroy,'flat').pack(side='right')
