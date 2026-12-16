#!/usr/bin/env bash
# rebuild-image.sh <client|server> [master commit, default HEAD]
#
# Rebuilds an image from the checked-out commit from nothing, as docker-publish.yml builds it, and prints its digest:
# a new builder on the BuildKit CI pins (BUILDKIT in docker-publish.yml), no cache, the commit's time as
# SOURCE_DATE_EPOCH. The same commit gives the same digest (docs/reproducible-builds.md); with a published image for the
# commit (sha-<7>), it's compared. reproducible.yml runs this too (weekly).
#
# The server image carries master's migration list (master-migrations.sh): for a commit on master, master is the commit
# itself (HEAD, the default); for a preview, the master commit its build read. Needs a full clone (not shallow), Docker
# with Buildx, and emulation for each platform this machine can't run (the script says how).
# Env: PLATFORMS (default linux/amd64,linux/arm64); OCI_OUT, to also write the image there as an OCI layout tarball (from
# the same builder, nothing rebuilt), for diff-oci.py; COMPARE=false, to skip the comparison with the published image.
# BUILDKITD_CONFIG: a buildkitd.toml's text for the builder (reproducible.yml's Docker Hub mirror). Writes digest= to $GITHUB_OUTPUT when it's set.
set -euo pipefail

image=${1:?usage: $0 <client|server> [master commit]}
master=${2:-HEAD}
platforms=${PLATFORMS:-linux/amd64,linux/arm64}
case "$image" in
  client) context=grifballwebapp.client; dockerfile=grifballwebapp.client/Dockerfile; package=grifballwebappclient ;;
  server) context=.; dockerfile=GrifballWebApp.Server/Dockerfile; package=grifballwebappserver ;;
  *) echo "usage: $0 <client|server> [master commit]" >&2; exit 1 ;;
esac

buildkit=$(sed -n -E 's/^  BUILDKIT: image=(.*)$/\1/p' .github/workflows/docker-publish.yml)
[[ -n "$buildkit" ]] || { echo "No BUILDKIT in .github/workflows/docker-publish.yml" >&2; exit 1; }
epoch=$(git log -1 --format=%ct)
if [[ "$image" = server ]]; then
  .github/scripts/master-migrations.sh .master-migrations "$master"
fi

builder="rebuild-$$"
# BUILDKITD_CONFIG, when set, is a buildkitd.toml's text (CI's: a mirror of Docker Hub for the Dockerfiles' FROM pulls).
# Where the base images come from doesn't change the image.
config=()
configfile=$(mktemp)
if [[ -n "${BUILDKITD_CONFIG:-}" ]]; then
  printf '%s\n' "$BUILDKITD_CONFIG" > "$configfile"
  config=(--buildkitd-config "$configfile")
fi
docker buildx create --name "$builder" --driver docker-container --driver-opt "image=$buildkit" "${config[@]}" > /dev/null
trap 'docker buildx rm -f "$builder" > /dev/null 2>&1 || true; rm -f "$configfile"' EXIT
supported=$(docker buildx inspect --bootstrap "$builder" | sed -n -E 's/^Platforms:[[:space:]]*//p')
for platform in ${platforms//,/ }; do
  if ! grep -qE "(^|[ ,])$platform(\*)?(,|$)" <<< "$supported"; then
    echo "This machine can't build $platform. Install emulation for it, then run this again:" >&2
    echo "  docker run --privileged --rm tonistiigi/binfmt --install ${platform#linux/}" >&2
    exit 1
  fi
done

metadata=$(mktemp)
build() {
  docker buildx build --builder "$builder" --platform "$platforms" --provenance=false \
    --build-arg "SOURCE_DATE_EPOCH=$epoch" \
    --build-arg "SOURCE_REVISION=$(git rev-parse HEAD)" \
    -f "$dockerfile" "$@" "$context"
}
build --no-cache --output type=image,push=false,rewrite-timestamp=true --metadata-file "$metadata"
[[ -z "${OCI_OUT:-}" ]] || build --output "type=oci,dest=$OCI_OUT,rewrite-timestamp=true"
digest=$(grep -o '"containerimage.digest": *"sha256:[0-9a-f]*"' "$metadata" | grep -o 'sha256:[0-9a-f]*')
[[ -n "$digest" ]] || { echo "No digest in the build's metadata" >&2; exit 1; }
[[ -z "${GITHUB_OUTPUT:-}" ]] || echo "digest=$digest" >> "$GITHUB_OUTPUT"
echo "Rebuilt $image ($platforms): $digest"

[[ "${COMPARE:-true}" != false ]] || exit 0
# Exactly 7 characters, as docker/metadata-action tags it: --short=7 lengthens an ambiguous prefix
head=$(git rev-parse HEAD)
published="ghcr.io/playgrifball/$package:sha-${head:0:7}"
if remote=$(docker buildx imagetools inspect "$published" --format '{{json .Manifest.Digest}}' 2> /dev/null); then
  remote=${remote//\"/}
  echo "Published $published: $remote"
  if [[ "$remote" = "$digest" ]]; then
    echo "Same image, byte for byte."
  else
    echo "Different. (A preview is amd64 only: PLATFORMS=linux/amd64, with the master commit its build read.)"
    exit 2
  fi
fi
