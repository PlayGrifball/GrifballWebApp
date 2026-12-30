#!/usr/bin/env bash
# add-migration-prepare.sh [base ref]   (default origin/master)
#
# The checks and the clean-up before add-migration.yml makes a migration, in a checkout of the branch it runs on.
# Reads from the environment (never from arguments, so a name can't be taken for a command): REF_TYPE (branch|tag),
# BRANCH, DEFAULT_BRANCH, NAME (the migration), REPLACE (true|false).
#
# Refuses master, a tag, a name that isn't PascalCase or is already a migration, a branch that doesn't have master's
# latest migrations, a branch with a migration that a commit on another origin/* branch also has (another pull request's: merged
# in, or stacked: replacing would delete it), and (without REPLACE) a branch that already has a
# migration of its own: a pull request adds at most one per project (check-one-migration.sh). With REPLACE the branch's own
# migrations (the files added since the merge base, none of them another branch's) are deleted and each GrifballContextModelSnapshot.cs is put
# back to the base's, so the new migration is made on top of master's. Hand edits to the removed migrations' Up and Down are
# lost with them. Migrations the base has are never touched.
set -euo pipefail

base=${1:-origin/master}
projects=(SqlServer Postgres Sqlite)
dirs=()
for p in "${projects[@]}"; do dirs+=("GrifballWebApp.Migrations.$p/Migrations"); done

# An annotation ends at a newline: escape them (and %) as the runner expects
fail() {
  local message=$2 cr=$'\r' lf=$'\n'
  message=${message//%/%25}
  message=${message//"$cr"/%0D}
  message=${message//"$lf"/%0A}
  echo "::error title=$1::$message" >&2
  exit 1
}

[[ "${REF_TYPE:-}" == "branch" ]] || fail "Run it on a branch" "This workflow adds a migration to a branch, but it was started on a ${REF_TYPE:-ref} (${BRANCH:-}). Pick the pull request's branch in \"Use workflow from\"."
[[ -n "${BRANCH:-}" && "$BRANCH" != "${DEFAULT_BRANCH:-master}" ]] || fail "Not on ${DEFAULT_BRANCH:-master}" "A migration is never added straight to ${DEFAULT_BRANCH:-master}: pick the pull request's branch in \"Use workflow from\"."
[[ "${NAME:-}" =~ ^[A-Z][A-Za-z0-9]*$ ]] || fail "Bad migration name" "The name \"${NAME:-}\" is not PascalCase: start with a capital letter, then letters and digits only (for example AddMedalPictures)."

# Migrations master gained since the branch left it: the new one would be made against a snapshot the branch lacks
behind=$(git diff --name-only "HEAD...$base" -- "${dirs[@]}")
if [[ -n "$behind" ]]; then
  fail "The branch is behind master" "$base has migration changes this branch lacks (e.g. ${behind%%$'\n'*}). Merge master into the branch first (git merge origin/master), then run this again."
fi

# Migrations on the branch that master doesn't have (.cs files, Designer included, not the snapshot): added since the merge
# base. One is another pull request's, not the branch's own, when a commit that added it is also on another origin/* branch
# (merged in, or the branch is stacked on that one, or one is stacked on this): replacing would delete that migration. The
# branch's own origin/<branch> and the default branch don't count. Every commit in base..HEAD is looked at, merges included
# (an ordinary `git pull` merge, or a migration made again while resolving a merge, adds it in a merge commit).
other_branch_with() { # <file>: prints a branch other than this one that has a commit adding the file
  local commit ref
  while read -r commit; do
    while read -r ref; do
      [[ "$ref" == "origin/${BRANCH:-}" || "$ref" == "$base" || "$ref" == origin/HEAD || "$ref" == origin ]] && continue
      echo "$ref"
      return 0
    done < <(git for-each-ref --contains "$commit" --format='%(refname:short)' refs/remotes/origin)
  done < <(git log -m --no-renames --diff-filter=A --format=%H "$base..HEAD" -- "$1")
  return 1
}
migration_files() {
  grep -E '\.cs$' | grep -v 'ModelSnapshot\.cs$' | sort -u || true
}
mapfile -t added < <(git diff --no-renames --diff-filter=A --name-only "$base...HEAD" -- "${dirs[@]}" | migration_files)
own=()
foreign=()
other=""
for path in "${added[@]}"; do
  [[ -n "$path" ]] || continue
  if found=$(other_branch_with "$path"); then foreign+=("$path"); other=$found; else own+=("$path"); fi
done

if [[ ${#foreign[@]} -gt 0 ]]; then
  printf '  %s\n' "${foreign[@]}" >&2
  fail "Migrations from another branch" "The branch has the migration files above, which a commit on $other also has: they are another pull request's migration (merged in, or that branch is stacked on this one or this one on it). A pull request adds at most one migration per project, so wait until that pull request is merged (then merge $base into this branch), or take the merge out, or delete $other if it is stacked on this branch and no longer needed. Nothing was changed."
fi

if [[ ${#own[@]} -gt 0 && "${REPLACE:-false}" != "true" ]]; then
  printf '  %s\n' "${own[@]}" >&2
  fail "The branch already has a migration" "The branch already adds the migration(s) above, and a pull request adds at most one per project. Put the change in that migration (edit it, or change its Up and Down), or run this again with \"replace\" ticked to remove it and make a new one (its hand edits are lost)."
fi

if [[ "${REPLACE:-false}" == "true" ]]; then
  if [[ ${#own[@]} -gt 0 ]]; then
    echo "Removing the branch's own migration files (hand edits to their Up and Down go with them):"
    printf '  %s\n' "${own[@]}"
    rm -f -- "${own[@]}"
  else
    echo "The branch has no migration of its own to replace."
  fi
fi

# With no migration of its own left, each snapshot is $base's: one left changed (the migration's files deleted by hand) would
# hide the branch's model changes from the new migration
for d in "${dirs[@]}"; do
  git checkout "$base" -- "$d/GrifballContextModelSnapshot.cs"
done
echo "Each GrifballContextModelSnapshot.cs is $base's."

# A name already used by a migration (master's, or the branch's that stays)
used=$(find "${dirs[@]}" -name "*_${NAME}.cs" 2>/dev/null | sort)
if [[ -n "$used" ]]; then
  echo "$used" >&2
  fail "Migration name already used" "A migration named ${NAME} exists (above). Pick another name."
fi
echo "Ready to add ${NAME}."
