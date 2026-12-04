#!/usr/bin/env bash
# Pins each Dockerfile's base images by digest: every "FROM image:tag" with no @sha256 becomes
# "FROM image:tag@sha256:<the tag's digest now>" (its multi-platform index). Usage: pin-image-digests.sh [Dockerfile...]
# (default: every file named Dockerfile in the repository, the files Renovate pins: renovate.json). Skipped: images
# already pinned, earlier stages (FROM build AS publish), build arguments ($VAR) and scratch.
#
# Why: Renovate moves the .NET images' tag in the .NET major PR from .NET's release list, which has no digests, so that
# PR leaves them unpinned; Renovate pins digests only on master's Dockerfiles, after the merge. apk-lock.yml runs this
# on Renovate's PRs before it re-resolves apk.lock, so the PR builds from pinned images (docs/reproducible-builds.md).
# Needs Docker with Buildx.
set -euo pipefail

if (($# == 0)); then
  mapfile -t files < <(git ls-files ':(glob)**/Dockerfile')
  set -- "${files[@]}"
fi

digest() { docker buildx imagetools inspect "$1" --format '{{.Manifest.Digest}}'; }

for file in "$@"; do
  stages=" "
  out=$(mktemp)
  while IFS= read -r line || [[ -n "$line" ]]; do
    if [[ "$line" =~ ^([[:space:]]*FROM[[:space:]]+)((--[^[:space:]]+[[:space:]]+)*)([^[:space:]]+)(.*)$ ]]; then
      head="${BASH_REMATCH[1]}${BASH_REMATCH[2]}" image=${BASH_REMATCH[4]} tail=${BASH_REMATCH[5]}
      if [[ "$tail" =~ [[:space:]][Aa][Ss][[:space:]]+([^[:space:]]+) ]]; then
        stage=${BASH_REMATCH[1],,}
      else
        stage=""
      fi
      if [[ "$image" != *@* && "$image" != *'$'* && "${image,,}" != scratch && "$stages" != *" ${image,,} "* ]]; then
        pinned=$(digest "$image") || pinned=""
        [[ "$pinned" =~ ^sha256:[0-9a-f]{64}$ ]] || { echo "::error::No digest for $image ($file): '$pinned'" >&2; exit 1; }
        line="$head$image@$pinned$tail"
        echo "$file: $image@$pinned"
      fi
      [[ -z "$stage" ]] || stages+="$stage "
    fi
    printf '%s\n' "$line" >> "$out"
  done < "$file"
  if cmp -s "$out" "$file"; then rm "$out"; else cat "$out" > "$file"; rm "$out"; fi
done
