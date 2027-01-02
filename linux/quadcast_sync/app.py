"""QuadCastSync für Linux – Hauptprogramm (Tray, Zustände, Sende-Schleife)."""
import os, sys, threading, time, subprocess, datetime, math

import gi
gi.require_version("Gtk", "3.0")
from gi.repository import GLib
GLib.set_prgname("quadcast-sync")   # daran erkennt der Schreibtisch die Fenster
from gi.repository import Gtk

from . import log, VERSION
from .config import Config
from .effects import Fx, NotifyRule, LedMap, solid, render, LED_COUNT
from .hid import MicDevice
from .audio import Audio
from . import events

CONFIG_DIR = os.path.join(os.environ.get("XDG_CONFIG_HOME") or os.path.expanduser("~/.config"), "quadcast-sync")
STATE_DIR = os.path.join(os.environ.get("XDG_STATE_HOME") or os.path.expanduser("~/.local/state"), "quadcast-sync")
CACHE_DIR = os.path.join(os.environ.get("XDG_CACHE_HOME") or os.path.expanduser("~/.cache"), "quadcast-sync")
INI = os.path.join(CONFIG_DIR, "QuadCastSync.ini")
LOGFILE = os.path.join(STATE_DIR, "QuadCastSync.log")
AUTOSTART = os.path.join(os.environ.get("XDG_CONFIG_HOME") or os.path.expanduser("~/.config"), "autostart", "quadcast-sync.desktop")

now = time.monotonic


def post(fn, *a):
    GLib.idle_add(lambda: (fn(*a), False)[1])


class App:
    def __init__(self):
        log.init(LOGFILE)
        self.cfg = Config.load(INI)
        log.enabled = self.cfg.enable_log
        log.e("==== QuadCastSync %s (Linux) gestartet (KeepAlive %d ms) ====" % (VERSION, self.cfg.keepalive_ms))
        self.t0 = now()
        self.mic = MicDevice(self.on_hid_report)
        self.audio = Audio()
        # Zustand
        self.hw_muted = False
        self.sys_muted = False
        self.last_vol, self.last_spk_mute = -1.0, False
        self.shown_vol, self.shown_spk_mute = 0.0, False
        self.volume_until = 0.0
        self.ringing = False
        self.ring_since, self.ring_last = 0.0, 0.0
        self.suspended = False
        self.saver = False
        self.active_rule = None
        self.notify_start = self.notify_until = 0.0
        self.avatar_talk, self.avatar_at = False, 0.0
        self.preview_kind, self.preview_fx = None, None
        self.preview_start = self.preview_until = 0.0
        self.fg_proc = ""
        self.last_fg = 0.0
        self.running_procs = set()
        self.last_proc_scan = 0.0
        self.play, self.rec = [], []     # (Programm, läuft, pid)
        self.cue_start, self.cue_last = {}, {}
        self.tel_prev, self.tel_rise = False, 0.0
        self.state = ""
        self.last_status = 0.0
        self.live_frame = solid(0)
        self._map, self._map_layout = None, None
        # Senden
        self.pending = None
        self.frame_lock = threading.Lock()
        self.send_event = threading.Event()
        self.force_reopen = False
        self.running = True
        threading.Thread(target=self.send_loop, daemon=True, name="senden").start()
        threading.Thread(target=self.audio_loop, daemon=True, name="ton").start()
        # Ereignisse und Befehle
        self.events = events.Events(lambda a, h: post(self.on_notification, a, h),
                                    lambda on: post(self.on_screensaver, on),
                                    lambda s: post(self.on_sleep, s))
        try:
            srv = events.CommandServer(lambda t: post(self.run_command, t))
            srv.start()
        except OSError as ex:
            log.e("Befehls-Schnittstelle nicht verfügbar: %s" % ex)
        # Symbol im Statusfeld von RAIDPool OS
        self.status = None
        try:
            self.status = events.StatusServer(lambda t: post(self.run_command, t))
            self.status.start()
        except OSError as ex:
            log.e("Status-Schnittstelle nicht verfügbar: %s" % ex)
        # Oberfläche
        from . import ui
        self.ui = ui
        self.settings_win = None
        self.flyout = None
        self.tray = ui.Tray(self)
        if self.cfg.ui_tour < 1:
            # erster Start: beim Anmelden automatisch starten und kurz erklären
            self.cfg.ui_tour = 1
            Config.set(INI, "UiTour", "1")
            self.autostart = True
            self.tray.notify("QuadCastSync läuft. Das Mikrofon-Symbol in der Leiste öffnet Schnellmenü und Einstellungen.")
        GLib.timeout_add(40, self.tick)

    # ------------------------------------------------------------ Ton (Hintergrund)
    def audio_loop(self):
        last_refresh = 0.0
        last_streams = 0.0
        while self.running:
            self.audio.dirty.wait(0.4)
            changed = self.audio.dirty.is_set()
            self.audio.dirty.clear()
            t = now()
            try:
                if t - last_refresh > 3 or (changed and not self.audio.source):
                    last_refresh = t
                    self.audio.refresh(self.cfg.mic_name)
                if changed or t - last_refresh < 0.05:
                    m = self.audio.get_mic_mute()
                    sp = self.audio.get_speaker()
                    post(self.on_audio, m, sp)
                need_streams = self.cfg.call_effect or self.cfg.fx["onair"].enabled or self.cfg.fx["meeting"].enabled or \
                    any(r.fx.enabled and (r.audio_cue or r.solid_mode == 2) for r in self.cfg.rules)
                if need_streams and (changed or t - last_streams > 1.0):
                    last_streams = t
                    play, rec = self.audio.streams(self.cfg.call_apps if self.cfg.call_effect else ())
                    post(self.on_streams, play, rec)
                elif need_streams and self.audio.levels:
                    post(self.on_streams, *self.audio.measured())
            except Exception as ex:
                log.w("Ton: %s" % ex)
                time.sleep(1)

    def on_audio(self, m, sp):
        if m is not None and m != self.sys_muted:
            self.sys_muted = m
            log.w("System-Mikrofon " + ("stumm" if m else "aktiv"))
        if sp:
            v, sm = sp
            if self.last_vol >= 0 and (abs(v - self.last_vol) > 0.004 or sm != self.last_spk_mute):
                self.volume_until = now() + self.cfg.volume_show_ms / 1000.0
            self.last_vol, self.last_spk_mute = v, sm
            self.shown_vol, self.shown_spk_mute = v, sm

    def on_streams(self, play, rec):
        self.play, self.rec = play, rec
        t = now()
        apps = self.cfg.call_apps
        hit = lambda name: any(a in name for a in apps)
        sound = any(r and hit(n) for n, r, _ in play)
        capture = any(r and hit(n) for n, r, _ in rec)
        if sound and not capture:
            if not self.ring_since:
                self.ring_since = t
            self.ring_last = t
        elif self.ring_since and t - self.ring_last > self.cfg.ring_gap_ms / 1000.0:
            self.ring_since = 0.0
        r = bool(self.cfg.call_effect and self.ring_since and (self.ring_last - self.ring_since) * 1000 >= self.cfg.ring_min_ms
                 and t - self.ring_last <= self.cfg.ring_gap_ms / 1000.0 and not capture)
        if r != self.ringing:
            self.ringing = r
            log.e("Eingehender Anruf erkannt" if r else "Anruf-Klingeln beendet")

    def capturing(self, rule=None, apps=None):
        for n, r, _ in self.rec:
            if not r:
                continue
            if rule is not None and rule.hits(n):
                return True
            if apps is not None and any(a in n for a in apps):
                return True
            if rule is None and apps is None:
                return True
        return False

    # ------------------------------------------------------------ Mikrofon-Tasten (HID-Threads)
    def on_hid_report(self, rd, r):
        log.w("HID-Eingang [%s]: %s" % (rd.info.short, r[:16].hex(" ")))
        if len(r) >= 3 and r[0] == 0x77 and r[1] == 0x06:
            m = r[2] != 0
            post(self.set_hw_mute, m, "Mikrofon-Taste")
            return
        if rd.info.desc.top_page == 0x0B and self.cfg.telephony_mode != "off":
            on = rd.info.desc.usage_state(r, 0x0B, 0x2F)
            if on >= 0:
                post(self.telephony, on == 1)

    def telephony(self, on):
        mode = self.cfg.telephony_mode
        if on and not self.tel_prev:
            self.tel_rise = now()
            if mode == "state":
                self.set_hw_mute(True, "Telefonie-Taste")
            else:
                # GNOME schaltet bei der Mikrofon-Taste evtl. selbst um – kurz warten und dann übernehmen
                before = self.sys_muted
                GLib.timeout_add(350, self._tel_check, before)
        elif not on and self.tel_prev:
            if mode == "state" or (mode == "auto" and now() - self.tel_rise > 0.7):
                self.set_hw_mute(False, "Telefonie-Taste")
        self.tel_prev = on

    def _tel_check(self, before):
        m = self.audio.get_mic_mute()
        if m is not None and m != before:
            self.hw_muted = m
            self.sys_muted = m
            log.w("Telefonie-Taste: System hat bereits umgeschaltet -> " + ("stumm" if m else "aktiv"))
        else:
            self.set_hw_mute(not self.hw_muted, "Telefonie-Taste")
        return False

    def set_hw_mute(self, m, source):
        log.w("%s: Mikrofon %s" % (source, "stumm" if m else "aktiv"))
        self.hw_muted = m
        if self.cfg.sync_mute and self.audio.set_mic_mute(m):
            self.sys_muted = m

    # ------------------------------------------------------------ Ereignisse
    def on_screensaver(self, on):
        self.saver = on
        log.w("Bildschirm gesperrt/aus" if on else "Bildschirm wieder an")

    def on_sleep(self, going):
        self.suspended = going
        log.e("Energiesparmodus" if going else "Aufgewacht")
        if going:
            self.send_now(solid(0))
        else:
            self.force_reopen = True
            self.send_event.set()

    def on_notification(self, app, hay):
        if not self.cfg.notify_enabled:
            return
        for rule in self.cfg.rules:
            if not rule.fx.enabled or not rule.hits(hay):
                continue
            if rule.hits(self.fg_proc):
                return  # Programm ist gerade vorne
            self.trigger_rule(rule, "Benachrichtigung")
            return

    def trigger_rule(self, rule, source):
        self.active_rule = rule
        self.notify_start = now()
        self.notify_until = self.notify_start + (rule.seconds if rule.seconds > 0 else 1800)
        log.e("Ereignis: %s (%s)" % (rule.name, source))

    def check_notification(self, t):
        r = self.active_rule
        if not r:
            return
        if t > self.notify_until:
            self.active_rule = None
        elif r.until_focus and t - self.notify_start > 1.5 and r.hits(self.fg_proc):
            log.w("Ereignis beendet, %s geöffnet" % self.fg_proc)
            self.active_rule = None

    def check_audio_cues(self, t):
        if not self.cfg.notify_enabled:
            return
        for rule in self.cfg.rules:
            if not rule.fx.enabled or not rule.audio_cue:
                continue
            sound = any(r and rule.hits(n) for n, r, _ in self.play)
            st = self.cue_start.get(id(rule))
            if sound:
                if st is None:
                    self.cue_start[id(rule)] = t
                self.cue_last[id(rule)] = t
                continue
            if st is None or t - self.cue_last.get(id(rule), t) < 0.9:
                continue
            del self.cue_start[id(rule)]
            dur = self.cue_last[id(rule)] - st
            # kurze Töne; unter Linux halten Programme die Wiedergabe oft ein paar Sekunden offen
            if dur > 6 or self.capturing(rule) or rule.hits(self.fg_proc) or self.active_rule is rule:
                log.w("Ton von %s ignoriert (%d ms)" % (rule.name, dur * 1000))
                continue
            self.trigger_rule(rule, "Signalton")

    def solid_active(self, rule):
        if rule.solid_mode <= 0 or not rule.keywords():
            return False
        if self.fg_proc and rule.hits(self.fg_proc):
            return True
        if rule.solid_mode >= 2 and self.capturing(rule):
            return True
        if rule.solid_mode >= 3 and any(rule.hits(p) for p in self.running_procs):
            return True
        return False

    # ------------------------------------------------------------ Befehle
    def run_command(self, cmd):
        p = [x.lstrip("-/").strip('"') for x in (cmd or "").replace("\0", " ").split()]
        if not p:
            self.open_settings()
            return
        verb = p[0].lower()
        log.e("Befehl: " + " ".join(p))
        try:
            if verb in ("settings", "einstellungen"):
                self.open_settings()
            elif verb in ("menu", "schnellmenue", "schnellmenü"):
                self.show_flyout()
            elif verb == "mute":
                self.toggle_mic_mute()
            elif verb == "reconnect":
                self.reconnect()
            elif verb == "stop":
                self.stop_effect()
            elif verb == "avatar":
                a = p[1].lower() if len(p) > 1 else "on"
                self.avatar_talk = a not in ("off", "aus", "idle", "0")
                self.avatar_at = now()
            elif verb in ("event", "ereignis"):
                name = " ".join(p[1:]).lower()
                for r in self.cfg.rules:
                    if r.name.lower() == name or r.hits(name):
                        self.trigger_rule(r, "Befehl")
                        return
                log.e("Unbekanntes Ereignis: " + name)
            elif verb in ("effect", "effekt"):
                fx = Fx(p[1].lower() if len(p) > 1 else "blink",
                        int(p[2].lstrip("#"), 16) if len(p) > 2 else 0xFFFFFF,
                        int(p[3].lstrip("#"), 16) if len(p) > 3 else 0,
                        int(p[4]) if len(p) > 4 else 5)
                sec = int(p[5]) if len(p) > 5 else 5
                self.trigger_rule(NotifyRule("Befehl", "", sec, False, fx), "Befehl")
            elif verb == "quit":
                self.quit()
        except Exception as ex:
            log.e("Befehl fehlerhaft: %s" % ex)

    # ------------------------------------------------------------ Takt (40 ms)
    def tick(self):
        t = now()
        try:
            if t - self.last_fg >= 0.3:
                self.last_fg = t
                self.fg_proc = events.foreground_process()
            if any(r.fx.enabled and r.solid_mode >= 3 for r in self.cfg.rules) and t - self.last_proc_scan > 3:
                self.last_proc_scan = t
                self.running_procs = events.running_processes()
            self.check_audio_cues(t)
            self.check_notification(t)
        except Exception as ex:
            log.w("Fehler: %s" % ex)
        frame, state = self.render(t)
        self.live_frame = self.apply_brightness(frame)
        self.submit(frame)
        if state != self.state:
            self.state = state
            if state != "Lautstärke":
                log.e("Zustand: " + state)
            self.tray.update(state)
        if self.status and t - self.last_status >= 0.5:
            self.last_status = t
            self.status.publish({"v": 1, "state": state, "color": "%06X" % self.ui.state_color(self, state),
                                 "muted": self.mic_muted, "connected": self.connected})
        return True

    @property
    def map(self):
        if self._map is None or self._map_layout != self.cfg.led_layout:
            self._map, self._map_layout = LedMap(self.cfg.led_layout), self.cfg.led_layout
        return self._map

    def fx_frame(self, fx, t):
        if fx.type == "solid":
            return solid(fx.c1)
        return render(fx, (t - self.t0) * 1000, self.map)

    def bar(self, level, col):
        f = bytearray(solid(self.cfg.color_volume_bg))
        if level <= 0.005:
            return bytes(f)
        m = self.map
        rgb = bytes([(col >> 16) & 255, (col >> 8) & 255, col & 255])
        for i in range(LED_COUNT):
            h = m.h[i]
            if self.cfg.volume_flip_y:
                h = 1 - h
            if h <= level + 0.001:
                f[i * 3:i * 3 + 3] = rgb
        return bytes(f)

    def base_color(self):
        if self.sys_muted or self.hw_muted:
            return self.cfg.color_mute
        if self.last_spk_mute:
            return self.cfg.color_speaker_mute
        return self.cfg.color_normal

    def volume_color(self):
        mode = self.cfg.volume_color_mode
        col = {"red": 0xFF0000, "blue": 0x0000FF, "white": 0xFFFFFF, "custom": self.cfg.color_volume}.get(mode)
        if col is None:
            col = self.base_color()
        if col == 0:
            col = self.cfg.color_normal or 0xFFFFFF
        return col

    def volume_frame(self):
        if self.shown_spk_mute:
            return self.bar(max(self.shown_vol, 0.1), self.cfg.color_volume_muted)
        return self.bar(self.shown_vol, self.volume_color())

    def render(self, t):
        c = self.cfg
        if t < self.preview_until:
            if self.preview_fx is not None:
                return self.fx_frame(self.preview_fx, t), "Vorschau"
            k = self.preview_kind
            if k == "volume":
                ph = ((t - self.preview_start) % 2.0)
                return self.bar(ph if ph <= 1 else 2 - ph, self.volume_color()), "Vorschau"
            return self.fx_frame(c.fx.get(k, c.fx["normal"]), t), "Vorschau"
        standby = self.suspended or ((c.off_when_display_off or c.off_when_locked) and self.saver)
        if standby:
            return solid(0), "Standby (aus)"
        if self.ringing:
            return self.fx_frame(c.fx["call"], t), "Anruf"
        if t < self.volume_until:
            return self.volume_frame(), "Lautstärke"
        if self.active_rule:
            return self.fx_frame(self.active_rule.fx, t), "Benachrichtigung: " + self.active_rule.name
        if self.sys_muted or self.hw_muted:
            return self.fx_frame(c.fx["micmute"], t), "Mikrofon stumm"
        if self.last_spk_mute:
            return self.fx_frame(c.fx["spkmute"], t), "Lautsprecher stumm"
        if self.avatar_talk and c.fx["avatar"].enabled:
            if t - self.avatar_at > 1800:
                self.avatar_talk = False
            else:
                return self.fx_frame(c.fx["avatar"], t), "Gespräch mit Avatar"
        if c.notify_enabled:
            for rule in c.rules:
                if rule.fx.enabled and self.solid_active(rule):
                    return solid(rule.fx.c1), rule.name + " aktiv"
        if c.fx["meeting"].enabled and self.capturing(apps=c.call_apps):
            return self.fx_frame(c.fx["meeting"], t), "Im Meeting"
        if c.fx["onair"].enabled and self.capturing():
            return self.fx_frame(c.fx["onair"], t), "Mikrofon in Benutzung"
        return self.fx_frame(c.fx["normal"], t), "Aktiv"

    def apply_brightness(self, f):
        b = self.cfg.brightness
        if b >= 100:
            return f
        return bytes(v * b // 100 for v in f)

    def submit(self, frame):
        with self.frame_lock:
            self.pending = self.apply_brightness(frame)
        self.send_event.set()

    def send_now(self, frame):
        try:
            self.mic.send_frame(self.apply_brightness(frame))
        except Exception:
            pass

    # ------------------------------------------------------------ Sende-Schleife
    def send_loop(self):
        last = None
        last_sent = 0.0
        last_try = 0.0
        lost_at = 0.0
        failed = 0
        not_found_logged = False
        last_scan = 0.0
        while self.running:
            self.send_event.wait(0.05)
            self.send_event.clear()
            try:
                if self.force_reopen:
                    self.force_reopen = False
                    self.mic.close()
                    last, last_try, failed = None, 0.0, 0
                    lost_at = lost_at or now()
                if not self.mic.is_open or not self.mic.healthy:
                    if self.mic.is_open:
                        log.e("Verbindung zum Mikrofon verloren")
                        self.mic.close()
                        failed, last_try = 0, 0.0
                        lost_at = lost_at or now()
                    wait = 0.3 if failed < 10 else 2.0
                    if now() - last_try < wait:
                        continue
                    last_try = now()
                    if not self.mic.open():
                        failed += 1
                        # Direkt nach dem Einstecken fehlt die Freigabe kurz, das ist noch kein Fehler
                        if self.mic.denied and failed == 10:
                            log.e("Kein Zugriff auf das Mikrofon (/dev/hidraw). Ist die udev-Regel installiert? Danach Mikro neu einstecken.")
                        if not not_found_logged:
                            log.e("Mikrofon nicht gefunden/bereit, versuche es weiter ...")
                            not_found_logged = True
                        continue
                    if lost_at:
                        log.e("Mikrofon wieder verbunden nach %d ms" % ((now() - lost_at) * 1000))
                    else:
                        log.e("Mikrofon verbunden")
                    not_found_logged, failed, last = False, 0, None
                    last_scan = now()
                if now() - last_scan > 3:
                    last_scan = now()
                    if self.mic.changed():
                        self.force_reopen = True
                        continue
                with self.frame_lock:
                    f = self.pending
                if f is None:
                    continue
                if last is not None and f == last and (now() - last_sent) * 1000 < self.cfg.keepalive_ms:
                    continue
                t0 = now()
                ok = self.mic.send_frame(f)
                if not ok:
                    log.e("Senden fehlgeschlagen, verbinde sofort neu")
                    lost_at = lost_at or (last_sent or t0)
                    self.mic.close()
                    if self.mic.open():
                        ok = self.mic.send_frame(f)
                    if not ok:
                        self.mic.close()
                        last, last_try, failed = None, now(), 1
                        continue
                took = (now() - t0) * 1000
                if took > 200:
                    log.e("Senden eines Bildes dauerte %d ms" % took)
                if lost_at:
                    lost_at = 0.0
                elif last_sent and not self.suspended:
                    gap = (now() - last_sent) * 1000
                    if gap > self.cfg.keepalive_ms + 700:
                        log.e("Lücke beim Senden: %d ms ohne Lichtbefehl" % gap)
                last, last_sent = f, now()
            except Exception as ex:
                log.e("Sende-Fehler: %s" % ex)
                try:
                    self.mic.close()
                except Exception:
                    pass
                last = None
                lost_at = lost_at or now()

    # ------------------------------------------------------------ Schnittstelle für die Oberfläche
    @property
    def connected(self):
        return self.mic.is_open

    @property
    def mic_muted(self):
        return self.sys_muted or self.hw_muted

    @property
    def version(self):
        return VERSION

    def save(self, key, value):
        Config.set(INI, key, value)
        log.w("Einstellung %s = %s" % (key, value))
        if key == "Log":
            log.enabled = self.cfg.enable_log
        if key == "MicName":
            self.audio.dirty.set()
        fid = {"ColorNormal": "normal", "ColorMicMute": "micmute", "ColorSpeakerMute": "spkmute"}.get(key)
        if fid:
            fx = self.cfg.fx[fid]
            fx.c1 = {"normal": self.cfg.color_normal, "micmute": self.cfg.color_mute, "spkmute": self.cfg.color_speaker_mute}[fid]
            Config.set(INI, "Fx." + fid, fx.serialize())
        if key == "CallEffect":
            self.cfg.fx["call"].enabled = self.cfg.call_effect

    def preview(self, what):
        self.preview_fx, self.preview_kind = None, what
        self.preview_start = now()
        self.preview_until = self.preview_start + (4 if what in ("call", "volume") else 2)

    def preview_effect(self, fx, ms):
        self.preview_fx, self.preview_kind = fx, "fx"
        self.preview_start = now()
        self.preview_until = self.preview_start + ms / 1000.0

    def stop_effect(self):
        self.active_rule = None
        self.preview_until = 0.0

    def toggle_mic_mute(self):
        target = not self.mic_muted
        if self.audio.set_mic_mute(target):
            self.sys_muted = target
        if not target and self.hw_muted:
            self.tray.notify("Das Mikrofon ist am Gerät stumm geschaltet – oben auf das Mikrofon tippen.")

    def reconnect(self):
        log.e("Neu verbinden (manuell)")
        self.force_reopen = True
        self.send_event.set()

    def _open(self, path):
        try:
            subprocess.Popen(["xdg-open", path], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        except Exception as ex:
            log.e("Öffnen fehlgeschlagen: %s" % ex)

    def open_log(self):
        if not os.path.exists(LOGFILE):
            log.e("Protokoll angelegt")
        self._open(LOGFILE)

    def open_ini(self):
        self._open(INI)

    @property
    def autostart(self):
        return os.path.exists(AUTOSTART)

    @autostart.setter
    def autostart(self, on):
        try:
            if on:
                os.makedirs(os.path.dirname(AUTOSTART), exist_ok=True)
                with open(AUTOSTART, "w") as f:
                    f.write("[Desktop Entry]\nType=Application\nName=QuadCastSync\nExec=quadcast-sync\n"
                            "Icon=quadcast-sync\nX-GNOME-Autostart-enabled=true\nNoDisplay=true\n")
            elif os.path.exists(AUTOSTART):
                os.remove(AUTOSTART)
        except OSError as ex:
            log.e("Autostart: %s" % ex)

    def open_settings(self):
        if self.settings_win is None:
            self.settings_win = self.ui.SettingsWindow(self)
            self.settings_win.connect("destroy", lambda *_: setattr(self, "settings_win", None))
        self.settings_win.sync_all()
        self.settings_win.show_all()
        self.settings_win.after_show()
        self.settings_win.present()

    def show_flyout(self):
        if self.flyout is None:
            self.flyout = self.ui.Flyout(self)
        self.flyout.toggle()

    def quit(self):
        log.e("Beendet")
        self.running = False
        self.send_now(solid(0))
        try:
            os.unlink(events.socket_path())
        except OSError:
            pass
        if self.status:
            self.status.close()
        Gtk.main_quit()


def main():
    args = [a for a in sys.argv[1:]]
    cmd = " ".join(args).strip()
    if cmd in ("--version", "-v"):
        print(VERSION)
        return
    # läuft schon? Dann den Befehl weitergeben (ohne Befehl: Einstellungen öffnen)
    if events.send_command(cmd or "settings"):
        return
    # Statusmeldungen der Avatar-App sollen QuadCastSync nicht von selbst starten
    if cmd.lower().lstrip("-/").startswith(("avatar", "stop", "quit")):
        return
    app = App()
    if cmd:
        GLib.idle_add(lambda: (app.run_command(cmd), False)[1])
    try:
        Gtk.main()
    except KeyboardInterrupt:
        app.quit()
