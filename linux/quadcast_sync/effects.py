"""Licht-Effekte, Auslöser und Regeln – gleiche Logik und gleiches Speicherformat wie die Windows-Version."""
import math

LED_COUNT = 108


class Fx:
    def __init__(self, type="solid", c1=0xFF0000, c2=0x000000, speed=5, enabled=True):
        self.enabled = enabled
        self.type = type
        self.c1 = c1
        self.c2 = c2
        self.speed = speed

    def clone(self):
        return Fx(self.type, self.c1, self.c2, self.speed, self.enabled)

    def serialize(self):
        return "%s,%s,%06X,%06X,%d" % ("1" if self.enabled else "0", self.type, self.c1, self.c2, self.speed)

    @staticmethod
    def parse(s, fallback=None):
        f = fallback.clone() if fallback else Fx()
        try:
            p = [x.strip() for x in s.split(",")]
            i = 0
            if len(p) >= 5:
                f.enabled = p[0] == "1"
                i = 1
            if len(p) > i:
                t = p[i].lower(); i += 1
                if find(t):
                    f.type = t
            if len(p) > i:
                f.c1 = int(p[i].lstrip("#"), 16) & 0xFFFFFF; i += 1
            if len(p) > i:
                f.c2 = int(p[i].lstrip("#"), 16) & 0xFFFFFF; i += 1
            if len(p) > i:
                f.speed = max(1, min(10, int(p[i]))); i += 1
        except Exception:
            pass
        return f


class NotifyRule:
    def __init__(self, name="", match="", seconds=8, until_focus=True, fx=None, enabled=True,
                 solid_mode=0, audio_cue=False):
        self.name = name
        self.match = match
        self.seconds = seconds            # 0 = bis das Programm geöffnet wird
        self.until_focus = until_focus
        self.fx = fx or Fx("blink", 0xFFFFFF, 0, 5)
        self.fx.enabled = enabled
        # feste Farbe 1: 0 aus, 1 im Vordergrund, 2 + Sprachchat, 3 solange es läuft
        self.solid_mode = solid_mode
        self.audio_cue = audio_cue

    def keywords(self):
        return [k.strip().lower() for k in (self.match or "").split(",") if k.strip()]

    def hits(self, hay):
        if not hay:
            return False
        hay = hay.lower()
        return any(k in hay for k in self.keywords())

    def serialize(self):
        clean = lambda s: (s or "").replace("|", " ").replace("\n", " ").strip()
        return "%s|%s|%s|%d|%s|%s,%06X,%06X,%d|%d|%s|2" % (
            "1" if self.fx.enabled else "0", clean(self.name), clean(self.match), self.seconds,
            "1" if self.until_focus else "0", self.fx.type, self.fx.c1, self.fx.c2, self.fx.speed,
            self.solid_mode, "1" if self.audio_cue else "0")

    @staticmethod
    def parse(s, fallback):
        try:
            p = s.split("|")
            if len(p) < 6:
                return fallback
            n = NotifyRule(p[1].strip(), p[2].strip(), max(0, min(600, int(p[3]))), p[4].strip() == "1",
                           Fx.parse("1," + p[5], fallback.fx))
            n.fx.enabled = p[0].strip() == "1"
            try:
                n.solid_mode = max(0, min(3, int(p[6]))) if len(p) > 6 else fallback.solid_mode
            except ValueError:
                n.solid_mode = fallback.solid_mode
            if n.solid_mode == 1 and n.name == "Claude" and len(p) < 9:
                n.solid_mode = 2
            n.audio_cue = (p[7].strip() == "1") if len(p) > 7 else fallback.audio_cue
            return n
        except Exception:
            return fallback


class EffectInfo:
    def __init__(self, key, label, c1, c2, sp):
        self.key, self.label, self.uses_c1, self.uses_c2, self.uses_speed = key, label, c1, c2, sp


ALL = [
    EffectInfo("solid", "Feste Farbe", True, False, False),
    EffectInfo("blink", "Blinken", True, True, True),
    EffectInfo("breathe", "Atmen", True, True, True),
    EffectInfo("fade", "Farbwechsel", True, True, True),
    EffectInfo("heartbeat", "Herzschlag", True, True, True),
    EffectInfo("strobe", "Blitz", True, True, True),
    EffectInfo("wave", "Welle", True, True, True),
    EffectInfo("scanner", "Lauflicht", True, True, True),
    EffectInfo("fill", "Füllen", True, True, True),
    EffectInfo("sparkle", "Funkeln", True, True, True),
    EffectInfo("police", "Blaulicht", True, True, True),
    EffectInfo("fire", "Feuer", True, True, True),
    EffectInfo("rainbow", "Regenbogen", False, False, True),
    EffectInfo("rainbowwave", "Regenbogen-Welle", False, False, True),
    EffectInfo("rainbowblink", "Regenbogen blinkend", False, False, True),
]


def find(key):
    for e in ALL:
        if e.key == key:
            return e
    return None


def label(key):
    e = find(key)
    return e.label if e else key


# ------------------------------------------------------------------ Auslöser
STATE_IDS = ["normal", "micmute", "spkmute", "call", "avatar", "meeting", "onair"]
_LABELS = {"normal": "Normalbetrieb", "micmute": "Mikrofon stumm", "spkmute": "Lautsprecher stumm",
           "call": "Eingehender Anruf", "avatar": "Gespräch mit Avatar", "meeting": "Im Teams-Meeting",
           "onair": "Mikrofon in Benutzung"}
_SUBS = {"normal": "Grundzustand", "micmute": "Tap-to-Mute oder System stumm",
         "spkmute": "Lautsprecher im System stumm", "call": "Teams/WhatsApp klingelt",
         "avatar": "Avatar-App meldet ein laufendes Gespräch", "meeting": "Teams nimmt gerade auf",
         "onair": "Ein Programm nimmt gerade auf"}


def trigger_label(i):
    return _LABELS.get(i, i)


def trigger_sub(i):
    return _SUBS.get(i, "")


def is_base(i):
    return i in ("normal", "micmute", "spkmute")


def default_fx(i):
    d = {
        "normal": Fx("solid", 0xFF0000, 0x200000, 4),
        "micmute": Fx("solid", 0x000000, 0x000000, 4),
        "spkmute": Fx("solid", 0xFFFFFF, 0x000000, 4),
        "call": Fx("rainbowblink", 0xFF00C8, 0x000000, 6),
        "avatar": Fx("solid", 0x0050FF, 0x000A30, 4),
        "meeting": Fx("breathe", 0xFF0000, 0x300000, 3, enabled=False),
        "onair": Fx("solid", 0xFF0000, 0x000000, 3, enabled=False),
    }
    return d.get(i, Fx())


def default_rules():
    claude = NotifyRule("Claude", "claude", 0, True, Fx("breathe", 0xD97757, 0x1A0904, 4), True, 2, True)
    return [
        claude,
        NotifyRule("Teams-Nachricht", "ms-teams,microsoft teams,teams-for-linux", 10, True, Fx("blink", 0x6264A7, 0, 4)),
        NotifyRule("WhatsApp", "whatsapp", 10, True, Fx("fade", 0x25D366, 0x003A14, 5)),
        NotifyRule("Outlook / Mail", "outlook,olk,thunderbird,evolution", 10, True, Fx("breathe", 0x0078D4, 0x000814, 5), False),
        NotifyRule("Eigene Regel 1", "", 8, False, Fx("sparkle", 0xFFFFFF, 0, 6), False),
        NotifyRule("Eigene Regel 2", "", 8, False, Fx("police", 0xFF0000, 0x0000FF, 6), False),
    ]


# ------------------------------------------------------------------ Anordnung der LEDs
class LedMap:
    def __init__(self, layout):
        # gleiche Logik wie LedGrid() in der Windows-Version
        l = layout or ""
        ln = 18 if l.startswith("col18") else (12 if "12" in l else 9)
        self.n = LED_COUNT
        self.col, self.row, self.h = [0] * self.n, [0] * self.n, [0.0] * self.n
        for i in range(self.n):
            if l.startswith("row"):
                cols, rows = ln, self.n // ln
                c = i % ln
                r = i // ln
                row = r if l.endswith("top") else rows - 1 - r
            else:
                cols, rows = self.n // ln, ln
                c = i // ln
                r = i % ln
                from_top = l.endswith("top") or (l.endswith("snake") and c % 2 == 0) or (l.endswith("snakeup") and c % 2 == 1)
                row = r if from_top else ln - 1 - r
            self.col[i], self.row[i] = c, row
            self.cols, self.rows = cols, rows
            self.h[i] = 1 - row / (rows - 1) if rows > 1 else 0


# ------------------------------------------------------------------ Berechnung
def _rate(speed):
    return 0.22 * math.pow(1.36, max(1, min(10, speed)) - 1)


def _frac(x):
    return x - math.floor(x)


def _tri(x):
    f = _frac(x)
    return f * 2 if f < 0.5 else 2 - f * 2


def mix(a, b, t):
    t = max(0.0, min(1.0, t))
    r = int(((a >> 16) & 255) + ((((b >> 16) & 255) - ((a >> 16) & 255)) * t))
    g = int(((a >> 8) & 255) + ((((b >> 8) & 255) - ((a >> 8) & 255)) * t))
    bl = int((a & 255) + (((b & 255) - (a & 255)) * t))
    return (r << 16) | (g << 8) | bl


def hsv(h, v):
    h = ((h % 360) + 360) % 360
    x = 1 - abs((h / 60) % 2 - 1)
    r = g = b = 0.0
    if h < 60: r, g = 1, x
    elif h < 120: r, g = x, 1
    elif h < 180: g, b = 1, x
    elif h < 240: g, b = x, 1
    elif h < 300: r, b = x, 1
    else: r, b = 1, x
    return (int(r * 255 * v) << 16) | (int(g * 255 * v) << 8) | int(b * 255 * v)


def _hash(a, b):
    h = (a * 374761393 + b * 668265263) & 0xFFFFFFFFFFFFFFFF
    h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFFFFFFFFFF
    h ^= h >> 16
    return (h & 0xFFFF) / 65535.0


def _noise(led, t):
    i = math.floor(t)
    f = t - i
    f = f * f * (3 - 2 * f)
    return _hash(led, i) * (1 - f) + _hash(led, i + 1) * f


def solid(c, n=LED_COUNT):
    return bytes([(c >> 16) & 255, (c >> 8) & 255, c & 255]) * n


def render(fx, ms, m):
    if fx.type == "solid":
        return solid(fx.c1, m.n)
    out = bytearray(m.n * 3)
    t = ms / 1000.0
    cyc = t * _rate(fx.speed)
    c1, c2 = fx.c1, fx.c2
    ty = fx.type
    for i in range(m.n):
        h = m.h[i]
        x = m.col[i] / (m.cols - 1) if m.cols > 1 else 0
        if ty == "blink":
            col = c1 if _frac(cyc) < 0.5 else c2
        elif ty == "breathe":
            col = mix(c2, c1, math.pow((1 - math.cos(2 * math.pi * cyc)) / 2, 1.6))
        elif ty == "fade":
            col = mix(c1, c2, (1 - math.cos(math.pi * cyc)) / 2)
        elif ty == "strobe":
            col = c1 if _frac(cyc * 1.5) < 0.07 else c2
        elif ty == "heartbeat":
            p = _frac(cyc * 0.8)
            k = max(math.exp(-p * 28), math.exp(-(p - 0.22) * 22) * 0.8 if p > 0.22 else 0)
            col = mix(c2, c1, k)
        elif ty == "wave":
            v = 0.5 + 0.5 * math.sin(2 * math.pi * (h * 1.1 - cyc))
            col = mix(c2, c1, v * v)
        elif ty == "scanner":
            pos = _tri(cyc * 0.5)
            d = abs(x - pos) * max(4, m.cols) / 2.2
            col = mix(c2, c1, max(0, 1 - d))
        elif ty == "fill":
            col = c1 if h <= _tri(cyc * 0.5) * 1.02 else c2
        elif ty == "sparkle":
            tt = cyc * 6
            r = _hash(i, math.floor(tt))
            col = mix(c2, c1, 1 - _frac(tt) if r < 0.12 else 0)
        elif ty == "police":
            p = _frac(cyc * 0.8)
            left = x < 0.5
            on = (p < 0.1 or 0.2 <= p < 0.3) if left else (0.5 <= p < 0.6 or 0.7 <= p < 0.8)
            col = (c1 if left else c2) if on else 0
        elif ty == "fire":
            nz = _noise(i, t * (2 + fx.speed * 0.9))
            heat = max(0, min(1, (1 - h) * 0.9 + nz * 0.55 - 0.2))
            col = mix(0, mix(c1, c2, max(0, heat - 0.45) * 1.8), min(1, heat * 1.6))
        elif ty == "rainbow":
            col = hsv(cyc * 120, 1)
        elif ty == "rainbowwave":
            col = hsv(cyc * 120 + x * 240 + h * 60, 1)
        elif ty == "rainbowblink":
            col = hsv(t * 300 + m.row[i] * 40 + m.col[i] * 6, 1) if _frac(cyc * 2.2) < 0.64 else 0
        else:
            col = c1
        out[i * 3] = (col >> 16) & 255
        out[i * 3 + 1] = (col >> 8) & 255
        out[i * 3 + 2] = col & 255
    return bytes(out)
