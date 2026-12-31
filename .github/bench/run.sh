#!/usr/bin/env bash
# Compares two commits: builds both in Release and measures them in turns (docs/guide/guides/benchmarks.md).
#   TARGET   a branch, or the number of a pull request (on your machine, any commit)
#   BASE     a branch or a commit; empty: where TARGET left main. The same as TARGET: what it costs, compared with nothing
#   CASES    parts of the names of the cases, with a space between them
#   MINUTES  how long to measure, 1 to 45
set -euo pipefail

fail() {
  echo "::error::$1" >&2 # not in the answer of a function
  exit 1
}

commit_of() { # <branch or commit>
  [[ $1 =~ ^[A-Za-z0-9][A-Za-z0-9._/-]*$ ]] || fail "The target and the base are a branch, a commit or the number of a pull request"
  [[ $1 != HEAD ]] || { git rev-parse HEAD; return; } # not origin/HEAD, which is main
  git rev-parse --verify --quiet "refs/remotes/origin/$1^{commit}" || git rev-parse --verify --quiet "$1^{commit}" || fail "There is no branch or commit $1 here"
}

[[ ${MINUTES:=40} =~ ^[0-9]+$ ]] && ((MINUTES >= 1 && MINUTES <= 45)) || fail "The minutes go from 1 to 45"
[[ ${CASES:?} =~ ^[A-Za-z0-9_.,=()\ -]+$ ]] || fail "The cases have only letters, numbers and _ . , = ( ) -"
read -ra cases <<<"$CASES"
for one in "${cases[@]}"; do [[ $one =~ ^[A-Za-z0-9] ]] || fail "A case begins with a letter or a number"; done

if [[ ${TARGET:?} =~ ^[0-9]{1,7}$ ]]; then
  git fetch --quiet origin "refs/pull/$TARGET/head" || fail "There is no pull request $TARGET"
  target=$(git rev-parse FETCH_HEAD)
else
  target=$(commit_of "$TARGET")
fi

if [[ -n ${BASE:-} ]]; then
  base=$(commit_of "$BASE")
else
  base=$(git merge-base origin/main "$target")
  [[ $base != "$target" ]] || fail "$TARGET is in main already: say what to compare it with (base)"
fi

# Only what is in a branch of this repository, which only its people can push. The code of a fork does not run here
for commit in "$target" "$base"; do
  if [[ ${GITHUB_ACTIONS:-} == true && -z $(git branch --remotes --list 'origin/*' --contains "$commit") ]]; then
    fail "${commit:0:9} is not in a branch of this repository. A pull request of a fork is first read, and pushed to a branch here"
  fi
done

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
work=$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/bench.XXXXXX")
trap 'git worktree remove --force "$work/src-base" 2>/dev/null || true; git worktree remove --force "$work/src-target" 2>/dev/null || true' EXIT
mkdir "$work/bin"

build() { # <commit> <name>
  git worktree add --quiet --detach "$work/src-$2" "$1"
  bench=Tests/Game.Benchmarks
  [[ -d $work/src-$2/src/$bench ]] || bench=Game.Benchmarks # a revision from before it moved
  [[ -f $work/src-$2/src/$bench/Probe.cs ]] || fail "$2 (${1:0:9}) is older than this benchmark: join main in the branch, or give another base"
  echo "Building $2, $(git log -1 --format='%h %s' "$1")"
  (cd "$work/src-$2/src" && dotnet build --configuration Release --verbosity quiet "$bench")
  cp -r "$work/src-$2/src/$bench/bin/Release/net11.0" "$work/bin/$2"
}

build "$base" base
build "$target" target
cp -r "$work/bin/base" "$work/bin/copy"

(lscpu 2>/dev/null || true) | grep -E 'Model name|^CPU\(s\)' || true
export DOTNET_gcConcurrent=0 # the collector works on the thread that is measured
export DOTNET_TieredPGO=0    # the compiled code does not depend on what each process saw first
dotnet "$work/bin/base/Game.Benchmarks.dll" probe plan "$work/plan.txt" "${cases[@]}" >"$work/plan.log" || fail "The cases cannot be measured, see above"
python3 "$here/measure.py" --check
python3 "$here/measure.py" "$work/bin" "$work/plan.txt" "$base" "$target" "$MINUTES"
