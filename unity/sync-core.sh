#!/usr/bin/env bash
# 把 Core（netstandard2.1）与 data/ 同步进 Unity 工程。改了 Core 或数据后运行一次。
# 产物不入库：Assets/Plugins/AnimeStudio/ 与 Assets/StreamingAssets/data/ 已在 .gitignore。
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
dotnet build "$root/src/AnimeStudio.Core/AnimeStudio.Core.csproj" -c Release -f netstandard2.1 -v q -nologo
out="$root/src/AnimeStudio.Core/bin/Release/netstandard2.1"
plugin="$root/unity/Assets/Plugins/AnimeStudio"
mkdir -p "$plugin"
cp "$out/AnimeStudio.Core.dll" "$out/AnimeStudio.Core.pdb" "$plugin/"
data="$root/unity/Assets/StreamingAssets/data"
rm -rf "$data"
mkdir -p "$data"
cp -r "$root/data/." "$data/"
echo "已同步 Core 与 data → unity/Assets"
