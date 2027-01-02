#!/usr/bin/env bash
# Tests of add-migration-prepare.sh, add-migration-run.sh, add-migration.mjs collect and add-migration-commit.mjs, on
# throwaway repositories with dotnet and gh stubbed (run.sh runs this file). The files the stub dotnet makes are
# fixtures; no real migration is made here.
#   prepare: refuses a tag, master, a bad or used name, a branch behind master's migrations, and (without replace) a branch
#     that has its own migration; with replace removes only the branch's own migrations and restores the snapshots.
#   run + collect: the migration in all three projects, the changed files copied out, the Up bodies in the summary; an
#     empty migration in every project is "no change" and copies nothing.
#   commit: one createCommitOnBranch with the expected head, the files and deletions; refuses a moved branch and what the
#     default branch's own files rule out (a master file deleted or overwritten, a subfolder, a symlink, a big file, the
#     wrong files); the made files pass the repository's own migration checks (check-migrations.mjs and the two scripts).
set -euo pipefail
# The runner's own summary and output files are not ours to write to
unset GITHUB_STEP_SUMMARY GITHUB_OUTPUT
here=$(cd "$(dirname "$0")" && pwd)
scripts=$(dirname "$here")
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
failures=0
ok() { echo "ok: $*"; }
bad() { echo "FAIL: $*"; failures=$((failures + 1)); }

projects=(SqlServer Postgres Sqlite)
dir() { echo "GrifballWebApp.Migrations.$1/Migrations"; }

# Stubs: dotnet makes the migration files `ef migrations add` would (Up from STUB_UP); gh answers the two calls the commit makes
mkdir "$work/bin"
cat > "$work/bin/dotnet" <<'STUB'
#!/usr/bin/env bash
echo "dotnet $*" >> "$STUB_LOG"
if [[ "$1 $2 $3" == "ef migrations add" ]]; then
  name=$4; project=$6
  [[ -n "${STUB_FAIL:-}" && "$project" == *"$STUB_FAIL" ]] && { echo "build failed" >&2; exit 1; }
  up=${STUB_UP-        migrationBuilder.Sql(\"select 1\");}
  [[ -n "${STUB_EMPTY:-}" && "$project" == *"$STUB_EMPTY" ]] && up=""
  id=$(date -u +%Y%m%d%H%M%S)
  m="$project/Migrations/${id}_$name"
  printf 'public partial class %s : Migration\n{\n    protected override void Up(MigrationBuilder migrationBuilder)\n    {\n%s\n    }\n\n    protected override void Down(MigrationBuilder migrationBuilder)\n    {\n    }\n}\n' "$name" "$up" > "$m.cs"
  printf '[Migration("%s_%s")]\npartial class %s\n{\n    protected override void BuildTargetModel(ModelBuilder modelBuilder)\n    {\n        modelBuilder.HasAnnotation("ProductVersion", "x");\n    }\n}\n' "$id" "$name" "$name" > "$m.Designer.cs"
  echo "// snapshot after $name (connection $ConnectionStrings__GrifballWebApp)" >> "$project/Migrations/GrifballContextModelSnapshot.cs"
fi
exit 0
STUB
cat > "$work/bin/gh" <<'STUB'
#!/usr/bin/env bash
echo "gh $*" >> "$STUB_LOG"
if [[ "$1 $2" == "api graphql" ]]; then
  cat > "$STUB_PAYLOAD"
  echo '{"data":{"createCommitOnBranch":{"commit":{"oid":"0123456789abcdef","url":"https://example.invalid/commit/0123456789abcdef"}}}}'
elif [[ "$1 $2" == "api repos/"*"/git/trees/"* ]]; then
  git -C "$STUB_ORIGIN" ls-tree --name-only "${2#*/git/trees/}"
elif [[ "$1" == "api" ]]; then
  echo "$STUB_HEAD"
fi
STUB
chmod +x "$work/bin/dotnet" "$work/bin/gh"
export STUB_LOG=$work/log STUB_PAYLOAD=$work/payload.json STUB_ORIGIN=$work/origin
: > "$STUB_LOG"

# master: an initial migration and a snapshot per project; each project names its EF Core version
origin=$work/origin
git init -q -b master "$origin"
g() { git -C "$work/repo" -c user.name=t -c user.email=t@example.invalid "$@"; }
go() { git -C "$origin" -c user.name=t -c user.email=t@example.invalid "$@"; }
for p in "${projects[@]}"; do
  mkdir -p "$origin/$(dir "$p")"
  echo "// master initial" > "$origin/$(dir "$p")/20250101000000_Initial.cs"
  echo "// master initial designer" > "$origin/$(dir "$p")/20250101000000_Initial.Designer.cs"
  echo "// master snapshot" > "$origin/$(dir "$p")/GrifballContextModelSnapshot.cs"
done
for p in "${projects[@]}"; do
  echo '<Project><ItemGroup><PackageReference Include="Microsoft.EntityFrameworkCore.Design" Version="9.8.7"><PrivateAssets>all</PrivateAssets></PackageReference></ItemGroup></Project>' \
    > "$origin/GrifballWebApp.Migrations.$p/GrifballWebApp.Migrations.$p.csproj"
done
go add -A; go commit -q -m initial
git clone -q "$origin" "$work/repo"
git -C "$work/repo" config core.hooksPath /dev/null

# prepare <expected exit: ok|fail> <what> <REF_TYPE> <BRANCH> <NAME> <REPLACE> [message regex]
prepare() {
  local want=$1 what=$2 type=$3 branch=$4 name=$5 replace=$6 regex=${7:-}
  : > "$work/prep-output"
  if (cd "$work/repo" && GITHUB_OUTPUT=$work/prep-output MINE=${mine:-false} REF_TYPE=$type BRANCH=$branch DEFAULT_BRANCH=master NAME=$name REPLACE=$replace "$scripts/add-migration-prepare.sh" origin/master) > "$work/out" 2>&1; then
    [[ $want == ok ]] && ok "prepare: $what" || { bad "prepare: $what passed"; sed 's/^/  | /' "$work/out"; }
  else
    if [[ $want == fail && -z "$regex" ]] || { [[ $want == fail ]] && grep -Eq "^::error title=[^:]*::.*($regex)" "$work/out"; }; then ok "prepare: $what"
    else bad "prepare: $what failed (wanted $want, /$regex/)"; sed 's/^/  | /' "$work/out"; fi
  fi
}
reset() { g checkout -q -f "$1"; g clean -fdq; }
export RUNNER_TEMP=$work/runner; out=$RUNNER_TEMP/migration
collect() { (cd "$work/repo" && GITHUB_STEP_SUMMARY=$work/summary GITHUB_OUTPUT=$work/gh-output node "$scripts/add-migration.mjs" collect --name "$1" --out "$out"); }

g checkout -q -b feature
prepare fail "a tag is refused" tag v1.0 AddUrl false 'started on a tag'
prepare fail "master is refused" branch master AddUrl false 'never added straight to master'
prepare fail "a lowercase name is refused" branch feature addUrl false 'not PascalCase'
prepare fail "a name with a dash is refused" branch feature 'Add-Url' false 'not PascalCase'
prepare fail "a name with a shell word is refused" branch feature 'X;rm' false 'not PascalCase'
prepare fail "a name with a newline is refused" branch feature $'Bad\nname' false 'Bad%0Aname" is not PascalCase'
[[ "$(grep -c '^::error' "$work/out")" == 1 && "$(grep -c '' "$work/out")" == 1 ]] && ok "prepare: the annotation of a name with a newline is one line" || { bad "prepare: newline in the annotation"; cat "$work/out"; }
prepare fail "a name master already has is refused" branch feature Initial false 'Initial exists'
prepare ok "a branch with no migration of its own, without replace" branch feature AddUrl false
prepare ok "replace on a branch with none" branch feature AddUrl true
if (cd "$work/repo" && for p in "${projects[@]}"; do cmp -s "$(dir "$p")/GrifballContextModelSnapshot.cs" <(git show "origin/master:$(dir "$p")/GrifballContextModelSnapshot.cs") || exit 1; done); then ok "prepare: replace puts the snapshots back to master's"; else bad "prepare: snapshots"; fi
reset feature

# The branch's own migration (SqlServer, Postgres, Sqlite), with changed snapshots
for p in "${projects[@]}"; do
  d="$work/repo/$(dir "$p")"
  echo "// own" > "$d/20260101000000_Own.cs"; echo "// own designer" > "$d/20260101000000_Own.Designer.cs"
  echo "// snapshot with own" > "$d/GrifballContextModelSnapshot.cs"
done
g add -A; g commit -q -m "own migration"
prepare fail "a branch with its own migration is refused without replace, saying to use it" branch feature AddUrl false 'already adds.*run this again with "replace"'
prepare fail "its own name is used, without replace, still refused for the migration" branch feature Own false 'already adds'
prepare ok "replace removes the branch's own migration" branch feature AddUrl true
gone=1
for p in "${projects[@]}"; do
  d="$work/repo/$(dir "$p")"
  [[ ! -e "$d/20260101000000_Own.cs" && ! -e "$d/20260101000000_Own.Designer.cs" ]] || gone=0
  [[ -e "$d/20250101000000_Initial.cs" && -e "$d/20250101000000_Initial.Designer.cs" ]] || gone=0
  [[ "$(cat "$d/GrifballContextModelSnapshot.cs")" == "// master snapshot" ]] || gone=0
done
[[ $gone == 1 ]] && ok "prepare: replace removed only the branch's files, kept master's, restored the snapshots" || bad "prepare: replace left the wrong files"
reset feature
prepare ok "replace may reuse the name of the migration it removes" branch feature Own true

# A migration that came in by merging another unmerged branch is not the branch's own: replace would delete it
reset feature
g checkout -q -b sibling origin/master
for p in "${projects[@]}"; do echo "// sibling" > "$work/repo/$(dir "$p")/20260301000000_Sibling.cs"; echo "// sibling designer" > "$work/repo/$(dir "$p")/20260301000000_Sibling.Designer.cs"; done
g add -A; g commit -q -m "sibling migration"
g push -q origin sibling:refs/heads/sibling; g fetch -q origin
g checkout -q feature; g merge -q --no-ff -m "merge sibling" sibling
prepare fail "a migration merged in from another unmerged branch is refused with replace, naming that branch" branch feature AddUrl true 'on origin/sibling, a branch this one contains'
mine=true; prepare fail "and confirming 'mine' does not change that: the clear case stays refused" branch feature AddUrl true 'on origin/sibling, a branch this one contains'; mine=false
prepare fail "and without replace" branch feature AddUrl false 'another pull request.s migration'
[[ -e "$work/repo/$(dir SqlServer)/20260301000000_Sibling.cs" && -e "$work/repo/$(dir Sqlite)/20260101000000_Own.cs" ]] && ok "prepare: nothing was removed" || bad "prepare: files removed"
g reset -q --hard HEAD~1

# More ways a branch gets its migration. Each starts from master; the origin has the other branches (origin/*).
own_files() { # own_files <name>: a migration of that name in each project
  for p in "${projects[@]}"; do echo "// $1" > "$work/repo/$(dir "$p")/20260401000000_$1.cs"; echo "// $1 designer" > "$work/repo/$(dir "$p")/20260401000000_$1.Designer.cs"; echo "// snapshot $1" > "$work/repo/$(dir "$p")/GrifballContextModelSnapshot.cs"; done
}
removed() { [[ ! -e "$work/repo/$(dir SqlServer)/20260401000000_$1.cs" ]]; }
# An ordinary pull: this workflow committed the migration (on origin/pulled), the clone has an unpushed commit of its own, git pull merges
g checkout -q -b pulled origin/master; echo a > "$work/repo/note.txt"; g add note.txt; g commit -q -m "start"
g checkout -q -b pulled-remote; own_files Pulled; g add -A; g commit -q -m "migration (made by the workflow)"
g push -q origin pulled-remote:refs/heads/pulled; g fetch -q origin
g checkout -q pulled; echo b >> "$work/repo/note.txt"; g commit -q -am "local commit"; g merge -q --no-edit origin/pulled
prepare ok "replace after an ordinary git pull merge: the migration made on the branch is the branch's own" branch pulled AddUrl true
removed Pulled && ok "prepare: and it was removed" || bad "prepare: the pulled migration stayed"
reset pulled
# The migration was remade while resolving a merge: only the merge commit adds it
g checkout -q -b remade origin/master; echo a > "$work/repo/note2.txt"; g add note2.txt; g commit -q -m "start"
g checkout -q -b remade-side; echo s > "$work/repo/side.txt"; g add side.txt; g commit -q -m "side"
g checkout -q remade; echo r >> "$work/repo/note2.txt"; g commit -q -am "r"; g merge -q --no-commit --no-ff remade-side > /dev/null || true
own_files Remade; g add -A; g commit -q -m "merge, with the migration made again"
prepare ok "replace when the migration was remade in a merge commit" branch remade AddUrl true
removed Remade && ok "prepare: and it was removed" || bad "prepare: the remade migration stayed"
reset remade
# A branch stacked on another: the parent's commits are on the child's first-parent line, and on origin/parent
g checkout -q -b parent origin/master; own_files Parent; g add -A; g commit -q -m "parent migration"
g push -q origin parent:refs/heads/parent; g checkout -q -b child parent; echo c > "$work/repo/child.txt"; g add child.txt; g commit -q -m "child"; g fetch -q origin
prepare fail "a stacked child is refused with replace, naming the parent's branch" branch child AddUrl true 'on origin/parent, a branch this one contains'
mine=true; prepare fail "the child stays refused with 'mine' too" branch child AddUrl true 'on origin/parent, a branch this one contains'; mine=false
removed Parent && bad "prepare: the parent's migration was removed" || ok "prepare: the parent's migration stayed"
g push -q origin child:refs/heads/child; g fetch -q origin; g checkout -q parent
prepare fail "the parent itself is refused once a branch stacked on it exists: the direction is unclear, and it says so, naming that branch" branch parent AddUrl true 'Git can.t tell.*origin/child|origin/child has commits.*Git can.t tell'
removed Parent && bad "prepare: the parent's migration was removed without a confirmation" || ok "prepare: nothing was removed without the confirmation"
mine=true; prepare ok "the parent can confirm 'These migrations are mine' and replace" branch parent AddUrl true; mine=false
removed Parent && ok "prepare: and its migration was removed" || bad "prepare: the confirmed migration stayed"
reset parent
mine=true; prepare fail "'mine' is only for the unclear case: a name used on master is still refused" branch parent Initial true 'Initial exists'; mine=false
reset parent
g push -q origin --delete child; g fetch -q --prune origin
reset parent
prepare ok "the parent is fine again once the stacked branch is gone" branch parent AddUrl true
reset parent
# A child stacked on a parent whose migration was remade in a merge commit: only that merge commit adds the files, so a log that skips merges would call them the child's own
g checkout -q -b rparent origin/master; echo a > "$work/repo/note3.txt"; g add note3.txt; g commit -q -m "start"
g checkout -q -b rparent-side; echo s > "$work/repo/side3.txt"; g add side3.txt; g commit -q -m "side"
g checkout -q rparent; echo r >> "$work/repo/note3.txt"; g commit -q -am "r"; g merge -q --no-commit --no-ff rparent-side > /dev/null 2>&1 || true
own_files Rparent; g add -A; g commit -q -m "merge, with the migration made again"
g push -q origin rparent:refs/heads/rparent; g checkout -q -b rchild rparent; echo c > "$work/repo/child3.txt"; g add child3.txt; g commit -q -m "child"; g fetch -q origin
prepare fail "a child of a branch that remade its migration in a merge commit is refused, naming the parent" branch rchild AddUrl true 'on origin/rparent, a branch this one contains'
reset rchild

# A plain branch: its own migration is its own
g checkout -q -b plain origin/master; own_files Plain; g add -A; g commit -q -m "plain migration"
prepare ok "a plain branch with its own migration, replace" branch plain AddUrl true
removed Plain && ok "prepare: and it was removed" || bad "prepare: the plain migration stayed"
reset plain
# The branch's migration files were deleted by hand but its snapshot was left changed: restored, so its changes are not lost
g rm -q "$(dir SqlServer)/20260401000000_Plain.cs" "$(dir SqlServer)/20260401000000_Plain.Designer.cs" "$(dir Postgres)/20260401000000_Plain.cs" "$(dir Postgres)/20260401000000_Plain.Designer.cs" "$(dir Sqlite)/20260401000000_Plain.cs" "$(dir Sqlite)/20260401000000_Plain.Designer.cs"
g commit -q -m "delete the migration files by hand"
prepare ok "no migration of its own, replace off, a stale snapshot" branch plain AddUrl false
stale=1; for p in "${projects[@]}"; do [[ "$(cat "$work/repo/$(dir "$p")/GrifballContextModelSnapshot.cs")" == "// master snapshot" ]] || stale=0; done
[[ $stale == 1 ]] && ok "prepare: the stale snapshots are put back to master's" || bad "prepare: a stale snapshot was kept"
grep -q '^::warning title=Stale snapshots' "$work/out" && grep -q '^stale_fix=git checkout origin/master -- .*SqlServer.*Postgres.*Sqlite\|^stale_fix=git checkout origin/master -- .*Migrations' "$work/prep-output" \
  && ok "prepare: a stale snapshot is warned about, with the git command that puts them back" || { bad "prepare: no stale warning"; cat "$work/out" "$work/prep-output"; }
# ... and when the run then finds no model change, the summary and a warning say the branch keeps them
(cd "$work/repo" && STUB_UP= PATH="$work/bin:$PATH" "$scripts/add-migration-run.sh" Nothing) > /dev/null 2>&1
rm -rf "$out"; : > "$work/summary"; : > "$work/gh-output"
if STALE_FIX=$(sed -n 's/^stale_fix=//p' "$work/prep-output") collect Nothing > "$work/out" 2>&1 && grep -qx 'changed=false' "$work/gh-output" \
  && grep -q '^::warning title=Stale snapshots' "$work/out" && grep -q 'git checkout origin/master -- ' "$work/summary" && grep -q 'snapshots are stale' "$work/summary"; then ok "collect: no change on a branch with stale snapshots says so, with the command"
else bad "collect: stale snapshots with no change"; cat "$work/out" "$work/summary"; fi
# ... unless an empty migration was asked for: it is collected, for SQL to be written into it
rm -rf "$out"; : > "$work/summary"; : > "$work/gh-output"
if ALLOW_EMPTY=true collect Nothing > "$work/out" 2>&1 && grep -qx 'changed=true' "$work/gh-output" && [[ $(find "$out/files" -type f -name '*_Nothing.cs' | wc -l) == 3 ]] \
  && grep -q '// (empty)' "$work/summary"; then ok "collect: an empty migration asked for is collected"
else bad "collect: empty migration asked for"; cat "$work/out" "$work/summary"; fi
rm -rf "$out"
reset feature

# Behind master: master gains a migration the branch lacks
go checkout -q -b scratch
for p in "${projects[@]}"; do echo "// newer" > "$origin/$(dir "$p")/20250601000000_Newer.cs"; done
go add -A; go commit -q -m "master migration"; go checkout -q master; go merge -q scratch
reset feature
g fetch -q origin
prepare fail "a branch behind master's migrations is refused, saying to merge master" branch feature AddUrl true 'Merge master into the branch'
g merge -q -m merge origin/master
prepare ok "after merging master, replace works again" branch feature AddUrl true
prepare fail "a name of the newest master migration is refused" branch feature Newer true 'Newer exists'

# run + collect, with the branch's own migration replaced
export RUNNER_TEMP=$work/runner; out=$RUNNER_TEMP/migration
collect() { (cd "$work/repo" && GITHUB_STEP_SUMMARY=$work/summary GITHUB_OUTPUT=$work/gh-output node "$scripts/add-migration.mjs" collect --name "$1" --out "$out"); }
reset feature
(cd "$work/repo" && REF_TYPE=branch BRANCH=feature DEFAULT_BRANCH=master NAME=AddUrl REPLACE=true "$scripts/add-migration-prepare.sh" origin/master) > /dev/null 2>&1
: > "$STUB_LOG"; : > "$work/summary"; : > "$work/gh-output"
if (cd "$work/repo" && PATH="$work/bin:$PATH" "$scripts/add-migration-run.sh" AddUrl) > "$work/out" 2>&1; then ok "run: the three projects"; else bad "run failed"; cat "$work/out"; fi
for p in "${projects[@]}"; do
  grep -q "dotnet ef migrations add AddUrl --project GrifballWebApp.Migrations.$p --startup-project GrifballWebApp.Migrations.$p" "$STUB_LOG" || bad "run: no ef add for $p"
  grep -q "dotnet restore GrifballWebApp.Migrations.$p" "$STUB_LOG" || bad "run: no restore for $p"
done
grep -q 'dotnet tool install --global dotnet-ef --version 9.8.7' "$STUB_LOG" && ok "run: dotnet-ef at the version the project references" || bad "run: dotnet-ef version"
grep -q 'connection Data Source=design.db' "$work/repo/$(dir Sqlite)/GrifballContextModelSnapshot.cs" && ok "run: a placeholder connection string, no database" || bad "run: connection string"
# The projects must agree on the EF version
sed -i 's/9.8.7/9.9.9/' "$work/repo/GrifballWebApp.Migrations.Postgres/GrifballWebApp.Migrations.Postgres.csproj"
if (cd "$work/repo" && PATH="$work/bin:$PATH" "$scripts/add-migration-run.sh" AddUrl) > "$work/out" 2>&1; then bad "run: mixed EF versions passed"
elif grep -q '^::error::the migrations projects reference different .*SqlServer=9.8.7 Postgres=9.9.9' "$work/out"; then ok "run: different EF versions in the projects fail, naming them"
else bad "run: mixed versions"; cat "$work/out"; fi
git -C "$work/repo" checkout -q -- GrifballWebApp.Migrations.Postgres/GrifballWebApp.Migrations.Postgres.csproj
if collect AddUrl > "$work/out" 2>&1; then ok "collect: a migration with a body"; else bad "collect failed"; cat "$work/out"; fi
grep -qx 'changed=true' "$work/gh-output" && ok "collect: changed=true" || bad "collect: output"
n=$(cd "$out/files" && find . -type f | wc -l)
[[ $n == 9 ]] && ok "collect: three files per project copied (migration, Designer, snapshot)" || bad "collect: $n files copied"
[[ "$(sort "$out/deleted.txt")" == "$(for p in "${projects[@]}"; do echo "$(dir "$p")/20260101000000_Own.Designer.cs"; echo "$(dir "$p")/20260101000000_Own.cs"; done | sort)" ]] \
  && ok "collect: the replaced migration's files are listed as deleted" || { bad "collect: deleted.txt"; cat "$out/deleted.txt"; }
[[ "$(grep -c '^### .*: Up' "$work/summary")" == 3 ]] && grep -q 'select 1' "$work/summary" && grep -q 'earlier migration' "$work/summary" \
  && ok "collect: the summary lists the files and each project's Up body" || { bad "collect: summary"; cat "$work/summary"; }

# What was made passes the repository's own migration checks (the ids are real: the stub stamps the time as the tool does)
g checkout -q -b made; g commit -q -m "made"
made=1
for p in "${projects[@]}"; do (cd "$work/repo" && node "$scripts/check-migrations.mjs" --dir "$(dir "$p")" --base origin/master) > "$work/out" 2>&1 || { made=0; cat "$work/out"; }; done
(cd "$work/repo" && "$scripts/check-one-migration.sh" origin/master && "$scripts/check-master-migrations.sh" origin/master) > "$work/out" 2>&1 || { made=0; cat "$work/out"; }
[[ $made == 1 ]] && ok "collect: the migrations pass check-migrations, check-one-migration and check-master-migrations" || bad "collect: the made migrations fail the repository's checks"
reset feature

# commit, from that output
export DEFAULT_BRANCH=master GH_TOKEN=secret-token-value
export REPOSITORY=owner/repo BRANCH=feature EXPECTED=aaaa111 NAME=AddUrl ACTOR=someone RUN_URL=https://example.invalid/run/1 STUB_HEAD=aaaa111
: > "$work/summary"; : > "$STUB_LOG"
if (PATH="$work/bin:$PATH" GITHUB_STEP_SUMMARY=$work/summary node "$scripts/add-migration-commit.mjs") > "$work/out" 2>&1; then ok "commit: the mutation went out"; else bad "commit failed"; cat "$work/out"; fi
ssh=$(node -e 'const i = JSON.parse(require("fs").readFileSync(process.argv[1])).variables.input; console.log([i.expectedHeadOid, i.branch.branchName, i.branch.repositoryNameWithOwner, i.message.headline, i.fileChanges.additions.length, i.fileChanges.deletions.length].join("|"))' "$STUB_PAYLOAD")
[[ "$ssh" == "aaaa111|feature|owner/repo|feat: add the AddUrl migration|9|6" ]] && ok "commit: expected head, branch, message, 9 additions, 6 deletions" || bad "commit payload: $ssh"
payload() { node -e 'const i = JSON.parse(require("fs").readFileSync(process.argv[1])).variables.input; '"$1" "$STUB_PAYLOAD" "${2:-}"; }
payload 'process.exit(i.message.body.includes("someone") && i.message.body.includes("https://example.invalid/run/1") ? 0 : 1)' && ok "commit: the message names who started the run" || bad "commit: message body"
f=$(payload 'console.log(i.fileChanges.additions.find(a => a.path.endsWith("_AddUrl.cs")).path)')
if [[ "$(payload 'process.stdout.write(Buffer.from(i.fileChanges.additions.find(a => a.path === process.argv[2]).contents, "base64").toString())' "$f")" == "$(cat "$out/files/$f")" ]]; then ok "commit: file contents are the made file, base64"; else bad "commit: contents"; fi
grep -q 'Approve workflows to run' "$work/summary" && grep -q 'git commit --allow-empty' "$work/summary" && grep -q 'wait for approval' "$work/summary" \
  && ok "commit: the summary says the pull request's checks wait for approval, with the empty commit as the fallback" || { bad "commit: summary"; cat "$work/summary"; }
# What gh was asked, in order: the default branch's three Migrations folders, the branch head, then one mutation; the token only in the environment
kinds=$(awk '{print $3}' "$STUB_LOG" | sed -E 's#^repos/[^/]+/[^/]+/git/(trees|ref)/.*#\1#' | tr '\n' ' ')
if [[ "$kinds" == "trees trees trees ref graphql " ]] && ! grep -q secret-token-value "$STUB_LOG"; then ok "commit: gh read the default branch's folders and the branch head, then made one commit; no token on a command line"
else bad "commit: gh calls were: $kinds"; cat "$STUB_LOG"; fi
grep -q 'git/trees/master:GrifballWebApp.Migrations.SqlServer/Migrations' "$STUB_LOG" && ok "commit: the default branch's folder is read by name" || bad "commit: trees path"

: > "$STUB_LOG"
if (PATH="$work/bin:$PATH" STUB_HEAD=bbbb222 node "$scripts/add-migration-commit.mjs") > "$work/out" 2>&1; then bad "commit: a moved branch passed"
elif grep -q '^::error title=The branch moved::' "$work/out" && ! grep -q graphql "$STUB_LOG"; then ok "commit: a branch that moved is refused before any mutation"
else bad "commit: moved branch"; cat "$work/out"; fi
# A branch name with a slash and a space: encoded in the API path, not in the payload
: > "$STUB_LOG"
(PATH="$work/bin:$PATH" BRANCH='fix/a b' node "$scripts/add-migration-commit.mjs") > "$work/out" 2>&1 || cat "$work/out"
grep -q 'git/ref/heads/fix/a%20b ' "$STUB_LOG" && ok "commit: the branch name is URL-encoded in the API path" || { bad "commit: branch encoding"; cat "$STUB_LOG"; }
if (PATH="$work/bin:$PATH" BRANCH=master node "$scripts/add-migration-commit.mjs") > "$work/out" 2>&1; then bad "commit: the default branch passed"; else ok "commit: the default branch is refused"; fi

# The artifact is not trusted: each case changes a copy of the files and must be refused before any mutation
refused() { # refused <what> <message regex> <shell commands run in the copy's migration folder, $m>
  local what=$1 regex=$2 m="$work/case/migration"
  rm -rf "$work/case"; mkdir -p "$work/case"; cp -a "$out" "$m"
  (cd "$m" && eval "$3")
  : > "$STUB_LOG"
  if (PATH="$work/bin:$PATH" RUNNER_TEMP="$work/case" node "$scripts/add-migration-commit.mjs") > "$work/out2" 2>&1; then bad "commit: $what passed"
  elif grep -Eq "^::error title=Not committed::.*($regex)" "$work/out2" && ! grep -q 'api graphql' "$STUB_LOG"; then ok "commit: $what is refused before any mutation"
  else bad "commit: $what: wrong refusal"; cat "$work/out2"; fi
}
S=$(dir SqlServer); P=$(dir Postgres); Q=$(dir Sqlite)
refused "a deletion of a file master has" 'refusing to delete .*20250101000000_Initial.cs: the default branch has it' "echo $S/20250101000000_Initial.cs > deleted.txt"
refused "an overwrite of a file master has" 'refusing to commit .*20250101000000_Initial.cs: the default branch has it already' "rm files/$Q/*.Designer.cs; echo x > files/$Q/20250101000000_Initial.cs"
refused "a file in a subfolder" 'sub/x.cs: not a file of a Migrations folder' "mkdir files/$P/sub; mv files/$P/*.Designer.cs files/$P/sub/x.cs"
refused "a symlink" 'not a regular file' "rm files/$Q/*_AddUrl.cs; ln -s /etc/hostname files/$Q/20260101000000_AddUrl.cs"
refused "an oversized file" 'more than a migration file has' "truncate -s 9M files/$S/GrifballContextModelSnapshot.cs"
refused "a tenth file" 'too many files' "echo x > files/$S/20260102000000_Extra.cs"
refused "a migration under another name" 'expected one new migration named AddUrl, found 0' "for f in files/$P/*_AddUrl*; do mv \$f \${f/AddUrl/Other}; done"
refused "a file outside the Migrations folders" 'refusing to commit .github/workflows/evil.cs: not a file of a Migrations folder' "rm files/$S/*.Designer.cs; mkdir -p files/.github/workflows; echo x > files/.github/workflows/evil.cs"
refused "a deletion outside the Migrations folders" 'refusing to delete .github/workflows/ci.yml' "echo .github/workflows/ci.yml > deleted.txt"
refused "a snapshot missing" 'expected exactly' "rm files/$S/GrifballContextModelSnapshot.cs"
if (PATH="$work/bin:$PATH" NAME='x;y' node "$scripts/add-migration-commit.mjs") > "$work/out" 2>&1; then bad "commit: a bad name passed"; else ok "commit: a bad name is refused"; fi

# A migration that is empty in only some projects is still a change: all nine files
reset feature
(cd "$work/repo" && REF_TYPE=branch BRANCH=feature DEFAULT_BRANCH=master NAME=Partial REPLACE=true "$scripts/add-migration-prepare.sh" origin/master) > /dev/null 2>&1
(cd "$work/repo" && STUB_EMPTY=Sqlite PATH="$work/bin:$PATH" "$scripts/add-migration-run.sh" Partial) > /dev/null 2>&1
rm -rf "$out"; : > "$work/gh-output"
if collect Partial > "$work/out" 2>&1 && grep -qx 'changed=true' "$work/gh-output" && [[ "$(cd "$out/files" && find . -type f | wc -l)" == 9 ]]; then ok "collect: a migration empty in one project only is committed, all nine files"
else bad "collect: partly empty"; cat "$work/out"; fi

# Folding two own migrations per project into one (check-one-migration.sh's advice): prepare, collect and commit all accept 12 deletions
reset feature
g checkout -q -b fold origin/master
for n in One Two; do for p in "${projects[@]}"; do echo "// $n" > "$work/repo/$(dir "$p")/2026050100000${#n}_$n.cs"; echo "// $n designer" > "$work/repo/$(dir "$p")/2026050100000${#n}_$n.Designer.cs"; done; done
g add -A; g commit -q -m "two migrations"
prepare ok "replace on a branch with two migrations per project" branch fold AddUrl true
(cd "$work/repo" && PATH="$work/bin:$PATH" "$scripts/add-migration-run.sh" AddUrl) > /dev/null 2>&1
rm -rf "$out"; : > "$work/gh-output"
if collect AddUrl > "$work/out" 2>&1 && [[ "$(grep -c '' "$out/deleted.txt")" == 12 ]]; then ok "collect: twelve deleted files"; else bad "collect: fold"; cat "$work/out"; fi
: > "$STUB_LOG"
if (PATH="$work/bin:$PATH" BRANCH=fold node "$scripts/add-migration-commit.mjs") > "$work/out" 2>&1 && [[ "$(payload 'console.log(i.fileChanges.deletions.length)')" == 12 ]]; then ok "commit: twelve deletions go out in one commit"
else bad "commit: fold"; cat "$work/out"; fi
reset feature

# an empty migration everywhere: no change, nothing copied
reset feature
(cd "$work/repo" && REF_TYPE=branch BRANCH=feature DEFAULT_BRANCH=master NAME=Nothing REPLACE=true "$scripts/add-migration-prepare.sh" origin/master) > /dev/null 2>&1
(cd "$work/repo" && STUB_UP= PATH="$work/bin:$PATH" "$scripts/add-migration-run.sh" Nothing) > /dev/null 2>&1
rm -rf "$out"; : > "$work/summary"; : > "$work/gh-output"
if collect Nothing > "$work/out" 2>&1 && grep -qx 'changed=false' "$work/gh-output" && [[ ! -e "$out" ]] && grep -q 'no change' "$work/summary"; then ok "collect: an empty Up and Down in every project commits nothing and says so"
else bad "collect: no change"; cat "$work/out" "$work/summary"; fi

# one project failing stops the run, naming nothing made after it
reset feature
if (cd "$work/repo" && STUB_FAIL=Postgres PATH="$work/bin:$PATH" "$scripts/add-migration-run.sh" AddUrl) > "$work/out" 2>&1; then bad "run: a failing project passed"; else ok "run: a failing dotnet ef fails the run"; fi

if [[ "$failures" != 0 ]]; then echo "$failures add-migration failure(s)"; exit 1; fi
echo "All add-migration tests passed."
