"""Einstellungen – gleiche Schlüssel und gleiches Format wie die Windows-Version (QuadCastSync.ini)."""
import os
from . import log
from .effects import Fx, NotifyRule, STATE_IDS, default_fx, default_rules

DEFAULT_TEXT = """# QuadCastSync Einstellungen (Linux)
# Farben als RRGGBB (hex), z.B. FF0000 = rot

# Teil des Gerätenamens des Mikrofons im System
MicName=QuadCast
# Helligkeit 0-100
Brightness=100

# Farbe im Normalbetrieb
ColorNormal=FF0000
# Mikrofon stumm (000000 = aus)
ColorMicMute=000000
# Lautsprecher stumm
ColorSpeakerMute=FFFFFF

# Lautstärke-Anzeige: current | red | blue | white | custom (= ColorVolume)
VolumeColorMode=current
ColorVolume=00A0FF
ColorVolumeMuted=303030
ColorVolumeBg=000000
VolumeShowMs=1500
VolumeFlipY=0
LedLayout=col9snakeup

# Stummschaltung am Mikrofon (Tap-to-Mute) auch im System übernehmen
SyncWindowsMute=1
# Auswertung der Mute-Taste über die Telefonie-Schnittstelle: auto | toggle | state | off
TelephonyMode=auto

# Bunt blinken bei eingehendem Anruf
CallEffect=1
CallApps=ms-teams,teams,teams-for-linux,whatsapp
RingMinMs=1500
RingGapMs=2500

OffWhenLocked=1
OffWhenDisplayOff=1

# Wie oft die aktuelle Farbe erneut gesendet wird (ms, 150-600)
KeepAliveMs=300

# 1 = ausführliches Protokoll zur Fehlersuche
Log=0
"""


def _col(v):
    return int(v.lstrip("#"), 16) & 0xFFFFFF


def _bool(v):
    return v.lower() in ("1", "true", "ja", "yes", "on")


class Config:
    def __init__(self):
        self.mic_name = "QuadCast"
        self.brightness = 100
        self.color_normal = 0xFF0000
        self.color_mute = 0x000000
        self.color_speaker_mute = 0xFFFFFF
        self.color_volume = 0x00A0FF
        self.volume_color_mode = "current"
        self.led_layout = "col9snakeup"
        self.teams_sync = True
        self.color_volume_muted = 0x303030
        self.color_volume_bg = 0x000000
        self.volume_show_ms = 1500
        self.volume_flip_y = False
        self.sync_mute = True
        self.telephony_mode = "auto"
        self.call_effect = True
        self.call_apps = ["ms-teams", "teams", "teams-for-linux", "whatsapp"]
        self.ring_min_ms = 1500
        self.ring_gap_ms = 2500
        self.off_when_locked = True
        self.off_when_display_off = True
        self.keepalive_ms = 300
        self.ui_tour = 0
        self.notify_enabled = True
        self.enable_log = False
        self.fx = {i: default_fx(i) for i in STATE_IDS}
        self.rules = default_rules()

    def get_fx(self, i):
        if i in self.fx:
            return self.fx[i]
        if i.startswith("notify"):
            try:
                n = int(i[6:])
                if 1 <= n <= len(self.rules):
                    return self.rules[n - 1].fx
            except ValueError:
                pass
        return None

    @staticmethod
    def load(path):
        c = Config()
        try:
            if not os.path.exists(path):
                os.makedirs(os.path.dirname(path), exist_ok=True)
                with open(path, "w", encoding="utf-8") as f:
                    f.write(DEFAULT_TEXT)
            with open(path, encoding="utf-8-sig") as f:
                lines = f.read().splitlines()
            for raw in lines:
                line = raw.strip()
                if not line or line.startswith("#") or line.startswith(";") or "=" not in line:
                    continue
                k, v = line.split("=", 1)
                k, v = k.strip().lower(), v.strip()
                try:
                    if k == "micname": c.mic_name = v
                    elif k == "brightness": c.brightness = max(0, min(100, int(v)))
                    elif k == "colornormal": c.color_normal = _col(v)
                    elif k == "colormicmute": c.color_mute = _col(v)
                    elif k == "colorspeakermute": c.color_speaker_mute = _col(v)
                    elif k == "colorvolume": c.color_volume = _col(v)
                    elif k == "colorvolumemuted": c.color_volume_muted = _col(v)
                    elif k == "colorvolumebg": c.color_volume_bg = _col(v)
                    elif k == "volumeshowms": c.volume_show_ms = int(v)
                    elif k == "volumeflipy": c.volume_flip_y = _bool(v)
                    elif k == "volumecolormode": c.volume_color_mode = v.lower()
                    elif k == "ledlayout": c.led_layout = v.lower()
                    elif k == "teamssync": c.teams_sync = _bool(v)
                    elif k == "syncwindowsmute": c.sync_mute = _bool(v)
                    elif k == "telephonymode": c.telephony_mode = v.lower()
                    elif k == "calleffect": c.call_effect = _bool(v)
                    elif k == "callapps": c.call_apps = [q.strip().lower() for q in v.split(",") if q.strip()]
                    elif k == "ringminms": c.ring_min_ms = int(v)
                    elif k == "ringgapms": c.ring_gap_ms = int(v)
                    elif k == "offwhenlocked": c.off_when_locked = _bool(v)
                    elif k == "offwhendisplayoff": c.off_when_display_off = _bool(v)
                    elif k == "log": c.enable_log = _bool(v)
                    elif k == "uitour": c.ui_tour = int(v)
                    elif k == "notifyenabled": c.notify_enabled = _bool(v)
                    elif k == "keepalivems": c.keepalive_ms = max(150, min(600, int(v)))
                    elif k.startswith("fx."):
                        i = k[3:]
                        if i in c.fx:
                            c.fx[i] = Fx.parse(v, c.fx[i])
                    elif k.startswith("notify") and len(k) == 7 and k[6].isdigit():
                        ri = int(k[6]) - 1
                        if 0 <= ri < len(c.rules):
                            c.rules[ri] = NotifyRule.parse(v, c.rules[ri])
                except Exception:
                    log.w("Einstellung ungültig: " + line)
        except Exception as ex:
            log.e("Einstellungen konnten nicht gelesen werden: %s" % ex)
        c.fx["normal"].c1 = c.color_normal
        c.fx["micmute"].c1 = c.color_mute
        c.fx["spkmute"].c1 = c.color_speaker_mute
        for i in ("normal", "micmute", "spkmute"):
            c.fx[i].enabled = True
        c.fx["call"].enabled = c.call_effect
        return c

    @staticmethod
    def set(path, key, value):
        """Einen Wert in der Datei setzen (Zeile ersetzen oder anhängen)."""
        try:
            lines = []
            if os.path.exists(path):
                with open(path, encoding="utf-8-sig") as f:
                    lines = f.read().splitlines()
            done = False
            for n, l in enumerate(lines):
                if l.strip().lower().startswith(key.lower() + "="):
                    lines[n] = key + "=" + value
                    done = True
                    break
            if not done:
                lines.append(key + "=" + value)
            tmp = path + ".tmp"
            with open(tmp, "w", encoding="utf-8") as f:
                f.write("\n".join(lines) + "\n")
            os.replace(tmp, path)
        except Exception as ex:
            log.w("Einstellung konnte nicht gespeichert werden: %s" % ex)
