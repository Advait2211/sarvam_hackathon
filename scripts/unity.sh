#!/bin/zsh
# Runs Unity without a window:  scripts/unity.sh <logname> [Unity arguments...]
cd "$(dirname "$0")/.." && source scripts/root.sh
name=$1; shift
"$UNITY" -batchmode -quit -projectPath "$PWD" -logFile "$LOGS/$name.log" "$@"
code=$?
grep -E "error CS|Exception|BuildFailed|Kasrat\]" "$LOGS/$name.log" | grep -v "^UnityEngine" | sort -u | head -40
[ $code -eq 0 ] || echo "Unity failed ($code). Full log: $LOGS/$name.log" >&2
exit $code
