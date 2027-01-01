"""Ereignisse unter Linux: Benachrichtigungen (D-Bus), Sperre/Standby, aktives Fenster, Befehle von außen."""
import json, os, re, select, socket, subprocess, threading, time
from . import log

_STR = re.compile(r'^\s*string "(.*)"\s*$')
_BOOL = re.compile(r'^\s*boolean (true|false)')


def _monitor(bus, rule, on_block):
    """dbus-monitor laufen lassen und jede Nachricht (Kopf + Werte) als Zeilenliste melden."""
    def run():
        while True:
            try:
                p = subprocess.Popen(["dbus-monitor", "--" + bus, rule], stdout=subprocess.PIPE, bufsize=0,
                                     stderr=subprocess.DEVNULL, env=dict(os.environ, LC_ALL="C"))
                block, buf = [], b""

                def flush():
                    nonlocal block
                    if block:
                        try:
                            on_block(block)
                        except Exception as ex:
                            log.w("D-Bus: %s" % ex)
                        block = []

                fd = p.stdout.fileno()
                while True:
                    # Eine Nachricht ist fertig, wenn kurz nichts mehr kommt oder die nächste beginnt
                    r, _, _ = select.select([fd], [], [], 0.15)
                    if not r:
                        flush()
                        continue
                    chunk = os.read(fd, 65536)
                    if not chunk:
                        break
                    buf += chunk
                    *lines, buf = buf.split(b"\n")
                    for raw in lines:
                        line = raw.decode("utf-8", "replace")
                        if line.startswith("method call") or line.startswith("signal"):
                            flush()
                        block.append(line)
                flush()
            except FileNotFoundError:
                log.e("dbus-monitor fehlt – Ereignisse nicht verfügbar")
                return
            except Exception as ex:
                log.w("dbus-monitor: %s" % ex)
            time.sleep(5)
    threading.Thread(target=run, daemon=True, name="dbus-" + bus).start()


class Events:
    """Ruft die Callbacks im Hintergrund-Thread auf; die App reicht sie an GLib weiter."""

    def __init__(self, on_notify, on_screensaver, on_sleep):
        self.on_notify, self.on_screensaver, self.on_sleep = on_notify, on_screensaver, on_sleep
        _monitor("session", "type='method_call',interface='org.freedesktop.Notifications',member='Notify'", self._notify)
        for iface in ("org.gnome.ScreenSaver", "org.freedesktop.ScreenSaver", "org.cinnamon.ScreenSaver", "org.mate.ScreenSaver"):
            _monitor("session", "type='signal',interface='%s',member='ActiveChanged'" % iface, self._saver)
        _monitor("system", "type='signal',interface='org.freedesktop.login1.Manager',member='PrepareForSleep'", self._sleep)

    def _notify(self, block):
        if not block or "member=Notify" not in block[0]:
            return
        strs = [m.group(1) for m in (_STR.match(l) for l in block[1:]) if m]
        # Notify(app_name, replaces_id, app_icon, summary, body, ...)
        app = strs[0] if strs else ""
        summary = strs[2] if len(strs) > 2 else ""
        body = strs[3] if len(strs) > 3 else ""
        log.w("Benachrichtigung von %s: %s" % (app, summary))
        self.on_notify(app.lower(), (app + " " + summary + " " + body).lower())

    def _saver(self, block):
        for l in block[1:]:
            m = _BOOL.match(l)
            if m:
                self.on_screensaver(m.group(1) == "true")
                return

    def _sleep(self, block):
        for l in block[1:]:
            m = _BOOL.match(l)
            if m:
                self.on_sleep(m.group(1) == "true")
                return


# ------------------------------------------------------------------ Prozesse und aktives Fenster
def proc_name(pid):
    try:
        with open("/proc/%d/comm" % pid) as f:
            name = f.read().strip()
        with open("/proc/%d/cmdline" % pid, "rb") as f:
            cmd = f.read().split(b"\0")[0].decode(errors="ignore")
        return (name + " " + os.path.basename(cmd)).lower()
    except Exception:
        return ""


def running_processes():
    out = set()
    for d in os.listdir("/proc"):
        if d.isdigit():
            n = proc_name(int(d))
            if n:
                out.add(n)
    return out


_xprop_ok = None


def foreground_process():
    """Programm des aktiven Fensters (X11/XWayland über xprop); leer, wenn unbekannt."""
    global _xprop_ok
    if _xprop_ok is False or not os.environ.get("DISPLAY"):
        return ""
    try:
        out = subprocess.run(["xprop", "-root", "-notype", "_NET_ACTIVE_WINDOW"], capture_output=True, text=True, timeout=1).stdout
        _xprop_ok = True
        m = re.search(r"0x[0-9a-fA-F]+", out)
        if not m or int(m.group(0), 16) == 0:
            return ""
        out = subprocess.run(["xprop", "-id", m.group(0), "-notype", "_NET_WM_PID", "WM_CLASS"], capture_output=True, text=True, timeout=1).stdout
        pid = re.search(r"_NET_WM_PID = (\d+)", out)
        cls = re.search(r'WM_CLASS = (.*)', out)
        name = proc_name(int(pid.group(1))) if pid else ""
        return (name + " " + (cls.group(1).replace('"', "") if cls else "")).lower().strip()
    except FileNotFoundError:
        _xprop_ok = False
        log.e("xprop fehlt – aktives Fenster wird nicht erkannt (Paket x11-utils)")
        return ""
    except Exception:
        return ""


# ------------------------------------------------------------------ Befehle von außen
def socket_path():
    base = os.environ.get("XDG_RUNTIME_DIR") or "/tmp"
    return os.path.join(base, "quadcast-sync.sock")


def send_command(text):
    """An die laufende Instanz schicken; False, wenn keine läuft."""
    try:
        s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        s.settimeout(2)
        s.connect(socket_path())
        s.sendall(text.encode("utf-8"))
        s.close()
        return True
    except OSError:
        return False


class CommandServer(threading.Thread):
    def __init__(self, on_command):
        super().__init__(daemon=True, name="befehle")
        self.on_command = on_command
        path = socket_path()
        try:
            os.unlink(path)
        except OSError:
            pass
        self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        self.sock.bind(path)
        os.chmod(path, 0o600)
        self.sock.listen(4)

    def run(self):
        while True:
            try:
                c, _ = self.sock.accept()
                c.settimeout(2)
                data = b""
                while True:
                    chunk = c.recv(4096)
                    if not chunk:
                        break
                    data += chunk
                c.close()
                text = data.decode("utf-8", "ignore").replace("\0", " ").strip()
                self.on_command(text)
            except Exception as ex:
                log.w("Befehl: %s" % ex)
                time.sleep(0.2)


# ------------------------------------------------------------------ Statusfeld von RAIDPool OS
class StatusServer(threading.Thread):
    """Meldet der Leiste den Zustand und nimmt Aufträge an, je eine Zeile JSON: {"do": "settings"}."""

    ALLOWED = ("settings", "menu", "mute", "reconnect", "quit")

    def __init__(self, on_command, path=None):
        super().__init__(daemon=True, name="status")
        self.on_command = on_command
        self.path = path or os.path.join(os.environ.get("XDG_RUNTIME_DIR") or "/tmp", "quadcast-sync-status.sock")
        try:
            os.unlink(self.path)
        except OSError:
            pass
        self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        self.sock.bind(self.path)
        os.chmod(self.path, 0o600)
        self.sock.listen(4)
        self.lock = threading.Lock()
        self.clients = []
        self.line = None

    def run(self):
        while True:
            try:
                c, _ = self.sock.accept()
            except OSError:
                return
            c.settimeout(0.2)   # eine hängende Leiste darf das Licht nicht aufhalten
            with self.lock:
                self.clients.append(c)
                if self.line:
                    self._send(c)
            threading.Thread(target=self._read, args=(c,), daemon=True).start()

    def _send(self, c):
        try:
            c.sendall(self.line)
        except OSError:
            self._drop(c)

    def _drop(self, c):
        if c in self.clients:
            self.clients.remove(c)
        try:
            c.close()
        except OSError:
            pass

    def _read(self, c):
        buf = b""
        while True:
            try:
                chunk = c.recv(1024)
            except socket.timeout:
                continue
            except OSError:
                chunk = b""
            if not chunk or len(buf) > 4096:
                break
            buf += chunk
            *lines, buf = buf.split(b"\n")
            for l in lines:
                try:
                    what = json.loads(l).get("do")
                except (ValueError, AttributeError):
                    continue
                if what in self.ALLOWED:
                    self.on_command(what)
        with self.lock:
            self._drop(c)

    def publish(self, state):
        line = (json.dumps(state, ensure_ascii=False) + "\n").encode()
        with self.lock:
            if line == self.line:
                return
            self.line = line
            for c in list(self.clients):
                self._send(c)

    def close(self):
        for s in [self.sock] + self.clients:
            try:
                s.close()
            except OSError:
                pass
        try:
            os.unlink(self.path)
        except OSError:
            pass
