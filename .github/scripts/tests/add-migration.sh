#!/usr/bin/env bash
# Tests of add-migration-prepare.sh, add-migration-run.sh, add-migration.mjs collect and add-migration-commit.mjs, on
# throwaway repositories with dotnet and gh stubbed (run.sh runs this file). The files the stub dotnet makes are
# fixtures; no real migration is made here.
#   prepare: refuses a tag, master, a bad or used name, a branch behind master's migrations, and (without replace) a branch
#     that has its own migration; with replace removes only the branch's own migrations and restores the snapshots.
#   run + collect: the migration in all three projects, the changed files copied out, the Up bodies in the summary; an
#     empty migration in every project is "no change" and copies nothing.
#   commit: one createCommitOnBranch with the expected head, the files and deletions; refuses a moved branch and a file
#     outside the Migrations folders.
set -euo pipefail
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
  m="$project/Migrations/20990101000000_$name"
  printf 'public partial class %s : Migration\n{\n    protected override void Up(MigrationBuilder migrationBuilder)\n    {\n%s\n    }\n\n    protected override void Down(MigrationBuilder migrationBuilder)\n    {\n    }\n}\n' "$name" "${STUB_UP-        migrationBuilder.Sql(\"select 1\");}" > "$m.cs"
  echo "// designer $name" > "$m.Designer.cs"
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
elif [[ "$1" == "api" ]]; then
  echo "$STUB_HEAD"
fi
STUB
chmod +x "$work/bin/dotnet" "$work/bin/gh"
export STUB_LOG=$work/log STUB_PAYLOAD=$work/payload.json
: > "$STUB_LOG"

# master: an initial migration and a snapshot per project; the SqlServer project names its EF Core version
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
echo '<Project><ItemGroup><PackageReference Include="Microsoft.EntityFrameworkCore.Design" Version="9.8.7"><PrivateAssets>all</PrivateAssets></PackageReference></ItemGroup></Project>' \
  > "$origin/GrifballWebApp.Migrations.SqlServer/GrifballWebApp.Migrations.SqlServer.csproj"
go add -A; go commit -q -m initial
git clone -q "$origin" "$work/repo"
git -C "$work/repo" config core.hooksPath /dev/null

# prepare <expected exit: ok|fail> <what> <REF_TYPE> <BRANCH> <NAME> <REPLACE> [message regex]
prepare() {
  local want=$1 what=$2 type=$3 branch=$4 name=$5 replace=$6 regex=${7:-}
  if (cd "$work/repo" && REF_TYPE=$type BRANCH=$branch DEFAULT_BRANCH=master NAME=$name REPLACE=$replace "$scripts/add-migration-prepare.sh" origin/master) > "$work/out" 2>&1; then
    [[ $want == ok ]] && ok "prepare: $what" || { bad "prepare: $what passed"; sed 's/^/  | /' "$work/out"; }
  else
    if [[ $want == fail && -z "$regex" ]] || { [[ $want == fail ]] && grep -Eq "^::error title=[^:]*::.*($regex)" "$work/out"; }; then ok "prepare: $what"
    else bad "prepare: $what failed (wanted $want, /$regex/)"; sed 's/^/  | /' "$work/out"; fi
  fi
}
reset() { g checkout -q -f "$1"; g clean -fdq; }

g checkout -q -b feature
prepare fail "a tag is refused" tag v1.0 AddUrl false 'started on a tag'
prepare fail "master is refused" branch master AddUrl false 'never added straight to master'
prepare fail "a lowercase name is refused" branch feature addUrl false 'not PascalCase'
prepare fail "a name with a dash is refused" branch feature 'Add-Url' false 'not PascalCase'
prepare fail "a name with a shell word is refused" branch feature 'X;rm' false 'not PascalCase'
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
if collect AddUrl > "$work/out" 2>&1; then ok "collect: a migration with a body"; else bad "collect failed"; cat "$work/out"; fi
grep -qx 'changed=true' "$work/gh-output" && ok "collect: changed=true" || bad "collect: output"
n=$(cd "$out/files" && find . -type f | wc -l)
[[ $n == 9 ]] && ok "collect: three files per project copied (migration, Designer, snapshot)" || bad "collect: $n files copied"
[[ "$(sort "$out/deleted.txt")" == "$(for p in "${projects[@]}"; do echo "$(dir "$p")/20260101000000_Own.Designer.cs"; echo "$(dir "$p")/20260101000000_Own.cs"; done | sort)" ]] \
  && ok "collect: the replaced migration's files are listed as deleted" || { bad "collect: deleted.txt"; cat "$out/deleted.txt"; }
[[ "$(grep -c '^### .*: Up' "$work/summary")" == 3 ]] && grep -q 'select 1' "$work/summary" && grep -q 'earlier migration' "$work/summary" \
  && ok "collect: the summary lists the files and each project's Up body" || { bad "collect: summary"; cat "$work/summary"; }

# commit, from that output
export GH_TOKEN=x REPOSITORY=owner/repo BRANCH=feature EXPECTED=aaaa111 NAME=AddUrl ACTOR=someone RUN_URL=https://example.invalid/run/1 STUB_HEAD=aaaa111
: > "$work/summary"; : > "$STUB_LOG"
if (PATH="$work/bin:$PATH" GITHUB_STEP_SUMMARY=$work/summary node "$scripts/add-migration-commit.mjs") > "$work/out" 2>&1; then ok "commit: the mutation went out"; else bad "commit failed"; cat "$work/out"; fi
ssh=$(node -e 'const i = JSON.parse(require("fs").readFileSync(process.argv[1])).variables.input; console.log([i.expectedHeadOid, i.branch.branchName, i.branch.repositoryNameWithOwner, i.message.headline, i.fileChanges.additions.length, i.fileChanges.deletions.length].join("|"))' "$STUB_PAYLOAD")
[[ "$ssh" == "aaaa111|feature|owner/repo|feat: add the AddUrl migration|9|6" ]] && ok "commit: expected head, branch, message, 9 additions, 6 deletions" || bad "commit payload: $ssh"
payload() { node -e 'const i = JSON.parse(require("fs").readFileSync(process.argv[1])).variables.input; '"$1" "$STUB_PAYLOAD" "${2:-}"; }
payload 'process.exit(i.message.body.includes("someone") && i.message.body.includes("https://example.invalid/run/1") ? 0 : 1)' && ok "commit: the message names who started the run" || bad "commit: message body"
f=$(payload 'console.log(i.fileChanges.additions.find(a => a.path.endsWith("20990101000000_AddUrl.cs")).path)')
if [[ "$(payload 'process.stdout.write(Buffer.from(i.fileChanges.additions.find(a => a.path === process.argv[2]).contents, "base64").toString())' "$f")" == "$(cat "$out/files/$f")" ]]; then ok "commit: file contents are the made file, base64"; else bad "commit: contents"; fi
grep -q 'git commit --allow-empty' "$work/summary" && grep -q 'starts no other workflows\|starts no other' "$work/summary" && ok "commit: the summary says the checks need the next push, with the commands" || { bad "commit: summary"; cat "$work/summary"; }
if grep -q 'rm -rf\|token' "$STUB_LOG"; then bad "commit: secrets or odd commands in gh calls"; fi

: > "$STUB_LOG"
if (PATH="$work/bin:$PATH" STUB_HEAD=bbbb222 node "$scripts/add-migration-commit.mjs") > "$work/out" 2>&1; then bad "commit: a moved branch passed"
elif grep -q '^::error title=The branch moved::' "$work/out" && ! grep -q graphql "$STUB_LOG"; then ok "commit: a branch that moved is refused before any mutation"
else bad "commit: moved branch"; cat "$work/out"; fi
mkdir -p "$out/files/.github/workflows"; echo x > "$out/files/.github/workflows/evil.cs"
if (PATH="$work/bin:$PATH" node "$scripts/add-migration-commit.mjs") > "$work/out" 2>&1; then bad "commit: a file outside Migrations passed"
elif grep -q 'refusing to commit .github/workflows/evil.cs' "$work/out"; then ok "commit: a file outside the Migrations folders is refused"
else bad "commit: outside file"; cat "$work/out"; fi
rm -rf "$out/files/.github"
if (PATH="$work/bin:$PATH" NAME='x;y' node "$scripts/add-migration-commit.mjs") > "$work/out" 2>&1; then bad "commit: a bad name passed"; else ok "commit: a bad name is refused"; fi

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
