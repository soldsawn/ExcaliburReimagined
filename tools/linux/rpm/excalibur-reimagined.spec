%global app excalibur-reimagined
%global debug_package %{nil}
%global __strip /bin/true
%global __os_install_post %{nil}
%global _build_id_links none

Name:           excalibur-reimagined
Version:        %{exr_version}
Release:        1%{?dist}
Summary:        Casper Excalibur fan, guc modu ve klavye isigi kontrolu
License:        MIT AND (GPL-2.0-only OR MIT)
URL:            https://github.com/soldsawn/ExcaliburReimagined
Source0:        %{name}-%{version}.tar.gz

ExclusiveArch:  x86_64
AutoReqProv:    no

Requires:       dkms
Requires:       gcc
Requires:       make
Requires:       libX11
Requires:       libICE
Requires:       libSM
Requires:       fontconfig
Requires:       freetype
Requires:       libXcursor
Requires:       libXi
Requires:       libXrandr
Requires:       libXext
Requires:       systemd
Requires:       util-linux
Requires:       mokutil
Recommends:     kernel-devel

%description
Casper Excalibur dizustuleri icin fan profilleri, guvenlik kurallari,
guc modlari, islemci/ekran karti watt sinirlari, uc bolgeli klavye isigi,
pil durumu ve sicaklik gecmisi. Arka plan hizmeti, pencereli arayuz ve
komut satiri (exr). Fedora icin excalibur_ec cekirdek modulunu DKMS ile
kurar (ec_sys gerektirmez, Secure Boot'ta MOK imzasiyla calisir).

%prep
%setup -q

%build
# Binary is pre-published self-contained; kernel module is built by DKMS in %post.

%install
rm -rf %{buildroot}

install -D -m 0755 %{app} %{buildroot}/opt/%{app}/%{app}
install -D -m 0644 BENI-OKU.txt %{buildroot}%{_docdir}/%{app}/BENI-OKU.txt

mkdir -p %{buildroot}%{_bindir}
ln -s /opt/%{app}/%{app} %{buildroot}%{_bindir}/%{app}

install -D -m 0644 %{app}.service %{buildroot}%{_unitdir}/%{app}.service
install -D -m 0755 sleep-hook %{buildroot}%{_prefix}/lib/systemd/system-sleep/%{app}
install -D -m 0644 %{app}.desktop %{buildroot}%{_datadir}/applications/%{app}.desktop

mkdir -p %{buildroot}%{_datadir}/icons/hicolor/256x256/apps
./%{app} --extract-icon %{buildroot}%{_datadir}/icons/hicolor/256x256/apps/%{app}.png

install -d -m 0755 %{buildroot}/var/lib/%{app}
install -d -m 0755 %{buildroot}/var/log/%{app}

# DKMS source for the excalibur_ec kernel module
MOD=%{buildroot}/usr/src/excalibur-ec-%{version}
install -d -m 0755 "$MOD"
install -m 0644 excalibur-ec/excalibur_ec.c excalibur-ec/excalibur_ec.h excalibur-ec/Makefile "$MOD/"
sed "s/@VERSION@/%{version}/g" excalibur-ec/dkms.conf > "$MOD/dkms.conf"

%pre
# Clean up an earlier tar.gz install.sh installation so the two never run side by side.
if [ -f /etc/systemd/system/%{app}.service ]; then
  systemctl disable --now %{app}.service >/dev/null 2>&1 || true
  rm -f /etc/systemd/system/%{app}.service
  if [ "$(readlink -f /usr/local/bin/exr 2>/dev/null)" = "/opt/%{app}/%{app}" ]; then
    rm -f /usr/local/bin/exr
  fi
  rm -f /usr/local/bin/%{app} /usr/share/pixmaps/%{app}.png /opt/%{app}/uninstall.sh
  systemctl daemon-reload >/dev/null 2>&1 || true
fi

%post
mkdir -p /var/lib/%{app} /var/log/%{app}

# Short name exr: only when nothing else owns it.
if ! command -v exr >/dev/null 2>&1; then
  ln -sf /opt/%{app}/%{app} /usr/bin/exr
fi

SB=no
if [ -f /sys/kernel/security/lockdown ] && ! grep -q "\[none\]" /sys/kernel/security/lockdown; then
  SB=yes
fi
if [ "$SB" = yes ]; then
  FALLBACK="Secure Boot acikken fan kontrolu yalniz excalibur_ec moduluyle calisir."
else
  FALLBACK="Fan kontrolu baslatilamadi."
fi

if command -v dkms >/dev/null 2>&1; then
  # Every registered version goes first: an earlier package's source leaves with it, and a reinstall builds again.
  for ver in $(dkms status -m excalibur-ec 2>/dev/null | sed -n 's|^excalibur-ec/\([^,:]*\).*|\1|p' | sort -u); do
    dkms remove -m excalibur-ec -v "$ver" --all >/dev/null 2>&1 || true
  done
  dkms add -m excalibur-ec -v %{version} >/dev/null 2>&1 || true
  if [ "$SB" = yes ]; then
    dkms install -m excalibur-ec -v %{version} && BUILT=yes || BUILT=no
  else
    dkms install -m excalibur-ec -v %{version} >/dev/null 2>&1 && BUILT=yes || BUILT=no
  fi
  if [ "$BUILT" = yes ]; then
    modprobe -r excalibur_ec 2>/dev/null || true
    if ! modprobe excalibur_ec 2>/dev/null; then
      if [ "$SB" = yes ] && command -v mokutil >/dev/null 2>&1; then
        CERT=/var/lib/dkms/mok.pub
        [ -f "$CERT" ] || CERT=/etc/pki/akmods/certs/public_key.der
        KEY=$(mokutil --test-key "$CERT" 2>&1 || true)
        case "$KEY" in
          *"already enrolled"*)
            echo "UYARI: excalibur_ec modulu yuklenemedi ('journalctl -k | grep -i excalibur' ile bakin). $FALLBACK" ;;
          *"enrollment request"*)
            echo "!! Modulun anahtari onay bekliyor. Bilgisayari yeniden baslatin; acilista cikan mavi ekranda"
            echo "   Enroll MOK > Continue > Yes secip belirlediginiz parolayi yazin. Sonra fan kontrolu calisir." ;;
          *)
            echo "!! Secure Boot acik: modulun imza anahtarini bir kez onaylamaniz gerekiyor."
            echo "   Terminalde: sudo mokutil --import $CERT"
            echo "   (bir parola belirleyin; yazarken ekranda hicbir sey gorunmez, ayni parolayi iki kez yazin),"
            echo "   sonra yeniden baslatip mavi ekranda Enroll MOK > Continue > Yes secip parolayi girin." ;;
        esac
      else
        echo "UYARI: excalibur_ec modulu yuklenemedi. $FALLBACK"
      fi
    fi
  else
    echo "UYARI: excalibur_ec modulu derlenemedi (gerekirse: sudo dnf install kernel-devel-$(uname -r)). $FALLBACK"
  fi
else
  echo "UYARI: dkms kurulu degil, excalibur_ec modulu derlenemedi (sudo dnf install dkms). $FALLBACK"
fi

if [ -d /run/systemd/system ]; then
  systemctl daemon-reload >/dev/null 2>&1 || true
  systemctl enable %{app}.service >/dev/null 2>&1 || true
  systemctl restart %{app}.service >/dev/null 2>&1 || true
fi

if [ "$SB" = yes ] && [ ! -e /dev/excalibur_ec ]; then
  echo "   (Anahtari onaylamak istemezseniz BIOS'ta, acilista F2 > Security, Secure Boot'u kapatabilirsiniz.)"
fi
echo "Excalibur Reimagined kuruldu. Uygulama menusunden acabilir ya da terminalde 'exr status' yazabilirsiniz."

%preun
if [ "$1" -eq 0 ]; then
  if [ -d /run/systemd/system ]; then
    systemctl stop %{app}.service >/dev/null 2>&1 || true
    systemctl disable %{app}.service >/dev/null 2>&1 || true
  fi
  [ -x /opt/%{app}/%{app} ] && /opt/%{app}/%{app} release >/dev/null 2>&1 || true
  modprobe -r excalibur_ec >/dev/null 2>&1 || true
  # Only on removal: on an upgrade or a reinstall this runs after the new package's post, which has the module in place.
  if command -v dkms >/dev/null 2>&1; then
    dkms remove -m excalibur-ec -v %{version} --all >/dev/null 2>&1 || true
  fi
fi

%postun
if [ "$1" -eq 0 ]; then
  if [ -L /usr/bin/exr ] && [ "$(readlink /usr/bin/exr)" = "/opt/%{app}/%{app}" ]; then
    rm -f /usr/bin/exr
  fi
  if [ -d /run/systemd/system ]; then
    systemctl daemon-reload >/dev/null 2>&1 || true
    systemctl reset-failed %{app}.service >/dev/null 2>&1 || true
  fi
fi

%files
/opt/%{app}/%{app}
%{_bindir}/%{app}
%{_unitdir}/%{app}.service
%{_prefix}/lib/systemd/system-sleep/%{app}
%{_datadir}/applications/%{app}.desktop
%{_datadir}/icons/hicolor/256x256/apps/%{app}.png
%{_docdir}/%{app}/BENI-OKU.txt
/usr/src/excalibur-ec-%{version}
%dir /var/lib/%{app}
%dir /var/log/%{app}
