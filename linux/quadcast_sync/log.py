"""Protokoll: wichtige Ereignisse immer, Details nur mit Log=1."""
import os, threading, datetime

_lock = threading.Lock()
enabled = False
path = None


def init(p):
    global path
    path = p
    os.makedirs(os.path.dirname(p), exist_ok=True)


def _append(tag, msg):
    if not path:
        return
    with _lock:
        try:
            if os.path.exists(path) and os.path.getsize(path) > 2 * 1024 * 1024:
                old = path[:-4] + ".alt.log"
                if os.path.exists(old):
                    os.remove(old)
                os.rename(path, old)
            ts = datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S.%f")[:-3]
            with open(path, "a", encoding="utf-8") as f:
                f.write(ts + tag + msg + "\n")
        except Exception:
            pass


def w(msg):
    """Ausführlich (nur mit Log=1)."""
    if enabled:
        _append("   ", msg)


def e(msg):
    """Wichtiges Ereignis – immer."""
    _append(" ! ", msg)
