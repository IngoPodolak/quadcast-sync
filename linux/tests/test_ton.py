"""Anruf-Erkennung mit echtem Tonsystem (PipeWire oder PulseAudio mit der Ausgabe „test“):
Stille, Nachrichtenton und Klingeln aus einem Programm namens WhatsApp."""
import array, math, os, subprocess, sys, threading, time, types
sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
import gi
gi.require_version("Gtk", "3.0")
from quadcast_sync import app as A
from quadcast_sync.audio import Audio
from quadcast_sync.config import Config


def tone(sec, f=700):
    return array.array("h", (int(9000 * math.sin(i * f * math.tau / 48000)) for i in range(int(48000 * sec)))).tobytes()


def quiet(sec):
    return bytes(int(48000 * sec) * 2)


def run(data):
    """Wie oft galt es als Anruf, wann zuletzt"""
    me = types.SimpleNamespace(cfg=Config(), ring_since=0.0, ring_last=0.0, ringing=False)
    audio, seen, open_ = Audio(), [], False
    p = subprocess.Popen(["pacat", "--device=test", "--client-name=WhatsApp", "--raw", "--format=s16le", "--rate=48000", "--channels=1", "--latency-msec=50"], stdin=subprocess.PIPE)

    def feed():
        try:
            p.stdin.write(data)
            p.stdin.close()
        except OSError:
            pass
    threading.Thread(target=feed, daemon=True).start()
    t0 = last = time.monotonic()
    audio.streams(me.cfg.call_apps)
    while time.monotonic() - t0 < len(data) / 96000 + 4:
        time.sleep(0.4)
        if time.monotonic() - last > 1:
            last = time.monotonic()
            play, rec = audio.streams(me.cfg.call_apps)
        else:
            play, rec = audio.measured()
        open_ |= bool(audio.levels)
        assert not rec, rec   # die eigene Messung darf nicht als Aufnahme gelten
        A.App.on_streams(me, play, rec)
        seen.append(me.ringing)
    p.kill()
    audio.streams(me.cfg.call_apps)
    assert open_, "keine offene Wiedergabe gesehen"
    return seen


r = run(quiet(8))
assert not any(r), ("Stille", r)
r = run(quiet(2) + tone(0.6) + quiet(5))
assert not any(r), ("Nachrichtenton", r)
r = run(quiet(2) + (tone(1.2) + quiet(0.8)) * 4 + quiet(8))
assert any(r) and not r[-1] and not any(r[-8:]), ("Klingeln", r)
assert sum(r) * 0.4 > 4, r
print("Anruf-Erkennung in Ordnung")
