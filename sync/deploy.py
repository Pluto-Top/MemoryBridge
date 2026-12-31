"""Explicit per-user cutover. Keep the original scripts for exact rollback."""
import sys,os,shutil,hashlib,contextlib,tempfile,json,subprocess
from pathlib import Path
HERE=Path(__file__).resolve().parent
sys.path.insert(0,str(HERE))
from bridge import ROOT,LAB,legacy,valid_file,database,setkey,get
from migrate import migrate,daypath,dry_run
SOURCE={'client_sync.py':('entry_client.py','8ce78f2f838cca68b68dedf3ee662914524aa3382b39efbcf3716d46b806eac6'),
        'sr_three.py':('entry_room.py','47bfd75909c52d19c384769d8a14ec962a3f4c45965a104dcbe2ded45e2a9fd6')}
FILES=['bridge.py','rules.py','core/secret_patterns.py','core/language_resources.py','core/__init__.py','prompts/credentials.json','LICENSE-ScopeRecall']
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def text_digest(p):return hashlib.sha256(p.read_bytes().replace(b'\r\n',b'\n')).hexdigest()
def require(cond,why):
    if not cond:raise ValueError(why)
def write(path,data):
    valid_file(path)
    path.parent.mkdir(parents=True,exist_ok=True)
    with tempfile.NamedTemporaryFile('wb',dir=path.parent,delete=False) as out:out.write(data)
    os.replace(out.name,path)
TARGET='0.5.21'
ENGINE_FILES=('bridge.py','rules.py')
BASE42='71d4ddbdc7549c050abe18b56bba0a31c9c5d720cee874fae22344c527fbe132'
BASE43='dd27278b2e27177a000db1100e03ab807cebfe6c52b9f646cd3297cd28d27c65'
BASE44='c717296f5ed0c27f3b281d9e0cd16a650c7fd1277939dfcfee072f81948e2d44'
RULES44='ca999035a13d2d1f5995a2607c4f70f56109ffe1fabd91ac526dc92f7b785925'
BASE46='efad8b915575129ad3136cf5e649d8f1d3b2f7af382f646faed7382033658b03'
RULES46='6d5344e06b56fc7534f1c7bae9f6625609824dd7722829fcd3037beee79cef75'
BASE47A='553769f18a206f07ce502378a6ba79c98238a7350985159af9dc649ee9faad64'
BASE52='1eb12cdcc229f198036246111d0cf1032541e50b3492bfee525f82da3accff53'
RULES52='02e73f5bf2a29120bed8027d1c13c5806af162657484f1d6457736c309f45cc6'
BASE53='a7444c8437752f7383dfe069ed0be5215ab4b00033207806caabd612b0bc5dfc'
BASE53A='2e859befc0e3d0de7eb4a38f49fa41e456edfb63f527c946427da7f9fb712591'
BASE54='7f9cecb2aa6cce33864d8767f797d15d67cb6829b8d054fc52211fe6eb495179'
BASE55='9e560f0cc60b303cc69d2f3de7fd1a4f8507c9e8590c27b364ec7f0c067d7166'
RULES55='bad203649d3ebb9b46f0224ce9e0ea941102d558a3983118bead375268e382c5'
BASE511='e164608f3372df75bcc393ee4c0d692ca8da124cb7af412b7dab2015598c217b'
BASE512='505f603d0b731b925be4e5662350d9528d0377c1091861e25a1ec055124583e5'
BASE513='38ed04b80519c7db32eefd90089382e2f1c80d99d08d025821dc1507e3f92f9d'
RULES513='eed65ca7f11c4f5bbc2e0e76bad6d3df5b6db79784c57ebd58a5ac4c2e03d129'
BASE514='3fa9a3b48fac286d0df07ad591e4c6dbcf1d7cf93c63278277e57d1eb89c3954'
BASE515='663db8af9dbc94a68d0dc421d3a3beae50934adce97e26513e9535ebe50608f7'
BASE516='c35d37f4e153d0d4b7a2ca6f58c90adb1c45d1f8394c8a7516d8e348a0bea3fa'
BASE517='8da2f0d6be6943b53864543e7803bc5cd58a15495a6512db2513a5462589a01b'
BASE518='c2d084b6491ec5e33ca814e6ba1e0fc77e731fe950b701375a49205a80b37401'
BASE520='91a1be5c42266f6c6e62a41fdd2d44de541360de515ba426fa5b67b680cfda9a'
BASE519='4cb0a81dbfb5e3ac4ed2732155c8559d6c1a1eea0daeebab4fcf7823ccc8d39d'
RULES519='88da07846954cd617285d77cc7775cfdb58e297192d865c165f3ee93375d8e98'
def installed_version(tools):
    for f in FILES:
        path=tools/'MB4'/f
        valid_file(path)
        if not path.is_file():return 'unknown'
        if f not in ENGINE_FILES and digest(path)!=digest(HERE/f):return 'unknown'
    cur_b=digest(tools/'MB4/bridge.py')
    cur_r=digest(tools/'MB4/rules.py')
    cur_rn=text_digest(tools/'MB4/rules.py')
    if cur_b==digest(HERE/'bridge.py') and cur_r==digest(HERE/'rules.py'):return TARGET
    if cur_b==BASE520 and cur_r==RULES519:return '0.5.20'
    if cur_b==BASE519 and cur_r==RULES519:return '0.5.19'
    if cur_b==BASE518 and cur_r==RULES513:return '0.5.18'
    if cur_b==BASE517 and cur_r==RULES513:return '0.5.17'
    if cur_b==BASE516 and cur_r==RULES513:return '0.5.16'
    if cur_b==BASE515 and cur_r==RULES513:return '0.5.15'
    if cur_b==BASE514 and cur_r==RULES513:return '0.5.14'
    if cur_b==BASE513 and cur_r==RULES513:return '0.5.13'
    if cur_b==BASE512 and cur_r==RULES55:return '0.5.12'
    if cur_b==BASE511 and cur_r==RULES55:return '0.5.11'
    if cur_b==BASE55 and cur_r==RULES55:return '0.5.5'
    if cur_b==BASE54 and cur_rn==RULES52:return '0.5.4'
    if cur_b==BASE53 and cur_rn==RULES52:return '0.5.3'
    if cur_b==BASE53A and (cur_r==RULES46 or cur_rn==RULES52):return '0.5.3a'
    if cur_b==BASE52 and cur_rn==RULES52:return '0.5.2'
    if cur_b==BASE47A and cur_r==RULES46:return '0.4.7a'
    if cur_b==BASE46 and cur_r==RULES46:return '0.4.6'
    if cur_r==RULES44:
        return {BASE42:'0.4.2',BASE43:'0.4.3',BASE44:'0.4.4'}.get(cur_b,'unknown')
    return 'unknown'

def update_engine(tools,version):
    expected={'0.5.20':(BASE520,RULES519),'0.5.19':(BASE519,RULES519),'0.5.18':(BASE518,RULES513),'0.5.17':(BASE517,RULES513),'0.5.16':(BASE516,RULES513),'0.5.15':(BASE515,RULES513),'0.5.14':(BASE514,RULES513),'0.5.13':(BASE513,RULES513),'0.5.12':(BASE512,RULES55),'0.5.11':(BASE511,RULES55),'0.5.5':(BASE55,RULES55),'0.5.4':(BASE54,RULES52),'0.5.3':(BASE53,RULES52),'0.5.3a':(BASE53A,RULES46),'0.5.2':(BASE52,RULES52),'0.4.2':(BASE42,RULES44),'0.4.3':(BASE43,RULES44),'0.4.4':(BASE44,RULES44),'0.4.6':(BASE46,RULES46),'0.4.7a':(BASE47A,RULES46)}[version]
    # Only a known, complete installation can take the engine update.
    bdir=tools/('MemoryBridge-backup-'+version.replace('.',''))
    olds={}
    datas={}
    for name in ENGINE_FILES:
        path=tools/'MB4'/name
        backup=bdir/name
        valid_file(path);valid_file(backup)
        old=path.read_bytes()
        exp=expected[0] if name=='bridge.py' else expected[1]
        require(hashlib.sha256(old).hexdigest()==exp,'现有组件发生变化。')
        olds[name]=old
        datas[name]=(HERE/name).read_bytes()
        if not backup.exists():
            backup.parent.mkdir(parents=True,exist_ok=True)
            with backup.open('xb') as out:out.write(old)
        require(backup.read_bytes()==old,'已有不同的备份，停止更新。')
    require(installed_version(tools)==version and all(text_digest(tools/k)==text_digest(HERE/src) for k,(src,_) in SOURCE.items()),'共享组件已变化，停止更新。')
    written=[]
    try:
        for name in ENGINE_FILES:
            path=tools/'MB4'/name
            if olds[name]==datas[name]:continue
            write(path,datas[name])
            written.append(name)
        require(installed_version(tools)==TARGET,'更新后验证失败。')
    except BaseException:
        for name in reversed(written):
            path=tools/'MB4'/name
            if path.read_bytes()==datas[name]:write(path,olds[name])
        raise
    return {'active':'MemoryBridge '+TARGET,'updated':True}

def change(sr,mode,home):
    require(mode in ('install','rollback'),'未知操作')
    tools=sr/'tools'
    install=tools/'MB4'
    backup=tools/'MemoryBridge-rollback-040'
    for p in [*SOURCE,*('MB4/'+f for f in FILES),*('MemoryBridge-rollback-040/'+f for f in SOURCE)]:valid_file(tools/p)
    require((sr/'py/Scripts/python.exe').is_file(),'未找到原客户端的 Python 入口。')
    previous={}
    for name,(src,old) in SOURCE.items():
        path=tools/name
        require(path.is_file(),'未找到旧版入口。')
        if digest(path)==old:previous[name]='old'
        elif path.read_bytes()==(HERE/src).read_bytes():previous[name]='new'
        else:raise ValueError('入口已被其他程序更新，未覆盖。')
        if (backup/name).exists():require(digest(backup/name)==old,'备份与原版本不匹配。')
        if previous[name]=='new':require((backup/name).is_file(),'缺少旧入口备份。')
    if mode=='rollback' and set(previous.values())=={'old'}:return {'active':'previous'}
    if mode=='install' and set(previous.values())=={'new'}:
        version=installed_version(tools)
        if version in ('0.4.2','0.4.3','0.4.4','0.4.6','0.4.7a','0.5.2','0.5.3','0.5.3a','0.5.4','0.5.5','0.5.11','0.5.12','0.5.13','0.5.14','0.5.15','0.5.16','0.5.17','0.5.18','0.5.19','0.5.20'):return update_engine(tools,version)
        if version==TARGET:return {'active':'MemoryBridge '+TARGET,'already':True}
        raise ValueError('共享组件不匹配，未覆盖。')
    if mode=='install':
        for f in FILES:
            dest=install/f
            if dest.exists():require(digest(dest)==digest(HERE/f),'存在不同版本的共享组件，停止覆盖。')
            else:write(dest,(HERE/f).read_bytes())
        for name in SOURCE:
            if previous[name]=='old' and not (backup/name).exists():write(backup/name,(tools/name).read_bytes())
    touched=[]
    try:
        with database(home) as db:
            if mode=='install':
                summary=migrate(db,sr,daypath() if not LAB else None)
                if not summary.get('already'):
                    require(summary['safe']==summary['eligible'],'旧记录未能全部安全迁移，已中止。')
                setkey(db,'installed',1)
            else:
                summary={}
                setkey(db,'installed','')
            for name,(src,old) in SOURCE.items():
                dest=tools/name
                data=(HERE/src if mode=='install' else backup/name).read_bytes()
                require(digest(dest)==(old if previous[name]=='old' else digest(HERE/src)),'入口并发变化。')
                if dest.read_bytes()!=data:
                    touched.append((dest,dest.read_bytes()))
                    write(dest,data)
                require(dest.read_bytes()==data,'入口回读不一致。')
            return {'active':'MemoryBridge '+TARGET if mode=='install' else 'previous',**summary}
    except BaseException:
        for p,data in reversed(touched):write(p,data)
        raise
def desktop_update(sr,action):
    """Do not access the memory store or migrate the original adapters."""
    tools=sr/'tools'
    def inspect():
        for name in SOURCE:valid_file(tools/name)
        for name,(src,original) in SOURCE.items():
            entry=tools/name
            backup=tools/'MemoryBridge-rollback-040'/name
            valid_file(entry);valid_file(backup)
            if not entry.is_file():return 'missing'
            if digest(entry)==original:return 'previous' if all(
                (tools/k).is_file() and digest(tools/k)==h for k,(_,h) in SOURCE.items()) else 'unknown'
            if digest(entry)!=digest(HERE/src) and text_digest(entry)!=text_digest(HERE/src):return 'unknown'
            if not backup.is_file() or digest(backup)!=original:return 'backup'
        return installed_version(tools)
    current=inspect()
    backups=tools/'MemoryBridge-backup-052'
    def restorable():
        if current!=TARGET or digest(HERE/'rules.py')!=RULES52:return False
        for filename,expected in [('bridge.py',BASE52),('rules.py',RULES52)]:
            p=backups/filename
            valid_file(p)
            if not p.is_file() or digest(p)!=expected:return False
        return True
    if action=='restore-0.5.2':
        require(restorable(),'缺少与 0.5.2 匹配的备份。')
        old=(backups/'bridge.py').read_bytes()
        require(hashlib.sha256(old).hexdigest()==BASE52 and inspect()==TARGET,'备份或当前版本发生变化。')
        slot=tools/'MB4/bridge.py'
        write(slot,old)
        try:
            require(inspect()=='0.5.2','还原校验失败。')
        except Exception:
            if digest(slot)==BASE52:write(slot,(HERE/'bridge.py').read_bytes())
            raise
        return {'current':'0.5.2','target':TARGET,'updated':True}
    if action!='inspect':
        require(current in ('0.4.2','0.4.3','0.4.4','0.4.6','0.4.7a','0.5.2','0.5.3','0.5.3a','0.5.4','0.5.5','0.5.11','0.5.12','0.5.13','0.5.14','0.5.15','0.5.16','0.5.17','0.5.18','0.5.19','0.5.20') and action=='upgrade-'+current,'当前版本已变化，请重新检查。')
        result=update_engine(tools,current)
        require(result.get('updated') and inspect()==TARGET,'未能验证更新结果，请重新检查。')
        return {'current':TARGET,'target':TARGET,'updated':True}
    return {'current':current,'target':TARGET,'updated':False,'restorable':restorable()}

def cli():
    require(not LAB,'测试模式不能切换真实客户端。')
    action=sys.argv[1] if len(sys.argv)==2 else 'check'
    if action in ('inspect','upgrade-0.4.2','upgrade-0.4.3','upgrade-0.4.4','upgrade-0.4.6','upgrade-0.4.7a','upgrade-0.5.2','upgrade-0.5.3','upgrade-0.5.3a','upgrade-0.5.4','upgrade-0.5.5','upgrade-0.5.11','upgrade-0.5.12','upgrade-0.5.13','upgrade-0.5.14','upgrade-0.5.15','upgrade-0.5.16','upgrade-0.5.17','upgrade-0.5.18','upgrade-0.5.19','upgrade-0.5.20','restore-0.5.2'):
        print(json.dumps(desktop_update(legacy(),action)));return
    if action=='check':
        report=dry_run()
        tools=legacy()/'tools'
        for name,(src,expected) in SOURCE.items():
            h=digest(tools/name)
            report[name]='previous' if h==expected else installed_version(tools) if h==digest(HERE/src) else 'unknown'
        print(json.dumps(report));return
    require(action in ('install','rollback'),'未知操作')
    print(json.dumps(change(legacy(),action,ROOT),ensure_ascii=False))
if __name__=='__main__':
    try:cli()
    except Exception as e:
        print('未完成切换。'+str(e)[:200],file=sys.stderr)
        sys.exit(1)
