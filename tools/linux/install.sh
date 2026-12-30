#!/bin/bash
# Excalibur Reimagined (Linux) kurulumu. Kullanım: sudo bash install.sh
set -e
APP=excalibur-reimagined
DIR=/opt/$APP
HERE="$(cd "$(dirname "$0")" && pwd)"
VERSION="0.2.3"
if [ -f "$HERE/VERSION" ]; then VERSION="$(tr -d '[:space:]' < "$HERE/VERSION")"; fi

if [ "$(id -u)" -ne 0 ]; then echo "Bu betik yönetici yetkisi ister: sudo bash install.sh"; exit 1; fi
if [ ! -f "$HERE/$APP" ]; then echo "$APP dosyası bu klasörde yok; paketi açtığınız klasörden çalıştırın."; exit 1; fi

echo "== Dosyalar: $DIR"
mkdir -p "$DIR" /var/lib/$APP /var/log/$APP
install -m 755 "$HERE/$APP" "$DIR/$APP"
install -m 755 "$HERE/uninstall.sh" "$DIR/uninstall.sh"
ln -sf "$DIR/$APP" /usr/local/bin/$APP
# Kısa yol: yalnız başka bir şeye ait değilse.
if ! command -v exr >/dev/null 2>&1 || [ "$(readlink -f "$(command -v exr)")" = "$DIR/$APP" ]; then ln -sf "$DIR/$APP" /usr/local/bin/exr; fi

echo "== Masaüstü kısayolu"
mkdir -p /usr/share/pixmaps /usr/share/applications
"$DIR/$APP" --extract-icon /usr/share/pixmaps/$APP.png 2>/dev/null || true
cat > /usr/share/applications/$APP.desktop <<DESKTOP
[Desktop Entry]
Type=Application
Name=Excalibur Reimagined
Comment=Casper Excalibur fan kontrolü, güç modu ve klavye aydınlatması
Exec=/usr/local/bin/$APP gui
Icon=$APP
Terminal=false
Categories=System;Settings;HardwareSettings;
Keywords=Excalibur;Casper;Fan;Power;RGB;
StartupWMClass=excalibur-reimagined
DESKTOP
chmod 644 /usr/share/applications/$APP.desktop

SB=no
if [ -f /sys/kernel/security/lockdown ] && ! grep -q "\[none\]" /sys/kernel/security/lockdown; then SB=yes; fi

MOD_LOADED=no
if [ -d "$HERE/excalibur-ec" ]; then
  echo "== Çekirdek modülü (excalibur_ec)"
  KVER="$(uname -r)"
  BUILT=no
  if command -v dkms >/dev/null 2>&1; then
    MOD_SRC="/usr/src/excalibur-ec-$VERSION"
    mkdir -p "$MOD_SRC"
    install -m 644 "$HERE/excalibur-ec/excalibur_ec.c" "$HERE/excalibur-ec/excalibur_ec.h" "$HERE/excalibur-ec/Makefile" "$MOD_SRC/"
    sed "s/@VERSION@/$VERSION/g" "$HERE/excalibur-ec/dkms.conf" > "$MOD_SRC/dkms.conf"
    dkms remove -m excalibur-ec -v "$VERSION" --all >/dev/null 2>&1 || true
    dkms add -m excalibur-ec -v "$VERSION" >/dev/null 2>&1 || true
    if dkms install -m excalibur-ec -v "$VERSION"; then BUILT=yes; fi
  elif [ -d "/lib/modules/$KVER/build" ]; then
    TMPMOD="$(mktemp -d)"
    cp "$HERE/excalibur-ec/excalibur_ec.c" "$HERE/excalibur-ec/excalibur_ec.h" "$HERE/excalibur-ec/Makefile" "$TMPMOD/"
    if make -C "$TMPMOD" KVER="$KVER"; then
      mkdir -p "/lib/modules/$KVER/extra"
      install -m 644 "$TMPMOD/excalibur_ec.ko" "/lib/modules/$KVER/extra/excalibur_ec.ko"
      depmod -a "$KVER"
      BUILT=yes
    fi
    rm -rf "$TMPMOD"
  else
    echo "UYARI: çekirdek başlıkları bulunamadı (/lib/modules/$KVER/build)."
  fi

  if [ "$BUILT" = yes ]; then
    modprobe -r excalibur_ec 2>/dev/null || true
    if modprobe excalibur_ec 2>/dev/null; then
      MOD_LOADED=yes
      echo "excalibur_ec yüklendi."
    elif [ "$SB" = yes ] && command -v mokutil >/dev/null 2>&1; then
      CERT=/var/lib/dkms/mok.pub
      [ -f "$CERT" ] || CERT=/etc/pki/akmods/certs/public_key.der
      [ -f "$CERT" ] || CERT=/var/lib/shim-signed/mok/MOK.der
      echo "!! Secure Boot açık: modülün imza anahtarını bir kez onaylayın: sudo mokutil --import $CERT"
      echo "   Yeniden başlatınca mavi ekranda Enroll MOK > Continue > Yes seçip belirlediğiniz parolayı yazın."
    else
      echo "UYARI: excalibur_ec yüklenemedi ('journalctl -k | grep -i excalibur' ile kontrol edin)."
    fi
  fi
fi

if [ "$MOD_LOADED" != yes ]; then
  if modinfo ec_sys >/dev/null 2>&1; then
    echo "== EC erişimi (ec_sys, yazma açık)"
    echo "options ec_sys write_support=1" > /etc/modprobe.d/$APP.conf
    echo "ec_sys" > /etc/modules-load.d/$APP.conf
    modprobe -r ec_sys 2>/dev/null || true
    modprobe ec_sys write_support=1 || echo "UYARI: ec_sys yüklenemedi."
    mountpoint -q /sys/kernel/debug || mount -t debugfs none /sys/kernel/debug || true
  else
    echo "UYARI: Ne excalibur_ec ne de ec_sys yüklenebildi. Fedora'da ec_sys çekirdekte yoktur; dkms ve kernel-devel kurup betiği yeniden çalıştırın."
  fi
fi

echo "== Servis"
cat > /etc/systemd/system/$APP.service <<UNIT
[Unit]
Description=Excalibur Reimagined fan control
After=systemd-modules-load.service

[Service]
ExecStart=$DIR/$APP service
# Servis durunca ya da çökünce fanlar dizüstünün kendi ayarına döner.
ExecStopPost=$DIR/$APP release
Restart=always
RestartSec=3

[Install]
WantedBy=multi-user.target
UNIT
mkdir -p /usr/lib/systemd/system-sleep
cat > /usr/lib/systemd/system-sleep/$APP <<'HOOK'
#!/bin/sh
# Uykudan önce fanlar dizüstüne bırakılır, uyanınca fan kontrolü yeniden başlar.
case "$1" in
  pre)  /usr/local/bin/excalibur-reimagined sleep pre ;;
  post) /usr/local/bin/excalibur-reimagined sleep post ;;
esac
HOOK
chmod 755 /usr/lib/systemd/system-sleep/$APP
systemctl daemon-reload
systemctl enable --now $APP.service
sleep 3

echo
if [ "$SB" = yes ] && [ ! -e /dev/excalibur_ec ]; then
  echo "!! Secure Boot açık: Linux bu modda EC'ye yazmaya izin vermiyor. Modül anahtarını onaylayın veya BIOS'ta (açılışta F2 > Security) Secure Boot'u kapatın."
fi
$APP status || true
echo
echo "Kuruldu. Uygulama menüsünden 'Excalibur Reimagined' olarak veya terminalden 'exr gui' / 'exr status' ile açabilirsiniz."
echo "Kaldırmak için: sudo $DIR/uninstall.sh"
