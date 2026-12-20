#!/bin/bash
set -euo pipefail
umask 077
cd "$(dirname "$0")"
profile="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
out="$2"
test -f "$profile"
test ! -e "$out"
test "$(basename "$out")" = 'DualBoot Bridge.app'
tmp=$(mktemp -d)
trap 'rm -f "$tmp/main.swift" "$tmp/Pins.swift"; rmdir "$tmp"' EXIT
mkdir -p "$out/Contents/MacOS" "$out/Contents/Resources"
cp helper.py "$out/Contents/Resources/"
cp "$profile" "$out/Contents/Resources/profile.json"
cp Bridge.swift "$tmp/main.swift"
cat > "$tmp/Pins.swift" <<EOF
let helperSHA = "$(shasum -a 256 helper.py | cut -c1-64)"
let profileSHA = "$(shasum -a 256 "$profile" | cut -c1-64)"
EOF
cat > "$out/Contents/Info.plist" <<'EOF'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleName</key><string>DualBoot Bridge</string>
<key>CFBundleDisplayName</key><string>DualBoot Bridge</string>
<key>CFBundleIdentifier</key><string>io.github.dualboot-bridge.menubar</string>
<key>CFBundleExecutable</key><string>DualBootBridge</string>
<key>CFBundleShortVersionString</key><string>0.1.0</string>
<key>CFBundleVersion</key><string>1</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>LSUIElement</key><true/>
<key>LSMinimumSystemVersion</key><string>13.0</string>
<key>NSAppleEventsUsageDescription</key><string>在你确认重启并核对启动目标后，请求系统正常重启。</string>
</dict></plist>
EOF
xcrun swiftc -swift-version 5 -O -target x86_64-apple-macosx13.0 "$tmp/main.swift" "$tmp/Pins.swift" -o "$out/Contents/MacOS/DualBootBridge"
codesign --force -s - --timestamp=none "$out"
codesign --verify --strict "$out"
"$out/Contents/MacOS/DualBootBridge" --check-menu
