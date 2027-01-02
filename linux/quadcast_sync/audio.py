"""Ton über PipeWire/PulseAudio (pactl): Mikrofon stumm, Lautsprecher-Lautstärke, laufende Wiedergaben und Aufnahmen."""
import array, os, subprocess, threading, time
from . import log

SELF_PID = os.getpid()


def _run(args, timeout=2.0):
    try:
        p = subprocess.run(["pactl"] + args, capture_output=True, text=True, timeout=timeout,
                           env=dict(os.environ, LC_ALL="C"))
        return p.stdout if p.returncode == 0 else None
    except Exception:
        return None


def _list(kind):
    """'pactl list <kind>' als Liste von Einträgen (Textformat – funktioniert auch mit älterem pactl ohne JSON).
    Jeder Eintrag: name, description, mute, corked und properties (dict)."""
    out = _run(["list", kind])
    if not out:
        return []
    items, cur, in_props = [], None, False
    for line in out.splitlines():
        if line and not line.startswith(("\t", " ")):
            # neuer Eintrag, z. B. "Source #3"
            cur = {"properties": {}, "index": line.rsplit("#", 1)[-1].strip()}
            items.append(cur)
            in_props = False
            continue
        if cur is None:
            continue
        t = line.strip()
        if line.startswith("\t\t") or line.startswith("        "):
            if in_props and " = " in t:
                k, v = t.split(" = ", 1)
                cur["properties"][k.strip()] = v.strip().strip('"')
            continue
        in_props = t.startswith("Properties:")
        if ":" in t and not in_props:
            k, v = t.split(":", 1)
            k, v = k.strip().lower(), v.strip()
            if k == "name": cur["name"] = v
            elif k == "description": cur["description"] = v
            elif k == "mute": cur["mute"] = v.lower() == "yes"
            elif k == "corked": cur["corked"] = v.lower() == "yes"
    return items


def _app(props):
    """Programmname einer Wiedergabe/Aufnahme (klein geschrieben, mehrere Angaben zusammen)."""
    keys = ("application.process.binary", "application.name", "node.name", "application.id", "media.name")
    parts = [str(props.get(k, "")) for k in keys if props.get(k)]
    return " ".join(parts).lower()


def _pid(props):
    try:
        return int(props.get("application.process.id", 0))
    except (TypeError, ValueError):
        return 0


class Level(threading.Thread):
    """Misst, ob eine Wiedergabe wirklich zu hören ist. Programme wie WhatsApp halten ihre Tonausgabe oft offen, auch wenn nichts klingt."""

    LOUD = 200      # von 32767, rund -44 dB
    HOLD = 0.45

    def __init__(self, index):
        super().__init__(daemon=True, name="pegel-" + index)
        self.p = subprocess.Popen(["parec", "--monitor-stream=" + index, "--raw", "--format=s16le", "--rate=8000", "--channels=1",
                                   "--latency-msec=100", "--client-name=QuadCastSync", "--property=media.name=QuadCastSync peak detect"],
                                  stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, bufsize=0)
        self.last = 0.0
        self.start()

    def run(self):
        rest = b""
        while True:
            d = self.p.stdout.read(1600)
            if not d:
                break
            d = rest + d
            n = len(d) & ~1
            rest = d[n:]
            a = array.array("h", d[:n])
            if a and max(max(a), -min(a)) > self.LOUD:
                self.last = time.monotonic()
        self.p.wait()

    @property
    def loud(self):
        return time.monotonic() - self.last < self.HOLD

    def stop(self):
        try:
            self.p.terminate()
        except OSError:
            pass


class Audio:
    def __init__(self):
        self.levels = {}           # Nummer der Wiedergabe -> Level
        self._last = ([], [])
        self.ok = _run(["info"]) is not None
        self.source = None          # Name der Mikrofon-Quelle
        self.source_desc = ""
        self.sink = None
        self.sink_desc = ""
        self.dirty = threading.Event()
        self.dirty.set()
        self._sub = None
        if self.ok:
            threading.Thread(target=self._subscribe, daemon=True, name="pactl-subscribe").start()
        else:
            log.e("pactl nicht verfügbar – keine Ton-Abstimmung (Paket pulseaudio-utils installieren)")

    # pactl subscribe meldet jede Änderung -> nur dann neu abfragen
    def _subscribe(self):
        while True:
            try:
                self._sub = subprocess.Popen(["pactl", "subscribe"], stdout=subprocess.PIPE, text=True,
                                             env=dict(os.environ, LC_ALL="C"))
                for line in self._sub.stdout:
                    if "'change'" in line or "'new'" in line or "'remove'" in line:
                        self.dirty.set()
            except Exception as ex:
                log.w("pactl subscribe: %s" % ex)
            time.sleep(3)

    def refresh(self, mic_name):
        """Mikrofon-Quelle (nach Namen) und Standard-Lautsprecher suchen."""
        if not self.ok:
            return
        mic_name = (mic_name or "QuadCast").lower()
        srcs = _list("sources")
        found = None
        for s in srcs:
            name = s.get("name", "")
            desc = s.get("description", "") or s.get("properties", {}).get("device.description", "")
            if name.endswith(".monitor") or s.get("properties", {}).get("device.class") == "monitor":
                continue
            if mic_name in name.lower() or mic_name in desc.lower():
                found = (name, desc)
                break
        if found:
            if found[0] != self.source:
                log.w("Mikrofon: " + found[1])
            self.source, self.source_desc = found
        else:
            self.source = None
        d = _run(["get-default-sink"])
        self.sink = d.strip() if d else None
        for s in _list("sinks"):
            if s.get("name") == self.sink:
                self.sink_desc = s.get("description", "")

    def get_mic_mute(self):
        if not self.source:
            return None
        out = _run(["get-source-mute", self.source])
        if out is None:
            return None
        return "yes" in out.lower()

    def set_mic_mute(self, m):
        if not self.source:
            return False
        return _run(["set-source-mute", self.source, "1" if m else "0"]) is not None

    def get_speaker(self):
        """(Lautstärke 0..1, stumm) des Standard-Lautsprechers."""
        if not self.sink:
            return None
        vol = _run(["get-sink-volume", self.sink])
        mute = _run(["get-sink-mute", self.sink])
        if vol is None or mute is None:
            return None
        pcts = []
        for tok in vol.replace("/", " ").split():
            if tok.endswith("%"):
                try:
                    pcts.append(int(tok[:-1]))
                except ValueError:
                    pass
        v = (sum(pcts) / len(pcts) / 100.0) if pcts else 0.0
        return min(1.0, v), "yes" in mute.lower()

    def streams(self, measure=()):
        """Laufende Wiedergaben und Aufnahmen: Liste von (Programm, läuft, pid).
        Bei Programmen aus measure zählt eine Wiedergabe nur, solange sie zu hören ist."""
        play, rec, seen = [], [], set()
        for s in _list("sink-inputs"):
            props = s.get("properties", {})
            if _pid(props) in (SELF_PID, 0):   # 0 = interne Module (Loopback, Remap)
                continue
            name, runs = _app(props), not s.get("corked", False)
            if runs and any(m in name for m in measure):
                i = s["index"]
                seen.add(i)
                if i not in self.levels:
                    try:
                        self.levels[i] = Level(i)
                    except OSError as ex:
                        log.w("Pegelmessung: %s" % ex)
                play.append((name, False, _pid(props), i))
                continue
            play.append((name, runs, _pid(props), None))
        for i in set(self.levels) - seen:
            self.levels.pop(i).stop()
        for s in _list("source-outputs"):
            props = s.get("properties", {})
            if _pid(props) in (SELF_PID, 0):
                continue
            # Pegelanzeigen (z. B. Lautstärkeregler) zählen nicht als Aufnahme
            if "peak detect" in str(props.get("media.name", "")).lower():
                continue
            if str(props.get("stream.monitor", "")).lower() == "true":
                continue
            rec.append((_app(props), not s.get("corked", False), _pid(props)))
        self._last = (play, rec)
        return self.measured()

    def measured(self):
        """Letzte Abfrage mit frischem Pegel, ohne pactl erneut zu fragen."""
        play, rec = self._last
        return [(n, r if i is None else i in self.levels and self.levels[i].loud, p) for n, r, p, i in play], rec
