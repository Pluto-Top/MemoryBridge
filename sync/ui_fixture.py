# Fixture for the CHECK_UI test build. Only the temporary test tree is used.
import hashlib, json, sys
from pathlib import Path
here=Path(__file__).resolve().parent
sys.path.insert(0,str(here))
import deploy as d
if __name__=="__main__":
    sr=Path(sys.argv[1]).resolve()
    assert sr==here.parents[1]/'test-install' and (sr.parent/'build/sync')==here
    tools=sr/'tools'
    old=b'# fixture 043'
    old_rules=b'# fixture rules 044'
    fake=b'# fixture for original adapter'
    d.BASE43=hashlib.sha256(old).hexdigest()
    d.RULES44=hashlib.sha256(old_rules).hexdigest()
    d.SOURCE={k:(src,hashlib.sha256(fake).hexdigest()) for k,(src,_) in d.SOURCE.items()}
    if not tools.exists():
        for k,(src,_) in d.SOURCE.items():
            d.write(tools/k,(here/src).read_bytes())
            d.write(tools/'MemoryBridge-rollback-040'/k,fake)
        for f in d.FILES:
            d.write(tools/'MB4'/f,old if f=='bridge.py' else old_rules if f=='rules.py' else (here/f).read_bytes())
    print(json.dumps(d.desktop_update(sr,sys.argv[2])))
