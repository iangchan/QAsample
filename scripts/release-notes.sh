#!/usr/bin/env bash
# Prints the GitHub Release notes (spec DEP-13) for the build an environment's deployment record
# says it runs now, read from that record's git history (DEP-08, DEP-09):
#
#   scripts/release-notes.sh prod            # the notes, as Markdown
#   scripts/release-notes.sh --version prod  # just the version, e.g. 0.2.26
#
# The notes say what the build is (version, commit, image digest), what changed since the build
# the environment ran before this one first arrived, and every deployment of it there, with its
# kind and reason. Built only from committed records, so running it again gives the same notes
# plus any newer deployments: the release workflow rewrites the release each time.
set -euo pipefail

usage() {
  echo "Usage: $0 [--version] <dev|qa|prod>" >&2
  exit 2
}

version_only=false
if [ "${1:-}" = "--version" ]; then
  version_only=true
  shift
fi
[ $# -eq 1 ] || usage
case "$1" in dev | qa | prod) ;; *) usage ;; esac
env=$1

root=$(git rev-parse --show-toplevel)
file="tests/ContractDemo.E2E/environments/$env.json"
cd "$root"
repo_url="https://github.com/${GITHUB_REPOSITORY:-iangchan/QAsample}"
image="${IMAGE_NAME:-ghcr.io/iangchan/contractdemo}"
max_changes=60

# Every deployment in the record's history, oldest first, one JSON object per line. A commit
# that changed the file without a new deployment repeats the last one, so keep each deployedAt
# once.
history=$(git log --reverse --format=%H -- "$file" | while read -r rev; do
  git show "$rev:$file" 2> /dev/null | jq -c '.deployment // empty' || true
done | jq -s -c 'unique_by(.deployedAt) | sort_by(.deployedAt) | .[]')

current=$(jq -c . "$file" | jq -c '.deployment')
version=$(jq -r .version <<< "$current")
commit=$(jq -r .commitSha <<< "$current")
digest=$(jq -r .digest <<< "$current")
if $version_only; then
  echo "$version"
  exit 0
fi

# The build the environment ran just before this version's first deployment there.
previous=$(jq -s -c --arg v "$version" '
  (map(.version == $v) | index(true)) as $first
  | if $first == null or $first == 0 then empty else .[$first - 1] end' <<< "$history")

md_cell() { echo "${1//|/\\|}"; }

echo "**$env runs:** version $version, commit [\`${commit:0:7}\`]($repo_url/commit/$commit), image \`$image@$digest\`."
echo ""
echo "Its source is the tag \`v$version\`. Each build passed CI, and every prod deployment passed the QA test gate unless marked overridden (spec DEP-03)."
echo ""

if [ -z "$previous" ]; then
  echo "## Changes"
  echo ""
  echo "This is the first build in $env's deployment records, so there is nothing to compare it with."
else
  prev_version=$(jq -r .version <<< "$previous")
  prev_commit=$(jq -r .commitSha <<< "$previous")
  echo "## Changes since $prev_version"
  echo ""
  echo "What $env ran before $version first arrived: commit \`${prev_commit:0:7}\`. Every commit between the two, including docs and pipeline changes that aren't in the image."
  echo ""
  if ! git cat-file -e "$prev_commit^{commit}" 2> /dev/null || ! git cat-file -e "$commit^{commit}" 2> /dev/null; then
    echo "One of the commits isn't in this clone, so the changes aren't listed: see the [comparison]($repo_url/compare/$prev_commit...$commit)."
  elif git merge-base --is-ancestor "$commit" "$prev_commit"; then
    echo "$version is an older build than $prev_version: it arrived as a rollback. Its own changes are in its earlier release."
  else
    # Commits by people, not the bot's deployment records. The backticks are Markdown.
    # shellcheck disable=SC2016
    changes=$(git log --no-merges --format='- %s ([`%h`]('"$repo_url"'/commit/%H))' \
      --perl-regexp --author='^(?!github-actions)' "$prev_commit..$commit")
    count=$(grep -c '^- ' <<< "$changes" || true)
    if [ "$count" -eq 0 ]; then
      echo "No commits: the same source as $prev_version."
    else
      head -n "$max_changes" <<< "$changes"
      if [ "$count" -gt "$max_changes" ]; then
        echo "- …and $((count - max_changes)) more"
      fi
    fi
    echo ""
    echo "[Full comparison]($repo_url/compare/$prev_commit...$commit)"
  fi
fi

echo ""
echo "## Deployments of $version to $env"
echo ""
echo "| When (UTC) | Kind | Run | Reason |"
echo "|---|---|---|---|"
jq -r --arg v "$version" 'select(.version == $v)
  | [(.deployedAt | sub("T"; " ") | sub(":[0-9]{2}Z$"; "")), (.kind // "not recorded"),
     (.workflowRun // ""), (.reason // ""),
     (if .testGateOverride then "**Test gate overridden** by " + .testGateOverride.by + ": " + .testGateOverride.reason + ". " else "" end)]
  | @tsv' <<< "$history" | tac | while IFS=$'\t' read -r at kind run reason override; do
  link=""
  if [ -n "$run" ]; then link="[${run##*/}]($run)"; fi
  echo "| $at | $kind | $link | $(md_cell "$override$reason") |"
done
echo ""
echo "Kinds were recorded from 2026-12-22; earlier deployments say \"not recorded\". Full history: \`scripts/release-history.sh $env\`."
