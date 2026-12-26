#!/usr/bin/env bash
# Builds one download of the server: the self-contained Single server with its start files and instructions.
# Usage: package-server.sh <win-x64|linux-x64> <version> <output folder>
# Not single-file and not trimmed: features, EF and reflection are used.
# The version is the one given (1.2.3 or 1.2.3-test), not the one GitVersion reads from the history.
set -euo pipefail
rid="$1"
version="$2"
mkdir -p "$3"
out=$(cd "$3" && pwd)
root=$(cd "$(dirname "$0")/../.." && pwd)
name="pallasite-server-$version-$rid"
stage="$out/$name"
files="$root/.github/release"
rm -rf "$stage"

cd "$root/src"
dotnet publish Executables/Single -c Release -r "$rid" --self-contained -p:DebugType=None -p:DebugSymbols=false \
  -p:DisableGitVersionTask=true -p:Version="$version" -o "$stage" "${@:4}"
cd "$root"
.github/scripts/check-shipped-quests.sh "$stage/data/quests/shipped"

rm -f "$stage/web.config"
cp LICENSE "$files/START-HERE.md" "$files/COMECAR-AQUI.md" "$stage/"
cp "$files/data-README.txt" "$stage/data/README.txt"

# nothing of a developer's machine or of a running server goes into a download
bad=$(find "$stage" \( -iname '*.db' -o -iname '*.db-*' -o -iname '*.pem' -o -iname '*.pfx' -o -iname '*.pdb' -o -iname '*.log' \
  -o -iname 'item_proto' -o -iname 'mob_proto' -o -iname 'atlasinfo.txt' -o -iname 'appsettings.*.json' -o -name logs \))
if [ -n "$bad" ]; then
  echo "::error::files that must not be in a download:"
  echo "$bad"
  exit 1
fi

case "$rid" in
  win-*)
    for script in start-server.cmd create-account.cmd; do sed 's/\r*$/\r/' "$files/$script" > "$stage/$script"; done
    python=python3
    "$python" -c '' 2>/dev/null || python=python
    (cd "$out" && "$python" -m zipfile -c "$name.zip" "$name")
    ;;
  *)
    for script in start-server.sh create-account.sh; do sed 's/\r$//' "$files/$script" > "$stage/$script"; done
    chmod +x "$stage/Pallasite.Single" "$stage"/*.sh
    tar -C "$out" -czf "$out/$name.tar.gz" "$name"
    ;;
esac
rm -rf "$stage"
