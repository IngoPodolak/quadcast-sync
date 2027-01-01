"""Grundtests ohne Bildschirm und ohne Mikrofon: Deskriptor, Paketaufbau mit simuliertem Gerät, Effekte, Einstellungen."""
import os, sys, socket, tempfile, threading, time
sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
from quadcast_sync.hid import Desc, MicDevice, HidInfo, Reader
from quadcast_sync import effects as E
from quadcast_sync.config import Config

# Telefonie-Schnittstelle: Phone Mute (0x0B/0x2F)
tel = bytes([0x05, 0x0B, 0x09, 0x05, 0xA1, 0x01, 0x85, 0x01, 0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x01,
             0x09, 0x20, 0x81, 0x02, 0x09, 0x2F, 0x81, 0x02, 0x95, 0x06, 0x81, 0x03, 0xC0])
d = Desc(tel)
assert d.top_page == 0x0B
assert d.usage_state(bytes([1, 0b10]), 0x0B, 0x2F) == 1
assert d.usage_state(bytes([1, 0b01]), 0x0B, 0x2F) == 0
assert d.usage_state(bytes([2, 0xFF]), 0x0B, 0x2F) == -1

# Herstellerschnittstelle mit Report-ID 0x44 und 64-Byte-Output
ven = bytes([0x06, 0x13, 0xFF, 0x09, 0x01, 0xA1, 0x01, 0x85, 0x44, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x40,
             0x09, 0x01, 0x91, 0x02, 0x09, 0x01, 0x81, 0x02, 0xC0])
v = Desc(ven)
assert v.top_page == 0xFF13 and v.out_len(0x44) == 64

# Simuliertes Mikrofon beantwortet jedes Paket
a, b = socket.socketpair(socket.AF_UNIX, socket.SOCK_SEQPACKET)
got = []
def device():
    while True:
        try:
            pk = b.recv(200)
        except OSError:
            return
        if not pk:
            return
        got.append(pk)
        ack = bytearray(65); ack[0] = 0x44; ack[14] = pk[0]; ack[15] = pk[1]
        b.send(bytes(ack))
threading.Thread(target=device, daemon=True).start()
m = MicDevice(lambda rd, r: None)
info = HidInfo("/dev/fake", 0x02B5, v)
m.light, m.light_fd = info, a.fileno()
m.light_reader = Reader(info, a.fileno(), m._light_report); m.light_reader.start()
frame = bytes([(i * 7) & 255 for i in range(324)])
assert m.send_frame(frame) and m.ack_mode
assert len(got) == 7 and len(got[0]) == 65
assert got[0][:3] == bytes([0x44, 0x01, 0x06])
assert got[1][:3] == bytes([0x44, 0x02, 0]) and got[1][4:7] == frame[0:3]
assert got[6][2] == 5 and got[6][4:7] == frame[300:303]

# Herstellerschnittstelle ohne Report-IDs: genau 64 Byte je Paket
ven0 = bytes([0x06, 0x13, 0xFF, 0x09, 0x01, 0xA1, 0x01, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x40,
              0x09, 0x01, 0x91, 0x02, 0x09, 0x01, 0x81, 0x02, 0xC0])
v0 = Desc(ven0)
assert not v0.has_ids and v0.out_len(0x44) == 64
assert v0.frame(b"\x44\x01\x06") == b"\x44\x01\x06" + bytes(61)
assert len(v0.frame(bytearray(64))) == 64

# Bestätigung ohne Report-ID-Byte (Kennung an Stelle 13) wird ebenfalls erkannt
c2, d2 = socket.socketpair(socket.AF_UNIX, socket.SOCK_SEQPACKET)
def device2():
    while True:
        try:
            pk = d2.recv(200)
        except OSError:
            return
        if not pk:
            return
        if len(pk) != 64:
            continue
        ack = bytearray(64); ack[13] = pk[0]; ack[14] = pk[1]
        d2.send(bytes(ack))
threading.Thread(target=device2, daemon=True).start()
m2 = MicDevice(lambda rd, r: None)
info0 = HidInfo("/dev/fake0", 0x02B5, v0)
m2.light, m2.light_fd = info0, c2.fileno()
m2.light_reader = Reader(info0, c2.fileno(), m2._light_report); m2.light_reader.start()
assert m2.send_frame(frame) and m2.ack_mode and m2.ack_misses == 0 and m2.acks_seen >= 7

# Ganzer Verbindungsaufbau mit den vier Schnittstellen des echten QuadCast 2 S. Nur die Maus-Schnittstelle steuert das Licht
from quadcast_sync import hid
mouse = bytes([0x05, 0x01, 0x09, 0x02, 0xA1, 0x01, 0x85, 0x02, 0x75, 0x08, 0x95, 0x04, 0x81, 0x03, 0xC0,
               0x06, 0x13, 0xFF, 0x0A, 0x00, 0xFF, 0xA1, 0x01, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x3F,
               0x85, 0x07, 0x09, 0x01, 0x91, 0x02, 0x85, 0x44, 0x09, 0x01, 0x81, 0x02, 0x09, 0x01, 0x91, 0x02, 0xC0])
feat = bytes([0x06, 0x59, 0xFF, 0x09, 0x01, 0xA1, 0x01, 0x85, 0x01, 0x75, 0x08, 0x95, 0x32, 0x09, 0x01, 0xB1, 0x02, 0xC0])
mute = bytes([0x05, 0x0C, 0x09, 0x01, 0xA1, 0x01, 0x85, 0x77, 0x75, 0x08, 0x95, 0x3F, 0x09, 0x01, 0x81, 0x02, 0x09, 0x01, 0x91, 0x02, 0xC0])
fakes = [HidInfo("/dev/hidraw10", 0x02B5, Desc(feat)), HidInfo("/dev/hidraw11", 0x0D84, Desc(mute)),
         HidInfo("/dev/hidraw8", 0x02B5, v0), HidInfo("/dev/hidraw9", 0x02B5, Desc(mouse))]
assert fakes[3].desc.top_page == 1 and fakes[3].desc.out_len(0x44) == 63
ends, sent = {}, {d.node: [] for d in fakes}


def fake_open(node, flags, *a):
    x, y = socket.socketpair(socket.AF_UNIX, socket.SOCK_SEQPACKET)
    ends[node] = y

    def run():
        while True:
            try:
                pk = y.recv(200)
            except OSError:
                return
            if not pk:
                return
            sent[node].append(pk)
            if node == "/dev/hidraw9" and len(pk) == 64 and pk[0] == 0x44:
                r = bytearray(64); r[0] = 0x44; r[14], r[15] = pk[0], pk[1]
                y.send(bytes(r))
    threading.Thread(target=run, daemon=True).start()
    return x.detach()


class FakeOs:
    open = staticmethod(fake_open)
    def __getattr__(self, n):
        return getattr(os, n)


hid.os, real_enum, hid.enumerate_devices = FakeOs(), hid.enumerate_devices, lambda: fakes
heard = []
m3 = MicDevice(lambda rd, r: heard.append(r))
assert m3.open() and m3.light.node == "/dev/hidraw9" and m3.ack_mode and not m3.extra
assert m3.send_frame(frame) and m3.ack_mode and m3.ack_misses == 0
assert len(sent["/dev/hidraw9"]) == 8 and all(len(p) == 64 for p in sent["/dev/hidraw9"]) and not sent["/dev/hidraw8"]
assert sent["/dev/hidraw9"][2][4:7] == frame[0:3]
ends["/dev/hidraw11"].send(bytes([0x77, 0x06, 0x01]) + bytes(61))
time.sleep(0.2)
assert heard and heard[0][:3] == bytes([0x77, 0x06, 0x01])   # die Mute-Taste kommt weiter an
m3.close()
hid.os, hid.enumerate_devices = os, real_enum

# Status für die Leiste von RAIDPool OS
from quadcast_sync.events import StatusServer
with tempfile.TemporaryDirectory() as tmp:
    cmds = []
    srv = StatusServer(cmds.append, os.path.join(tmp, "s.sock")); srv.start()
    srv.publish({"v": 1, "state": "Aktiv"})
    c = socket.socket(socket.AF_UNIX); c.connect(srv.path); c.settimeout(2)
    assert b"Aktiv" in c.recv(500)
    srv.publish({"v": 1, "state": "Mikrofon stumm"})
    assert b"Mikrofon stumm" in c.recv(500)
    c.sendall(b'{"do":"settings"}\nkaputt\n{"do":"effect rm"}\n{"do":"mute"}\n')
    time.sleep(0.5)
    assert cmds == ["settings", "mute"], cmds
    srv.close()

# Effekte: jedes liefert 108 LEDs
mp = E.LedMap("col9snakeup")
assert mp.cols == 12 and mp.rows == 9
for e in E.ALL:
    f = E.render(E.Fx(e.key, 0xFF2000, 0x0000FF, 5), 1234, mp)
    assert len(f) == 324, e.key

# Einstellungen: gleiches Format wie Windows, Speichern und Laden
with tempfile.TemporaryDirectory() as tmp:
    ini = os.path.join(tmp, "QuadCastSync.ini")
    c = Config.load(ini)
    assert c.rules[0].name == "Claude" and c.rules[0].solid_mode == 2
    Config.set(ini, "ColorNormal", "00FF00")
    Config.set(ini, "Fx.avatar", "1,breathe,0050FF,000A30,3")
    Config.set(ini, "Notify1", "1|Claude|claude|0|1|breathe,D97757,1A0904,4")   # alte Windows-Zeile ohne Zusatzfelder
    c = Config.load(ini)
    assert c.color_normal == 0x00FF00 and c.fx["normal"].c1 == 0x00FF00
    assert c.fx["avatar"].type == "breathe" and c.fx["avatar"].speed == 3
    assert c.rules[0].solid_mode == 2 and c.rules[0].audio_cue
print("alle Tests bestanden")
