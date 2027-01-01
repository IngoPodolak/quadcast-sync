"""Oberfläche für Linux: Einstellungsfenster (rot/schwarz, kantig) und Schnellmenü – gezeichnet mit GTK 3 + Cairo."""
import math, os, time

import gi
gi.require_version("Gtk", "3.0")
gi.require_version("PangoCairo", "1.0")
from gi.repository import Gtk, Gdk, GLib, Pango, PangoCairo
import cairo

from . import effects as E
from .config import Config
from .app import INI, CACHE_DIR

# ------------------------------------------------------------------ Design
BG = (10, 10, 10); SIDE = (17, 17, 17); CARD = (21, 21, 21); FIELD = (30, 30, 30); HOVER = (38, 38, 38)
BORDER = (40, 40, 40); ACCENT = (255, 31, 61); ACCENT_DARK = (150, 14, 34)
TEXT = (236, 236, 236); MUTED = (140, 140, 140); DIM = (90, 90, 90); OK = (34, 211, 107)
FONT = "Inter, Cantarell, Ubuntu, Noto Sans, sans-serif"
PRESETS = [0xFF0000, 0xFF5A00, 0xFFC400, 0x00E05A, 0x00D5FF, 0x0050FF, 0x8A2BFF, 0xFF00C8, 0xFFFFFF]

EV = (Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK | Gdk.EventMask.POINTER_MOTION_MASK |
      Gdk.EventMask.ENTER_NOTIFY_MASK | Gdk.EventMask.LEAVE_NOTIFY_MASK | Gdk.EventMask.SCROLL_MASK)


def rgb(c, a=255):
    return (c[0] / 255, c[1] / 255, c[2] / 255, a / 255)


def hexrgb(v):
    return ((v >> 16) & 255, (v >> 8) & 255, v & 255)


def src(cr, c, a=255):
    cr.set_source_rgba(*rgb(c, a))


def cut(cr, x, y, w, h, k):
    """Rechteck mit abgeschrägten Ecken oben rechts und unten links (Markenzeichen des Designs)."""
    cr.new_path()
    cr.move_to(x, y); cr.line_to(x + w - k, y); cr.line_to(x + w, y + k)
    cr.line_to(x + w, y + h); cr.line_to(x + k, y + h); cr.line_to(x, y + h - k); cr.close_path()


def text(cr, s, size, color, x, y, w, h, bold=False, italic=False, align="left", alpha=255):
    lay = PangoCairo.create_layout(cr)
    fd = Pango.FontDescription(FONT)
    fd.set_absolute_size(size * Pango.SCALE * 1.333)
    fd.set_weight(Pango.Weight.BOLD if bold else Pango.Weight.NORMAL)
    if italic:
        fd.set_style(Pango.Style.ITALIC)
    lay.set_font_description(fd)
    lay.set_text(s, -1)
    lay.set_ellipsize(Pango.EllipsizeMode.END)
    lay.set_width(int(max(1, w) * Pango.SCALE))
    lay.set_alignment({"left": Pango.Alignment.LEFT, "center": Pango.Alignment.CENTER, "right": Pango.Alignment.RIGHT}[align])
    _, lr = lay.get_pixel_extents()
    src(cr, color, alpha)
    cr.move_to(x, y + (h - lr.height) / 2 - lr.y)
    PangoCairo.show_layout(cr, lay)


def text_width(widget, s, size, bold=False):
    lay = widget.create_pango_layout(s)
    fd = Pango.FontDescription(FONT)
    fd.set_absolute_size(size * Pango.SCALE * 1.333)
    fd.set_weight(Pango.Weight.BOLD if bold else Pango.Weight.NORMAL)
    lay.set_font_description(fd)
    return lay.get_pixel_size()[0]


def rainbow_fill(cr, x, y, w, h):
    g = cairo.LinearGradient(x, y, x + w, y + h)
    for i, c in enumerate([(255, 0, 0), (255, 255, 0), (0, 255, 0), (0, 255, 255), (0, 0, 255), (255, 0, 255)]):
        g.add_color_stop_rgb(i / 5, c[0] / 255, c[1] / 255, c[2] / 255)
    cr.set_source(g)


CSS = b"""
window.qcs, .qcs-bg { background-color: #0a0a0a; color: #ececec; }
scrolledwindow, viewport { background-color: transparent; }
entry.qcs { background: #1e1e1e; color: #ececec; border: 1px solid #282828; border-radius: 0; padding: 8px 12px;
            box-shadow: none; caret-color: #ff1f3d; min-height: 20px; }
entry.qcs:focus { border-color: #ff1f3d; }
label.qcs { color: #ececec; }
label.qcs-sub { color: #8c8c8c; font-size: 0.85em; }
scrollbar slider { background-color: #333; min-width: 6px; border-radius: 3px; }
scrollbar { background: transparent; border: none; }
"""


def install_css():
    p = Gtk.CssProvider()
    p.load_from_data(CSS)
    Gtk.StyleContext.add_provider_for_screen(Gdk.Screen.get_default(), p, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)


# ------------------------------------------------------------------ Grundbaustein
class Q(Gtk.DrawingArea):
    bg = CARD

    def __init__(self, w=-1, h=-1):
        super().__init__()
        self.set_size_request(w, h)
        self.add_events(EV)
        self.hover = False
        self.mx = self.my = -1
        self.connect("draw", self._draw)
        self.connect("enter-notify-event", lambda *_: self._hov(True))
        self.connect("leave-notify-event", lambda *_: self._hov(False))
        self.connect("motion-notify-event", self._motion)
        self.connect("button-press-event", self._press)
        self.connect("button-release-event", self._release)
        self.connect("scroll-event", self._scroll)
        self.connect("realize", lambda *_: self._cursor())

    def _cursor(self):
        if getattr(self, "hand", False) and self.get_window():
            self.get_window().set_cursor(Gdk.Cursor.new_from_name(self.get_display(), "pointer"))

    def _hov(self, on):
        self.hover = on
        if not on:
            self.mx = self.my = -1
        self.queue_draw()

    def _motion(self, w, ev):
        self.mx, self.my = ev.x, ev.y
        self.motion(ev.x, ev.y)
        self.queue_draw()

    def _press(self, w, ev):
        if ev.button == 1:
            self.press(ev.x, ev.y)
        return True

    def _release(self, w, ev):
        if ev.button == 1:
            self.release(ev.x, ev.y)
        return True

    def _scroll(self, w, ev):
        return self.scroll(ev)

    def motion(self, x, y): pass
    def press(self, x, y): pass
    def release(self, x, y): pass
    def scroll(self, ev): return False

    def _draw(self, w, cr):
        a = self.get_allocation()
        src(cr, self.bg)
        cr.paint()
        self.paint(cr, a.width, a.height)
        return False

    def paint(self, cr, w, h): pass


class Toggle(Q):
    hand = True

    def __init__(self, on=False, changed=None):
        super().__init__(48, 26)
        self.set_valign(Gtk.Align.CENTER)
        self.on, self.changed, self.sensitive_ = on, changed, True

    def set_on(self, v):
        if v != self.on:
            self.on = v
            self.queue_draw()

    def press(self, x, y):
        if not self.sensitive_:
            return
        self.on = not self.on
        self.queue_draw()
        if self.changed:
            self.changed(self.on)

    def paint(self, cr, w, h):
        cut(cr, .5, .5, w - 1, h - 1, 7)
        if self.on:
            g = cairo.LinearGradient(0, 0, w, 0)
            g.add_color_stop_rgba(0, *rgb(ACCENT_DARK)); g.add_color_stop_rgba(1, *rgb(ACCENT))
            cr.set_source(g)
        else:
            src(cr, HOVER if self.hover else FIELD)
        cr.fill_preserve()
        src(cr, ACCENT if self.on else BORDER)
        cr.set_line_width(1); cr.stroke()
        k = h - 8
        x = w - k - 4 if self.on else 4
        cut(cr, x, 4, k, k, 4)
        src(cr, (255, 255, 255) if self.on else MUTED, 255 if self.sensitive_ else 120)
        cr.fill()


class Slider(Q):
    hand = True

    def __init__(self, lo, hi, step, fmt, changed=None, committed=None, show_value=True):
        super().__init__(-1, 30)
        self.lo, self.hi, self.step, self.fmt = lo, hi, step, fmt
        self.changed, self.committed, self.show_value = changed, committed, show_value
        self.value = lo
        self.drag = False

    def set_value(self, v):
        v = max(self.lo, min(self.hi, v))
        if v != self.value:
            self.value = v
            self.queue_draw()

    def _vw(self):
        return 76 if self.show_value else 0

    def _track(self):
        a = self.get_allocation()
        return 9, a.width - self._vw() - 18

    def _from_x(self, x):
        l, w = self._track()
        f = max(0, min(1, (x - l) / max(1, w)))
        v = self.lo + round(f * (self.hi - self.lo) / self.step) * self.step
        if v != self.value:
            self.value = v
            if self.changed:
                self.changed(v)
            self.queue_draw()

    def press(self, x, y):
        self.drag = True
        self._from_x(x)

    def motion(self, x, y):
        if self.drag:
            self._from_x(x)

    def release(self, x, y):
        if self.drag:
            self.drag = False
            if self.committed:
                self.committed(self.value)

    def scroll(self, ev):
        d = 1 if ev.direction == Gdk.ScrollDirection.UP else -1 if ev.direction == Gdk.ScrollDirection.DOWN else 0
        if not d:
            return False
        self.set_value(self.value + d * self.step * max(1, (self.hi - self.lo) // self.step // 20))
        if self.changed: self.changed(self.value)
        if self.committed: self.committed(self.value)
        return True

    def paint(self, cr, w, h):
        l, tw = self._track()
        cy = h / 2
        f = (self.value - self.lo) / max(1, self.hi - self.lo)
        src(cr, FIELD); cr.rectangle(l, cy - 2, tw, 4); cr.fill()
        fx = l + tw * f
        g = cairo.LinearGradient(l, 0, max(l + 1, fx), 0)
        g.add_color_stop_rgba(0, *rgb(ACCENT_DARK)); g.add_color_stop_rgba(1, *rgb(ACCENT))
        cr.set_source(g); cr.rectangle(l, cy - 2, fx - l, 4); cr.fill()
        k = 9 if (self.drag or self.hover) else 8
        if self.drag or self.hover:
            src(cr, ACCENT, 70); cr.arc(fx, cy, k * 1.7, 0, 2 * math.pi); cr.fill()
        cr.move_to(fx, cy - k); cr.line_to(fx + k, cy); cr.line_to(fx, cy + k); cr.line_to(fx - k, cy); cr.close_path()
        cr.set_source_rgb(1, 1, 1); cr.fill()
        if self.show_value:
            text(cr, self.fmt(self.value), 10, TEXT, w - self._vw(), 0, self._vw(), h, bold=True, align="right")


class Flow(Q):
    """Baustein, dessen Höhe von der Breite abhängt (Farbfelder, Effekt-Kacheln)."""

    def do_get_request_mode(self):
        return Gtk.SizeRequestMode.HEIGHT_FOR_WIDTH

    def do_get_preferred_height_for_width(self, width):
        h = self.pref_h(width)
        return h, h

    def do_get_preferred_width(self):
        return 120, 300

    def pref_h(self, w):
        return 30


class ColorPicker(Flow):
    hand = True
    SZ, GAP = 26, 8

    def __init__(self, allow_off=True, colors=PRESETS, changed=None):
        super().__init__()
        self.allow_off, self.colors, self.changed = allow_off, colors, changed
        self.value = 0

    def set_value(self, v):
        if v != self.value:
            self.value = v
            self.queue_draw()

    def items(self):
        return list(self.colors) + ([-1] if self.allow_off else []) + [-2]

    def per(self, w):
        return max(1, int((w + self.GAP) // (self.SZ + self.GAP)))

    def pref_h(self, w):
        per = self.per(w)
        rows = (len(self.items()) + per - 1) // per
        return rows * self.SZ + (rows - 1) * self.GAP + 4

    def rect(self, i):
        per = self.per(self.get_allocation().width)
        return (i % per) * (self.SZ + self.GAP) + 2, (i // per) * (self.SZ + self.GAP) + 2, self.SZ, self.SZ

    def hit(self, x, y):
        for i in range(len(self.items())):
            rx, ry, rw, rh = self.rect(i)
            if rx <= x < rx + rw and ry <= y < ry + rh:
                return i
        return -1

    def press(self, x, y):
        i = self.hit(x, y)
        if i < 0:
            return
        c = self.items()[i]
        if c == -1:
            c = 0
        elif c == -2:
            d = Gtk.ColorChooserDialog(title="Farbe wählen", transient_for=self.get_toplevel())
            r, g, b = hexrgb(self.value)
            d.set_rgba(Gdk.RGBA(r / 255, g / 255, b / 255, 1))
            ok = d.run() == Gtk.ResponseType.OK
            col = d.get_rgba()
            d.destroy()
            if not ok:
                return
            c = (int(col.red * 255) << 16) | (int(col.green * 255) << 8) | int(col.blue * 255)
        self.value = c
        self.queue_draw()
        if self.changed:
            self.changed(c)

    def paint(self, cr, w, h):
        hv = self.hit(self.mx, self.my) if self.hover else -1
        custom = self.value not in self.colors and not (self.value == 0 and self.allow_off)
        for i, c in enumerate(self.items()):
            x, y, s, _ = self.rect(i)
            sel = (c >= 0 and c == self.value) or (c == -1 and self.value == 0) or (c == -2 and custom)
            if sel:
                cut(cr, x - 2, y - 2, s + 4, s + 4, 7)
                cr.set_source_rgb(1, 1, 1); cr.set_line_width(2); cr.stroke()
            ins = 2 if sel else 0
            cut(cr, x + ins, y + ins, s - 2 * ins, s - 2 * ins, 6)
            if c >= 0:
                src(cr, hexrgb(c)); cr.fill_preserve()
            elif c == -1:
                cr.set_source_rgb(0, 0, 0); cr.fill_preserve()
            else:
                if custom:
                    src(cr, hexrgb(self.value))
                else:
                    rainbow_fill(cr, x, y, s, s)
                cr.fill_preserve()
            src(cr, TEXT if i == hv else (255, 255, 255), 255 if i == hv else 60)
            cr.set_line_width(1); cr.stroke()
            if c == -1:
                src(cr, ACCENT); cr.set_line_width(2)
                cr.move_to(x + ins + 4, y + s - ins - 4); cr.line_to(x + s - ins - 4, y + ins + 4); cr.stroke()
            if c == -2:
                text(cr, "+", 11, (0, 0, 0) if custom and sum(hexrgb(self.value)) > 450 else (255, 255, 255), x, y, s, s, bold=True, align="center")


class Segmented(Q):
    hand = True

    def __init__(self, keys, labels, changed=None, picked=None, highlight=True):
        super().__init__(-1, 34)
        self.keys, self.labels, self.changed, self.picked, self.highlight = keys, labels, changed, picked, highlight
        self.value = None

    def set_value(self, v):
        if v != self.value:
            self.value = v
            self.queue_draw()

    def seg(self, i, w):
        n = max(1, len(self.keys))
        sw = (w - (n - 1) * 4) / n
        return i * (sw + 4), sw

    def hit(self, x):
        w = self.get_allocation().width
        for i in range(len(self.keys)):
            sx, sw = self.seg(i, w)
            if sx <= x < sx + sw:
                return i
        return -1

    def press(self, x, y):
        i = self.hit(x)
        if i < 0:
            return
        if self.picked:
            self.picked(self.keys[i])
        if self.highlight:
            self.value = self.keys[i]
            self.queue_draw()
            if self.changed:
                self.changed(self.value)

    def paint(self, cr, w, h):
        hv = self.hit(self.mx) if self.hover else -1
        for i, k in enumerate(self.keys):
            x, sw = self.seg(i, w)
            sel = k == self.value
            cut(cr, x + .5, .5, sw - 1, h - 1, 7)
            src(cr, ACCENT if sel else (HOVER if i == hv else FIELD)); cr.fill_preserve()
            if not sel:
                src(cr, BORDER); cr.set_line_width(1); cr.stroke()
            else:
                cr.new_path()
            text(cr, self.labels[i], 9, (255, 255, 255) if sel else MUTED, x, 0, sw, h, bold=sel, align="center")


class Button(Q):
    hand = True

    def __init__(self, label, kind=0, clicked=None, width=-1, glyph=None):
        super().__init__(width, 38)
        self.label, self.kind, self.clicked, self.glyph = label, kind, clicked, glyph
        self.set_valign(Gtk.Align.CENTER)

    def press(self, x, y):
        pass

    def release(self, x, y):
        a = self.get_allocation()
        if 0 <= x < a.width and 0 <= y < a.height and self.clicked:
            self.clicked()

    def paint(self, cr, w, h):
        cut(cr, .5, .5, w - 1, h - 1, 9)
        if self.kind == 1:
            fill = (255, 70, 95) if self.hover else ACCENT
        elif self.kind == 2:
            fill = (60, 10, 16) if self.hover else FIELD
        else:
            fill = HOVER if self.hover else FIELD
        src(cr, fill); cr.fill_preserve()
        src(cr, fill if self.kind == 1 else (ACCENT if self.kind == 2 else BORDER)); cr.set_line_width(1); cr.stroke()
        tc = (255, 255, 255) if self.kind == 1 else (ACCENT if self.kind == 2 else TEXT)
        t = (self.glyph + "  " if self.glyph else "") + self.label.upper()
        text(cr, t, 9, tc, 0, 0, w, h, bold=True, align="center")


class Entry(Gtk.Entry):
    def __init__(self, committed=None):
        super().__init__()
        self.get_style_context().add_class("qcs")
        self.committed = committed
        self._last = ""
        self.connect("activate", lambda *_: self._commit())
        self.connect("focus-out-event", lambda *_: (self._commit(), False)[1])

    def set_value(self, v):
        self._last = v
        if not self.has_focus():
            self.set_text(v)

    def _commit(self):
        t = self.get_text()
        if t != self._last:
            self._last = t
            if self.committed:
                self.committed(t)


class StatusPill(Q):
    def __init__(self, app):
        super().__init__(200, 28)
        self.app = app
        self.set_valign(Gtk.Align.CENTER)

    def paint(self, cr, w, h):
        ok = self.app.connected
        t = "Verbunden" if ok else "Nicht verbunden"
        c = OK if ok else ACCENT
        tw = text_width(self, t, 9.5, True)
        pw = tw + 36
        x = w - pw
        cut(cr, x + .5, .5, pw - 1, h - 1, 7)
        src(cr, c, 30); cr.fill_preserve(); src(cr, c, 120); cr.set_line_width(1); cr.stroke()
        src(cr, c); cr.arc(x + 16, h / 2, 4, 0, 2 * math.pi); cr.fill()
        text(cr, t, 9.5, c, x + 26, 0, tw + 6, h, bold=True)


class InfoText(Q):
    def __init__(self, s):
        super().__init__(160, 28)
        self.s = s
        self.set_valign(Gtk.Align.CENTER)

    def paint(self, cr, w, h):
        text(cr, self.s, 10, MUTED, 0, 0, w, h, align="right")


# ------------------------------------------------------------------ Mikrofon-Vorschau
def draw_mic(cr, x0, y0, W, H, frame, m):
    head_w = min(W * 0.72, H / 1.32 * 0.62)
    head_h = head_w / 0.62
    hx = x0 + (W - head_w) / 2
    hy = y0 + (H - head_h * 1.32) / 2 + head_h * 0.02
    mid = x0 + W / 2
    n = len(frame) // 3 if frame else 0
    if n:
        ar = sum(frame[0::3]) // n; ag = sum(frame[1::3]) // n; ab = sum(frame[2::3]) // n
        lum = (ar + ag + ab) / 765
        if lum > 0.02:
            rx, ry = W / 2, H / 2
            g = cairo.RadialGradient(mid, y0 + H / 2, 0, mid, y0 + H / 2, max(rx, ry))
            g.add_color_stop_rgba(0, ar / 255, ag / 255, ab / 255, (90 + 60 * min(1, lum * 2)) / 255)
            g.add_color_stop_rgba(1, ar / 255, ag / 255, ab / 255, 0)
            cr.save(); cr.translate(mid, y0 + H / 2); cr.scale(1, ry / max(rx, 1)); cr.translate(-mid, -(y0 + H / 2))
            cr.set_source(g); cr.arc(mid, y0 + H / 2, rx, 0, 2 * math.pi); cr.fill(); cr.restore()
    neck_w = head_w * 0.16
    g = cairo.LinearGradient(0, hy + head_h, 0, hy + head_h * 1.2)
    g.add_color_stop_rgb(0, .24, .24, .24); g.add_color_stop_rgb(1, .1, .1, .1)
    cr.set_source(g); cr.rectangle(mid - neck_w / 2, hy + head_h - 2, neck_w, head_h * 0.2); cr.fill()
    bw, bh = head_w * 0.96, head_h * 0.08
    cr.save(); cr.translate(mid, hy + head_h * 1.21); cr.scale(bw / 2, bh / 2); cr.arc(0, 0, 1, 0, 2 * math.pi); cr.restore()
    cr.set_source_rgb(.125, .125, .125); cr.fill_preserve(); cr.set_source_rgb(.22, .22, .22); cr.set_line_width(1); cr.stroke()
    r = head_w / 2
    cr.new_path()
    cr.arc(hx + r, hy + r, r, math.pi, 0)
    cr.line_to(hx + head_w, hy + head_h - r * 0.8)
    cr.save(); cr.translate(hx + r, hy + head_h - r * 0.8); cr.scale(1, 0.8); cr.arc(0, 0, r, 0, math.pi); cr.restore()
    cr.close_path()
    g = cairo.LinearGradient(hx, 0, hx + head_w, 0)
    g.add_color_stop_rgb(0, .1, .1, .1); g.add_color_stop_rgb(1, .04, .04, .04)
    cr.set_source(g); cr.fill_preserve()
    cr.set_source_rgb(.235, .235, .235); cr.set_line_width(max(1.5, head_w * 0.025)); cr.stroke()
    gx, gy = hx + head_w * 0.13, hy + head_h * 0.13
    gw, gh = head_w * 0.74, head_h * 0.74
    cw, ch = gw / m.cols, gh / m.rows
    d = min(cw, ch) * 0.74
    for i in range(m.n):
        col = (28, 28, 28)
        if frame and i * 3 + 2 < len(frame):
            R, G, B = frame[i * 3], frame[i * 3 + 1], frame[i * 3 + 2]
            if R + G + B > 12:
                col = (R, G, B)
        cx, cy = gx + (m.col[i] + .5) * cw, gy + (m.row[i] + .5) * ch
        if sum(col) > 60:
            src(cr, col, 70); cr.arc(cx, cy, d * 0.85, 0, 2 * math.pi); cr.fill()
        src(cr, col); cr.arc(cx, cy, d / 2, 0, 2 * math.pi); cr.fill()


class MicView(Q):
    def __init__(self, app, source=None, h=300):
        super().__init__(-1, h)
        self.app, self.source = app, source

    def paint(self, cr, w, h):
        draw_mic(cr, 0, 0, w, h, self.source() if self.source else self.app.live_frame, self.app.map)


# ------------------------------------------------------------------ Karten und Seiten
class Card(Gtk.Box):
    def __init__(self, title):
        super().__init__(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        self.title = title
        self.set_margin_start(0)
        self.props.margin = 0
        self.inner = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=12)
        self.inner.set_margin_top(58); self.inner.set_margin_bottom(20)
        self.inner.set_margin_start(22); self.inner.set_margin_end(22)
        self.pack_start(self.inner, True, True, 0)
        self.connect("draw", self._bg)
        self.rows = {}
        self.hidden = False

    def _bg(self, w, cr):
        a = self.get_allocation()
        cut(cr, .5, .5, a.width - 1, a.height - 1, 16)
        src(cr, CARD); cr.fill_preserve(); src(cr, BORDER); cr.set_line_width(1); cr.stroke()
        src(cr, ACCENT); cr.rectangle(22, 24, 3, 14); cr.fill()
        text(cr, self.title.upper(), 9, MUTED, 34, 20, a.width - 56, 22, bold=True)
        return False

    def add(self, label, ctrl, full=False, sub=None):
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL if full else Gtk.Orientation.HORIZONTAL, spacing=6 if full else 12)
        lbl = None
        if label:
            lbl = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
            l1 = Gtk.Label(label=label, xalign=0); l1.get_style_context().add_class("qcs")
            l1.set_line_wrap(True)
            lbl.pack_start(l1, False, False, 0)
            l2 = Gtk.Label(label=sub or "", xalign=0); l2.get_style_context().add_class("qcs-sub"); l2.set_line_wrap(True)
            l2.set_no_show_all(not sub); l2.set_visible(bool(sub))
            lbl.pack_start(l2, False, False, 0)
            lbl.l1, lbl.l2 = l1, l2
            box.pack_start(lbl, not full, True, 0)
        elif not full:
            box.pack_start(Gtk.Box(), True, True, 0)
        if full:
            box.pack_start(ctrl, False, False, 0)
        else:
            lbl and lbl.set_valign(Gtk.Align.CENTER)
            box.pack_end(ctrl, False, False, 0)
        self.inner.pack_start(box, False, False, 0)
        self.rows[ctrl] = (box, lbl)
        return self

    def show_row(self, ctrl, on):
        box, _ = self.rows[ctrl]
        box.set_no_show_all(not on)
        if on:
            box.show_all()
        else:
            box.hide()

    def set_label(self, ctrl, label, sub):
        _, lbl = self.rows[ctrl]
        if lbl:
            lbl.l1.set_text(label)
            lbl.l2.set_text(sub or "")
            lbl.l2.set_no_show_all(not sub)
            lbl.l2.set_visible(bool(sub))


class Header(Q):
    bg = BG

    def __init__(self, title, sub):
        super().__init__(-1, 84)
        self.title, self.sub = title, sub

    def paint(self, cr, w, h):
        text(cr, self.title.upper(), 24, TEXT, 0, 0, w, 50, bold=True, italic=True)
        text(cr, self.sub, 10, MUTED, 2, 48, w, 24)


class Page(Gtk.ScrolledWindow):
    def __init__(self):
        super().__init__()
        self.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        self.box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=18)
        for s in ("top", "bottom", "start", "end"):
            getattr(self.box, "set_margin_" + s)(36)
        self.flow = Gtk.FlowBox()
        self.flow.set_selection_mode(Gtk.SelectionMode.NONE)
        self.flow.set_min_children_per_line(1); self.flow.set_max_children_per_line(3)
        self.flow.set_column_spacing(18); self.flow.set_row_spacing(18)
        self.flow.set_homogeneous(True)
        self.flow.set_valign(Gtk.Align.START)
        self.cards = []
        self.top = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=18)
        self.box.pack_start(self.top, False, False, 0)
        self.box.pack_start(self.flow, False, False, 0)
        ev = Gtk.EventBox(); ev.get_style_context().add_class("qcs-bg")
        ev.add(self.box)
        self.add(ev)

    def add_top(self, w):
        self.top.pack_start(w, False, False, 0)

    def add_card(self, c):
        c.set_size_request(360, -1)
        c.set_valign(Gtk.Align.START)
        self.cards.append(c)
        self.flow.add(c)

    def arrange(self):
        for c in self.cards:
            child = c.get_parent()
            child.set_no_show_all(c.hidden)
            if c.hidden:
                child.hide()
            else:
                child.show_all()


class Hero(Gtk.Overlay):
    def __init__(self, app):
        super().__init__()
        self.app = app
        self.area = Q(-1, 320); self.area.bg = BG
        self.area.paint = self._paint
        self.add(self.area)
        self.chips = Segmented(["normal", "micmute", "spkmute", "volume", "call"],
                               ["Normal", "Mikro stumm", "Lautspr. stumm", "Lautstärke", "Anruf"],
                               picked=lambda k: app.preview(k), highlight=False)
        self.chips.bg = CARD
        self.chips.set_halign(Gtk.Align.START); self.chips.set_valign(Gtk.Align.START)
        self.chips.set_margin_start(310); self.chips.set_margin_top(190)
        self.chips.set_size_request(620, 36)
        self.add_overlay(self.chips)

    def tick(self):
        s = self.app.state
        k = {"Aktiv": "normal", "Mikrofon stumm": "micmute", "Lautsprecher stumm": "spkmute", "Lautstärke": "volume", "Anruf": "call"}.get(s)
        if not s.startswith("Vorschau"):
            self.chips.set_value(k)
        self.area.queue_draw()

    def _paint(self, cr, w, h):
        cut(cr, .5, .5, w - 1, h - 1, 22)
        src(cr, CARD); cr.fill_preserve()
        cr.save(); cr.clip_preserve()
        g = cairo.LinearGradient(0, 0, w * 0.55, 0)
        g.add_color_stop_rgba(0, *rgb(ACCENT, 55)); g.add_color_stop_rgba(1, *rgb(ACCENT, 0))
        cr.set_source(g); cr.paint()
        cr.set_source_rgba(1, 1, 1, 7 / 255); cr.set_line_width(1)
        for x in range(-h, w, 12):
            cr.move_to(x, h); cr.line_to(x + h, 0)
        cr.stroke()
        cr.restore()
        src(cr, BORDER); cr.set_line_width(1); cr.stroke()
        draw_mic(cr, 20, 8, 270, h - 16, self.app.live_frame, self.app.map)
        x = 310
        text(cr, "MIC CONTROL", 30, TEXT, x, 54, w - x, 56, bold=True, italic=True)
        st = "Normal" if self.app.state == "Aktiv" else self.app.state
        conn = "verbunden" if self.app.connected else "nicht verbunden"
        text(cr, "Zustand: %s  ·  Mikrofon %s" % (st, conn), 11, MUTED, x + 3, 112, w - x, 26)
        text(cr, "Zum Ausprobieren antippen – das Mikrofon zeigt den Zustand kurz an:", 9, DIM, x + 3, 160, w - x, 22)


class Sidebar(Q):
    bg = SIDE
    hand = True

    def __init__(self, app, items, glyphs, selected):
        super().__init__(260, -1)
        self.app, self.items, self.glyphs, self.on_select = app, items, glyphs, selected
        self.sel = 0

    def item_rect(self, i, w):
        return 14, 120 + i * 50, w - 28, 44

    def hit(self, x, y):
        w = self.get_allocation().width
        for i in range(len(self.items)):
            rx, ry, rw, rh = self.item_rect(i, w)
            if rx <= x < rx + rw and ry <= y < ry + rh:
                return i
        return -1

    def press(self, x, y):
        i = self.hit(x, y)
        if i >= 0 and i != self.sel:
            self.sel = i
            self.queue_draw()
            self.on_select(i)

    def paint(self, cr, w, h):
        src(cr, BORDER); cr.rectangle(w - 1, 0, 1, h); cr.fill()
        lx, ly, ls = 26, 30, 36
        cr.move_to(lx + ls / 2, ly); cr.line_to(lx + ls, ly + ls / 2); cr.line_to(lx + ls / 2, ly + ls); cr.line_to(lx, ly + ls / 2); cr.close_path()
        g = cairo.LinearGradient(lx, ly, lx + ls, ly + ls)
        g.add_color_stop_rgba(0, *rgb(ACCENT)); g.add_color_stop_rgba(1, *rgb(ACCENT_DARK))
        cr.set_source(g); cr.fill()
        cr.move_to(lx + ls / 2, ly + ls * .3); cr.line_to(lx + ls * .7, ly + ls / 2); cr.line_to(lx + ls / 2, ly + ls * .7); cr.line_to(lx + ls * .3, ly + ls / 2); cr.close_path()
        cr.set_source_rgb(1, 1, 1); cr.fill()
        text(cr, "QuadCast", 14, TEXT, 74, 26, w, 26, bold=True)
        text(cr, "S  Y  N  C", 8, ACCENT, 75, 50, w, 18, bold=True)
        hv = self.hit(self.mx, self.my) if self.hover else -1
        for i, name in enumerate(self.items):
            x, y, iw, ih = self.item_rect(i, w)
            sel = i == self.sel
            if sel or i == hv:
                cut(cr, x, y, iw, ih, 10)
                if sel:
                    g = cairo.LinearGradient(x, 0, x + iw, 0)
                    g.add_color_stop_rgba(0, *rgb(ACCENT, 70)); g.add_color_stop_rgba(1, *rgb(ACCENT, 0))
                    cr.set_source(g)
                else:
                    src(cr, (22, 22, 22))
                cr.fill()
                if sel:
                    src(cr, ACCENT); cr.rectangle(x, y + 8, 3, ih - 16); cr.fill()
            c = (255, 255, 255) if sel else MUTED
            text(cr, self.glyphs[i], 12, ACCENT if sel else c, x + 14, y, 26, ih, align="center")
            text(cr, name, 10.5, c, x + 52, y, iw - 56, ih, bold=sel)
        ok = self.app.connected
        dy = h - 104
        cut(cr, 14, dy, w - 28, 66, 10); src(cr, (24, 24, 24)); cr.fill()
        src(cr, OK if ok else ACCENT); cr.arc(32, dy + 21, 4.5, 0, 2 * math.pi); cr.fill()
        text(cr, "QuadCast 2 S", 10, TEXT, 46, dy + 10, w - 60, 22, bold=True)
        text(cr, ("verbunden · %d ms" % self.app.cfg.keepalive_ms) if ok else "nicht verbunden", 8.5, MUTED, 46, dy + 34, w - 60, 20)
        text(cr, "Version " + self.app.version + " · Linux", 8, DIM, 28, h - 30, w, 20)


class TitleBar(Q):
    bg = BG

    def __init__(self, win):
        super().__init__(-1, 44)
        self.win = win
        self.caption = ""

    def btn(self, x, w):
        if x < w - 3 * 48:
            return -1
        return 2 - int((w - x) // 48)

    def press(self, x, y):
        w = self.get_allocation().width
        if self.btn(x, w) < 0:
            ev = Gtk.get_current_event()
            if ev and ev.type == Gdk.EventType._2BUTTON_PRESS:
                self.toggle_max()
                return
            self.win.begin_move_drag(1, int(ev.x_root), int(ev.y_root), ev.time)

    def release(self, x, y):
        b = self.btn(x, self.get_allocation().width)
        if b == 0:
            self.win.iconify()
        elif b == 1:
            self.toggle_max()
        elif b == 2:
            self.win.close()

    def toggle_max(self):
        if self.win.is_maximized():
            self.win.unmaximize()
        else:
            self.win.maximize()

    def paint(self, cr, w, h):
        text(cr, self.caption, 9, DIM, 36, 0, w / 2, h)
        hv = self.btn(self.mx, w) if self.hover else -1
        for i in range(3):
            x = w - (3 - i) * 48
            if i == hv:
                src(cr, ACCENT if i == 2 else HOVER); cr.rectangle(x, 0, 48, h); cr.fill()
            c = (255, 255, 255) if i == hv else MUTED
            src(cr, c); cr.set_line_width(1.2)
            cx, cy = x + 24, h / 2
            if i == 0:
                cr.move_to(cx - 5, cy + .5); cr.line_to(cx + 5, cy + .5); cr.stroke()
            elif i == 1:
                cr.rectangle(cx - 5, cy - 5, 10, 10); cr.stroke()
            else:
                cr.move_to(cx - 5, cy - 5); cr.line_to(cx + 5, cy + 5); cr.move_to(cx + 5, cy - 5); cr.line_to(cx - 5, cy + 5); cr.stroke()


# ------------------------------------------------------------------ Effekt-Auswahl und Auslöser-Liste
class EffectPicker(Flow):
    hand = True
    CH, GAP = 34, 6

    def __init__(self, changed=None):
        super().__init__()
        self.value, self.changed = "solid", changed

    def set_value(self, v):
        if v != self.value:
            self.value = v
            self.queue_draw()

    def per(self, w):
        return max(2, int((w + self.GAP) // (118 + self.GAP)))

    def pref_h(self, w):
        per = self.per(w)
        rows = (len(E.ALL) + per - 1) // per
        return rows * self.CH + (rows - 1) * self.GAP

    def chip(self, i, w):
        per = self.per(w)
        cw = (w - (per - 1) * self.GAP) / per
        return (i % per) * (cw + self.GAP), (i // per) * (self.CH + self.GAP), cw, self.CH

    def hit(self, x, y):
        w = self.get_allocation().width
        for i in range(len(E.ALL)):
            cx, cy, cw, ch = self.chip(i, w)
            if cx <= x < cx + cw and cy <= y < cy + ch:
                return i
        return -1

    def press(self, x, y):
        i = self.hit(x, y)
        if i >= 0 and E.ALL[i].key != self.value:
            self.value = E.ALL[i].key
            self.queue_draw()
            if self.changed:
                self.changed(self.value)

    def paint(self, cr, w, h):
        hv = self.hit(self.mx, self.my) if self.hover else -1
        for i, e in enumerate(E.ALL):
            x, y, cw, ch = self.chip(i, w)
            sel = e.key == self.value
            cut(cr, x + .5, y + .5, cw - 1, ch - 1, 7)
            src(cr, ACCENT if sel else (HOVER if i == hv else FIELD)); cr.fill_preserve()
            if not sel:
                src(cr, BORDER); cr.set_line_width(1); cr.stroke()
            else:
                cr.new_path()
            text(cr, e.label, 8.5, (255, 255, 255) if sel else TEXT, x, y, cw, ch, bold=sel, align="center")


class TriggerList(Flow):
    hand = True
    RH, HH = 52, 30

    def __init__(self, app, selected):
        super().__init__()
        self.app, self.on_select = app, selected
        self.sel = "normal"

    def ids(self):
        return E.STATE_IDS + ["notify%d" % (i + 1) for i in range(len(self.app.cfg.rules))]

    def label_of(self, i):
        if i.startswith("notify"):
            return self.app.cfg.rules[int(i[6:]) - 1].name
        return E.trigger_label(i)

    def sub_of(self, i):
        if i.startswith("notify"):
            r = self.app.cfg.rules[int(i[6:]) - 1]
            return r.match or "noch nicht eingerichtet"
        return E.trigger_sub(i)

    def y(self, n):
        return n * self.RH + (self.HH * 2 if n >= len(E.STATE_IDS) else self.HH)

    def pref_h(self, w):
        return self.y(len(self.ids()))

    def hit(self, x, y):
        for n, i in enumerate(self.ids()):
            if self.y(n) <= y < self.y(n) + self.RH - 4:
                return n
        return -1

    def press(self, x, y):
        n = self.hit(x, y)
        if n >= 0:
            self.sel = self.ids()[n]
            self.queue_draw()
            self.on_select(self.sel)

    def paint(self, cr, w, h):
        hv = self.hit(self.mx, self.my) if self.hover else -1
        text(cr, "ZUSTÄNDE", 8, DIM, 0, 0, w, self.HH - 6, bold=True)
        text(cr, "EREIGNISSE", 8, DIM, 0, self.y(len(E.STATE_IDS)) - self.HH, w, self.HH - 6, bold=True)
        for n, i in enumerate(self.ids()):
            fx = self.app.cfg.get_fx(i)
            y, rh = self.y(n), self.RH - 6
            sel = i == self.sel
            cut(cr, .5, y + .5, w - 1, rh - 1, 9)
            src(cr, ACCENT if sel else (HOVER if n == hv else FIELD), 48 if sel else 255); cr.fill_preserve()
            src(cr, ACCENT if sel else BORDER); cr.set_line_width(1); cr.stroke()
            sx, sy = 12, y + rh / 2 - 11
            cut(cr, sx, sy, 22, 22, 5)
            info = E.find(fx.type) if fx else None
            if info and not info.uses_c1:
                rainbow_fill(cr, sx, sy, 22, 22)
            elif fx and info and info.uses_c2:
                g = cairo.LinearGradient(sx, sy, sx + 22, sy + 22)
                a, b = hexrgb(fx.c1), hexrgb(fx.c2)
                g.add_color_stop_rgb(0, a[0] / 255, a[1] / 255, a[2] / 255); g.add_color_stop_rgb(1, b[0] / 255, b[1] / 255, b[2] / 255)
                cr.set_source(g)
            else:
                src(cr, hexrgb(fx.c1) if fx else (0, 0, 0))
            cr.fill_preserve(); cr.set_source_rgba(1, 1, 1, 70 / 255); cr.stroke()
            on = E.is_base(i) or (fx is not None and fx.enabled)
            tx = 46
            text(cr, self.label_of(i), 10, TEXT if on else MUTED, tx, y + 5, w - tx - 56, 22, bold=sel)
            text(cr, (E.label(fx.type) if fx else "") + "  ·  " + self.sub_of(i), 8, DIM, tx, y + 25, w - tx - 56, 18)
            text(cr, "AN" if on else "AUS", 8, ACCENT if on else DIM, w - 56, y, 44, rh, bold=True, align="right")


class InfoBlock(Gtk.Label):
    def __init__(self, s):
        super().__init__(label=s, xalign=0)
        self.set_line_wrap(True)
        self.set_selectable(True)
        self.get_style_context().add_class("qcs-sub")


# ------------------------------------------------------------------ Einstellungsfenster
PAGES = ["Beleuchtung", "Effekte & Ereignisse", "Lautstärke-Anzeige", "Anrufe & Stummschaltung", "Energie & Start", "Gerät & Protokoll"]
GLYPHS = ["☀", "✦", "♪", "☎", "⏻", "⚙"]


class SettingsWindow(Gtk.Window):
    def __init__(self, app):
        super().__init__(title="QuadCastSync")
        install_css()
        self.app = app
        self.C = app.cfg
        self.get_style_context().add_class("qcs")
        self.set_decorated(False)
        self.set_default_size(1280, 820)
        self.set_icon_name("quadcast-sync")
        self.syncers = []
        self.connect("key-press-event", lambda w, e: (self.close() if e.keyval == Gdk.KEY_Escape else None, False)[1])
        root = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL)
        self.side = Sidebar(app, PAGES, GLYPHS, self.show_page)
        root.pack_start(self.side, False, False, 0)
        right = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        self.title_bar = TitleBar(self)
        right.pack_start(self.title_bar, False, False, 0)
        self.stack = Gtk.Stack()
        self.stack.set_transition_type(Gtk.StackTransitionType.CROSSFADE)
        right.pack_start(self.stack, True, True, 0)
        root.pack_start(right, True, True, 0)
        self.add(root)
        self.pages = []
        self.hero = None
        self.fx_preview = None
        self.build_light(); self.build_effects(); self.build_volume(); self.build_calls(); self.build_power(); self.build_device()
        self.sync_all()
        self._tick = 0
        GLib.timeout_add(50, self.on_tick)
        self.show_page(0)
        # Ränder zum Größe ändern, wenn nicht maximiert
        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK)
        self.connect("button-press-event", self._edge)

    def after_show(self):
        for p in self.pages:
            p.arrange()
        self.maximize()

    def _edge(self, w, ev):
        if self.is_maximized():
            return False
        W, H = self.get_size()
        g = 6
        l, r, t, b = ev.x < g, ev.x > W - g, ev.y < g, ev.y > H - g
        edge = {(1, 0, 1, 0): Gdk.WindowEdge.NORTH_WEST, (0, 1, 1, 0): Gdk.WindowEdge.NORTH_EAST,
                (1, 0, 0, 1): Gdk.WindowEdge.SOUTH_WEST, (0, 1, 0, 1): Gdk.WindowEdge.SOUTH_EAST,
                (1, 0, 0, 0): Gdk.WindowEdge.WEST, (0, 1, 0, 0): Gdk.WindowEdge.EAST,
                (0, 0, 1, 0): Gdk.WindowEdge.NORTH, (0, 0, 0, 1): Gdk.WindowEdge.SOUTH}.get((int(l), int(r), int(t), int(b)))
        if edge is not None:
            self.begin_resize_drag(edge, ev.button, int(ev.x_root), int(ev.y_root), ev.time)
            return True
        return False

    def on_tick(self):
        if not self.get_visible():
            return True
        if self.hero:
            self.hero.tick()
        if self.fx_preview and self.fx_preview.get_mapped():
            self.fx_preview.queue_draw()
        self._tick += 1
        if self._tick % 10 == 0:
            self.side.queue_draw()
            if getattr(self, "status", None):
                self.status.queue_draw()
        return True

    def sync_all(self):
        for s in self.syncers:
            s()

    def show_page(self, i):
        self.side.sel = i
        self.side.queue_draw()
        self.title_bar.caption = "EINSTELLUNGEN  /  " + PAGES[i].upper()
        self.title_bar.queue_draw()
        self.stack.set_visible_child(self.pages[i])

    # ---- Bausteine mit Bindung an die Einstellungen
    def tog(self, get, set_):
        t = Toggle(changed=set_)
        self.syncers.append(lambda: t.set_on(get()))
        return t

    def tog_cfg(self, key, attr):
        def set_(v):
            setattr(self.C, attr, v)
            self.app.save(key, "1" if v else "0")
        return self.tog(lambda: getattr(self.C, attr), set_)

    def col(self, key, attr, allow_off, preview):
        def ch(v):
            setattr(self.C, attr, v)
            self.app.save(key, "%06X" % v)
            if preview:
                self.app.preview(preview)
        cp = ColorPicker(allow_off, changed=ch)
        self.syncers.append(lambda: cp.set_value(getattr(self.C, attr)))
        return cp

    def sld(self, key, attr, lo, hi, step, fmt):
        s = Slider(lo, hi, step, fmt, changed=lambda v: setattr(self.C, attr, v), committed=lambda v: self.app.save(key, str(v)))
        self.syncers.append(lambda: s.set_value(getattr(self.C, attr)))
        return s

    def seg(self, key, attr, keys, labels):
        def ch(v):
            setattr(self.C, attr, v)
            self.app.save(key, v)
        sg = Segmented(keys, labels, changed=ch)
        self.syncers.append(lambda: sg.set_value(getattr(self.C, attr)))
        return sg

    def new_page(self):
        p = Page()
        self.pages.append(p)
        self.stack.add(p)
        return p

    # ---- Seiten
    def build_light(self):
        p = self.new_page()
        self.hero = Hero(self.app)
        p.add_top(self.hero)
        p.add_card(Card("Farben")
                   .add("Normalbetrieb", self.col("ColorNormal", "color_normal", False, "normal"), True)
                   .add("Mikrofon stumm", self.col("ColorMicMute", "color_mute", True, "micmute"), True)
                   .add("Lautsprecher stumm", self.col("ColorSpeakerMute", "color_speaker_mute", True, "spkmute"), True))
        p.add_card(Card("Helligkeit").add("Helligkeit der LEDs", self.sld("Brightness", "brightness", 5, 100, 5, lambda v: "%d %%" % v), True))
        p.add_card(Card("Standby")
                   .add("Aus bei gesperrtem PC", self.tog_cfg("OffWhenLocked", "off_when_locked"))
                   .add("Aus bei Bildschirm aus", self.tog_cfg("OffWhenDisplayOff", "off_when_display_off"), False,
                        "Im Energiesparmodus ist das Licht immer aus"))

    def cur_fx(self):
        return self.C.get_fx(self.fx_sel) or self.C.fx["normal"]

    def cur_rule(self):
        if not self.fx_sel.startswith("notify"):
            return None
        return self.C.rules[int(self.fx_sel[6:]) - 1]

    def save_fx(self):
        fx, rule = self.cur_fx(), self.cur_rule()
        if rule:
            self.app.save("Notify" + self.fx_sel[6:], rule.serialize())
            return
        if self.fx_sel == "normal":
            self.C.color_normal = fx.c1; self.app.save("ColorNormal", "%06X" % fx.c1)
        if self.fx_sel == "micmute":
            self.C.color_mute = fx.c1; self.app.save("ColorMicMute", "%06X" % fx.c1)
        if self.fx_sel == "spkmute":
            self.C.color_speaker_mute = fx.c1; self.app.save("ColorSpeakerMute", "%06X" % fx.c1)
        if self.fx_sel == "call":
            self.C.call_effect = fx.enabled; self.app.save("CallEffect", "1" if fx.enabled else "0")
        self.app.save("Fx." + self.fx_sel, fx.serialize())

    def build_effects(self):
        p = self.new_page()
        p.add_top(Header("Effekte & Ereignisse", "Jedem Zustand und Ereignis eine Farbe oder einen Effekt zuordnen."))
        self.fx_sel = "normal"
        loading = [False]
        started = time.monotonic()

        def load():
            loading[0] = True
            fx = self.cur_fx()
            info = E.find(fx.type) or E.ALL[0]
            base = E.is_base(self.fx_sel)
            enabled.set_on(base or fx.enabled)
            enabled.sensitive_ = not base
            card_fx.set_label(enabled, "Aktiv", "Grundzustand – immer aktiv" if base else
                              (E.trigger_sub(self.fx_sel) if self.fx_sel in ("meeting", "onair", "avatar") else None))
            pick.set_value(fx.type)
            c1.set_value(fx.c1); c2.set_value(fx.c2); speed.set_value(fx.speed)
            card_fx.show_row(c1, info.uses_c1)
            card_fx.show_row(c2, info.uses_c2)
            card_fx.show_row(speed, info.uses_speed)
            card_fx.set_label(c2, "Farbe 2", "Grundton zwischen den Pulsen" if fx.type in ("breathe", "heartbeat") else
                              "Farbe im heißen Kern" if fx.type == "fire" else "rechte Seite" if fx.type == "police" else None)
            rule = self.cur_rule()
            card_rule.hidden = rule is None
            if rule:
                name.set_value(rule.name); match.set_value(rule.match); dur.set_value(rule.seconds)
                focus.set_on(rule.until_focus); solid_.set_value(str(rule.solid_mode)); cue.set_on(rule.audio_cue)
            card_fx.title = "Effekt – " + lst.label_of(self.fx_sel)
            card_fx.queue_draw()
            lst.sel = self.fx_sel
            lst.queue_draw()
            p.arrange()
            loading[0] = False

        def changed():
            if loading[0]:
                return
            self.save_fx()
            lst.queue_draw()
            load()

        def sel(i):
            self.fx_sel = i
            load()

        def set_type(v):
            fx = self.cur_fx()
            fx.type = v
            info = E.find(v)
            if info and info.uses_c2 and fx.c2 == fx.c1:
                fx.c2 = E.mix(fx.c1, 0, 0.88) if v in ("breathe", "heartbeat") else 0
            changed()

        def rule_set(attr, v, save=True):
            r = self.cur_rule()
            if r is not None and not loading[0]:
                setattr(r, attr, v)
                if save:
                    changed()

        lst = TriggerList(self.app, sel)
        enabled = Toggle(changed=lambda v: (setattr(self.cur_fx(), "enabled", v), changed()))
        pick = EffectPicker(changed=set_type)
        c1 = ColorPicker(True, changed=lambda v: (setattr(self.cur_fx(), "c1", v), changed()))
        c2 = ColorPicker(True, changed=lambda v: (setattr(self.cur_fx(), "c2", v), changed()))
        speed = Slider(1, 10, 1, lambda v: "Langsam" if v <= 3 else "Mittel" if v <= 7 else "Schnell",
                       changed=lambda v: None if loading[0] else setattr(self.cur_fx(), "speed", v), committed=lambda v: changed())
        test = Button("Am Mikrofon zeigen", 1, lambda: self.app.preview_effect(self.cur_fx().clone(), 6000), 230)

        def prev_frame():
            fx = self.cur_fx()
            f = E.render(fx, (time.monotonic() - started) * 1000, self.app.map)
            b = max(25, self.C.brightness)
            return bytes(v * b // 100 for v in f) if b < 100 else f
        self.fx_preview = MicView(self.app, prev_frame, 300)

        name = Entry(lambda t: rule_set("name", t.strip()) if t.strip() else None)
        match = Entry(lambda t: rule_set("match", t.strip()))
        dur = Slider(0, 120, 2, lambda v: "bis geöffnet" if v == 0 else "%d s" % v,
                     changed=lambda v: rule_set("seconds", v, False), committed=lambda v: changed())
        focus = Toggle(changed=lambda v: rule_set("until_focus", v))
        solid_ = Segmented(["0", "1", "2", "3"], ["Aus", "Im Vordergrund", "+ Sprachchat", "Immer wenn offen"],
                           changed=lambda v: rule_set("solid_mode", int(v)))
        cue = Toggle(changed=lambda v: rule_set("audio_cue", v))
        master = self.tog_cfg("NotifyEnabled", "notify_enabled")

        card_list = Card("Auslöser").add("", lst, True)
        card_fx = (Card("Effekt").add("Aktiv", enabled).add("Effekt", pick, True).add("Farbe 1", c1, True)
                   .add("Farbe 2", c2, True).add("Geschwindigkeit", speed, True).add("", test))
        card_prev = Card("Vorschau").add("", self.fx_preview, True)
        card_rule = (Card("Benachrichtigung")
                     .add("Name", name, True)
                     .add("Erkennen an", match, True, "Programmname oder Text der Meldung, durch Komma getrennt")
                     .add("Dauer", dur, True)
                     .add("Stoppen, sobald das Programm geöffnet wird", focus)
                     .add("Einfarbig in Farbe 1 leuchten", solid_, True,
                          "z. B. während du mit Claude chattest – auch im Hintergrund per Sprachchat oder immer, wenn das Programm läuft")
                     .add("Auf kurzen Signalton reagieren", cue, False, "Erkennt „fertig“ am Ton des Programms im Hintergrund")
                     .add("Ereignisse überhaupt erkennen", master, False, "Benachrichtigungen des Systems"))
        card_help = Card("Von außen auslösen").add("", InfoBlock(
            "Andere Programme (z. B. Claude-Code-Hooks, Skripte, die Avatar-App) können Effekte starten:\n\n"
            "quadcast-sync event claude\nquadcast-sync effect breathe FF8800 000000 5 10\n"
            "quadcast-sync avatar on | off\nquadcast-sync stop"), True)
        for c in (card_list, card_fx, card_prev, card_rule, card_help):
            p.add_card(c)
        p.flow.set_homogeneous(False)
        self.syncers.append(load)

    def build_volume(self):
        p = self.new_page()
        p.add_top(Header("Lautstärke-Anzeige", "Ändert sich die Lautsprecher-Lautstärke, zeigt das Mikrofon kurz einen Balken."))
        p.add_card(Card("Balkenfarbe")
                   .add("Farbe", self.seg("VolumeColorMode", "volume_color_mode", ["current", "red", "blue", "white", "custom"],
                                          ["Aktuell", "Rot", "Blau", "Weiß", "Eigene"]), True, "„Aktuell“ = Farbe des momentanen Zustands")
                   .add("Eigene Farbe", self.col("ColorVolume", "color_volume", False, "volume"), True)
                   .add("Hintergrund", self.col("ColorVolumeBg", "color_volume_bg", True, "volume"), True))
        p.add_card(Card("Anzeige")
                   .add("Anzeigedauer", self.sld("VolumeShowMs", "volume_show_ms", 500, 5000, 100, lambda v: "%.1f s" % (v / 1000)), True)
                   .add("Balken von oben füllen", self.tog_cfg("VolumeFlipY", "volume_flip_y"))
                   .add("", Button("Jetzt testen", 1, lambda: self.app.preview("volume"), 180)))

    def build_calls(self):
        p = self.new_page()
        p.add_top(Header("Anrufe & Stummschaltung", "Stummschaltung abgleichen und bei Anrufen bunt blinken."))
        p.add_card(Card("Stummschaltung")
                   .add("Tap-to-Mute im System übernehmen", self.tog_cfg("SyncWindowsMute", "sync_mute"))
                   .add("Mute-Taste auswerten", self.seg("TelephonyMode", "telephony_mode", ["auto", "toggle", "state", "off"],
                                                       ["Auto", "Umschalten", "Zustand", "Aus"]), True,
                        "Nur ändern, wenn Tap-to-Mute nicht richtig erkannt wird"))

        def apps_commit(t):
            self.C.call_apps = [q.strip().lower() for q in t.split(",") if q.strip()]
            self.app.save("CallApps", ",".join(self.C.call_apps))
        apps = Entry(apps_commit)
        self.syncers.append(lambda: apps.set_value(", ".join(self.C.call_apps)))
        p.add_card(Card("Anrufe")
                   .add("Bunt blinken bei Anruf", self.tog_cfg("CallEffect", "call_effect"))
                   .add("Programme", apps, True, "Teil des Programmnamens, durch Komma getrennt")
                   .add("", Button("Effekt testen", 1, lambda: self.app.preview("call"), 180)))

    def build_power(self):
        p = self.new_page()
        p.add_top(Header("Energie & Start", "Wann das Licht ausgeht und ob QuadCastSync beim Anmelden startet."))
        p.add_card(Card("Start").add("Beim Anmelden starten", self.tog(lambda: self.app.autostart, lambda v: setattr(self.app, "autostart", v))))
        p.add_card(Card("Licht aus")
                   .add("Bei gesperrtem PC", self.tog_cfg("OffWhenLocked", "off_when_locked"))
                   .add("Bei ausgeschaltetem Bildschirm", self.tog_cfg("OffWhenDisplayOff", "off_when_display_off"))
                   .add("Energiesparmodus, Herunterfahren", InfoText("immer aus")))

    def build_device(self):
        p = self.new_page()
        p.add_top(Header("Gerät & Protokoll", "Verbindung zum Mikrofon und Fehlersuche."))
        self.status = StatusPill(self.app)

        def mic_commit(t):
            self.C.mic_name = t.strip()
            self.app.save("MicName", self.C.mic_name)
        mic = Entry(mic_commit)
        self.syncers.append(lambda: mic.set_value(self.C.mic_name))
        p.add_card(Card("Gerät")
                   .add("Status", self.status)
                   .add("Name des Mikrofons im System", mic, True, "Teil des Gerätenamens, Standard: QuadCast")
                   .add("Licht auffrischen alle", self.sld("KeepAliveMs", "keepalive_ms", 150, 600, 50, lambda v: "%d ms" % v), True,
                        "Kürzer = kein kurzes Bunt zwischendurch (Standard 300 ms)")
                   .add("", Button("Neu verbinden", 0, self.app.reconnect, 200)))
        p.add_card(Card("Protokoll")
                   .add("Ausführliches Protokoll", self.tog_cfg("Log", "enable_log"), False, "Wichtige Ereignisse werden immer protokolliert")
                   .add("", Button("Protokoll öffnen", 0, self.app.open_log, 220))
                   .add("", Button("Einstellungsdatei öffnen", 0, self.app.open_ini, 260)))
        p.add_card(Card("Über")
                   .add("QuadCastSync", InfoText("Version " + self.app.version))
                   .add("", Button("QuadCastSync beenden", 2, self.app.quit, 260)))


# ------------------------------------------------------------------ Schnellmenü
class Tile(Q):
    hand = True

    def __init__(self, glyph, label, is_on, click):
        super().__init__(110, 76)
        self.glyph, self.label, self.is_on, self.click = glyph, label, is_on, click

    def release(self, x, y):
        self.click()
        self.queue_draw()

    def paint(self, cr, w, h):
        on = self.is_on()
        cut(cr, .5, .5, w - 1, h - 1, 10)
        if on:
            g = cairo.LinearGradient(0, 0, w, h)
            g.add_color_stop_rgba(0, *rgb((255, 70, 95) if self.hover else ACCENT)); g.add_color_stop_rgba(1, *rgb(ACCENT_DARK))
            cr.set_source(g); cr.fill()
        else:
            src(cr, HOVER if self.hover else (31, 31, 31)); cr.fill_preserve(); src(cr, BORDER); cr.set_line_width(1); cr.stroke()
        c = (255, 255, 255) if on else TEXT
        text(cr, self.glyph, 13, c, 12, 8, 30, 26)
        text(cr, self.label(), 9, c, 12, h - 30, w - 16, 22, bold=True)


class Flyout(Gtk.Window):
    W = 392

    def __init__(self, app):
        super().__init__(type=Gtk.WindowType.TOPLEVEL)
        install_css()
        self.app = app
        C = app.cfg
        self.set_title("QuadCastSync Schnellmenü")   # daran erkennt RAIDPool OS das Fenster und rückt es über das Symbol
        self.set_decorated(False)
        self.set_skip_taskbar_hint(True)
        self.set_skip_pager_hint(True)
        self.set_keep_above(True)
        # Unter Wayland braucht ein Popup ein Elternfenster, das es hier nicht gibt
        wayland = "Wayland" in type(Gdk.Display.get_default()).__name__
        self.set_type_hint(Gdk.WindowTypeHint.UTILITY if wayland else Gdk.WindowTypeHint.POPUP_MENU)
        self.set_resizable(False)
        self.get_style_context().add_class("qcs")
        self.shown_at = 0
        self.connect("focus-out-event", lambda *_: (self.hide() if time.monotonic() - self.shown_at > 0.3 else None, False)[1])
        self.connect("key-press-event", lambda w, e: (self.hide() if e.keyval == Gdk.KEY_Escape else None, False)[1])

        lay = Gtk.Fixed()
        self.area = Q(self.W, 10); self.area.bg = CARD; self.area.paint = self._paint
        lay.put(self.area, 0, 0)
        pad = 18
        self.mic = MicView(app, None, 92); self.mic.set_size_request(64, 92)
        lay.put(self.mic, pad - 6, pad - 4)
        gear = Button("", 0, self.settings, 40, "⚙"); gear.set_size_request(40, 40)
        lay.put(gear, self.W - pad - 40, pad)
        y = pad + 98
        gap, tw, th = 10, (self.W - 2 * pad - 20) // 3, 76

        def flip(key, attr):
            v = not getattr(C, attr)
            setattr(C, attr, v)
            app.save(key, "1" if v else "0")
            return v
        self.tiles = [
            Tile("🎙", lambda: "Mikro stumm" if app.mic_muted else "Mikro an", lambda: not app.mic_muted, app.toggle_mic_mute),
            Tile("⇄", lambda: "Tap-to-Mute", lambda: C.sync_mute, lambda: flip("SyncWindowsMute", "sync_mute")),
            Tile("☎", lambda: "Anruf-Effekt", lambda: C.call_effect, lambda: flip("CallEffect", "call_effect")),
            Tile("🔒", lambda: "Aus bei Sperre", lambda: C.off_when_locked, lambda: flip("OffWhenLocked", "off_when_locked")),
            Tile("⏻", lambda: "Autostart", lambda: app.autostart, lambda: setattr(app, "autostart", not app.autostart)),
            Tile("✦", lambda: "Ereignisse", lambda: C.notify_enabled,
                 lambda: (flip("NotifyEnabled", "notify_enabled") or app.stop_effect())),
        ]
        for i, t in enumerate(self.tiles):
            t.set_size_request(tw, th)
            lay.put(t, pad + (i % 3) * (tw + gap), y + (i // 3) * (th + gap))
        y += 2 * th + gap + 20
        sun = InfoText("☀"); sun.set_size_request(26, 30); sun.s = "☀"
        lay.put(sun, pad, y)
        self.bright = Slider(5, 100, 5, lambda v: "%d %%" % v, changed=lambda v: setattr(C, "brightness", v),
                             committed=lambda v: app.save("Brightness", str(v)))
        self.bright.set_size_request(self.W - 2 * pad - 32, 30)
        lay.put(self.bright, pad + 32, y)
        y += 44

        def col(v):
            C.color_normal = v
            app.save("ColorNormal", "%06X" % v)
            app.preview("normal")
        self.color = ColorPicker(False, [0xFF0000, 0xFF5A00, 0x00E05A, 0x00D5FF, 0x0050FF, 0x8A2BFF, 0xFFFFFF], col)
        self.color.set_size_request(self.W - 2 * pad, 30)
        lay.put(self.color, pad, y)
        y += 52
        bw = 44
        b1 = Button("Einstellungen", 1, self.settings, self.W - 2 * pad - 2 * (bw + gap), "⚙")
        b2 = Button("", 0, app.reconnect, bw, "⟳")
        b3 = Button("", 2, self.quit, bw, "⏻")
        lay.put(b1, pad, y); lay.put(b2, self.W - pad - 2 * bw - gap, y); lay.put(b3, self.W - pad - bw, y)
        for b in (b1, b2, b3):
            b.set_size_request(b.get_size_request()[0], 40)
        y += 40 + pad
        self.H = y
        self.area.set_size_request(self.W, y)
        self.set_size_request(self.W, y)
        self.add(lay)
        self.connect("realize", self._shape)
        GLib.timeout_add(50, self._tick)

    def _shape(self, *_):
        # kantige Ecken wie im Einstellungsfenster
        k = 18
        s = cairo.ImageSurface(cairo.FORMAT_A1, self.W, self.H)
        cr = cairo.Context(s)
        cut(cr, 0, 0, self.W, self.H, k)
        cr.set_source_rgba(1, 1, 1, 1); cr.fill()
        try:
            self.shape_combine_region(Gdk.cairo_region_create_from_surface(s))
        except Exception:
            pass

    def _tick(self):
        if self.get_visible():
            self.mic.queue_draw()
            self.area.queue_draw()
            for t in self.tiles:
                t.queue_draw()
        return True

    def _paint(self, cr, w, h):
        g = cairo.LinearGradient(0, 0, w, 0)
        g.add_color_stop_rgba(0, *rgb(ACCENT)); g.add_color_stop_rgba(1, *rgb(ACCENT, 0))
        cr.set_source(g); cr.rectangle(0, 0, w, 3); cr.fill()
        cut(cr, .5, .5, w - 1, h - 1, 18); src(cr, BORDER); cr.set_line_width(1); cr.stroke()
        x = 84
        text(cr, "QuadCast 2 S", 13, TEXT, x, 22, w - x - 70, 26, bold=True)
        ok = self.app.connected
        src(cr, OK if ok else ACCENT); cr.arc(x + 5, 60, 4, 0, 2 * math.pi); cr.fill()
        st = "Normal" if self.app.state == "Aktiv" else self.app.state
        text(cr, ("Verbunden" if ok else "Nicht verbunden") + "  ·  " + st, 9, MUTED, x + 14, 49, w - x - 80, 22)

    def settings(self):
        self.hide()
        self.app.open_settings()

    def quit(self):
        self.hide()
        self.app.quit()

    def toggle(self):
        if self.get_visible():
            self.hide()
            return
        self.bright.set_value(self.app.cfg.brightness)
        self.color.set_value(self.app.cfg.color_normal)
        disp = Gdk.Display.get_default()
        seat = disp.get_default_seat()
        _, px, py = seat.get_pointer().get_position()
        mon = disp.get_monitor_at_point(px, py)
        wa = mon.get_workarea()
        x = wa.x + wa.width - self.W - 12
        y = wa.y + wa.height - self.H - 12
        if py < wa.y + wa.height / 2:   # Leiste oben (GNOME): unter die Leiste
            y = wa.y + 12
        self.move(x, y)
        self.shown_at = time.monotonic()
        self.show_all()
        self.present()


# ------------------------------------------------------------------ Tray-Symbol
def state_color(app, state):
    if state.startswith("Standby"):
        return 0x000000
    if state == "Mikrofon stumm":
        return app.cfg.color_mute
    if state == "Lautsprecher stumm":
        return app.cfg.color_speaker_mute
    if state == "Anruf":
        return 0xFF00C8
    if state.startswith("Benachrichtigung") and app.active_rule:
        return app.active_rule.fx.c1
    if state == "Gespräch mit Avatar":
        return app.cfg.fx["avatar"].c1
    if state == "Lautstärke":
        return 0x00BFFF
    return app.cfg.color_normal


def make_icon(color, path, size=64):
    s = cairo.ImageSurface(cairo.FORMAT_ARGB32, size, size)
    cr = cairo.Context(s)
    u = size / 16
    r, g, b = hexrgb(color)
    dark = r + g + b < 90
    hx, hy, hw, hh = 4.5 * u, 0.5 * u, 7 * u, 10.5 * u
    rad = hw / 2
    cr.new_path()
    cr.arc(hx + rad, hy + rad, rad, math.pi, 0)
    cr.arc(hx + rad, hy + hh - rad, rad, 0, math.pi)
    cr.close_path()
    if dark:
        cr.set_source_rgb(.18, .18, .18)
    else:
        cr.set_source_rgb(r / 255, g / 255, b / 255)
    cr.fill_preserve()
    cr.set_source_rgb(*((.6, .6, .6) if dark else (.16, .16, .16))); cr.set_line_width(u); cr.stroke()
    if dark:
        cr.set_source_rgb(1, 31 / 255, 61 / 255); cr.set_line_width(1.6 * u)
        cr.move_to(3 * u, 12 * u); cr.line_to(13 * u, 1.5 * u); cr.stroke()
    cr.set_source_rgb(.6, .6, .6); cr.set_line_width(1.4 * u)
    cr.move_to(8 * u, 11 * u); cr.line_to(8 * u, 14 * u); cr.move_to(5 * u, 15 * u); cr.line_to(11 * u, 15 * u); cr.stroke()
    s.write_to_png(path)


class Tray:
    def __init__(self, app):
        self.app = app
        os.makedirs(os.path.join(CACHE_DIR, "icons"), exist_ok=True)
        self.ind = None
        self.icon_path = None
        self.status_item = Gtk.MenuItem(label="QuadCastSync")
        self.status_item.set_sensitive(False)
        menu = Gtk.Menu()
        for label, fn in (("Schnellmenü …", app.show_flyout), ("Einstellungen …", app.open_settings)):
            it = Gtk.MenuItem(label=label); it.connect("activate", lambda *_ , f=fn: f()); menu.append(it)
        menu.append(Gtk.SeparatorMenuItem())
        menu.append(self.status_item)
        mute = Gtk.MenuItem(label="Mikrofon stumm / an"); mute.connect("activate", lambda *_: app.toggle_mic_mute()); menu.append(mute)
        rec = Gtk.MenuItem(label="Mikrofon neu verbinden"); rec.connect("activate", lambda *_: app.reconnect()); menu.append(rec)
        lg = Gtk.MenuItem(label="Protokoll öffnen"); lg.connect("activate", lambda *_: app.open_log()); menu.append(lg)
        menu.append(Gtk.SeparatorMenuItem())
        q = Gtk.MenuItem(label="Beenden"); q.connect("activate", lambda *_: app.quit()); menu.append(q)
        menu.show_all()
        self.menu = menu
        path = self._icon(0x808080)
        try:
            gi.require_version("AyatanaAppIndicator3", "0.1")
            from gi.repository import AyatanaAppIndicator3 as AI
        except (ValueError, ImportError):
            try:
                gi.require_version("AppIndicator3", "0.1")
                from gi.repository import AppIndicator3 as AI
            except (ValueError, ImportError):
                AI = None
        if AI:
            self.ind = AI.Indicator.new("quadcast-sync", path, AI.IndicatorCategory.HARDWARE)
            self.ind.set_status(AI.IndicatorStatus.ACTIVE)
            self.ind.set_menu(menu)
            self.ind.set_title("QuadCastSync")
            self.ind.set_secondary_activate_target(menu.get_children()[0])  # Mittelklick: Schnellmenü
        else:
            self.si = Gtk.StatusIcon.new_from_file(path)
            self.si.connect("activate", lambda *_: app.open_settings())
            self.si.connect("popup-menu", lambda *_: app.show_flyout())

    def _icon(self, color):
        p = os.path.join(CACHE_DIR, "icons", "mic-%06X.png" % color)
        if not os.path.exists(p):
            make_icon(color, p)
        return p

    def update(self, state):
        c = state_color(self.app, state)
        p = self._icon(c)
        if p == self.icon_path:
            pass
        self.icon_path = p
        if self.ind:
            self.ind.set_icon_full(p, "QuadCastSync")
        elif getattr(self, "si", None):
            self.si.set_from_file(p)
        conn = "" if self.app.connected else " – Mikrofon nicht verbunden"
        self.status_item.set_label("Status: " + state + conn)

    def notify(self, msg):
        try:
            import subprocess
            subprocess.Popen(["notify-send", "-a", "QuadCastSync", "QuadCastSync", msg])
        except Exception:
            pass
