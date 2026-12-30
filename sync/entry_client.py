"""MemoryBridge 0.4.0 adapter for the user's existing local hooks."""
import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent/'MB4'))
import bridge
bridge.main(False)
