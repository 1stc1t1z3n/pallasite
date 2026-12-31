#!/usr/bin/env bash
# The build refuses a wait on a task in the projects the tick runs (docs/decisions/ADR-012-no-blocking-waits.md): puts blocking-waits.cs in
# each of them and looks at which lines break the build. Needs a build before it. Run it anywhere: .github/scripts/check-blocking-waits.sh
set -euo pipefail
cd "$(dirname "$0")/../../src"
forms=../.github/scripts/blocking-waits.cs
rules='VSTHRD002|VSTHRD103|CA1849'

# an allowed wait says why on its line, and the rule comes back after it
git ls-files Libraries/Core Libraries/CorePluginAPI Libraries/Game.Server | grep '\.cs$' | xargs awk -v rules="$rules" '
  FNR == 1 { if (open) bad(last ": not restored"); open = 0 }
  function bad(what) { print "::error::" what; failed = 1 }
  { last = FILENAME }
  $0 ~ "pragma warning disable.*(" rules ")" { open = 1; if ($0 !~ /\/\/ *[^ ]/) bad(FILENAME ":" FNR ": a wait is allowed with its reason: #pragma warning disable <rule> // <reason>") }
  $0 ~ "pragma warning restore.*(" rules ")" { open = 0 }
  $0 ~ "SuppressMessage.*(" rules ")" { bad(FILENAME ":" FNR ": allow a wait at its line, with a #pragma") }
  END { if (open) bad(last ": not restored"); exit failed }'

# a project file, of any project, does not name the rules: NoWarn and its like would switch one off for the whole project
if git grep -nE "$rules" -- '*.csproj' '*.props' '*.targets'; then
  echo "::error::A project file switches off a rule about blocking waits: allow a wait at its line, with a #pragma"
  exit 1
fi

# src/.editorconfig alone sets them, as errors: a file nested below it would win for its folder, and root = true there ends what is above it
if git grep -niE "$rules" -- ':/*.editorconfig' ':/*.globalconfig' | grep -vE '^\.editorconfig:[0-9]+:.*severity *= *error' ||
  git grep -niE '^ *root *= *true' -- '*/.editorconfig'; then
  echo "::error::Only src/.editorconfig sets the rules about blocking waits, as errors: allow a wait at its line, with a #pragma"
  exit 1
fi

want=$(grep -n '// REFUSED' "$forms" | cut -d: -f1 | sort -n)
status=0
for project in Libraries/Core Libraries/CorePluginAPI Libraries/Game.Server; do
  copy=$project/BlockingWaits.scratch.cs
  trap 'rm -f "$copy"' EXIT
  cp "$forms" "$copy"
  built=0
  out=$(dotnet build "$project" --no-restore --no-dependencies --verbosity quiet 2>&1) || built=$?
  rm -f "$copy"
  got=$(grep -oE 'BlockingWaits\.scratch\.cs\([0-9]+,[0-9]+\): error' <<<"$out" | grep -oE '\([0-9]+' | tr -d '(' | sort -nu || true)
  if [[ $built != 0 && $got == "$want" ]]; then
    echo "$project: $(wc -l <<<"$want") forms refused, no other line"
  else
    echo "::error::$project (build: $built). Lines of blocking-waits.cs, < to refuse, > refused:"
    diff <(echo "$want") <(echo "$got") || true
    tail -n 5 <<<"$out"
    status=1
  fi
done
exit $status
