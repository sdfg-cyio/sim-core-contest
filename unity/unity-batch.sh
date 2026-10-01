#!/usr/bin/env bash
# 批处理调用 Unity：./unity-batch.sh 方法名 [日志名]
# 例：./unity-batch.sh Setup；./unity-batch.sh Smoke；./unity-batch.sh Build
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd -W 2>/dev/null || pwd)"
unity="${UNITY_EXE:-/d/Unity Hub/UnityInastall/6000.6.3f1/Editor/Unity.exe}"
log="$here/Logs/batch-${2:-$1}.log"
mkdir -p "$here/Logs"
"$unity" -batchmode -nographics -projectPath "$here" -executeMethod "AnimeStudio.Unity.Editor.ProjectTools.$1" -quit -logFile "$log"
code=$?
grep -E "error CS|\[ACGN\]|Exception" "$log" | head -40
echo "Unity 退出码 $code（日志 $log）"
exit $code
