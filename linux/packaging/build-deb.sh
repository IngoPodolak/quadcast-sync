#!/bin/sh
# Baut quadcast-sync_<version>_all.deb – Aufruf: packaging/build-deb.sh <version> <ausgabeordner>
set -e
VER="$1"; OUT="${2:-dist}"
HERE="$(cd "$(dirname "$0")/.." && pwd)"
ROOT="$(mktemp -d)"
mkdir -p "$ROOT/DEBIAN" "$ROOT/usr/lib/quadcast-sync" "$ROOT/usr/bin" "$ROOT/usr/lib/udev/rules.d" \
         "$ROOT/usr/share/applications" "$ROOT/usr/share/icons/hicolor/256x256/apps" "$ROOT/usr/share/doc/quadcast-sync"
cp -r "$HERE/quadcast_sync" "$ROOT/usr/lib/quadcast-sync/"
find "$ROOT/usr/lib/quadcast-sync" -name '__pycache__' -prune -exec rm -rf {} +
echo "VERSION = \"$VER\"" > "$ROOT/usr/lib/quadcast-sync/quadcast_sync/_version.py"
install -m 755 "$HERE/packaging/quadcast-sync" "$ROOT/usr/bin/quadcast-sync"
install -m 644 "$HERE/packaging/70-quadcast-sync.rules" "$ROOT/usr/lib/udev/rules.d/"
install -m 644 "$HERE/packaging/quadcast-sync.desktop" "$ROOT/usr/share/applications/"
install -m 644 "$HERE/packaging/quadcast-sync.png" "$ROOT/usr/share/icons/hicolor/256x256/apps/quadcast-sync.png"
install -m 644 "$HERE/README.md" "$ROOT/usr/share/doc/quadcast-sync/README.md"
cat > "$ROOT/DEBIAN/control" <<CTL
Package: quadcast-sync
Version: $VER
Section: sound
Priority: optional
Architecture: all
Maintainer: Ingo Podolak <IngoPodolak@users.noreply.github.com>
Depends: python3 (>= 3.8), python3-gi, python3-gi-cairo, gir1.2-gtk-3.0, gir1.2-ayatanaappindicator3-0.1 | gir1.2-appindicator3-0.1, pulseaudio-utils, dbus-bin | dbus, x11-utils, libnotify-bin, xdg-utils
Recommends: gnome-shell-extension-appindicator
Homepage: https://github.com/IngoPodolak/quadcast-sync
Description: Licht und Stummschaltung des HyperX QuadCast 2 S
 Tray-Programm für das HyperX QuadCast 2 S: Tap-to-Mute im System übernehmen,
 Licht je Zustand (normal, stumm, Lautsprecher stumm, Anruf, Benachrichtigungen),
 Lautstärke-Anzeige und anpassbare Effekte.
CTL
cat > "$ROOT/DEBIAN/postinst" <<'PST'
#!/bin/sh
set -e
if command -v udevadm >/dev/null 2>&1; then
  udevadm control --reload-rules || true
  udevadm trigger --subsystem-match=hidraw --action=change || true
fi
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q /usr/share/icons/hicolor || true
exit 0
PST
chmod 755 "$ROOT/DEBIAN/postinst"
mkdir -p "$OUT"
dpkg-deb --root-owner-group --build "$ROOT" "$OUT/quadcast-sync_${VER}_all.deb"
rm -rf "$ROOT"
