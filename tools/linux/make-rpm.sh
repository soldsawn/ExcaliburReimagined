#!/bin/bash
# Builds a Fedora/RHEL .rpm from the published Linux folder.
# Usage: bash tools/linux/make-rpm.sh <published-dir> <version> <output-dir>
set -euo pipefail

SRC="$(cd "$1" && pwd)"
VERSION="$2"
OUTDIR="$(mkdir -p "$3" && cd "$3" && pwd)"
HERE="$(cd "$(dirname "$0")" && pwd)"
APP=excalibur-reimagined
TOP="$(mktemp -d)"
trap 'rm -rf "$TOP"' EXIT

if ! command -v rpmbuild >/dev/null 2>&1; then
  echo "rpmbuild bulunamadı. Kurmak için: sudo dnf install rpm-build" >&2
  exit 1
fi
if [ ! -f "$SRC/$APP" ]; then
  echo "$SRC/$APP bulunamadı." >&2
  exit 1
fi

STAGE="$TOP/stage/$APP-$VERSION"
mkdir -p "$TOP/BUILD" "$TOP/BUILDROOT" "$TOP/RPMS" "$TOP/SOURCES" "$TOP/SPECS" "$TOP/SRPMS" "$TOP/tmp" "$STAGE/excalibur-ec"

install -m 755 "$SRC/$APP" "$STAGE/$APP"
install -m 644 "$HERE/BENI-OKU.txt" "$STAGE/BENI-OKU.txt"
install -m 644 "$HERE/deb/$APP.service" "$STAGE/$APP.service"
install -m 755 "$HERE/deb/sleep-hook" "$STAGE/sleep-hook"
install -m 644 "$HERE/deb/$APP.desktop" "$STAGE/$APP.desktop"
install -m 644 "$HERE/excalibur-ec/excalibur_ec.c" "$HERE/excalibur-ec/excalibur_ec.h" "$HERE/excalibur-ec/Makefile" "$HERE/excalibur-ec/dkms.conf" "$STAGE/excalibur-ec/"

cp "$HERE/rpm/$APP.spec" "$TOP/SPECS/$APP.spec"

# Normalize line endings in text files.
find "$STAGE" -type f ! -name "$APP" -exec sed -i 's/\r$//' {} +
sed -i 's/\r$//' "$TOP/SPECS/$APP.spec"

tar -czf "$TOP/SOURCES/$APP-$VERSION.tar.gz" -C "$TOP/stage" "$APP-$VERSION"

rpmbuild --define "_topdir $TOP" --define "_tmppath $TOP/tmp" --define "source_date_epoch_from_changelog 0" --define "exr_version $VERSION" -bb "$TOP/SPECS/$APP.spec"

RPM_FILE="$(find "$TOP/RPMS" -name '*.rpm' -print -quit)"
if [ -z "$RPM_FILE" ]; then
  echo "RPM üretilemedi." >&2
  exit 1
fi
cp -f "$RPM_FILE" "$OUTDIR/"
echo "rpm: $OUTDIR/$(basename "$RPM_FILE") ($(du -h "$OUTDIR/$(basename "$RPM_FILE")" | cut -f1))"
