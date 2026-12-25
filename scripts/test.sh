#!/bin/zsh
# scripts/test.sh          quick checks, then the unit tests in Unity
# scripts/test.sh --fast   only the quick checks (a second, no Unity)
cd "$(dirname "$0")/.."
python3 -I scripts/checks.py || exit 1
[ "$1" = "--fast" ] && exit 0
source scripts/root.sh
rm -f "$LOGS/tests.xml"
"$UNITY" -batchmode -projectPath "$PWD" -runTests -testPlatform EditMode -testResults "$LOGS/tests.xml" -logFile "$LOGS/tests.log"
exec python3 -I scripts/checks.py --results "$LOGS/tests.xml" "$LOGS/tests.log"
