#!/usr/bin/env bash
# The quests that ship with the server (content/quests: *.quest and *.json) must be where the server reads them: data/quests/shipped/ of a
# release, a publish or the image. Usage: check-shipped-quests.sh <folder with the shipped quests>
set -euo pipefail
folder="$1"
shopt -s nullglob
quests=(content/quests/*.json content/quests/*.quest)
[ "${#quests[@]}" -gt 0 ] || { echo "::error::content/quests has no quest"; exit 1; }
missing=0
for file in "${quests[@]}"; do
  if [ ! -f "$folder/$(basename "$file")" ]; then
    echo "::error::$(basename "$file") is not in $folder"
    missing=1
  fi
done
exit "$missing"
