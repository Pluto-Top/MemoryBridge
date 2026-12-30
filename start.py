"""Windows launcher for the private local cabinet."""
import sys
from pathlib import Path
sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parent))
from cabinet.main import run

if __name__=='__main__':
    raise SystemExit(run())
