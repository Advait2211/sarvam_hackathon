# Sourced by the other scripts (cwd = the repo). Finds Unity and picks where the heavy files go.
# With the T7 SSD plugged in: its Unity, caches and builds. Otherwise: Unity from Unity Hub, everything inside this folder.
VERSION=$(awk '/^m_EditorVersion:/ {print $2}' ProjectSettings/ProjectVersion.txt)
T7=/Volumes/T7_shield/Dev
if [ -d "$T7" ]; then
  UNITY=$T7/Unity/Installs/$VERSION/Unity.app/Contents/MacOS/Unity
  export UPM_CACHE_ROOT=$T7/Unity/UpmCache GRADLE_USER_HOME=$T7/Gradle KASRAT_BUILDS=$T7/Builds/kasrat
  DERIVED=$T7/XcodeData/Xcode/DerivedData/Kasrat
  [ -d /Volumes/T7_shield/Applications/Xcode.app ] && export DEVELOPER_DIR=/Volumes/T7_shield/Applications/Xcode.app/Contents/Developer
  # Unity's project cache lives on the SSD too. A real Library folder is never replaced.
  if [ ! -e Library ] && [ ! -L Library ]; then mkdir -p "$T7/UnityData/kasrat/Library" && ln -s "$T7/UnityData/kasrat/Library" Library; fi
else
  UNITY=/Applications/Unity/Hub/Editor/$VERSION/Unity.app/Contents/MacOS/Unity
  export KASRAT_BUILDS=$PWD/Builds
  DERIVED=$PWD/Builds/xcode-data
  if [ -L Library ] && [ ! -e Library ]; then echo "Library links to the T7 SSD, which isn't plugged in. Plug it in, or delete the link to build here." >&2; exit 3; fi
fi
[ -x "$UNITY" ] || { echo "Unity $VERSION not found. Plug in the T7 SSD, or install that version with Unity Hub." >&2; exit 3; }
LOGS=$KASRAT_BUILDS/logs
mkdir -p "$LOGS"
