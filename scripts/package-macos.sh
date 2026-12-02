#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PUBLISH_DIR="${1:-$ROOT_DIR/artifacts/osx-x64}"
OUTPUT_DIR="${2:-$ROOT_DIR/artifacts}"
APP_DIR="$OUTPUT_DIR/QQAntiRecall.app"
ZIP_PATH="$OUTPUT_DIR/QQAntiRecall-macos-x64.zip"
PROJECT_FILE="$ROOT_DIR/src/QQAntiRecall.App/QQAntiRecall.App.csproj"

if [[ ! -x "$PUBLISH_DIR/QQAntiRecall" ]]; then
  echo "Missing published macOS executable: $PUBLISH_DIR/QQAntiRecall" >&2
  exit 1
fi

case "$APP_DIR" in
  "$ROOT_DIR"/artifacts/*) ;;
  *)
    echo "Refusing to replace an application outside the artifacts directory: $APP_DIR" >&2
    exit 1
    ;;
esac

rm -rf "$APP_DIR"
mkdir -p "$APP_DIR/Contents/MacOS" "$APP_DIR/Contents/Resources"
ditto "$PUBLISH_DIR" "$APP_DIR/Contents/MacOS"
cat > "$APP_DIR/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleDevelopmentRegion</key>
  <string>zh_CN</string>
  <key>CFBundleDisplayName</key>
  <string>QQ 防撤回</string>
  <key>CFBundleExecutable</key>
  <string>QQAntiRecall</string>
  <key>CFBundleIdentifier</key>
  <string>io.github.qqantirecall</string>
  <key>CFBundleInfoDictionaryVersion</key>
  <string>6.0</string>
  <key>CFBundleName</key>
  <string>QQAntiRecall</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleShortVersionString</key>
  <string>0.0.0</string>
  <key>CFBundleVersion</key>
  <string>0.0.0</string>
  <key>LSApplicationCategoryType</key>
  <string>public.app-category.utilities</string>
  <key>LSMinimumSystemVersion</key>
  <string>10.15</string>
  <key>NSHighResolutionCapable</key>
  <true/>
</dict>
</plist>
PLIST
APP_VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$PROJECT_FILE" | head -n 1)"
if [[ -n "$APP_VERSION" ]]; then
  plutil -replace CFBundleShortVersionString -string "$APP_VERSION" "$APP_DIR/Contents/Info.plist"
  plutil -replace CFBundleVersion -string "$APP_VERSION" "$APP_DIR/Contents/Info.plist"
fi
chmod +x "$APP_DIR/Contents/MacOS/QQAntiRecall"

if command -v codesign >/dev/null 2>&1; then
  codesign --force --deep --sign - "$APP_DIR"
fi

rm -f "$ZIP_PATH"
ditto -c -k --keepParent "$APP_DIR" "$ZIP_PATH"
echo "Created $ZIP_PATH"
