"""Lightweight shared widgets. All sizes are logical pixels at the chosen UI scale."""
import tkinter as tk
from tkinter import ttk

PAPER='#FAF9F6'
CARD='#FFFFFF'
DARK='#183E3A'
INK='#193331'
MUTED='#556D6A'
EDGE='#D8E1DD'
AQUA='#E1F2EC'
TEAL='#076653'
SLATE='#2D5550'
HONEY='#F8E9C9'
RUST='#8A480B'
RED='#A33735'
FONT='Microsoft YaHei UI'
S=1.0

def font(n=14,bold=False):
    return (FONT,-round(n*S),'bold' if bold else 'normal')

def frame(p,bg=None,**kw):
    return tk.Frame(p,bg=bg or p['bg'],**kw)

def txt(p,text,n=14,color=INK,bold=False,**kw):
    return tk.Label(p,text=text,font=font(n,bold),fg=color,bg=p['bg'],anchor='w',justify='left',bd=0,**kw)

def btn(p,text,fn,style='soft',**kw):
    bg,fg,over={'soft':('#E8EFEB',DARK,'#D9E7E1'),'solid':(TEAL,'white','#075041'),
                'dark':(SLATE,'white','#426B65'),'red':('#FCE9E6',RED,'#F9DBD7'),
                'flat':(p['bg'],TEAL,AQUA)}[style]
    return tk.Button(p,text=text,command=fn,relief='flat',overrelief='flat',bd=0,highlightthickness=0,
                     bg=bg,fg=fg,activebackground=over,activeforeground=fg,
                     padx=kw.pop('padx',13),pady=kw.pop('pady',8),cursor='hand2',
                     font=font(14,True),takefocus=True,**kw)

def badge(p,text,bg=AQUA,fg=TEAL):
    tk.Label(p,text=text,bg=bg,fg=fg,font=font(13,True),padx=9,pady=4,bd=0).pack(side='left',padx=(0,6))

def field(p,value='',**kw):
    e=tk.Entry(p,fg=INK,insertbackground=TEAL,font=font(),relief='flat',highlightthickness=1,
               highlightbackground=EDGE,highlightcolor=TEAL,bg=CARD,**kw)
    if value: e.insert(0,value)
    return e

def select(p,values,current=None,width=14,edit=False):
    c=ttk.Combobox(p,values=list(values),width=width,font=font(14),state='normal' if edit else 'readonly')
    c.set(current if current is not None else list(values)[0])
    return c

def area(p,value='',locked=False,h=6):
    wrap=frame(p,CARD,highlightbackground=EDGE,highlightthickness=1)
    box=tk.Text(wrap,width=1,height=h,font=font(16),relief='flat',bg=CARD,fg=INK,
                spacing1=2,spacing3=4,selectbackground=TEAL,insertbackground=TEAL,
                padx=13,pady=10,undo=not locked,wrap='char')
    y=ttk.Scrollbar(wrap,orient='vertical',command=box.yview)
    box.config(yscrollcommand=y.set)
    y.pack(side='right',fill='y')
    box.pack(side='left',fill='both',expand=True)
    box.insert('1.0',value)
    if locked: box.config(state='disabled')
    wrap.pack(fill='both',expand=True,pady=(8,10))
    return box

def logo(p):
    l=tk.Canvas(p,bg=DARK,highlightthickness=0,width=54,height=43)
    l.create_arc(4,8,48,56,start=0,extent=180,style='arc',width=4,outline='#8BD1B3')
    l.create_arc(13,17,39,46,start=0,extent=180,style='arc',width=3,outline='#F4E9C4')
    l.create_oval(32,1,41,10,fill='#FFBF76',outline='')
    l.create_line(0,33,52,33,width=3,fill='#8BD1B3')
    l.create_line(9,40,41,40,width=2,fill='#F4E9C4')
    return l

def popup(app,title,w=620,h=490):
    box=tk.Toplevel(app,bg=PAPER)
    box.title(title+'   ·   记忆之桥')
    box.transient(app)
    ww=min(round(w*S),app.winfo_screenwidth()-30)
    hh=min(round(h*S),app.winfo_screenheight()-95)
    x=max(0,min(app.winfo_screenwidth()-ww,(app.winfo_rootx()+(app.winfo_width()-ww)//2)))
    y=max(0,min(app.winfo_screenheight()-hh-70,(app.winfo_rooty()+(app.winfo_height()-hh)//2)))
    box.geometry(f'{ww}x{hh}+{x}+{y}')
    box.minsize(min(ww,485),min(hh,400))
    box.grab_set()
    box.bind('<Escape>',lambda e: box.destroy())
    content=frame(box)
    content.pack(fill='both',expand=True,padx=24,pady=19)
    txt(content,title,21,INK,True).pack(fill='x',pady=(0,8))
    bottom=frame(content)
    bottom.pack(side='bottom',fill='x',pady=(7,0))
    return box,content,bottom

def clear(parent):
    for child in parent.winfo_children(): child.destroy()

def short(s,n=30):
    t=' '.join(s.split())
    return t[:n]+('…' if len(t)>n else '')

def stamp(s):
    from datetime import datetime
    return datetime.fromisoformat(s).astimezone().strftime('%Y-%m-%d  %H:%M') if s else '未注明'
