#!/bin/sh
# Puts the mod and tea of a branch (default feature/pane, which holds store and carry too) into artifacts/tried, without merging anything.
set -e
root=$(cd "$(dirname "$0")/.." && pwd -W 2>/dev/null || pwd)
branch=${1:-feature/pane}
to=${2:-tried}  # another folder while runs are going on
commit=$(git -C "$root" rev-parse --short "$branch")
rm -rf "$root/artifacts/$to"; mkdir -p "$root/artifacts/$to"
git -C "$root" archive "$commit" | tar -x -C "$root/artifacts/$to"
dotnet publish "$root/artifacts/$to/src/Tea" -c Release -o "$root/artifacts/$to/out" | tail -1
mkdir -p "$root/artifacts/$to/mod/bin"
cp "$root/artifacts/$to/out/tea.exe" "$root/artifacts/$to/out/e_sqlite3.dll" "$root/artifacts/$to/mod/bin/"
echo "$commit" > "$root/artifacts/$to/commit.txt"
