#!/bin/zsh
# scripts/build.sh mac       Kasrat.app, also copied to /Applications
# scripts/build.sh android   Kasrat.apk
# scripts/build.sh ios       an app for the connected iPhone (set APPLE_TEAM_ID to your signing team first)
set -e
cd "$(dirname "$0")/.."
source scripts/root.sh
[ -s Assets/Resources/Models/pose_detection.onnx ] || scripts/fetch-models.sh
case "$1" in
  mac)
    scripts/unity.sh build-mac -buildTarget OSXUniversal -executeMethod Kasrat.EditorTools.Build.Mac
    APP=$KASRAT_BUILDS/mac/Kasrat.app; PL=$APP/Contents/Info.plist
    grep -q NSCameraUsageDescription "$PL" || /usr/libexec/PlistBuddy -c "Add :NSCameraUsageDescription string 'Kasrat watches your body through the camera to count your exercise and correct your form. Video never leaves this Mac.'" "$PL"
    codesign --force --deep -s - "$APP"
    rm -rf /Applications/Kasrat.app && ditto "$APP" /Applications/Kasrat.app
    echo "Installed: /Applications/Kasrat.app" ;;
  android)
    scripts/unity.sh build-android -buildTarget Android -executeMethod Kasrat.EditorTools.Build.Android
    echo "APK: $KASRAT_BUILDS/android/Kasrat.apk" ;;
  ios)
    [ -n "$APPLE_TEAM_ID" ] || { echo "Set APPLE_TEAM_ID to your signing team first." >&2; exit 1; }
    scripts/unity.sh build-ios -buildTarget iOS -executeMethod Kasrat.EditorTools.Build.IOS
    xcodebuild -project "$KASRAT_BUILDS/ios/xcode/Unity-iPhone.xcodeproj" -scheme Unity-iPhone -configuration Release \
      -destination 'generic/platform=iOS' -allowProvisioningUpdates -derivedDataPath "$DERIVED" build 2>&1 | tail -5
    APP=$(find "$DERIVED/Build/Products" -name "*.app" -maxdepth 2 | head -1)
    echo "iPhone app: $APP"
    echo "Install it with: xcrun devicectl device install app --device <id> \"$APP\"" ;;
  *) echo "usage: scripts/build.sh mac|android|ios" >&2; exit 1 ;;
esac
