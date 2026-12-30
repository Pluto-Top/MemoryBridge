"""Owner-only actions for the offline edition."""
from pathlib import Path
import tkinter as tk
from tkinter import ttk, messagebox, simpledialog
from .client import CATEGORIES,PEERS,DATA,label,visibility
from .widgets import frame,txt,field,select,btn,popup,area,short,stamp,font,TEAL,MUTED,RED,INK,CARD,AQUA,clear,EDGE
from cabinet.protocol import format_subject, format_speaker

def versions(app,item):
    box,p,b=popup(app,'版本回看',650,505)
    names=[('当前版本' if i==item['version'] else '历史版本')+f'   v{i}' for i in range(item['version'],0,-1)]
    pick=select(p,names)
    pick.pack(fill='x',ipady=4,pady=6)
    pick.current(0)
    meta=txt(p,'',13,MUTED,wraplength=540)
    meta.pack(anchor='w')
    view=area(p,'',True)
    def load(e=None):
        view.config(state='normal')
        view.delete('1.0','end')
        view.config(state='disabled')
        ref=item['id']+'@v'+str(item['version']-pick.current())
        m=app.c.rpc('local.version',ref=ref)
        meta.config(text=f"{m['client']}   /   {format_speaker(m['speaker'])}   /   {format_subject(m['subject'])}    ·    {stamp(m['updated_at'])}")
        view.config(state='normal')
        view.insert('1.0',m['body'])
        view.config(state='disabled')
    pick.bind('<<ComboboxSelected>>',load)
    txt(b,'旧版仅供本人核对，不能用于授权查询。',13,MUTED).pack(side='left')
    btn(b,'关闭',box.destroy).pack(side='right')
    load()
    return pick,view

def preview(app,item):
    p=app.c.preview_entry(item['ref']).data
    box,main,foot=popup(app,'仅这一次使用',625,440)
    txt(main,'可以在这里删改副本。只有点击复制才会写入系统剪贴板，不会改原卡或发送消息。',14,MUTED,wraplength=538).pack(anchor='w')
    text=area(main,p['body'])
    txt(main,'剪贴板历史和目标应用可能留存内容。本地删除无法收回这些副本。',13,RED,wraplength=520).pack(anchor='w')
    def cancel(event=None):
        box.destroy()
        app.c.rpc('preview.cancel',preview_id=p['preview_id'])
        app.note('已取消，未交出内容')
    def deliver():
        if app.focus_displayof() is None:
            raise ValueError('请先返回预览窗口。')
        msg=app.c.copy_once(p,text.get('1.0','end-1c'),lambda s:app.write_copy(item['id'],s))
        box.destroy()
        app.note(msg)
    box.bind('<Escape>',cancel)
    box.protocol('WM_DELETE_WINDOW',cancel)
    btn(foot,'复制副本',deliver,'solid').pack(side='right')
    btn(foot,'取消',cancel,'flat').pack(side='right',padx=6)
    text.focus_set()
    return text,cancel,deliver

def permissions(app):
    box,p,foot=popup(app,'共享与授权',735,620)
    txt(p,'两位本机练习对象只在本窗口内试查。没有连接任何真实 AI。',14,TEAL,True).pack(anchor='w')
    top=frame(p)
    top.pack(fill='x',pady=9)
    peer=select(top,PEERS.values(),width=10)
    peer.pack(side='left',ipady=5)
    ids=list(PEERS)
    peer.current(0)
    def cid(): return ids[peer.current()]
    status=txt(top,'',13,MUTED)
    status.pack(side='left',padx=10)
    mode=select(p,['仅选定卡片','按类别授权（包含以后符合条件的卡片）'])
    mode.pack(fill='x',ipady=4)
    mode.current(0)
    txt(p,'点击多选。每次保存都替换旧范围，有效 30 天，每次最多 3 条。',13,MUTED).pack(anchor='w',pady=(8,3))
    ls=tk.Listbox(p,selectmode='multiple',exportselection=False,bg=CARD,bd=0,highlightthickness=1,
                  highlightbackground=EDGE,font=font(14),height=5,selectbackground=TEAL)
    ls.pack(fill='both',expand=True,pady=(1,5))
    options=[]
    current={}
    def populate(e=None):
        ls.delete(0,'end')
        options.clear()
        scope=current.get('scope',{})
        if mode.current()==0:
            for x in app.rows:
                if x['kind']=='memory' and x['lifecycle']=='active':
                    options.append(x['id'])
                    ls.insert('end',f"  {app.state_text(x)}  /  {'可共享' if x['sharing_scope']=='grantable' else '私有'}    {short(x['excerpt'],28)}")
                    if x['id'] in scope.get('entry_ids',[]): ls.selection_set('end')
        else:
            for key,name in CATEGORIES.items():
                options.append(key)
                ls.insert('end','  '+name)
                if key in scope.get('categories',[]): ls.selection_set('end')
    def sync(e=None):
        nonlocal current
        current=app.c.get_status(client_id=cid()).data.get('active_grant') or {}
        mode.current(1 if current.get('scope',{}).get('mode')=='categories' else 0)
        status.config(text='授权至 '+stamp(current['expires_at']) if current else '没有有效授权')
        populate()
        rev.configure(state='normal' if current else 'disabled')
        result('')
    def save():
        if not ls.curselection(): raise ValueError('请先点选一张卡片或一个类别。')
        keys=[options[i] for i in ls.curselection()]
        scope={'mode':'entries' if mode.current()==0 else 'categories',
               'entry_ids':keys if mode.current()==0 else [],'categories':keys if mode.current()!=0 else []}
        grant=app.c.rpc('grant.preview',client_id=cid(),capability='memory.search',scope=scope)
        if messagebox.askokcancel('核对授权范围',
            f"{peer.get()}  /  {mode.get()}\n选中 {len(keys)} 项，当前符合条件 {len(grant['eligible_refs'])} 张。\n"
            f"新增 {len(grant['added_refs'])} 张，移出 {len(grant['removed_refs'])} 张。\n\n以后符合条件的所选卡片也可能被读到。保存后会替换旧授权。",parent=box):
            app.c.save_grant(grant['preview_id'])
            sync()
            app.refresh()
    def revoke():
        if current and messagebox.askyesno('撤销授权','停止 '+peer.get()+' 的后续读取？',parent=box):
            app.c.revoke_grant(cid(),current['grant_id'])
            sync()
            app.refresh()
    bar=frame(p)
    bar.pack(fill='x',pady=4)
    btn(bar,'预览授权范围',save,'solid').pack(side='left')
    rev=btn(bar,'撤销授权',revoke,'red')
    rev.pack(side='left',padx=8)
    query=field(bar,width=14)
    def probe():
        if not query.get().strip(): raise ValueError('请先输入关键词。')
        matches=app.c.probe(cid(),query.get().strip())
        ev=app.c.list_history(client_id=cid(),limit=1).data['events']
        reason=label(ev[0]['result_code']) if ev else '无事件'
        result('本人记录  ·  '+reason+'\n'+('\n'.join(f"v{m['version']}    {m['snippet']}" for m in matches) or '练习对象没有获得正文。'))
    btn(bar,'试查',probe).pack(side='right')
    query.pack(side='right',ipady=7,padx=6,fill='x',expand=True)
    query.bind('<Return>',lambda e:probe())
    out=area(p,'',True,3)
    def result(t):
        out.config(state='normal')
        out.delete('1.0','end')
        out.insert('1.0',t)
        out.config(state='disabled')
    mode.bind('<<ComboboxSelected>>',populate)
    peer.bind('<<ComboboxSelected>>',sync)
    btn(foot,'完成',box.destroy,'flat').pack(side='right')
    txt(foot,'收藏、敏感、待确认、冲突和私有卡不会返回。',13,MUTED).pack(side='left')
    sync()
    return peer,ls,query,probe,out

def history(app):
    box,p,b=popup(app,'操作历史',700,500)
    txt(p,'最近 100 项记录。这里只有本机结果，不代表外部应用已经接收。',14,MUTED).pack(anchor='w')
    tree=ttk.Treeview(p,show='headings',columns=['time','actor','action','status'])
    for k,n,w in [('time','时间',144),('actor','操作方',83),('action','动作',102),('status','结果',230)]:
        tree.heading(k,text=n)
        tree.column(k,width=w,minwidth=50)
    tree.pack(fill='both',expand=True,pady=12)
    actions={'save':'保存','confirm':'确认','sharing':'共享范围','grant':'授权','revoke':'撤权','return':'查询',
             'search':'检索','deny':'拦截','purge':'删除','backup':'备份','restore':'恢复','index':'重建索引',
             'copy_to_clipboard':'复制','insert_failed':'预览结束','dispute':'冲突','lifecycle':'状态变更'}
    for event in app.c.list_history(limit=100).data['events']:
        actor=event['actor']
        who=PEERS.get(actor.removeprefix('adapter:'),'本人' if actor=='desktop' else '本机服务')
        tree.insert('','end',values=[stamp(event['occurred_at']),who,actions.get(event['action'],event['action']),label(event['result_code'])])
    btn(b,'关闭',box.destroy).pack(side='right')

def settings(app):
    box,p,b=popup(app,'工具与备份',690,595)
    def section(title,note):
        txt(p,title,16,INK,True).pack(anchor='w',pady=(8,2))
        txt(p,note,13,MUTED,wraplength=586).pack(anchor='w')
        bar=frame(p)
        bar.pack(fill='x',pady=(6,10))
        return bar
    keys=section('快捷键','窗口内按 Ctrl + K 搜索，Ctrl + Shift + M 收藏。全局键只唤出随身浮窗，本次运行有效。')
    shortcut=field(keys,app.hotkey.current_hotkey or 'Ctrl+Alt+M',width=18)
    shortcut.pack(side='left',ipady=7,padx=(0,6))
    def key():
        state=app.hotkey.register(shortcut.get())
        info.config(text=state.message)
    def stop():
        app.hotkey.unregister()
        info.config(text='全局快捷键已关闭。')
    btn(keys,'启用或改键',key).pack(side='left')
    btn(keys,'关闭全局键',stop,'flat').pack(side='left',padx=4)
    archive=section('本机加密备份','包含正文与旧版。旧备份独立留存，删除卡片不会改写它。只在同一库修复缺失文件，不恢复旧授权或覆盖新版。')
    def refresh():
        files=sorted((DATA/'backups').glob('*.mbx'),reverse=True)
        names=[x.name for x in files]
        choose.config(values=names or ['尚无备份'])
        choose.current(0)
    def password(confirm=False):
        s=simpledialog.askstring('备份口令','请输入至少 10 个字符。口令丢失后无法找回。',show='●',parent=box)
        if s is None: return None
        if len(s.strip())<10: raise ValueError('口令至少需要 10 个字符。')
        if confirm and s!=simpledialog.askstring('核对口令','请再输入一次备份口令。',show='●',parent=box):
            raise ValueError('两次口令不一致，没有创建备份。')
        return s
    def backup():
        secret=password(True)
        if secret:
            r=app.c.rpc('local.backup',password=secret)
            refresh()
            info.config(text=f"已备份 {r['versions']} 个版本。文件位于本机数据目录的 backups 文件夹。")
    def repair():
        if not choose.get().endswith('.mbx'): raise ValueError('请先创建一份备份。')
        secret=password()
        if not secret: return
        args=dict(password=secret,file=choose.get())
        r=app.c.rpc('local.inspect',**args)
        if messagebox.askokcancel('核对恢复结果',
            f"可补回缺失文件 {r['repair']} 个。\n已有 {r['existing']} 个，已删除或清理中 {r['deleted']} 个，版本不同 {r['changed']} 个，均跳过。\n\n恢复后将重建索引，补回的当前卡片仅自己可见。",parent=box):
            done=app.c.rpc('local.restore',digest=r['digest'],**args)
            app.refresh()
            info.config(text=f"已补回 {done['repair']} 个文件，并重建索引。")
    btn(archive,'创建备份',backup,'solid').pack(side='left',padx=(0,6))
    choose=select(archive,['尚无备份'],width=26)
    choose.pack(side='left',fill='x',expand=True,ipady=4)
    btn(archive,'核对与恢复',repair).pack(side='left',padx=(6,0))
    refresh()
    import os
    def rebuild():
        r=app.c.rpc('index.rebuild')
        app.refresh()
        info.config(text=f"已重建 {r['indexed']} 张现行卡片，校验 {r['history_validated']} 个旧版，跳过 {r['skipped']} 项。")
    tools=section('数据与索引','卡片正文在电脑上以可读文件保存。请勿把数据目录上传、同步或混入源码。')
    btn(tools,'重建索引',rebuild).pack(side='left')
    btn(tools,'打开数据目录',lambda:os.startfile(DATA)).pack(side='left',padx=6)
    def retry():
        for op in app.meta.get('pending',[]):
            if app.c.purge_result(app.c.retry_purge(op))!='PURGED':
                info.config(text='仍有文件被占用，请关闭后重试。')
                return
        app.refresh()
        info.config(text='待清理的删除操作已完成。')
    if app.meta.get('pending'): btn(tools,'重试清理',retry,'red').pack(side='left')
    info=txt(p,'本地版不联网，不读取聊天记录。未启用自动回忆。',14,TEAL,True,wraplength=575)
    info.pack(anchor='w',pady=(4,0))
    btn(b,'练习样例',lambda:(box.destroy(),sample(app)),'flat').pack(side='left')
    btn(b,'完成',box.destroy).pack(side='right')
    return shortcut,choose

def sample(app):
    from secrets import token_hex
    code=token_hex(3).upper()
    if not messagebox.askokcancel('本机练习',
        '创建一张随机的虚构偏好卡？它会留在本机，方便重启复查。练习结束后可点“彻底删除”。',
        parent=app): return
    item=app.c.create_memory(f'练习代号 {code}，虚构偏好是餐后喝一杯乌龙茶。','preference','project:虚构样例',
                             'other:练习人物',client='本机练习').data
    app.show_item(item['ref'],f'练习代号 {code}。可先预览副本，或确认后再到共享与授权中试查。')

def quick(app):
    box,p,b=popup(app,'随身浮窗',620,470)
    box.attributes('-topmost', True)
    txt(p,'查找本人可使用的卡片，按回车预览。未连接外部应用。',13,MUTED).pack(anchor='w')
    q=field(p)
    q.pack(fill='x',ipady=7,pady=9)
    group=frame(p)
    group.pack(fill='both',expand=True)
    ls=tk.Listbox(group,bg=CARD,highlightbackground=EDGE,highlightthickness=1,exportselection=False,
                  font=font(14),selectbackground=TEAL,selectforeground='white',bd=0)
    scroll=ttk.Scrollbar(group,orient='vertical',command=ls.yview)
    ls.configure(yscrollcommand=scroll.set)
    scroll.pack(side='right',fill='y')
    ls.pack(side='left',fill='both',expand=True)
    info=txt(b,'',13,MUTED)
    info.pack(side='left')
    choices=[]
    timer=None
    def search():
        nonlocal timer
        timer=None
        choices.clear()
        ls.delete(0,'end')
        for item in app.c.catalog(q.get())['items']:
            if item['lifecycle']!='active' or item.get('peer') or item['conflict_state']!='none': continue
            choices.append(item)
            ls.insert('end','  '+app.state_text(item)+'   /   '+visibility(item)+'     '+short(item['excerpt'],19))
        if choices: ls.selection_set(0)
        info.config(text=f'共 {len(choices)} 张' if choices else '未找到可以预览的卡片')
    def delay(event):
        nonlocal timer
        if event.keysym in ('Return','Down','Escape'): return
        if timer: box.after_cancel(timer)
        choices.clear()
        ls.delete(0,'end')
        timer=box.after(230,search)
    def close(event=None):
        nonlocal timer
        if timer: box.after_cancel(timer)
        timer=None
        box.destroy()
    def show(event=None):
        nonlocal timer
        if timer:
            box.after_cancel(timer)
            search()
        if not ls.curselection(): return
        row=choices[ls.curselection()[0]]
        close()
        preview(app,row)
    q.bind('<KeyRelease>',delay)
    q.bind('<Return>',show)
    q.bind('<Down>',lambda e:ls.focus_set())
    ls.bind('<Return>',show)
    ls.bind('<Double-1>',show)
    box.protocol('WM_DELETE_WINDOW',close)
    box.bind('<Escape>',close)
    btn(b,'预览副本',show,'solid').pack(side='right')
    btn(b,'取消',close,'flat').pack(side='right',padx=5)
    q.focus_set()
    search()
    return q,ls,search,show
