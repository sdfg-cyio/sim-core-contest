#!/usr/bin/env bash
# 一键 Unity 验证（每个版本收尾跑一次）：同步 Core → 打包 → 播放器冒烟（指纹对照控制台）→ 点击测试 → 截图 + 排版审计。
# 结果在 smoke/：player.json、uitest.txt、shots/*.png、shots/layout.txt。
set -uo pipefail
cd "$(dirname "$0")"
root="$(cd .. && pwd)"
fail=0
bash sync-core.sh | tail -1
./unity-batch.sh Build | grep -E "打包结果|error CS|退出码" || fail=1
exe=./Builds/ACGNStudio/ACGNStudio.exe
mkdir -p smoke
win() { cygpath -w "$PWD/$1"; }

timeout 180 "$exe" -batchmode -nographics -smoke "$(win smoke/player.json)" -logFile "$(win Logs/player-smoke.log)" >/dev/null 2>&1
expected=$(cd "$root" && dotnet run --project src/AnimeStudio.Console -c Debug -- --team min --preweeks 12 --fingerprint | grep -o "sha256:[0-9a-f]*" | cut -d: -f2 | tr '\n' ' ')
actual=$(grep -o '"[0-9a-f]\{64\}"' smoke/player.json | tr -d '"' | tr '\n' ' ')
if [ "$expected" = "$actual" ]; then echo "冒烟：播放器指纹 = 控制台指纹"; else echo "冒烟失败：控制台 $expected / 播放器 $actual"; fail=1; fi

timeout 300 "$exe" -screen-width 1600 -screen-height 900 -screen-fullscreen 0 -uitest "$(win smoke/uitest.txt)" -logFile "$(win Logs/player-uitest.log)" >/dev/null 2>&1 || fail=1
tail -1 smoke/uitest.txt; grep "^失败" smoke/uitest.txt

rm -rf smoke/shots
timeout 300 "$exe" -screen-width 1600 -screen-height 900 -screen-fullscreen 0 -autoshot "$(win smoke/shots)" -logFile "$(win Logs/player-shots.log)" >/dev/null 2>&1 || fail=1
bad=$(grep -E "^  \[|缺字：[^无]" smoke/shots/layout.txt | wc -l)
echo "截图 $(ls smoke/shots/*.png 2>/dev/null | wc -l) 张，排版问题 $bad 处"; [ "$bad" -eq 0 ] || { grep -E "^  \[|缺字：[^无]" smoke/shots/layout.txt | head; fail=1; }

# F1.5 时间线测试：4x 自动推进 60 周 → 冒字守恒、周时长、画面不影响 Core、舞台截图（smoke/shots/90-stage.png）
rm -rf smoke/playlog
timeout 300 "$exe" -screen-width 1600 -screen-height 900 -screen-fullscreen 0 -timetest "$(win smoke/timetest.txt)" -playlog "$(win smoke/playlog)" -logFile "$(win Logs/player-timetest.log)" >/dev/null 2>&1 || fail=1
tail -1 smoke/timetest.txt 2>/dev/null || { echo "时间线测试没有输出"; fail=1; }; grep -E "^失败|^信息" smoke/timetest.txt

# 试玩日志（v0.27）：时间线测试那一局的日志能被 playlog 读完，且没有写失败的行
log=$(ls smoke/playlog/*.jsonl 2>/dev/null | head -1)
if [ -n "$log" ] && ! grep -q '"t":"log-error"' "$log" && (cd "$root" && dotnet run --project src/AnimeStudio.Tools -- playlog "$(cygpath -w "$PWD/unity/$log")" > "$PWD/unity/smoke/playlog.txt" 2>&1); then
  echo "试玩日志 $(wc -l < "$log") 行，$(du -k "$log" | cut -f1) KB，汇总见 smoke/playlog.txt"
else
  echo "试玩日志失败：${log:-没有文件}"; fail=1
fi
[ $fail -eq 0 ] && echo "Unity 验证全部通过" || echo "Unity 验证有失败"
exit $fail
