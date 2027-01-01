"""HyperX QuadCast 2 S über /dev/hidraw* – gleiches Protokoll wie die Windows-Version."""
import os, glob, select, threading, time, queue
from . import log

VID = 0x03F0
PIDS = (0x02B5, 0x0D84)
LED_COUNT = 108
REPORT_ID = 0x44
ACK_WAIT = 0.06  # max. Wartezeit auf die Bestätigung eines Pakets


# ------------------------------------------------------------------ kleiner HID-Deskriptor-Parser
class Desc:
    """Liest aus dem Report-Deskriptor: Usage Page der Anwendung, Länge der Output-Reports
    und wo welche Eingabe-Usage steckt (für die Telefonie-Taste "Phone Mute")."""

    def __init__(self, data):
        self.top_page = None
        self.top_usage = None
        self.out_bits = {}     # report id -> Bits
        self.in_vars = []      # (rid, page, usage, bitpos, size)
        self.in_arrays = []    # (rid, bitpos, size, count, page, [usages] | (min,max))
        self.has_ids = False
        self._parse(data)

    def frame(self, packet):
        """Paket auf die Länge bringen, die die Schnittstelle erwartet.
        Mit Report-IDs zählt 0x44 als ID extra (Licht des QuadCast 2 S: 1 + 63 Byte), ohne ist es das erste Datenbyte."""
        n = self.out_len(packet[0])
        if n < 8:
            n = 63 if self.has_ids else 64
        return bytes(packet).ljust(n + (1 if self.has_ids else 0), b"\0")

    def out_len(self, rid):
        b = self.out_bits.get(rid, self.out_bits.get(0, 0))
        return (b + 7) // 8

    def _parse(self, d):
        g = {"page": 0, "size": 0, "count": 0, "rid": 0}
        stack = []
        usages, umin, umax = [], None, None
        in_bits, out_bits = {}, {}
        depth = 0
        i = 0
        while i < len(d):
            b = d[i]
            if b == 0xFE:  # langes Item
                i += 3 + (d[i + 1] if i + 1 < len(d) else 0)
                continue
            size = (0, 1, 2, 4)[b & 3]
            typ = (b >> 2) & 3
            tag = b >> 4
            raw = d[i + 1:i + 1 + size]
            val = int.from_bytes(raw, "little") if raw else 0
            i += 1 + size
            if typ == 1:  # global
                if tag == 0: g["page"] = val
                elif tag == 7: g["size"] = val
                elif tag == 8: g["rid"] = val; self.has_ids = True
                elif tag == 9: g["count"] = val
                elif tag == 10: stack.append(dict(g))
                elif tag == 11 and stack: g = stack.pop()
            elif typ == 2:  # lokal
                if tag == 0: usages.append(val if size == 4 else (g["page"] << 16) | val)
                elif tag == 1: umin = val
                elif tag == 2: umax = val
            elif typ == 0:  # main
                rid = g["rid"]
                if tag == 10:  # Collection
                    if depth == 0 and self.top_page is None:
                        self.top_page = g["page"]
                        self.top_usage = (usages[0] & 0xFFFF) if usages else None
                    depth += 1
                elif tag == 12:
                    depth = max(0, depth - 1)
                elif tag in (8, 9, 11):  # Input / Output / Feature
                    bits = g["size"] * g["count"]
                    if tag == 8:
                        pos = in_bits.get(rid, 0)
                        if not (val & 1):  # keine Konstante
                            if val & 2:  # Variable
                                for n in range(g["count"]):
                                    if usages:
                                        u = usages[min(n, len(usages) - 1)]
                                        pg, us = (u >> 16) or g["page"], u & 0xFFFF
                                    elif umin is not None:
                                        pg, us = g["page"], umin + n
                                    else:
                                        continue
                                    self.in_vars.append((rid, pg, us, pos + n * g["size"], g["size"]))
                            else:  # Array
                                lst = [u & 0xFFFF for u in usages] if usages else (umin or 0, umax or 0)
                                self.in_arrays.append((rid, pos, g["size"], g["count"], g["page"], lst))
                        in_bits[rid] = pos + bits
                    elif tag == 9:
                        out_bits[rid] = out_bits.get(rid, 0) + bits
                usages, umin, umax = [], None, None
        self.out_bits = out_bits

    def usage_state(self, report, page, usage):
        """1 = gedrückt, 0 = nicht, -1 = nicht in diesem Report."""
        rid = report[0] if self.has_ids and report else 0
        data = report[1:] if self.has_ids else report
        bits = int.from_bytes(data, "little")
        found = False
        for r, pg, us, pos, sz in self.in_vars:
            if r == rid and pg == page and us == usage:
                return 1 if (bits >> pos) & ((1 << sz) - 1) else 0
        for r, pos, sz, cnt, pg, lst in self.in_arrays:
            if r != rid or pg != page:
                continue
            if isinstance(lst, tuple):
                lo, hi = lst
                if not (lo <= usage <= hi):
                    continue
                found = True
                for n in range(cnt):
                    v = (bits >> (pos + n * sz)) & ((1 << sz) - 1)
                    # Arrays liefern die Usage direkt oder als Abstand zum Bereichsanfang
                    if v and (v == usage or lo + v == usage or lo + v - 1 == usage):
                        return 1
            else:
                if usage not in lst:
                    continue
                found = True
                idx = lst.index(usage)
                for n in range(cnt):
                    v = (bits >> (pos + n * sz)) & ((1 << sz) - 1)
                    if v == idx + 1 or (v and v == usage):
                        return 1
        return 0 if found else -1


class HidInfo:
    def __init__(self, node, pid, desc):
        self.node, self.pid, self.desc = node, pid, desc

    @property
    def short(self):
        p = self.desc.top_page
        return "%s (PID %04X, Seite %s)" % (os.path.basename(self.node), self.pid, "%04X" % p if p is not None else "?")


def enumerate_devices():
    out = []
    for sysdir in sorted(glob.glob("/sys/class/hidraw/hidraw*")):
        try:
            with open(os.path.join(sysdir, "device", "uevent")) as f:
                ue = f.read()
            hid_id = [l.split("=", 1)[1] for l in ue.splitlines() if l.startswith("HID_ID=")]
            if not hid_id:
                continue
            _, v, p = hid_id[0].split(":")
            v, p = int(v, 16), int(p, 16)
            if v != VID or p not in PIDS:
                continue
            with open(os.path.join(sysdir, "device", "report_descriptor"), "rb") as f:
                desc = Desc(f.read())
            out.append(HidInfo("/dev/" + os.path.basename(sysdir), p, desc))
        except Exception as ex:
            log.w("HID %s: %s" % (sysdir, ex))
    return out


def light_candidates(mine):
    """Schnittstellen, die das Licht steuern könnten, die wahrscheinlichste zuerst.
    Beim QuadCast 2 S steckt das Licht als zweite Sammlung (Seite FF13, Usage FF00, Report 0x44) in der Maus-Schnittstelle.
    Windows zeigt jede Sammlung einzeln, Linux nur eine Datei je Schnittstelle. Darum zählt der Report, nicht die erste Seite."""
    def rank(d):
        if d.desc.has_ids and d.desc.out_bits.get(REPORT_ID, 0) >= 63 * 8:
            return 0
        if (d.desc.top_page or 0) >= 0xFF00 and max([0] + list(d.desc.out_bits.values())) >= 63 * 8:
            return 1
        return None
    return sorted((d for d in mine if rank(d) is not None), key=lambda d: (rank(d), d.pid != 0x02B5))


class Reader(threading.Thread):
    def __init__(self, info, fd, on_report):
        super().__init__(daemon=True, name="hid-" + os.path.basename(info.node))
        self.info, self.fd, self.on_report = info, fd, on_report
        self.stopping = False
        self.dead = False

    def run(self):
        while not self.stopping:
            try:
                r, _, _ = select.select([self.fd], [], [], 0.5)
                if self.stopping:
                    return
                if not r:
                    continue
                data = os.read(self.fd, 256)
                if data:
                    self.on_report(self, data)
            except OSError as ex:
                if not self.stopping:
                    log.e("HID-Lesefehler bei %s: %s" % (self.info.short, ex))
                    self.dead = True
                return


class MicDevice:
    def __init__(self, on_report):
        self.on_report = on_report
        self.readers = []
        self.light = None
        self.light_fd = None
        self.light_reader = None
        self.acks = queue.Queue(64)
        self.lock = threading.RLock()
        self.ack_mode = True
        self.ack_misses = 0
        self.device_list = "(noch nicht gesucht)"
        self.denied = False
        self.extra = []        # weitere Licht-Kandidaten, wenn keiner antwortet
        self.acks_seen = 0
        self.nodes = set()     # beim Verbinden gefundene Schnittstellen
        self.logged = None

    def changed(self):
        """Ist seit dem Verbinden eine Schnittstelle dazugekommen? Nach dem Einstecken erscheinen sie nacheinander."""
        return bool({d.node for d in enumerate_devices()} - self.nodes)

    @property
    def is_open(self):
        return self.light_fd is not None

    @property
    def healthy(self):
        return self.light_reader is None or not self.light_reader.dead

    def open(self):
        self.close()
        mine = enumerate_devices()
        self.device_list = "\n".join("   " + d.short for d in mine) or "(kein QuadCast gefunden)"
        self.nodes = {d.node for d in mine}
        self.denied = False
        if not mine:
            return False
        if self.nodes != self.logged:
            self.logged = self.nodes
            log.e("QuadCast-Schnittstellen:\n" + "\n".join(
                "   %s  IDs=%s  Output(0x44)=%d Byte" % (d.short, d.desc.has_ids, d.desc.out_len(REPORT_ID)) for d in mine))
        cands = light_candidates(mine)
        fallback = None
        for c in cands:
            r = self._try_light(c)
            if r == 2:
                break
            if r == 1 and fallback is None:
                fallback = c
            self._close_light()
        if not self.is_open and fallback is not None:
            self._try_light(fallback)
            self.ack_mode = False
            # niemand bestätigt: an alle beschreibbaren Licht-Kandidaten senden, eine davon ist die richtige
            for c in cands:
                if c.node == fallback.node:
                    continue
                try:
                    self.extra.append((c, os.open(c.node, os.O_RDWR | os.O_NONBLOCK)))
                except OSError:
                    pass
            log.e("Licht-Schnittstelle antwortet nicht, sende ohne Bestätigung an: " +
                  ", ".join([fallback.short] + [c.short for c, _ in self.extra]))
        elif self.is_open:
            log.e("Licht-Schnittstelle bestätigt: " + self.light.short)
        if not self.is_open:
            if self.denied:
                log.w("Kein Zugriff auf das Mikrofon (/dev/hidraw). Ist die udev-Regel installiert? Danach Mikro neu einstecken.")
            else:
                log.e("Keine Licht-Schnittstelle gefunden.")
            return False
        for d in mine:
            if d.node == self.light.node:
                continue
            if d.desc.top_page == 1 and d.desc.top_usage in (2, 6):
                continue
            try:
                fd = os.open(d.node, os.O_RDONLY | os.O_NONBLOCK)
            except OSError:
                continue
            rd = Reader(d, fd, self.on_report)
            rd.start()
            self.readers.append(rd)
            log.w("Lausche auf " + d.short)
        return True

    def _try_light(self, c):
        try:
            fd = os.open(c.node, os.O_RDWR | os.O_NONBLOCK)
        except PermissionError:
            self.denied = True
            return 0
        except OSError:
            return 0
        self.light, self.light_fd = c, fd
        self.ack_mode, self.ack_misses = True, 0
        self.light_reader = Reader(c, fd, self._light_report)
        self.light_reader.start()
        self._drain()
        if not self._write(bytes([REPORT_ID, 0x01, 0x06])):
            return 0
        try:
            self.acks.get(timeout=0.5)
            log.w("Licht-Schnittstelle bestätigt: " + c.short)
            return 2
        except queue.Empty:
            return 1

    @staticmethod
    def _ack_of(r):
        """(Kennung, Befehl) einer Bestätigung – Linux liefert je nach Schnittstelle mit oder ohne Report-ID-Byte."""
        if len(r) > 15 and r[14] == REPORT_ID:
            return r[14], r[15]
        if len(r) > 14 and r[13] == REPORT_ID:
            return r[13], r[14]
        return None

    def _light_report(self, rd, r):
        if self._ack_of(r):
            self.acks_seen += 1
            try:
                self.acks.put_nowait(r)
            except queue.Full:
                pass
        else:
            self.on_report(rd, r)

    def _drain(self):
        while True:
            try:
                self.acks.get_nowait()
            except queue.Empty:
                return

    def _write(self, packet):
        buf = self.light.desc.frame(packet)
        for c, fd in self.extra:
            try:
                os.write(fd, c.desc.frame(packet))
            except OSError:
                pass
        for attempt in range(3):
            try:
                os.write(self.light_fd, buf)
                return True
            except BlockingIOError:
                time.sleep(0.002)
            except OSError as ex:
                log.e("Schreiben fehlgeschlagen: %s" % ex)
                return False
        return False

    def _xfer(self, packet):
        if not self._write(packet):
            return False
        if not self.ack_mode:
            time.sleep(0.002)
            return True
        until = time.monotonic() + ACK_WAIT
        while True:
            left = until - time.monotonic()
            if left <= 0:
                break
            try:
                r = self.acks.get(timeout=left)
            except queue.Empty:
                break
            a = self._ack_of(r)
            if a and a[0] == packet[0] and a[1] == packet[1]:
                self.ack_misses = 0
                return True
        self.ack_misses += 1
        if self.ack_misses > 20:
            self.ack_mode = False
            log.e("Mikrofon bestätigt nicht mehr, sende ohne Bestätigung weiter.")
        return True

    def send_frame(self, rgb):
        """rgb: 108 LEDs × 3 Byte."""
        with self.lock:
            if self.light_fd is None:
                return False
            self._drain()
            if not self._xfer(bytes([REPORT_ID, 0x01, 0x06])):
                return False
            for p in range(6):
                pk = bytearray(64)
                pk[0], pk[1], pk[2] = REPORT_ID, 0x02, p
                for c in range(20):
                    led = p * 20 + c
                    if led >= LED_COUNT:
                        break
                    pk[4 + 3 * c:7 + 3 * c] = rgb[led * 3:led * 3 + 3]
                if not self._xfer(pk):
                    return False
            return True

    def _close_extra(self):
        for _, fd in self.extra:
            try:
                os.close(fd)
            except OSError:
                pass
        self.extra = []

    def _close_light(self):
        if self.light_reader:
            self.light_reader.stopping = True
            self.light_reader = None
        if self.light_fd is not None:
            try:
                os.close(self.light_fd)
            except OSError:
                pass
            self.light_fd = None

    def close(self):
        with self.lock:
            for r in self.readers:
                r.stopping = True
                try:
                    os.close(r.fd)
                except OSError:
                    pass
            self.readers = []
            self._close_extra()
            self._close_light()
