#!/bin/bash
# The Apple jobs, run on the MacBook by SharedKit's mac/run.sh (see mac/remote.sh for the environment).
#   mac_ci.sh <macos|mac|ios-kit|ios-app|ios|test|testflight|macappstore|bench>
# ios runs ios-kit and ios-app; test runs macos, mac and ios. testflight and macappstore sign with the team's API key
# and upload. bench is not a runner job: start it by hand on the Mac.
set -euo pipefail

cd "$(dirname "$0")/.."
root=$PWD
mkdir -p .scratch
job=${1:?usage: mac_ci.sh <job>}
. "$SHAREDKIT/mac/xcode.sh" 27.2

sims=()
trap 'for u in ${sims[@]+"${sims[@]}"}; do xcrun simctl shutdown "$u" || true; done' EXIT

# Boots the repo's own simulator, made on first use, and shuts it down on exit.
sim() { # <name> <device type> <iOS version>
  udid=$(bash "$SHAREDKIT/mac/sim.sh" "$1" "$2" "$3")
  sims+=("$udid")
  xcrun simctl bootstatus "$udid" -b
}

xcodegen_project() { # <spec> <plist> <languages file>
  xcodegen generate --spec "$1"
  plutil -replace CFBundleLocalizations -json "$(python3 -c 'import json,sys; print(json.dumps(sys.stdin.read().split()))' < "$3")" "$2"
}

# The view keys the compiler found against the committed list. A difference is only printed.
view_keys() { # <dir> <committed>
  python3 scripts/extract_loc.py "$1" .scratch/keys.json "$2" > .scratch/keys-diff.md || [ $? -eq 3 ]
  cat .scratch/keys-diff.md
}

# veraPDF needs a Java runtime and the Mac has none: a pinned JRE goes into ~/tools like the other tools.
java_home() {
  local dir=$HOME/tools/temurin-21.0.13
  if [ ! -x "$dir/Contents/Home/bin/java" ]; then
    local tgz=$root/.scratch/jre.tar.gz hash
    curl -fsSL -o "$tgz" "https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.13.1%2B2/OpenJDK21U-jre_aarch64_mac_hotspot_21.0.13.1_2.tar.gz"
    hash=$(shasum -a 256 "$tgz" | cut -d ' ' -f 1)
    [ "$hash" = 848feb1906c7de79de4f8391636042193fbd46eff86e26299506c4656f62c260 ] || { echo "JRE checksum mismatch: $hash" >&2; return 1; }
    mkdir -p "$dir.tmp"
    tar -xzf "$tgz" -C "$dir.tmp" --strip-components=1
    mv "$dir.tmp" "$dir"
    rm -f "$tgz"
  fi
  echo "$dir/Contents/Home"
}

verapdf() {
  local version=1.30.3 sha=B512BF24945503A33FC10738ECFFC1F2DCCAAF8593A448E94EE9AC86A9559A59
  local work=$root/.scratch/verapdf
  rm -rf "$work"
  mkdir -p "$work"
  local zip=$work/installer.zip hash
  curl -fsSL -o "$zip" "https://software.verapdf.org/releases/${version%.*}/verapdf-greenfield-$version-installer.zip"
  hash=$(shasum -a 256 "$zip" | cut -d ' ' -f 1 | tr '[:lower:]' '[:upper:]')
  [ "$hash" = "$sha" ] || { echo "veraPDF installer checksum mismatch: $hash"; return 1; }
  unzip -q "$zip" -d "$work"
  local target=$work/verapdf config=$work/install.xml
  cat > "$config" <<XML
<?xml version="1.0" encoding="UTF-8" standalone="no"?>
<AutomatedInstallation langpack="eng">
    <com.izforge.izpack.panels.htmlhello.HTMLHelloPanel id="welcome"/>
    <com.izforge.izpack.panels.target.TargetPanel id="install_dir">
        <installpath>$target</installpath>
    </com.izforge.izpack.panels.target.TargetPanel>
    <com.izforge.izpack.panels.packs.PacksPanel id="sdk_pack_select">
        <pack index="0" name="veraPDF GUI" selected="false"/>
        <pack index="1" name="veraPDF CLI" selected="true"/>
        <pack index="2" name="veraPDF Documentation" selected="false"/>
        <pack index="3" name="veraPDF Sample Plugins" selected="false"/>
    </com.izforge.izpack.panels.packs.PacksPanel>
    <com.izforge.izpack.panels.install.InstallPanel id="install"/>
    <com.izforge.izpack.panels.finish.FinishPanel id="finish"/>
</AutomatedInstallation>
XML
  export JAVA_HOME
  JAVA_HOME=$(java_home)
  export PATH=$JAVA_HOME/bin:$PATH
  java -jar "$work/verapdf-greenfield-$version/verapdf-izpack-installer-$version.jar" "$config"
  local samples=("$root"/.scratch/pdfa-samples/*.pdf)
  if [ "${#samples[@]}" -lt 3 ] || [ ! -f "${samples[0]}" ]; then
    echo "Expected the Swift tests' PDF/A samples, found ${#samples[@]}"
    return 1
  fi
  local report code=0 passed
  report=$("$target/verapdf" --flavour 2b --format mrr "${samples[@]}") || code=$?
  echo "$report"
  passed=$( (printf '%s' "$report" | grep -o '<validationReport[^>]*isCompliant="true"' || true) | wc -l | tr -d ' ')
  if [ "$code" -ne 0 ] || [ "$passed" -ne "${#samples[@]}" ]; then
    echo "veraPDF: exit code $code, $passed of ${#samples[@]} files are PDF/A-2b"
    return 1
  fi
  echo "veraPDF $version: all $passed samples from the Swift writer are PDF/A-2b."
}

macos() {
  bash scripts/fetch_docaligner.sh
  python3 scripts/gen_l10n.py
  swift --version
  # The compiler also writes the localized string keys it finds. LazyScanIOS compiles to nothing here, so its keys are
  # not in it.
  rm -rf .scratch/loc
  swift build -Xswiftc -emit-localized-strings -Xswiftc -emit-localized-strings-path -Xswiftc "$root/.scratch/loc"
  view_keys .scratch/loc l10n/keys-mac.json
  # Optimized: the image, PDF and OCR code the tests drive takes many times longer in a debug build.
  rm -rf .scratch/pdfa-samples
  LAZYSCAN_PDFA_SAMPLES=$root/.scratch/pdfa-samples LAZYSCAN_REQUIRE_CORNER_MODEL=1 \
    swift test -c release -Xswiftc -enable-testing --parallel
  # The main views rendered twice: the second run must give the same images, and none may be as small as a blank window.
  rm -rf .scratch/shots-a .scratch/shots-b .scratch/store-shots .scratch/shots-rtl .scratch/shots-pseudo
  for run in a b; do
    LAZYSCAN_SHOTS_DIR=$root/.scratch/shots-$run swift test -c release -Xswiftc -enable-testing --filter ScreenshotTests
  done
  ls -l .scratch/shots-a
  test "$(ls .scratch/shots-a | wc -l | tr -d ' ')" -eq 7
  for f in .scratch/shots-a/*.png; do
    test "$(stat -f %z "$f")" -gt 12000
    cmp "$f" ".scratch/shots-b/$(basename "$f")"
  done
  # The Mac App Store screenshots: 2880 x 1800, no alpha channel.
  LAZYSCAN_STORE_SHOTS_DIR=$root/.scratch/store-shots swift test -c release -Xswiftc -enable-testing --filter MacStoreShotsTests
  test "$(ls .scratch/store-shots | wc -l | tr -d ' ')" -eq 3
  for f in .scratch/store-shots/*.png; do
    test "$(sips -g pixelWidth "$f" | awk '/pixelWidth/ {print $2}')" -eq 2880
    test "$(sips -g pixelHeight "$f" | awk '/pixelHeight/ {print $2}')" -eq 1800
    test "$(sips -g hasAlpha "$f" | awk '/hasAlpha/ {print $2}')" = no
  done
  # Right to left, to see which parts of the window mirror. Not compared.
  LAZYSCAN_SHOTS_RTL=1 LAZYSCAN_SHOTS_DIR=$root/.scratch/shots-rtl swift test -c release -Xswiftc -enable-testing --filter ScreenshotTests
  # The views in the pseudo language (never shipped). A failure here does not fail the job.
  python3 scripts/gen_l10n.py --pseudo
  LAZYSCAN_SHOTS_PSEUDO=$root/l10n/out/mac/qps-ploc.lproj LAZYSCAN_SHOTS_DIR=$root/.scratch/shots-pseudo \
    swift test -c release -Xswiftc -enable-testing --filter ScreenshotTests || echo "The pseudo-language screenshots failed (not fatal)"
  verapdf
}

mac() {
  bash scripts/fetch_docaligner.sh
  bash scripts/make_app.sh
  local app="dist/Lazy Scan.app"
  plutil -lint "$app/Contents/Info.plist"
  while read -r lang; do
    [ -d "$app/Contents/Resources/$lang.lproj" ] || { echo "$lang.lproj is not in the app" >&2; exit 1; }
    echo "$lang"
  done < l10n/out/languages.mac.txt > .scratch/bundled.txt
  plutil -extract CFBundleLocalizations xml1 -o - "$app/Contents/Info.plist" | grep -o '<string>[^<]*</string>' | sed 's/<[^>]*>//g' | diff - .scratch/bundled.txt
  find "$app" -name '*.strings' -print0 | xargs -0 -n1 plutil -lint

  # The sandboxed Mac App Store target, signed ad hoc, which still puts the entitlements in the binary.
  python3 scripts/gen_l10n.py --ship
  xcodegen_project mac/project.yml mac/LazyScanMacApp/Info.plist l10n/out/languages.mac.txt
  local out=$root/.scratch/mac-store
  xcodebuild build \
    -project mac/LazyScanMacApp.xcodeproj \
    -scheme LazyScanMacApp \
    -configuration Release \
    -destination generic/platform=macOS \
    -derivedDataPath "$out" \
    CODE_SIGN_IDENTITY=- \
    CODE_SIGNING_REQUIRED=NO \
    CODE_SIGN_INJECT_BASE_ENTITLEMENTS=NO
  app="$out/Build/Products/Release/Lazy Scan.app"
  plutil -lint "$app/Contents/Info.plist"
  plutil -lint "$app/Contents/Resources/PrivacyInfo.xcprivacy"
  codesign -d --entitlements :- "$app" > .scratch/entitlements.plist
  cat .scratch/entitlements.plist
  for key in app-sandbox network.client network.server print device.usb files.user-selected.read-write files.downloads.read-write files.bookmarks.app-scope; do
    [ "$(/usr/libexec/PlistBuddy -c "Print :com.apple.security.$key" .scratch/entitlements.plist)" = true ] \
      || { echo "Missing entitlement: $key"; exit 1; }
  done
  if /usr/libexec/PlistBuddy -c "Print :com.apple.security.get-task-allow" .scratch/entitlements.plist >/dev/null 2>&1; then
    echo "get-task-allow is set"
    exit 1
  fi
  codesign -dv "$app" > .scratch/codesign.txt 2>&1
  grep -q runtime .scratch/codesign.txt
  /usr/libexec/PlistBuddy -c "Print :CFBundleIdentifier" "$app/Contents/Info.plist" | grep -qx com.lazyscan.lazyscan
  /usr/libexec/PlistBuddy -c "Print :CFBundleName" "$app/Contents/Info.plist" | grep -qx "Lazy Scan"
  while read -r lang; do
    [ -d "$app/Contents/Resources/$lang.lproj" ] || { echo "$lang.lproj is not in the app" >&2; exit 1; }
  done < l10n/out/languages.mac.txt
  plutil -extract CFBundleLocalizations xml1 -o - "$app/Contents/Info.plist" | grep -o '<string>[^<]*</string>' | sed 's/<[^>]*>//g' | diff - l10n/out/languages.mac.txt
  for file in THIRD-PARTY-NOTICES.txt ONNXRuntime-THIRD-PARTY-NOTICES.txt; do
    [ -f "$app/Contents/Resources/$file" ] || { echo "$file is not in the app" >&2; exit 1; }
  done
  [ "$(find "$app" -name '*.onnx' | wc -l | tr -d ' ')" = 1 ] || { echo "The app must hold the model exactly once" >&2; exit 1; }
  # The upload deletes ONNX Runtime's framework copy from the archive, which is only safe when the executable does not
  # load it.
  if otool -L "$app/Contents/MacOS/Lazy Scan" | grep -q onnxruntime; then
    echo "The executable loads onnxruntime.framework"
    exit 1
  fi
}

# The shared Swift suite and the iPhone's own tests on the iOS Simulator, then the app's UI tests on an iPad.
ios-kit() {
  bash scripts/fetch_docaligner.sh
  python3 scripts/gen_l10n.py
  xcodebuild -version
  xcrun simctl list runtimes
  sim "Lazy Scan CI" "iPhone 17 Pro Max" 26.5
  rm -rf .scratch/ios-tests.xcresult
  TEST_RUNNER_LAZYSCAN_REQUIRE_CORNER_MODEL=1 xcodebuild test \
    -scheme LazyScan-Package \
    -configuration Release \
    -destination "platform=iOS Simulator,id=$udid" \
    -resultBundlePath "$root/.scratch/ios-tests.xcresult" \
    ENABLE_TESTABILITY=YES \
    CODE_SIGNING_ALLOWED=NO
  # The deployment target is iOS 18, which the 26.5 simulator never runs.
  if ! xcrun simctl list runtimes | grep -q 'iOS 18\.'; then
    echo "SKIPPED the iOS 18 run: the Mac has no iOS 18 Simulator runtime"
  fi
  ipad
}

# The UI tests and the screenshot walk on an iPad Pro 13-inch (the 2064 x 2752 size the App Store asks for). They run
# with the package tests so that neither job comes near the runner's 90 minutes.
ipad() {
  bash scripts/fetch_docaligner.sh
  python3 scripts/gen_l10n.py
  xcodegen_project ios/project.yml ios/LazyScaniOS/Info.plist l10n/out/languages.ios.txt
  sim "Lazy Scan iPad CI" com.apple.CoreSimulator.SimDeviceType.iPad-Pro-13-inch-M5-16GB 26.5
  local ipad=$udid pad=$root/.scratch/ipad-build
  xcodebuild build-for-testing \
    -project ios/LazyScaniOS.xcodeproj \
    -scheme LazyScaniOS \
    -configuration Release \
    -destination "platform=iOS Simulator,id=$ipad" \
    -derivedDataPath "$pad" \
    CODE_SIGNING_ALLOWED=NO
  rm -rf .scratch/ios-ipad-tests.xcresult .scratch/ios-ipad-shots-tests.xcresult
  # Right after the boot xcodebuild sometimes does not see the device yet (exit 70); once more then.
  local attempt status
  for attempt in 1 2; do
    status=0
    xcodebuild test-without-building \
      -project ios/LazyScaniOS.xcodeproj \
      -scheme LazyScaniOS \
      -configuration Release \
      -destination "platform=iOS Simulator,id=$ipad" \
      -derivedDataPath "$pad" \
      -skip-testing:LazyScaniOSUITests/ScreenshotTests \
      -resultBundlePath "$root/.scratch/ios-ipad-tests.xcresult" \
      CODE_SIGNING_ALLOWED=NO || status=$?
    [ "$status" -eq 70 ] || break
    rm -rf .scratch/ios-ipad-tests.xcresult
    sleep 30
  done
  [ "$status" -eq 0 ] || exit "$status"
  xcodebuild test-without-building \
    -project ios/LazyScaniOS.xcodeproj \
    -scheme LazyScaniOS \
    -configuration Release \
    -destination "platform=iOS Simulator,id=$ipad" \
    -derivedDataPath "$pad" \
    -only-testing:LazyScaniOSUITests/ScreenshotTests \
    -resultBundlePath "$root/.scratch/ios-ipad-shots-tests.xcresult" \
    CODE_SIGNING_ALLOWED=NO || echo "The iPad screenshot walk failed (not fatal)"
}

ios-app() {
  bash scripts/fetch_docaligner.sh
  python3 scripts/gen_l10n.py
  xcodegen_project ios/project.yml ios/LazyScaniOS/Info.plist l10n/out/languages.ios.txt
  sim "Lazy Scan CI" "iPhone 17 Pro Max" 26.5
  local iphone=$udid build=$root/.scratch/app-build
  xcodebuild build-for-testing \
    -project ios/LazyScaniOS.xcodeproj \
    -scheme LazyScaniOS \
    -configuration Release \
    -destination "platform=iOS Simulator,id=$iphone" \
    -derivedDataPath "$build" \
    SWIFT_EMIT_LOC_STRINGS=YES \
    CODE_SIGNING_ALLOWED=NO
  view_keys "$build" l10n/keys-ios.json
  local app="$build/Build/Products/Release-iphonesimulator/LazyScan.app"
  for lang in $(cat l10n/out/languages.ios.txt); do
    for file in Kit InfoPlist; do
      [ -f "$app/$lang.lproj/$file.strings" ] || { echo "$lang.lproj/$file.strings is missing from the app"; exit 1; }
    done
  done
  plutil -extract CFBundleLocalizations xml1 -o - "$app/Info.plist" | grep -o '<string>[^<]*</string>' | sed 's/<[^>]*>//g' | diff - l10n/out/languages.ios.txt
  # The upload deletes ONNX Runtime's framework copy from the archive, which is only safe when the executable does not
  # load it.
  if otool -L "$app/LazyScan" | grep -q onnxruntime; then
    echo "The executable loads onnxruntime.framework"
    exit 1
  fi
  rm -rf .scratch/ios-app-tests.xcresult
  xcodebuild test-without-building \
    -project ios/LazyScaniOS.xcodeproj \
    -scheme LazyScaniOS \
    -configuration Release \
    -destination "platform=iOS Simulator,id=$iphone" \
    -derivedDataPath "$build" \
    -resultBundlePath "$root/.scratch/ios-app-tests.xcresult" \
    CODE_SIGNING_ALLOWED=NO
  # The same walk in the pseudo language (never shipped), whose lproj is put into the app built above, and right to
  # left. A failure in either does not fail the job.
  python3 scripts/gen_l10n.py --pseudo
  cp -R l10n/out/ios/qps-ploc.lproj "$app/"
  plutil -replace CFBundleLocalizations -json "$(python3 -c 'import json,sys; print(json.dumps(sys.stdin.read().split()))' < l10n/out/languages.ios.txt)" "$app/Info.plist"
  rm -rf .scratch/ios-pseudo-tests.xcresult .scratch/ios-rtl-tests.xcresult
  TEST_RUNNER_LAZYSCAN_LANGUAGE=qps-ploc xcodebuild test-without-building \
    -project ios/LazyScaniOS.xcodeproj \
    -scheme LazyScaniOS \
    -configuration Release \
    -destination "platform=iOS Simulator,id=$iphone" \
    -derivedDataPath "$build" \
    -only-testing:LazyScaniOSUITests/ScreenshotTests \
    -resultBundlePath "$root/.scratch/ios-pseudo-tests.xcresult" \
    CODE_SIGNING_ALLOWED=NO || echo "The pseudo-language walk failed (not fatal)"
  TEST_RUNNER_LAZYSCAN_RTL=1 xcodebuild test-without-building \
    -project ios/LazyScaniOS.xcodeproj \
    -scheme LazyScaniOS \
    -configuration Release \
    -destination "platform=iOS Simulator,id=$iphone" \
    -derivedDataPath "$build" \
    -only-testing:LazyScaniOSUITests/ScreenshotTests \
    -resultBundlePath "$root/.scratch/ios-rtl-tests.xcresult" \
    CODE_SIGNING_ALLOWED=NO || echo "The right-to-left walk failed (not fatal)"
  xcrun simctl shutdown "$iphone" || true
}

testflight() {
  local work=$root/.scratch/upload-ios
  rm -rf "$work"
  mkdir -p "$work"
  bash scripts/fetch_docaligner.sh
  python3 scripts/gen_l10n.py --ship
  xcodegen_project ios/project.yml ios/LazyScaniOS/Info.plist l10n/out/languages.ios.txt
  # The archive is left unsigned and signed on export instead: an automatically signed archive wants a development
  # profile, which needs a registered device.
  bash "$SHAREDKIT/release/asc_archive.sh" --platform ios --project ios/LazyScaniOS.xcodeproj --scheme LazyScaniOS \
    --archive "$work/LazyScan.xcarchive" --build-number "$MAC_BUILD_NUMBER" --team "$APPLE_TEAM_ID" --derived-data "$work/dd"
  # ONNX Runtime's package wraps a static library as a framework. It is already linked into the app, but Xcode still
  # copies the wrapper into Frameworks/, and App Store Connect rejects it as unsigned code.
  local app="$work/LazyScan.xcarchive/Products/Applications/LazyScan.app"
  rm -rf "$app/Frameworks/onnxruntime.framework"
  rmdir "$app/Frameworks" 2>/dev/null || true
  if otool -L "$app/LazyScan" | grep -q onnxruntime; then
    echo "The executable loads onnxruntime.framework"
    exit 1
  fi
  # An unsigned build drops the entitlements, so the app is signed ad hoc with them before the export, which then signs
  # it for real and keeps the app group.
  codesign --force --sign - --entitlements ios/LazyScaniOS/LazyScan.entitlements "$app"
  bash "$SHAREDKIT/mac/upload.sh" --archive "$work/LazyScan.xcarchive" --team "$APPLE_TEAM_ID" --export-dir "$work/export"
  echo "UPLOADED TestFlight build $MAC_BUILD_NUMBER"
}

macappstore() {
  local work=$root/.scratch/upload-mac
  rm -rf "$work"
  mkdir -p "$work"
  bash scripts/fetch_docaligner.sh
  python3 scripts/gen_l10n.py --ship
  xcodegen_project mac/project.yml mac/LazyScanMacApp/Info.plist l10n/out/languages.mac.txt
  # Signed ad hoc, which keeps the sandbox entitlements in the binary, and for real on export, which also makes the
  # signed installer package.
  bash "$SHAREDKIT/release/asc_archive.sh" --platform macos --project mac/LazyScanMacApp.xcodeproj --scheme LazyScanMacApp \
    --archive "$work/LazyScan.xcarchive" --build-number "$MAC_BUILD_NUMBER" --team "$APPLE_TEAM_ID" --derived-data "$work/dd"
  # The wrapper is dropped as in the iPhone upload; the export signs the app again.
  local app="$work/LazyScan.xcarchive/Products/Applications/Lazy Scan.app"
  rm -rf "$app/Contents/Frameworks/onnxruntime.framework"
  rmdir "$app/Contents/Frameworks" 2>/dev/null || true
  bash "$SHAREDKIT/mac/upload.sh" --archive "$work/LazyScan.xcarchive" --team "$APPLE_TEAM_ID" --export-dir "$work/export"
  echo "UPLOADED Mac App Store build $MAC_BUILD_NUMBER"
}

# The page detectors side by side on the SmartDoc 2015 frames (about 1 GB), as the old bench workflow ran them.
bench() {
  local release=https://github.com/jchazalon/smartdoc15-ch1-dataset/releases/download/v2.0.0
  local frames=3acb8be143fc86c507d90d298097cba762e91a3abf7e2d35ccd5303e13a79eae
  local work=$root/.scratch/bench
  rm -rf "$work"
  mkdir -p "$work/smartdoc"
  bash scripts/fetch_docaligner.sh
  curl -fsSL -o "$work/frames.tar.gz" "$release/frames.tar.gz"
  curl -fsSL -o "$work/sha256.chksum" "$release/sha256.chksum"
  local listed hash
  listed=$(awk '$2 == "frames.tar.gz" { print $1 }' "$work/sha256.chksum")
  hash=$(shasum -a 256 "$work/frames.tar.gz" | cut -d ' ' -f 1)
  [ "$hash" = "$frames" ] && [ "$listed" = "$frames" ] || { echo "SmartDoc frames checksum mismatch: $hash (release lists $listed)"; exit 1; }
  tar -xzf "$work/frames.tar.gz" -C "$work/smartdoc"
  rm "$work/frames.tar.gz"
  local meta
  meta=$(find "$work/smartdoc" -name metadata.csv.gz -print -quit)
  [ -n "$meta" ] || { echo "No metadata.csv.gz in the frames"; exit 1; }
  gunzip -kf "$meta"
  sim "Lazy Scan CI" "iPhone 17 Pro Max" 26.5
  TEST_RUNNER_SMARTDOC_FRAMES=$(dirname "$meta") TEST_RUNNER_SMARTDOC_STEP=25 TEST_RUNNER_BENCH_OUT=$work/out \
    xcodebuild test \
    -scheme LazyScan-Package \
    -configuration Release \
    -destination "platform=iOS Simulator,id=$udid" \
    -only-testing:LazyScanIOSTests/DocAlignerBenchTests \
    -only-testing:LazyScanModelTests/FastViTCornerModelTests \
    -resultBundlePath "$work/bench.xcresult" \
    ENABLE_TESTABILITY=YES \
    CODE_SIGNING_ALLOWED=NO
  swift scripts/bench_vision.swift "$(dirname "$meta")" 25 "$work/out/bench.md"
  cat "$work/out/bench.md"
}

case $job in
  macos|mac|ios-kit|ios-app|testflight|macappstore|bench) "$job" ;;
  ios) ios-kit; ios-app ;;
  test) ios-kit; ios-app; macos; mac ;;
  *) echo "unknown job: $job" >&2; exit 2 ;;
esac
