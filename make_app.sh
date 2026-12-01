#!/bin/bash
# Builds a release version and wraps it as "Tiny Code Lab.app" in the project folder.
set -e
cd "$(dirname "$0")"
swift build -c release
APP="Tiny Code Lab.app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp .build/release/CSharpLab "$APP/Contents/MacOS/CSharpLab"
cp Resources/AppIcon.icns "$APP/Contents/Resources/AppIcon.icns"
cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleName</key><string>Tiny Code Lab</string>
<key>CFBundleDisplayName</key><string>Tiny Code Lab</string>
<key>CFBundleExecutable</key><string>CSharpLab</string>
<key>CFBundleIdentifier</key><string>local.csharplab</string>
<key>CFBundleIconFile</key><string>AppIcon</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>${VERSION:-1.0.0}</string>
<key>CFBundleVersion</key><string>${VERSION:-1.0.0}</string>
<key>LSMinimumSystemVersion</key><string>13.0</string>
<key>NSHighResolutionCapable</key><true/>
<key>NSPrincipalClass</key><string>NSApplication</string>
</dict></plist>
PLIST
if [ -n "$SIGN_ID" ]; then
  # Developer ID signing with hardened runtime (needed for notarization): SIGN_ID="Developer ID Application: ..."
  codesign --force --deep --options runtime --timestamp -s "$SIGN_ID" "$APP"
else
  codesign --force --deep -s - "$APP" >/dev/null 2>&1 || true
fi
echo "Built: $(pwd)/$APP"
