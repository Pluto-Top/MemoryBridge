"""Migration from the existing single-owner integration. Never open chat history."""
from pathlib import Path
import time,sqlite3,json,os
from datetime import datetime
from bridge import valid_file,legacy,ROOT,HOSTS,database,put,get,setkey,toggle,stamp
import rules as R

def old_rows(sr):
    p=sr/'room-memory/shared/memory.sqlite3'
    valid_file(p)
    if not p.is_file():raise ValueError('旧共享库不存在')
    db=sqlite3.connect(p.as_uri()+'?mode=ro',uri=True)
    try:
        db.execute('pragma query_only=on')
        db.execute('begin')
        for t in ('entry_controls','safety_retractions','private_intervals','object_blocks','deletion_operations',
                  'source_group_blocks','source_authorizations','restored_absence_blocks'):
            if db.execute('select 1 from '+t+' limit 1').fetchone():raise ValueError('旧库有额外的隔离或删除策略，停止迁移')
        scopes=db.execute('select scope_id from instance_scopes').fetchall()
        if scopes!=[('audience:13:owner_private|platform:3:cli|user:5:local|workspace:6:hermes|agent:7:default',)]:
            raise ValueError('旧共享范围变化，停止迁移')
        if set(v[0] for v in db.execute('select entry_id from entries'))!={'room-'+h for h in HOSTS}:raise ValueError('旧客户端范围变化')
        return list(db.execute("""select entry_id,role,content,recorded_at from source_events
             where source_revision=1 and read_blocked=0 and suppressed=0 and capture_state='complete'
             and segment_total=1 and project_id is null and branch_id is null and dataset_id is null
             and secret_scan_names in ('','[]') and scope_id=? and source_event_key like 'desk:%'
             and ((role='user' and origin='human_direct') or (role='assistant' and origin='assistant_visible'))
             order by recorded_at""",scopes[0]))
    finally:db.close()

def migrate(db,sr,dayfile):
    if get(db,'imported'):return {'already':True}
    rows=old_rows(sr)
    counts=dict(eligible=len(rows),safe=0,short=0)
    for entry,role,text,dt in rows:
        who=entry.removeprefix('room-')
        if who not in HOSTS:continue
        v=text.removeprefix('【独立客户端】').removeprefix('【成员自述，未核实】').strip()
        if put(db,who,'成员' if role=='assistant' else '用户',v,int(datetime.fromisoformat(dt.replace('Z','+00:00')).timestamp())):
            counts['safe']+=1
    if dayfile and dayfile.is_file():
        valid_file(dayfile)
        if dayfile.stat().st_size>65536:raise ValueError('短期记录文件过大')
        for row in json.loads(dayfile.read_text('utf8'))['items']:
            if row['desk'] in R.DESKS and row['kind'] in ('心情','闲聊') and 0<row['at']<=stamp():
                counts['short']+=int(put(db,row['desk'],row['kind'],row['text'],row['at'],R.DAY if row['kind']=='心情' else 7*R.DAY))
    counts['distinct']=db.execute('select count(*) from notes').fetchone()[0]
    toggle(db,(sr/'room-memory/paused').exists())
    setkey(db,'imported',json.dumps(counts))
    return counts
def daypath():
    custom=os.environ.get('MB_DAILY_FILE')
    return Path(custom) if custom else Path.home()/'MemoryBridge/daily.json'
def dry_run():
    c=sqlite3.connect(':memory:')
    try:
        c.execute('create table settings(k text primary key,v text)')
        c.execute('create table notes(id integer primary key,origin,kind,body,created,expires,slot,tag unique)')
        c.execute('create table turns(k primary key,time)')
        return migrate(c,legacy(),daypath())
    finally:c.close()
if __name__=='__main__':print(dry_run())
