#!/usr/bin/env bash
# Tests of .github/scripts: bash .github/scripts/tests/run.sh (the Migrations workflow runs them).
#   check-master-migrations.sh: every fixtures/pass-*.txt (git diff --name-status output) passes; every
#     fixtures/fail-*.txt fails, listing exactly the lines of its .expect; then the same on a real
#     repository, from a branch against its master.
#   master-migrations.sh: a repository whose master regenerated a migration in a merged branch, then
#     renamed one: "now" and "ever" lists as the preview reset expects them.
#   check-one-migration.sh: one new migration per project passes; a second in one project fails, naming both.
#   apk-archive.sh --check: the lock's tag and whether its release is published (gh stubbed).
#   changed-areas.sh: the workflows' backend/frontend/images flags for a PR's files (gh stubbed).
#   sonar-pr-issues.sh: waits for SonarCloud's analysis, then fails a PR with issues or hotspots, one annotation each
#     (curl stubbed per endpoint); and analyzers/*.globalconfig name the analyzer version Directory.Build.props uses.
#   close-stuck-report.sh: a test report's check run left in progress is completed with the tests' outcome (gh stubbed).
#   layer-coverage.mjs: each layer's numbers from its own test project's Cobertura report, and their change from master.
#   signalr-models.mjs: the typed SignalR client's DTOs as re-exports of the client's models (openapi.json).
#   sablier-wake.sh: wakes a scaled-to-zero group through Sablier (curl stubbed), then waits for a real TCP port.
#   chart-release.sh: a published chart version's GitHub release, its notes the chart's changes since the previous one by
#     PR (gh stubbed): its tag, not the latest release, and nothing made when the version is already released.
#   chart-publish.sh: a chart version pushed and signed, or on a re-run signed if it wasn't; output only once it verifies
#     (helm, cosign stubbed).
#   env-deploy.sh: a deploy commit (the chart at the images' commit, with promoted-images.yaml), its env/<env>/<date>
#     tag (staging and prod only) and env/<env>/current; test never moves back; a deploy of the same images is reused.
#   env-run-images.sh: the images a promotion's earlier attempt deployed. env-release.sh: the promotion's release, from
#     env-deploy.sh's commits, naming the dated tag; a re-run doesn't release twice (gh, docker stubbed).
#   pin-image-digests.sh: unpinned base images pinned to their tag's digest, the rest left alone (docker stubbed).
#   check-spelling.mjs: American English only; British spellings, in any case and inside names, fail where they are,
#     but not inside an allowance; an unused allowance fails, and so does a listed path outside the repository.
#   add-migration*.sh|mjs (add-migration.yml): see add-migration.sh, run from here (dotnet, gh stubbed); the pure parts are
#     add-migration.test.mjs, run by the Migrations workflow.
#   workflows.sh (the workflows' wiring: needs, outputs, step order, permissions): the repository's workflows pass, and
#     copies broken one way each (yq) fail in the check meant to catch it.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
scripts=$(dirname "$here")
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
failures=0
ok() { echo "ok: $*"; }
bad() { echo "FAIL: $*"; failures=$((failures + 1)); }

guard() { "$scripts/check-master-migrations.sh" "$@"; }

for f in "$here"/fixtures/pass-*.txt; do
  name=$(basename "$f" .txt)
  if guard < "$f" > "$work/out" 2>&1; then ok "$name"; else bad "$name failed:"; sed 's/^/  | /' "$work/out"; fi
done
for f in "$here"/fixtures/fail-*.txt; do
  name=$(basename "$f" .txt)
  if guard < "$f" > "$work/out" 2>&1; then bad "$name passed"; continue; fi
  grep -q '^::error title=Master migrations changed::' "$work/out" || { bad "$name: no ::error annotation"; continue; }
  grep -q 'add a new migration instead' "$work/out" || { bad "$name: doesn't say to add a new migration"; continue; }
  sed -n '/^Master migrations changed:$/,/^$/p' "$work/out" | sed -e '1d' -e '/^$/d' -e 's/^  //' > "$work/listed"
  if diff -u "${f%.txt}.expect" "$work/listed" > "$work/diff"; then ok "$name"; else bad "$name listed:"; cat "$work/diff"; fi
done

# A repository: master with migrations, then branches.
repo=$work/repo
git init -q -b master "$repo"
g() { git -C "$repo" -c user.name=t -c user.email=t@example.invalid "$@"; }
S=GrifballWebApp.Migrations.SqlServer/Migrations
P=GrifballWebApp.Migrations.Postgres/Migrations
add() { mkdir -p "$repo/$(dirname "$1")"; echo "${2:-x}" > "$repo/$1"; g add "$1"; }
for m in 20250101000000_Initial 20250201000000_Second; do
  add "$S/$m.cs"; add "$S/$m.Designer.cs"
done
add "$P/20250101000005_Initial.cs"; add "$P/20250101000005_Initial.Designer.cs"
add "$S/GrifballContextModelSnapshot.cs"; add "$P/GrifballContextModelSnapshot.cs"
g commit -q -m initial
# The workflow runs in a clone, against origin/master.
git clone -q "$repo" "$work/clone"
c() { git -C "$work/clone" -c user.name=t -c user.email=t@example.invalid "$@"; }
in_clone() { (cd "$work/clone" && "$@"); }

c checkout -q -b feature
echo y > "$work/clone/$S/20250301000000_Third.cs"; echo y > "$work/clone/$S/20250301000000_Third.Designer.cs"
echo y >> "$work/clone/$S/GrifballContextModelSnapshot.cs"
c add -A; c commit -q -m third
if in_clone guard origin/master > "$work/out" 2>&1; then ok "repo: a new migration and the snapshot"; else bad "repo: a new migration failed"; cat "$work/out"; fi

# check-one-migration.sh: one new migration per project passes (one in another project too); a second fails, naming both.
one() { "$scripts/check-one-migration.sh" "$@"; }
echo y > "$work/clone/$P/20250301000005_Third.cs"; echo y > "$work/clone/$P/20250301000005_Third.Designer.cs"
c add -A; c commit -q -m third-postgres
if in_clone one origin/master > "$work/out" 2>&1; then ok "one: one new migration per project"; else bad "one: one per project failed"; cat "$work/out"; fi
echo y > "$work/clone/$S/20250302000000_Fourth.cs"; echo y > "$work/clone/$S/20250302000000_Fourth.Designer.cs"
c add -A; c commit -q -m fourth
if in_clone one origin/master > "$work/out" 2>&1; then bad "one: two new migrations passed"
elif grep -q '^::error title=More than one new migration::' "$work/out" \
  && grep -qxF "  GrifballWebApp.Migrations.SqlServer: 20250301000000_Third.Designer.cs 20250302000000_Fourth.Designer.cs" "$work/out" \
  && ! grep -q 'Postgres:' "$work/out"; then ok "one: two new migrations fail, naming the project's two"
else bad "one: two new migrations, wrong output"; cat "$work/out"; fi
c reset -q --hard HEAD~2

echo edited >> "$work/clone/$S/20250201000000_Second.cs"
c add -A; c commit -q -m edit
if in_clone guard origin/master > "$work/out" 2>&1; then bad "repo: an edited master migration passed"
elif grep -qxF "  $S/20250201000000_Second.cs (modified)" "$work/out"; then ok "repo: an edited master migration fails"
else bad "repo: edited, but not listed"; cat "$work/out"; fi

# Behind master: master's newer migration isn't the PR's change.
c reset -q --hard HEAD~1
add "$S/20250401000000_MasterOnly.cs"; add "$S/20250401000000_MasterOnly.Designer.cs"; g commit -q -m master-only
c fetch -q origin
if in_clone guard origin/master > "$work/out" 2>&1; then ok "repo: behind master, master's new migration not blamed"; else bad "repo: behind master failed"; cat "$work/out"; fi

# master-migrations.sh: a branch that regenerated its migration before merging (never master's),
# then master renaming one later (a rename the guard would now refuse): ever keeps the old name.
g checkout -q -b pr
add "$S/20250501000000_Draft.cs"; add "$S/20250501000000_Draft.Designer.cs"; g commit -q -m draft
g rm -q "$S/20250501000000_Draft.cs" "$S/20250501000000_Draft.Designer.cs"
add "$S/20250502000000_Final.cs"; add "$S/20250502000000_Final.Designer.cs"; g commit -q -m regenerate
g checkout -q master
g merge -q --no-ff pr -m "Merge pr"
g mv "$S/20250201000000_Second.Designer.cs" "$S/20250201000009_SecondRenamed.Designer.cs"
g mv "$S/20250201000000_Second.cs" "$S/20250201000009_SecondRenamed.cs"
g commit -q -m rename
(cd "$repo" && "$scripts/master-migrations.sh" "$work/lists" master) > "$work/out" 2>&1 || { bad "master-migrations.sh failed"; cat "$work/out"; }
printf '%s\n' 20250101000000_Initial 20250201000009_SecondRenamed 20250401000000_MasterOnly 20250502000000_Final > "$work/want-now"
printf '%s\n' 20250101000000_Initial 20250201000000_Second 20250201000009_SecondRenamed 20250401000000_MasterOnly 20250502000000_Final > "$work/want-ever"
diff -u "$work/want-now" "$work/lists/sqlserver.txt" && ok "master-migrations.sh: master's migrations now" || bad "master-migrations.sh: sqlserver.txt"
diff -u "$work/want-ever" "$work/lists/sqlserver-ever.txt" && ok "master-migrations.sh: every one master has had, not the branch's draft" || bad "master-migrations.sh: sqlserver-ever.txt"
[[ "$(cat "$work/lists/postgres.txt")" = 20250101000005_Initial ]] && ok "master-migrations.sh: PostgreSQL's" || bad "master-migrations.sh: postgres.txt"

git clone -q --depth 1 "file://$repo" "$work/shallow"
if (cd "$work/shallow" && "$scripts/master-migrations.sh" "$work/lists2" origin/master) > "$work/out" 2>&1; then bad "master-migrations.sh ran in a shallow clone"
else ok "master-migrations.sh refuses a shallow clone"; fi

# changed-areas.sh: which side a PR's files make the test workflows run, with gh stubbed to list them
mkdir -p "$work/bin"
cat > "$work/bin/gh" <<'GH'
#!/usr/bin/env bash
[ -n "${GH_FAILS:-}" ] && exit 1
cat "$GH_LIST"
GH
chmod +x "$work/bin/gh"
areas() { # areas <event> <files...>: prints "backend=... frontend=... images=... migrations=..."
  local event=$1; shift
  : > "$work/areas"
  printf '%s\n' "$@" > "$work/files"
  GH_LIST="$work/files" GITHUB_EVENT_NAME=$event GITHUB_REPOSITORY=o/r PR=1 GITHUB_OUTPUT="$work/areas" PATH="$work/bin:$PATH" \
    "$scripts/changed-areas.sh" > /dev/null
  tr '\n' ' ' < "$work/areas" | sed 's/ $//'
}
expect_areas() { # expect_areas <name> <expected> <event> <files...>
  local name=$1 expected=$2; shift 2
  local got; got=$(areas "$@")
  [[ "$got" = "$expected" ]] && ok "changed-areas.sh: $name" || bad "changed-areas.sh: $name gave '$got', not '$expected'"
}
expect_areas "backend only" "backend=true frontend=false images=false migrations=false" pull_request GrifballWebApp.Server/Program.cs docs/x.md
expect_areas "client only" "backend=false frontend=true images=false migrations=false" pull_request grifballwebapp.client/src/main.ts
expect_areas "docs only" "backend=false frontend=false images=false migrations=false" pull_request docs/historical-import.md readme.md charts/grif/values.yaml
expect_areas "the solution and the test workflow" "backend=true frontend=false images=false migrations=false" pull_request GrifballWebApp.slnx .github/workflows/dotnet-tests.yml
expect_areas "the script itself: everything" "backend=true frontend=true images=true migrations=true" pull_request .github/scripts/changed-areas.sh
# The typed SignalR client's inputs other than the C# code: the generator's version, the script that writes it, the
# document it re-exports from, and the client itself (a hand edit): the typed-signalr job checks it
for f in .config/dotnet-tools.json .github/scripts/signalr-models.mjs grifballwebapp.client/openapi.json grifballwebapp.client/src/generated/signalr/TypedSignalR.Client/index.ts; do
  got=$(areas pull_request "$f")
  [[ "$got" = backend=true* ]] && ok "changed-areas.sh: $f runs the .NET workflow" || bad "changed-areas.sh: $f gave '$got': the typed-signalr check would be skipped"
done
expect_areas "a push: everything" "backend=true frontend=true images=true migrations=true" push docs/x.md
GH_FAILS=1 expect_areas "unreadable file list: everything" "backend=true frontend=true images=true migrations=true" pull_request docs/x.md
# What the images are built from: the arm64 check runs; app code alone doesn't change it
expect_areas "a Dockerfile" "backend=true frontend=false images=true migrations=false" pull_request GrifballWebApp.Server/Dockerfile
expect_areas "the client's packages" "backend=false frontend=true images=true migrations=false" pull_request grifballwebapp.client/package-lock.json
expect_areas "a project file" "backend=true frontend=false images=true migrations=false" pull_request GrifballWebApp.Server/GrifballWebApp.Server.csproj
expect_areas "the image workflow" "backend=false frontend=false images=true migrations=false" pull_request .github/workflows/docker-publish.yml
expect_areas "the build's analyzers" "backend=true frontend=false images=true migrations=false" pull_request Directory.Build.props
expect_areas "the analyzers' rules" "backend=true frontend=false images=false migrations=false" pull_request analyzers/sonar-main.globalconfig
# The migrations: the image's build bundles them, so the PR builds its images (images stays false: no arm64 check)
expect_areas "a migration" "backend=true frontend=false images=false migrations=true" pull_request GrifballWebApp.Migrations.Postgres/Migrations/20261112000000_X.cs
expect_areas "the design-time context" "backend=true frontend=false images=false migrations=true" pull_request GrifballWebApp.Infrastructure/DesignTimeContext.cs
# The migrations projects' unit tests aren't the migrations themselves: backend alone, no image step
expect_areas "a migrations unit test" "backend=true frontend=false images=false migrations=false" pull_request GrifballWebApp.Migrations.Postgres.Test/PostgresHistoryModelTests.cs
expect_areas "code, not packages" "backend=true frontend=true images=false migrations=false" pull_request GrifballWebApp.Server/Program.cs grifballwebapp.client/src/app/app.ts
# A PR as big as this one: past a pipe's buffer (a pipe into grep -q broke here and read as "no change")
big="GrifballWebApp.Server/Program.cs grifballwebapp.client/src/main.ts $(seq -f 'docs/a-long-directory-name-to-pass-the-pipe-buffer/page-%g.md' 1 2500 | tr '\n' ' ')"
# shellcheck disable=SC2086 # one word per file
expect_areas "2500 files, the code first" "backend=true frontend=true images=false migrations=false" pull_request $big

# apk-archive.sh --check: the lock's tag, and whether its release is published with every package (gh stubbed: the
# release list, then the release's assets). It only reads: the stub fails on anything else.
mkdir -p "$work/apk/GrifballWebApp.Server" "$work/apkbin"
cat > "$work/apk/GrifballWebApp.Server/Dockerfile" <<'DF'
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine@sha256:abc AS base
DF
cat > "$work/apk/GrifballWebApp.Server/apk.lock" <<'LOCK'
# alpine: 3.24.4
# base: mcr.microsoft.com/dotnet/aspnet:10.0-alpine@sha256:abc
x86_64 tzdata 2026a-r0 1111
x86_64 icu-libs 76.1-r0 2222
LOCK
cat > "$work/apkbin/gh" <<'GH'
#!/usr/bin/env bash
case "$*" in
  *"releases --paginate"*) cat "$APK_RELEASES" ;;
  *"releases/7 --jq"*) cat "$APK_ASSETS" ;;
  *) echo "unexpected gh $*" >&2; exit 1 ;;
esac
GH
chmod +x "$work/apkbin/gh"
apk_check() { # apk_check <releases> <assets>: runs --check, leaving its outputs in $work/apkout
  printf '%s' "$1" > "$work/apkrel"; printf '%s' "$2" > "$work/apkassets"; : > "$work/apkout"
  (cd "$work/apk" && APK_RELEASES="$work/apkrel" APK_ASSETS="$work/apkassets" GITHUB_REPOSITORY=o/r GITHUB_OUTPUT="$work/apkout" \
    PATH="$work/apkbin:$PATH" "$scripts/apk-archive.sh" --check) > "$work/out" 2>&1
}
apk_tag="apk-$(sha256sum "$work/apk/GrifballWebApp.Server/apk.lock" | cut -c1-12)"
all=$(printf '1111.apk sha256:1111\n2222.apk sha256:2222')
if apk_check "7 false" "$all" && [[ "$(cat "$work/apkout")" = "$(printf 'tag=%s\npublished=true' "$apk_tag")" ]]; then
  ok "apk-archive --check: published with every package"
else bad "apk-archive --check: published"; cat "$work/out" "$work/apkout"; fi
if apk_check "" "" && [[ "$(cat "$work/apkout")" = "$(printf 'tag=%s\npublished=false' "$apk_tag")" ]]; then
  ok "apk-archive --check: no release yet"
else bad "apk-archive --check: no release"; cat "$work/out" "$work/apkout"; fi
if apk_check "7 true" "1111.apk sha256:1111" && grep -qx "published=false" "$work/apkout"; then
  ok "apk-archive --check: only a draft"
else bad "apk-archive --check: a draft"; cat "$work/out" "$work/apkout"; fi
if apk_check "7 false" "1111.apk sha256:1111"; then bad "apk-archive --check: published without a package passed"
elif grep -q "is published without icu-libs" "$work/out"; then ok "apk-archive --check: published without a package fails"
else bad "apk-archive --check: incomplete, wrong error"; cat "$work/out"; fi

# sonar-pr-issues.sh: SonarCloud's API stubbed, each endpoint on its own. curl answers the analysis task with the next of
# $SONAR_STATUSES' lines (the last one from then on); a page of the PR's issues with $SONAR_FILES/issues-<page>.json, of
# its hotspots with hotspots-<page>.json, and its measures with measures.json. An endpoint named in $SONAR_DOWN (task,
# issues, hotspots, measures) fails as curl --fail does. It logs each call.
mkdir -p "$work/sonarbin" "$work/sonar/.sonarqube/out/.sonar" "$work/sonarfiles"
cat > "$work/sonarbin/curl" <<'CURL'
#!/usr/bin/env bash
url=${!#}
echo "$*" >> "$SONAR_CALLS"
down() { [[ " ${SONAR_DOWN:-} " == *" $1 "* ]] && { echo "curl: (22) The requested URL returned error: 500" >&2; exit 22; }; return 0; }
case "$url" in
  */api/ce/task?id=task-1)
    down task
    n=$(( $(cat "$SONAR_COUNT" 2>/dev/null || echo 0) + 1 )); echo "$n" > "$SONAR_COUNT"
    status=$(sed -n "${n}p" "$SONAR_STATUSES"); [[ -n $status ]] || status=$(tail -n 1 "$SONAR_STATUSES")
    printf '{"task":{"id":"task-1","status":"%s"}}' "$status" ;;
  */api/issues/search?componentKeys=Proj\&pullRequest=7\&issueStatuses=OPEN,CONFIRMED\&ps=100\&p=*)
    down issues; cat "$SONAR_FILES/issues-${url##*&p=}.json" ;;
  */api/hotspots/search?projectKey=Proj\&pullRequest=7\&status=TO_REVIEW\&ps=100\&p=*)
    down hotspots; cat "$SONAR_FILES/hotspots-${url##*&p=}.json" ;;
  */api/measures/component?component=Proj\&pullRequest=7\&metricKeys=new_violations)
    down measures; cat "$SONAR_FILES/measures.json" ;;
  *) echo "unexpected curl $url" >&2; exit 22 ;;
esac
CURL
chmod +x "$work/sonarbin/curl"
printf 'projectKey=Proj\nceTaskId=task-1\n' > "$work/sonar/.sonarqube/out/.sonar/report-task.txt"
none='{"total":0,"issues":[]}'
no_hotspots='{"paging":{"pageIndex":1,"pageSize":100,"total":0},"hotspots":[]}'
measure() { printf '{"component":{"key":"Proj","measures":[{"metric":"new_violations","periods":[{"index":1,"value":"%s"}]}]}}' "$1"; }
two='{"total":2,"issues":[
  {"component":"Proj:GrifballWebApp.Server/Program.cs","line":12,"rule":"csharpsquid:S1244","message":"Do not check floating point equality: 100% sure, really."},
  {"component":"Proj:grifballwebapp.client/package.json","rule":"javascript:S1","message":"A file-level issue."}]}'
sonar_check() { # sonar_check <statuses, one per line> <issues page 1> [issues page 2] [hotspots page 1] [new_violations]
  printf '%s\n' "$1" > "$work/statuses"
  printf '%s' "$2" > "$work/sonarfiles/issues-1.json"; printf '%s' "${3:-}" > "$work/sonarfiles/issues-2.json"
  printf '%s' "${4:-$no_hotspots}" > "$work/sonarfiles/hotspots-1.json"; measure "${5:-0}" > "$work/sonarfiles/measures.json"
  rm -f "$work/count"; : > "$work/calls"
  (cd "$work/sonar" && PR=7 SONAR_PROJECT_KEY=Proj SONAR_POLL_SECONDS=0 SONAR_WAIT_SECONDS="${WAIT:-600}" \
    SONAR_STATUSES="$work/statuses" SONAR_COUNT="$work/count" SONAR_FILES="$work/sonarfiles" SONAR_CALLS="$work/calls" \
    PATH="$work/sonarbin:$PATH" "$scripts/sonar-pr-issues.sh") > "$work/out" 2>&1
}
fails_with() { # fails_with <name> <the exact ::error line>: the last sonar_check failed, saying exactly that
  local status=$1; shift
  if [[ $status = 0 ]]; then bad "sonar-pr-issues: $1 passed"
  elif grep -qxF "$2" "$work/out"; then ok "sonar-pr-issues: $1 fails"
  else bad "sonar-pr-issues: $1, wrong output"; cat "$work/out"; fi
}
if sonar_check "$(printf 'PENDING\nIN_PROGRESS\nSUCCESS')" "$none" \
  && grep -qx 'No SonarCloud issues or security hotspots in PR #7.' "$work/out" \
  && [[ $(grep -c 'api/ce/task' "$work/calls") = 3 ]] && ! grep -q -- '--user' "$work/calls"; then
  ok "sonar-pr-issues: waits for the analysis, then passes a PR with no issues or hotspots"
else bad "sonar-pr-issues: no issues"; cat "$work/out"; fi
if sonar_check SUCCESS "$two" "" "" 2; then bad "sonar-pr-issues: a PR with issues passed"
elif grep -qxF '::error title=SonarCloud issues::PR #7 adds 2 SonarCloud issue(s) and hotspot(s) (new_violations: 2). Fix each one (a false positive takes a targeted #pragma or NOSONAR, with the reason):' "$work/out" \
  && grep -qxF '::error file=GrifballWebApp.Server/Program.cs,line=12,title=csharpsquid%3AS1244::GrifballWebApp.Server/Program.cs:12 csharpsquid:S1244 Do not check floating point equality: 100%25 sure, really.' "$work/out" \
  && grep -qxF '::error file=grifballwebapp.client/package.json,title=javascript%3AS1::grifballwebapp.client/package.json javascript:S1 A file-level issue.' "$work/out"; then
  ok "sonar-pr-issues: fails a PR with issues, an annotation for each (file:line, rule, message)"
else bad "sonar-pr-issues: issues, wrong output"; cat "$work/out"; fi
first_page='{"total":101,"issues":[{"component":"Proj:a.cs","line":1,"rule":"csharpsquid:S1","message":"First page."}]}'
last_page='{"total":101,"issues":[{"component":"Proj:b.cs","line":2,"rule":"csharpsquid:S2","message":"Second page."}]}'
if sonar_check SUCCESS "$first_page" "$last_page" "" 101; then bad "sonar-pr-issues: two pages passed"
elif grep -q 'adds 2 SonarCloud issue' "$work/out" && grep -q '^::error file=b.cs,line=2,' "$work/out"; then
  ok "sonar-pr-issues: reads every page"
else bad "sonar-pr-issues: two pages, wrong output"; cat "$work/out"; fi
hotspot='{"paging":{"pageIndex":1,"pageSize":100,"total":1},"hotspots":[{"component":"Proj:GrifballWebApp.Server/Dockerfile","line":31,"ruleKey":"docker:S6506","vulnerabilityProbability":"MEDIUM","message":"Not disabling redirects might allow for redirections to insecure websites."}]}'
if sonar_check SUCCESS "$none" "" "$hotspot"; then bad "sonar-pr-issues: a PR with a hotspot passed"
elif grep -qxF '::error file=GrifballWebApp.Server/Dockerfile,line=31,title=docker%3AS6506::GrifballWebApp.Server/Dockerfile:31 docker:S6506 Security hotspot: Not disabling redirects might allow for redirections to insecure websites.' "$work/out"; then
  ok "sonar-pr-issues: fails a PR with a security hotspot to review, annotated"
else bad "sonar-pr-issues: hotspot, wrong output"; cat "$work/out"; fi
st=0; sonar_check SUCCESS "$none" "" "" 3 || st=$?; fails_with "$st" "new_violations above 0 with nothing listed" \
  '::error title=SonarCloud issues::PR #7 adds 0 SonarCloud issue(s) and hotspot(s) (new_violations: 3). Fix each one (a false positive takes a targeted #pragma or NOSONAR, with the reason):'
st=0; sonar_check FAILED "$none" || st=$?; fails_with "$st" "a failed analysis" \
  "::error title=SonarCloud check::SonarCloud's analysis task task-1 ended FAILED."
st=0; WAIT=0 sonar_check PENDING "$none" || st=$?; fails_with "$st" "an analysis that doesn't finish" \
  "::error title=SonarCloud check::SonarCloud's analysis task task-1 was still PENDING after 0s."
st=0; SONAR_DOWN=task sonar_check SUCCESS "$none" || st=$?; fails_with "$st" "an unreachable task API" \
  '::error title=SonarCloud check::Could not read the analysis task task-1.'
st=0; SONAR_DOWN=issues sonar_check SUCCESS "$none" || st=$?; fails_with "$st" "an unreachable issues API" \
  "::error title=SonarCloud check::Could not list the PR's issues."
st=0; SONAR_DOWN=hotspots sonar_check SUCCESS "$none" || st=$?; fails_with "$st" "an unreachable hotspots API" \
  "::error title=SonarCloud check::Could not list the PR's hotspots."
st=0; SONAR_DOWN=measures sonar_check SUCCESS "$none" || st=$?; fails_with "$st" "an unreachable measures API" \
  "::error title=SonarCloud check::Could not read the PR's new_violations measure."
st=0; sonar_check SUCCESS 'not json' || st=$?; fails_with "$st" "an issue list that isn't JSON" \
  "::error title=SonarCloud check::SonarCloud's list of the PR's issues isn't the JSON expected."
st=0; sonar_check SUCCESS "$none" "" '{"hotspots":[]}' || st=$?; fails_with "$st" "a hotspot list without its total" \
  "::error title=SonarCloud check::SonarCloud's list of the PR's hotspots isn't the JSON expected."
if SONAR_TOKEN=tok sonar_check SUCCESS "$none" && grep -q -- '--user tok: .*api/ce/task' "$work/calls" \
  && [[ $(grep -c -- '--user' "$work/calls") = 1 ]]; then
  ok "sonar-pr-issues: sends the token to the task API alone"
else bad "sonar-pr-issues: token"; cat "$work/out" "$work/calls"; fi
rm "$work/sonar/.sonarqube/out/.sonar/report-task.txt"
st=0; sonar_check SUCCESS "$none" || st=$?; fails_with "$st" "no scanner report" \
  "::error title=SonarCloud check::No .sonarqube/out/.sonar/report-task.txt: the scanner's end step didn't upload an analysis."

# The analyzer rules (analyzers/*.globalconfig) were made for the SonarAnalyzer.CSharp version the build uses: a new
# version (Renovate's SonarAnalyzer PR) needs them regenerated (.github/scripts/sonar-rules.sh)
root=$(cd "$scripts/../.." && pwd)
analyzer=$(sed -n 's/.*Include="SonarAnalyzer.CSharp" Version="\([^"]*\)".*/\1/p' "$root/Directory.Build.props")
for f in "$root"/analyzers/sonar-main.globalconfig "$root"/analyzers/sonar-tests.globalconfig; do
  made_for=$(sed -n '1s/.*(SonarAnalyzer\.CSharp \([^)]*\)).*/\1/p' "$f")
  if [[ -n $analyzer && $made_for = "$analyzer" ]]; then ok "${f##*/} is for SonarAnalyzer.CSharp $analyzer"
  else bad "${f##*/} is for SonarAnalyzer.CSharp '$made_for', the build uses '$analyzer': run bash .github/scripts/sonar-rules.sh"; fi
  # Each rule on is an error (the build fails on it), none a warning that only scrolls past
  if grep -q '= warning$' "$f"; then bad "${f##*/} has rules as warnings: run bash .github/scripts/sonar-rules.sh"
  else ok "${f##*/} has its rules as errors"; fi
done

# layer-coverage.mjs: a layer counts its own package only, each line once (listed by its class and its method), and
# a test project without its layer's package (the architecture tests) is left out
cov=$work/coverage
mkdir -p "$cov"
cat > "$cov/GrifballWebApp.Domain.Test.cobertura.xml" <<'XML'
<coverage><packages>
<package name="GrifballWebApp.Domain"><classes><class name="A" filename="A.cs"><methods><method name="M"><lines>
<line number="1" hits="1" branch="True" condition-coverage="50% (1/2)" /></lines></method></methods><lines>
<line number="1" hits="1" branch="True" condition-coverage="50% (1/2)" /><line number="2" hits="0" branch="False" />
<line number="3" hits="0" branch="False" /><line number="4" hits="2" branch="False" /></lines></class></classes></package>
</packages></coverage>
XML
cat > "$cov/GrifballWebApp.Application.Test.cobertura.xml" <<'XML'
<coverage><packages>
<package name="GrifballWebApp.Domain"><classes><class name="A" filename="A.cs"><lines>
<line number="2" hits="5" branch="False" /><line number="3" hits="5" branch="False" /></lines></class></classes></package>
<package name="GrifballWebApp.Application"><classes><class name="B" filename="B.cs"><lines>
<line number="1" hits="1" branch="False" /><line number="2" hits="0" branch="False" /></lines></class></classes></package>
</packages></coverage>
XML
cat > "$cov/GrifballWebApp.Architecture.Test.cobertura.xml" <<'XML'
<coverage><packages><package name="GrifballWebApp.Domain"><classes><class name="A" filename="A.cs"><lines>
<line number="2" hits="1" branch="False" /></lines></class></classes></package></packages></coverage>
XML
# GrifballWebApp.Migrations.Postgres.Test: its own package, at 80% (below the migrations projects' 100% target, but
# above the usual 70%) to show the two targets apart
cat > "$cov/GrifballWebApp.Migrations.Postgres.Test.cobertura.xml" <<'XML'
<coverage><packages>
<package name="GrifballWebApp.Migrations.Postgres"><classes><class name="P" filename="P.cs"><lines>
<line number="1" hits="1" branch="False" /><line number="2" hits="1" branch="False" /><line number="3" hits="1" branch="False" />
<line number="4" hits="1" branch="False" /><line number="5" hits="0" branch="False" /></lines></class></classes></package>
</packages></coverage>
XML
node "$scripts/layer-coverage.mjs" collect "$cov" "$cov/layers.json"
node "$scripts/layer-coverage.mjs" render "$cov/layers.json" "" abc1234 > "$cov/table.md"
if grep -qF '| Domain | 50.0% · 2/4 | 50.0% | ❌ 1 lines short |' "$cov/table.md" \
  && grep -qF '| Application | 50.0% · 1/2 | – | ❌ 1 lines short |' "$cov/table.md" \
  && ! grep -q Architecture "$cov/table.md"; then ok "layer-coverage: each layer from its own tests"
else bad "layer-coverage table:"; sed 's/^/  | /' "$cov/table.md"; fi
# A migrations project targets 100%, not the usual 70%: 80% (which would meet 70%) still shows ❌ against it
if grep -qF '| Migrations.Postgres | 80.0% · 4/5 | – | ❌ 1 lines short |' "$cov/table.md"
then ok "layer-coverage: a migrations project targets 100%, not 70%"
else bad "layer-coverage: migrations target not 100%:"; sed 's/^/  | /' "$cov/table.md"; fi
# A migrations project at 100% on master dropping to 80% fails, by its own target, same as any other layer at its target
printf '{"GrifballWebApp.Migrations.Postgres":{"lines":5,"linesCovered":5,"branches":0,"branchesCovered":0}}\n' > "$cov/migrations-base.json"
if node "$scripts/layer-coverage.mjs" render "$cov/layers.json" "$cov/migrations-base.json" > "$cov/table.md"; then bad "layer-coverage: a migrations project dropping below 100% passed"
elif grep -qF '**Migrations.Postgres dropped below their target**' "$cov/table.md"; then ok "layer-coverage: a migrations project dropping below 100% fails"
else bad "layer-coverage: the migrations drop isn't named:"; sed 's/^/  | /' "$cov/table.md"; fi
printf '{"GrifballWebApp.Domain":{"lines":4,"linesCovered":1,"branches":2,"branchesCovered":1}}\n' > "$cov/base.json"
if node "$scripts/layer-coverage.mjs" render "$cov/layers.json" "$cov/base.json" | grep -qF '| Domain | 50.0% (+25.0) · 2/4 | 50.0% (±0) |'
then ok "layer-coverage: change from master"; else bad "layer-coverage: no change from master shown"; fi
# A layer master had at the target that drops below it fails; one still below it doesn't
printf '{"GrifballWebApp.Domain":{"lines":4,"linesCovered":3,"branches":2,"branchesCovered":1}}\n' > "$cov/base.json"
if node "$scripts/layer-coverage.mjs" render "$cov/layers.json" "$cov/base.json" > "$cov/table.md"; then bad "layer-coverage: a drop below the target passed"
elif grep -qF '**Domain dropped below their target**' "$cov/table.md"; then ok "layer-coverage: a drop below the target fails"
else bad "layer-coverage: the drop isn't named:"; sed 's/^/  | /' "$cov/table.md"; fi

# close-stuck-report.sh: a test report's check run left "in progress" (GitHub answered the reporter's update with 404)
# is completed with the test step's own outcome; one already completed is left alone; if completing it fails, so does
# the script (the job goes red instead of a check staying pending). gh stubbed: the list call must ask for every run of
# the report's name (filter=all), and its own --jq runs (through jq) over REPORT_RUNS, the check runs GitHub would
# list (REPORT_EMPTY_FIRST: answered [] that many times first, as GitHub's reads lag); the PATCH is recorded, and
# refused REPORT_PATCH_FAILS times first ("all": every time).
mkdir -p "$work/reportbin"
cat > "$work/reportbin/gh" <<'GH'
#!/usr/bin/env bash
case "$*" in
  *"-X GET repos/o/r/commits/abc/check-runs "*)
    [[ "$*" == *"check_name=.NET Test Results (Unit)"* && "$*" == *"filter=all"* ]] || { echo "bad list call: $*" >&2; exit 9; }
    expr=""; while [[ $# -gt 0 ]]; do [[ "$1" == --jq ]] && expr=$2; shift; done
    [[ -n "$expr" ]] || { echo "no --jq" >&2; exit 9; }
    echo x >> "$REPORT_PATCHED.listed"
    runs=$REPORT_RUNS
    [[ "$(wc -l < "$REPORT_PATCHED.listed")" -le "${REPORT_EMPTY_FIRST:-0}" ]] && runs='{"check_runs":[]}'
    [[ -n "${REPORT_LIST_FAILS:-}" && "$(wc -l < "$REPORT_PATCHED.listed")" = 1 ]] && exit 1
    jq -r "$expr" <<< "$runs" ;;
  *"-X PATCH"*) echo "$*" >> "$REPORT_PATCHED"
    [[ "${REPORT_PATCH_FAILS:-0}" = all ]] && exit 1
    [[ "$(wc -l < "$REPORT_PATCHED")" -gt "${REPORT_PATCH_FAILS:-0}" ]] ;;
  *) echo "unexpected gh $*" >&2; exit 9 ;;
esac
GH
chmod +x "$work/reportbin/gh"
report() { # report <runs json> <outcome> [patch fails] [list fails] [empty first]: exit code; PATCHes in $work/patched
  : > "$work/patched"; rm -f "$work/patched.listed"
  REPORT_RUNS="$1" REPORT_PATCHED="$work/patched" REPORT_PATCH_FAILS="${3:-}" REPORT_LIST_FAILS="${4:-}" \
    REPORT_EMPTY_FIRST="${5:-0}" PATH="$work/reportbin:$PATH" REPORT_RETRY_SECONDS=0 REPO=o/r SHA=abc \
    NAME='.NET Test Results (Unit)' OUTCOME="$2" "$scripts/close-stuck-report.sh" > "$work/out" 2>&1
}
# A rerun's report stuck behind an earlier attempt's completed one, and an older stuck one: the newest in progress
stuck='{"check_runs":[{"id":5,"status":"in_progress"},{"id":7,"status":"completed"},{"id":9,"status":"in_progress"}]}'
done='{"check_runs":[{"id":7,"status":"completed"},{"id":9,"status":"completed"}]}'
if report "$stuck" success && grep -q 'check-runs/9 ' "$work/patched" && grep -q 'conclusion=success' "$work/patched"
then ok "close-stuck-report: the newest stuck report gets the tests' success"; else bad "close-stuck-report: success not set:"; cat "$work/out" "$work/patched"; fi
if report "$stuck" failure && grep -q 'conclusion=failure' "$work/patched"
then ok "close-stuck-report: and their failure"; else bad "close-stuck-report: failure not set:"; cat "$work/out" "$work/patched"; fi
# Concurrency cancels a PR's older run: its tests didn't pass
if report "$stuck" cancelled && grep -q 'conclusion=failure' "$work/patched"
then ok "close-stuck-report: a canceled test step is a failure"; else bad "close-stuck-report: canceled not a failure:"; cat "$work/out" "$work/patched"; fi
if report "$done" success && [[ ! -s "$work/patched" ]] && grep -q 'nothing stuck' "$work/out"
then ok "close-stuck-report: completed reports are left alone"; else bad "close-stuck-report: touched completed ones:"; cat "$work/out" "$work/patched"; fi
# GitHub's reads lag the run the reporter just created: an empty list right after its 404 is read again
if report "$stuck" success "" "" 2 && grep -q 'check-runs/9 ' "$work/patched"
then ok "close-stuck-report: an empty list is read again"; else bad "close-stuck-report: gave up on an empty list:"; cat "$work/out"; fi
# GitHub 404s an update in the seconds after the run is created (#401: created at :24.0, updates refused at :24.9 and
# :25.7): retried, and so is a failed list call
if report "$stuck" success 2 && [[ "$(wc -l < "$work/patched")" = 3 ]]
then ok "close-stuck-report: a 404 right after creation is retried"; else bad "close-stuck-report: no retry:"; cat "$work/out" "$work/patched"; fi
if report "$stuck" success "" yes && grep -q 'conclusion=success' "$work/patched"
then ok "close-stuck-report: a failed list call is retried"; else bad "close-stuck-report: list not retried:"; cat "$work/out"; fi
if report "$stuck" success all; then bad "close-stuck-report: a failed PATCH passed"
else ok "close-stuck-report: a report it can't complete fails the job"; fi

# signalr-models.mjs: tsrts's proxies as they are, its DTOs as re-exports of the client's models (a renamed one aliased);
# a DTO the document lacks fails, naming it
sm=$here/fixtures/signalr-models
if node "$scripts/signalr-models.mjs" "$sm/tsrts" "$sm/openapi.json" "$work/signalr" > "$work/out" 2>&1 && diff -ru "$sm/expected" "$work/signalr" > "$work/diff"
then ok "signalr-models: proxies copied, DTOs re-exported"; else bad "signalr-models:"; cat "$work/out" "$work/diff"; fi
echo '{"components":{"schemas":{"CaptainDto":{}}}}' > "$work/lacking.json"
if node "$scripts/signalr-models.mjs" "$sm/tsrts" "$work/lacking.json" "$work/signalr2" > "$work/out" 2>&1; then bad "signalr-models: a missing DTO passed"
elif grep -q '::error title=SignalR DTOs not in openapi.json::GrifballWebApp.Application.Teams.PlayerDto, GrifballWebApp.Application.Teams.DraftState' "$work/out"
then ok "signalr-models: a DTO the document lacks fails, named"; else bad "signalr-models: missing DTO not named:"; cat "$work/out"; fi

# Run from a path that a file URL spells differently (a space): it still writes the client
spaced="$work/a checkout/scripts"
mkdir -p "$spaced" && cp "$scripts/signalr-models.mjs" "$spaced/"
if node "$spaced/signalr-models.mjs" "$sm/tsrts" "$sm/openapi.json" "$work/signalr3" > "$work/out" 2>&1 && [[ -f "$work/signalr3/GrifballWebApp.Application.Teams.ts" ]]
then ok "signalr-models: runs from a path with a space"; else bad "signalr-models: did nothing from a path with a space:"; cat "$work/out"; fi

# Run through a symlink (to the script, and to its directory): argv[1] is the symlink's path, not the real one
symlinked="$work/symlinked-scripts"
mkdir -p "$symlinked"
ln -s "$scripts/signalr-models.mjs" "$symlinked/signalr-models.mjs"
if node "$symlinked/signalr-models.mjs" "$sm/tsrts" "$sm/openapi.json" "$work/signalr4" > "$work/out" 2>&1 && [[ -f "$work/signalr4/GrifballWebApp.Application.Teams.ts" ]]
then ok "signalr-models: runs through a symlink to the script"; else bad "signalr-models: did nothing through a symlink:"; cat "$work/out"; fi
ln -s "$scripts" "$work/scripts-link"
if node "$work/scripts-link/signalr-models.mjs" "$sm/tsrts" "$sm/openapi.json" "$work/signalr5" > "$work/out" 2>&1 && [[ -f "$work/signalr5/GrifballWebApp.Application.Teams.ts" ]]
then ok "signalr-models: runs through a symlinked directory"; else bad "signalr-models: did nothing through a symlinked directory:"; cat "$work/out"; fi

# The dev proxies (src/proxy.conf*.js) send the hubs' page's paths where the SSR server does (src/app/core/http/backendPaths.ts)
client=$(cd "$scripts/../../grifballwebapp.client" && pwd)
if node --experimental-strip-types --no-warnings --input-type=module -e "
  import { createRequire } from 'node:module';
  const { backendPath } = await import('$client/src/app/core/http/backendPaths.ts');
  const require = createRequire(import.meta.url);
  const paths = ['/signalr-dev', '/signalr-dev/index.html', '/signalr-dev/spec.json', '/signalr-dev/_next/a.js', '/signalr-dev/TeamsHub',
    '/signalr-dev/TeamsHub/negotiate?negotiateVersion=1', '/signalr-dev/QueueHub?id=1', '/signalr-dev/Hubris.html'];
  let wrong = [];
  for (const file of ['proxy.conf.js', 'proxy.conf.docker.js']) {
    const page = require('$client/src/' + file).find(p => p.context.includes('/signalr-dev'));
    const [[from, to]] = Object.entries(page.pathRewrite);
    for (const path of paths)
      if (path.replace(new RegExp(from), to) !== backendPath('/signalr-dev', path)) wrong.push(file + ' ' + path);
  }
  if (wrong.length) { console.log(wrong.join(', ')); process.exit(1); }
" > "$work/out" 2>&1
then ok "proxy.conf: the hubs' page's paths as backendPath sends them"; else bad "proxy.conf differs from backendPath:"; cat "$work/out"; fi

# sablier-wake.sh: Sablier's blocking strategy stubbed (curl answers $WAKE_CODE with X-Sablier-Session-Status
# $WAKE_STATUS, or fails to connect when $WAKE_CODE is 000, and logs its arguments); the port is real: a listener on
# 127.0.0.1, or a port nothing listens on.
mkdir -p "$work/wakebin"
cat > "$work/wakebin/curl" <<'CURL'
#!/usr/bin/env bash
echo "$*" >> "$WAKE_CALLS"
while (( $# )); do
  case "$1" in
    --output) body=$2; shift ;;
    --dump-header) headers=$2; shift ;;
  esac
  shift
done
if [[ "$WAKE_CODE" = 000 ]]; then echo "curl: (7) Failed to connect to sablier port 10000" >&2; printf 000; exit 7; fi
printf 'HTTP/1.1 %s\r\nX-Sablier-Session-Status: %s\r\n\r\n' "$WAKE_CODE" "$WAKE_STATUS" > "$headers"
printf '{"title":"stubbed %s"}' "$WAKE_CODE" > "$body"
printf '%s' "$WAKE_CODE"
CURL
chmod +x "$work/wakebin/curl"
node -e 'const s=require("net").createServer(c=>c.end()).listen(0,"127.0.0.1",()=>console.log(s.address().port))' > "$work/listener" &
listener=$!
for _ in $(seq 50); do [[ -s "$work/listener" ]] && break; sleep 0.1; done
open_port=$(cat "$work/listener")
closed_port=$(node -e 'const s=require("net").createServer().listen(0,"127.0.0.1",()=>{console.log(s.address().port);s.close()})')
wake() { # wake <code> <session status> <host,port>
  : > "$work/calls"
  WAKE_CODE=$1 WAKE_STATUS=$2 WAKE_CALLS="$work/calls" SABLIER_URL=http://sablier.test:10000/api/strategies/blocking \
    SABLIER_GROUP=grif-test WAKE_TCP=$3 WAKE_TCP_SECONDS=2 WAKE_POLL_SECONDS=0.2 PATH="$work/wakebin:$PATH" \
    "$scripts/sablier-wake.sh" > "$work/out" 2>&1
}
if wake 200 ready "127.0.0.1,$open_port" \
  && grep -qF -- '--data-urlencode group=grif-test --data-urlencode session_duration=30m --data-urlencode timeout=180s' "$work/calls" \
  && grep -qF 'http://sablier.test:10000/api/strategies/blocking' "$work/calls" \
  && grep -qF "127.0.0.1:$open_port accepts connections" "$work/out"
then ok "sablier-wake: asks for the group's blocking session, then waits for the port"; else bad "sablier-wake: ready:"; cat "$work/out" "$work/calls"; fi
if wake 200 ready "127.0.0.1:$open_port"; then ok "sablier-wake: host:port too"; else bad "sablier-wake: host:port:"; cat "$work/out"; fi
if wake 504 not-ready "127.0.0.1,$open_port"; then bad "sablier-wake: a 504 passed"
elif grep -qF '::error title=Wake grif-test::Sablier answered 504 for group grif-test: {"title":"stubbed 504"}' "$work/out"
then ok "sablier-wake: Sablier's error status fails, with its answer"; else bad "sablier-wake: 504, wrong output:"; cat "$work/out"; fi
if wake 404 "" "127.0.0.1,$open_port"; then bad "sablier-wake: a 404 passed"
elif grep -qF 'Sablier answered 404' "$work/out"; then ok "sablier-wake: an unknown group fails"; else bad "sablier-wake: 404:"; cat "$work/out"; fi
if wake 000 "" "127.0.0.1,$open_port"; then bad "sablier-wake: no Sablier passed"
elif grep -qF "::error title=Wake grif-test::Sablier didn't answer at http://sablier.test:10000/api/strategies/blocking: curl: (7)" "$work/out"
then ok "sablier-wake: Sablier unreachable fails, saying so"; else bad "sablier-wake: unreachable:"; cat "$work/out"; fi
if wake 200 not-ready "127.0.0.1,$open_port"; then bad "sablier-wake: a not-ready session passed"
elif grep -qF 'but the group grif-test is not-ready' "$work/out"; then ok "sablier-wake: a 200 that isn't ready fails"; else bad "sablier-wake: not-ready:"; cat "$work/out"; fi
if wake 200 ready "127.0.0.1,$closed_port"; then bad "sablier-wake: a closed port passed"
elif grep -qF "::error title=Wake grif-test::127.0.0.1:$closed_port didn't accept a connection in 2s after grif-test was ready" "$work/out"
then ok "sablier-wake: a port that stays closed fails after the wait"; else bad "sablier-wake: closed port:"; cat "$work/out"; fi
if wake 200 ready "sqlserver"; then bad "sablier-wake: no port passed"
elif grep -qF 'WAKE_TCP is not host,port: sqlserver' "$work/out"; then ok "sablier-wake: a host without a port fails"; else bad "sablier-wake: no port:"; cat "$work/out"; fi
kill "$listener" 2> /dev/null || true


# chart-release.sh: a repository whose master changes the chart through merged PRs, a squash-merged one (#N in the
# subject) and a direct commit, and also changes other files. gh stubbed: the release lookup answers 404 unless
# CHART_RELEASE_EXISTS is set; the create call's arguments and notes are kept for the checks.
crepo=$work/chartrepo
git init -q -b master "$crepo"
cg() { git -C "$crepo" -c user.name=t -c user.email=t@example.invalid "$@"; }
cchange() { mkdir -p "$crepo/$(dirname "$1")"; echo "$2" >> "$crepo/$1"; cg add "$1"; cg commit -q -m "$2"; }
for i in $(seq 1 22); do cchange charts/grifballwebapp/values.yaml "Old chart change $i"; done
cchange README.md "Docs only"
mkdir -p "$work/chartbin"
cat > "$work/chartbin/gh" <<'GH'
#!/usr/bin/env bash
case "$*" in
  "api repos/o/r/releases/tags/"*)
    if [[ -n "${CHART_RELEASE_EXISTS:-}" ]]; then echo '{"id":1}'; else echo 'gh: Not Found (HTTP 404)' >&2; exit 1; fi ;;
  "api repos/o/r/releases -X POST"*)
    printf '%s\n' "$@" > "$CHART_CREATED"
    for a in "$@"; do if [[ "$a" = body=@* ]]; then cp "${a#body=@}" "$CHART_BODY"; fi; done
    echo "https://github.com/o/r/releases/tag/x" ;;
  *) echo "unexpected gh $*" >&2; exit 1 ;;
esac
GH
chmod +x "$work/chartbin/gh"
chart_release() { # chart_release <version>: releases HEAD as <version>; the create call in $work/created, its notes in $work/body
  rm -f "$work/created" "$work/body"
  (cd "$crepo" && CHART_CREATED="$work/created" CHART_BODY="$work/body" GITHUB_REPOSITORY=o/r \
    CHART=charts/grifballwebapp CHART_REPO=oci://ghcr.io/o/charts IDENTITY='^https://github\.com/o/r/x$' \
    PATH="$work/chartbin:$PATH" "$scripts/chart-release.sh" "$1" sha256:d1g3st) > "$work/out" 2>&1
}
head=$(cg rev-parse HEAD)
if chart_release 0.1.5 && grep -qxF 'tag_name=grifballwebapp-0.1.5' "$work/created" \
  && grep -qxF "target_commitish=$head" "$work/created" && grep -qxF 'make_latest=false' "$work/created" \
  && grep -qxF 'prerelease=false' "$work/created" && grep -qxF 'name=grifballwebapp 0.1.5' "$work/created"; then
  ok "chart-release: the version's release, tagged grifballwebapp-<version> at the commit, not the latest"
else bad "chart-release: first release not made:"; cat "$work/out" "$work/created" 2> /dev/null; fi
if grep -qF 'first tagged release' "$work/body" && grep -qF -- '- Old chart change 22 (' "$work/body" \
  && grep -qF -- '- Old chart change 3 (' "$work/body" && ! grep -qF -- '- Old chart change 2 (' "$work/body" \
  && ! grep -qF 'Docs only' "$work/body"; then
  ok "chart-release: the first release lists the chart's last 20 changes"
else bad "chart-release: first release notes:"; cat "$work/body" 2> /dev/null; fi
cg tag grifballwebapp-0.1.5

# Since then: a merged PR that changes the chart, a merged PR that doesn't, a squash-merged one and a direct commit.
cg checkout -q -b pr-7
cchange charts/grifballwebapp/templates/a.yaml "Work in the PR"
cg checkout -q master
cg merge -q --no-ff pr-7 -m "Merge pull request #7 from o/pr-7" -m "Chart: retry the poke"
cg checkout -q -b pr-8
cchange GrifballWebApp.Server/x.cs "Server only"
cg checkout -q master
cg merge -q --no-ff pr-8 -m "Merge pull request #8 from o/pr-8" -m "Server things"
cchange charts/grifballwebapp/Chart.yaml "Bump the gateway (#12)"
cchange charts/grifballwebapp/values.yaml "Direct chart fix"
head=$(cg rev-parse HEAD)
merge7=$(cg log --format=%H --grep '#7' -1)
if chart_release 0.1.9 && grep -qxF 'tag_name=grifballwebapp-0.1.9' "$work/created" \
  && grep -qF '### Since grifballwebapp-0.1.5' "$work/body" \
  && grep -qF 'https://github.com/o/r/compare/grifballwebapp-0.1.5...grifballwebapp-0.1.9' "$work/body" \
  && grep -qxF -- "- Chart: retry the poke ([#7](https://github.com/o/r/pull/7)) ([\`${merge7:0:7}\`](https://github.com/o/r/commit/$merge7))" "$work/body" \
  && grep -qF -- '- Bump the gateway ([#12](https://github.com/o/r/pull/12)) ([`' "$work/body" \
  && grep -qxF -- "- Direct chart fix ([\`${head:0:7}\`](https://github.com/o/r/commit/$head))" "$work/body" \
  && ! grep -qE 'Server|Work in the PR|Old chart change|first tagged' "$work/body"; then
  ok "chart-release: the chart's changes since the previous release, by PR"
else bad "chart-release: notes since the previous release:"; cat "$work/out" "$work/body" 2> /dev/null; fi
if grep -qxF '`oci://ghcr.io/o/charts/grifballwebapp:0.1.9`, digest `sha256:d1g3st`.' "$work/body" \
  && grep -qxF "cosign verify ghcr.io/o/charts/grifballwebapp@sha256:d1g3st --certificate-identity-regexp '^https://github\.com/o/r/x$' --certificate-oidc-issuer https://token.actions.githubusercontent.com" "$work/body"; then
  ok "chart-release: the chart's OCI reference, digest and how to verify it"
else bad "chart-release: OCI reference or verify line:"; cat "$work/body" 2> /dev/null; fi
if CHART_RELEASE_EXISTS=1 chart_release 0.1.9 && [[ ! -e "$work/created" ]] && grep -qF 'already released' "$work/out"; then
  ok "chart-release: a version already released (a re-run) is left alone"
else bad "chart-release: re-run:"; cat "$work/out"; fi

# chart-publish.sh: publishes and signs a chart version; on a re-run whose version is already published, signs it if
# this workflow hasn't. Either way the version and digest are output only once the chart verifies as signed. helm
# stubbed as helm v4 behaves: pull prints the digest, then fails when -d names a missing directory. cosign stubbed:
# verify passes for a reference listed in $PUB_SIGNED, sign adds it there (or fails, with PUB_SIGN_FAILS). Calls in
# $PUB_CALLS.
mkdir -p "$work/pubbin"
cat > "$work/pubbin/helm" <<'HELM'
#!/usr/bin/env bash
echo "helm $*" >> "$PUB_CALLS"
dir=""; prev=""; for a in "$@"; do [[ "$prev" == -d ]] && dir=$a; prev=$a; done
case "$1 $2" in
  "show chart") [[ -n "${PUB_PUBLISHED:-}" ]] || { echo 'Error: not found' >&2; exit 1; } ;;
  "pull "*)
    echo "Pulled: ghcr.io/o/charts/grifballwebapp:x"; echo "Digest: sha256:0ld"
    [[ -d "$dir" ]] || { echo "Error: failed to untar: stat $dir: no such file or directory" >&2; exit 1; } ;;
  "package "*) mkdir -p "$dir"; touch "$dir/grifballwebapp-0.1.42.tgz" ;;
  "push "*) echo "Pushed: ghcr.io/o/charts/grifballwebapp:0.1.42"; echo "Digest: sha256:n3w" ;;
  *) echo "unexpected helm $*" >&2; exit 9 ;;
esac
HELM
cat > "$work/pubbin/cosign" <<'COSIGN'
#!/usr/bin/env bash
echo "cosign $*" >> "$PUB_CALLS"
case "$1" in
  verify) grep -qxF "$2" "$PUB_SIGNED" || { echo 'Error: no matching signatures' >&2; exit 1; } ;;
  sign) [[ -z "${PUB_SIGN_FAILS:-}" ]] || { echo 'Error: signing failed' >&2; exit 1; }; echo "${*: -1}" >> "$PUB_SIGNED" ;;
  *) echo "unexpected cosign $*" >&2; exit 9 ;;
esac
COSIGN
chmod +x "$work/pubbin/helm" "$work/pubbin/cosign"
publish() { # publish <version> [a reference already signed]: exit code; calls in $work/pubcalls, outputs in $work/pubout
  : > "$work/pubcalls"; : > "$work/pubout"; printf '%s\n' "${2:-}" > "$work/signed"
  (cd "$work" && PUB_CALLS="$work/pubcalls" PUB_SIGNED="$work/signed" GITHUB_OUTPUT="$work/pubout" \
    CHART=charts/grifballwebapp CHART_REPO=oci://ghcr.io/o/charts IDENTITY='^https://github\.com/o/r/x$' \
    PATH="$work/pubbin:$PATH" "$scripts/chart-publish.sh" "$1") > "$work/out" 2>&1
}
pubout() { printf 'version=%s\ndigest=%s\n' "$1" "$2"; }
verify_call="cosign verify ghcr.io/o/charts/grifballwebapp@sha256:%s --certificate-identity-regexp ^https://github\.com/o/r/x$ --certificate-oidc-issuer https://token.actions.githubusercontent.com"
# shellcheck disable=SC2059 # the format is ours
if publish 0.1.42 && grep -qxF 'helm push dist/grifballwebapp-0.1.42.tgz oci://ghcr.io/o/charts' "$work/pubcalls" \
  && grep -qxF 'cosign sign --yes ghcr.io/o/charts/grifballwebapp@sha256:n3w' "$work/pubcalls" \
  && grep -qxF "$(printf "$verify_call" n3w)" "$work/pubcalls" && [[ "$(cat "$work/pubout")" = "$(pubout 0.1.42 sha256:n3w)" ]]
then ok "chart-publish: a new version is pushed, signed and verified, then output"
else bad "chart-publish: new version:"; cat "$work/out" "$work/pubcalls" "$work/pubout"; fi
if PUB_PUBLISHED=1 publish 0.1.42 ghcr.io/o/charts/grifballwebapp@sha256:0ld \
  && [[ "$(cat "$work/pubout")" = "$(pubout 0.1.42 sha256:0ld)" ]] && ! grep -qE '^helm push|^cosign sign' "$work/pubcalls"
then ok "chart-publish: a re-run of a published, signed version outputs its digest (helm pull into a directory that exists)"
else bad "chart-publish: re-run, signed:"; cat "$work/out" "$work/pubcalls" "$work/pubout"; fi
# shellcheck disable=SC2059
if PUB_PUBLISHED=1 publish 0.1.42 && ! grep -q '^helm push' "$work/pubcalls" \
  && [[ "$(grep '^cosign' "$work/pubcalls")" = "$(printf '%s\n' "$(printf "$verify_call" 0ld)" \
    'cosign sign --yes ghcr.io/o/charts/grifballwebapp@sha256:0ld' "$(printf "$verify_call" 0ld)")" ]] \
  && [[ "$(cat "$work/pubout")" = "$(pubout 0.1.42 sha256:0ld)" ]]
then ok "chart-publish: a re-run of a version published but never signed signs it, verifies it, then outputs it"
else bad "chart-publish: re-run, unsigned:"; cat "$work/out" "$work/pubcalls" "$work/pubout"; fi
if PUB_PUBLISHED=1 PUB_SIGN_FAILS=1 publish 0.1.42; then bad "chart-publish: an unsigned re-run that couldn't sign passed"
elif [[ ! -s "$work/pubout" ]]; then ok "chart-publish: a chart that can't be signed outputs nothing (so no release)"
else bad "chart-publish: unsigned, sign failed:"; cat "$work/out" "$work/pubout"; fi

# env-deploy.sh, env-run-images.sh and env-release.sh: gh stubbed as the REST API, answering JSON (through --jq when
# given, as gh does): ENV_REFS, the repository's tags ("<tag> <sha>" lines); ENV_PARENT, the parent of any deploy commit
# read (not the images' commit c0ffee), ENV_MESSAGE its message; ENV_IMAGES, every commit's promoted-images.yaml (unset:
# none); ENV_COMPARE, the compare API's status, one word per call (the last from then on); ENV_SETTLED, what
# env/test/current reads as, one sha per read; ENV_RELEASES, the release list; ENV_CHART_TREES, the chart directory's
# tree at each ref ("<ref> <sha>" lines, as the contents API lists charts/). Each call is logged in $ENV_CALLS as
# "<method> <path> <fields>", a POSTed --input as the next line; a release's notes go to $ENV_BODY, its asset to
# $ENV_ASSET. docker stubbed (logged too): every image's revision label is $ENV_REVISION (empty: none).
mkdir -p "$work/envbin"
cat > "$work/envbin/gh" <<'GH'
#!/usr/bin/env bash
shift  # api
method="" path="" jqx="" input="" fields=()
while (($#)); do
  case "$1" in
    -X) method=$2; shift ;;
    --jq) jqx=$2; shift ;;
    --input) input=$2; shift ;;
    -f|-F) fields+=("$2"); shift ;;
    -H) shift ;;
    --paginate) ;;
    *) path=$1 ;;
  esac
  shift
done
[[ -n "$method" ]] || { if ((${#fields[@]})); then method=POST; else method=GET; fi; }
path=${path#https://uploads.github.com/}; path=${path#repos/o/r/}
echo "$method $path${fields[*]:+ ${fields[*]}}" >> "$ENV_CALLS"
[[ -z "$input" ]] || { cat "$input"; echo; } >> "$ENV_CALLS"
notfound() { echo "gh: Not Found (HTTP 404)" >&2; exit 1; }
nth() { # nth <words> <call pattern>: the word for this call of that kind (the last one from then on)
  local words count; read -ra words <<< "$1"; count=$(grep -cE "$2" "$ENV_CALLS")
  ((count <= ${#words[@]})) || count=${#words[@]}; echo "${words[count - 1]}"
}
tags() { # tags <prefix>: the matching tags, as git/matching-refs lists them
  while read -r tag sha; do
    [[ -n "$tag" && "refs/tags/$tag" == "$1"* ]] && jq -cn --arg ref "refs/tags/$tag" --arg sha "$sha" '{ref: $ref, object: {type: "commit", sha: $sha}}'
  done <<< "${ENV_REFS:-}" | jq -cs .
}
case "$method $path" in
  "GET git/matching-refs/"*) json=$(tags "refs/${path#git/matching-refs/}") ;;
  "GET git/ref/tags/env/test/current") json=$(jq -cn --arg sha "$(nth "${ENV_SETTLED:-d3p10y}" '^GET git/ref/tags/env/test/current$')" '{object: {sha: $sha}}') ;;
  "GET git/ref/"*) json=$(tags "refs/${path#git/ref/}" | jq -c --arg ref "refs/${path#git/ref/}" '.[] | select(.ref == $ref)'); [[ -n "$json" ]] || notfound ;;
  "GET git/commits/c0ffee") json='{"tree":{"sha":"tree0"}}' ;;
  "GET git/commits/"*) json=$(jq -cn --arg p "${ENV_PARENT:-}" --arg m "${ENV_MESSAGE:-}" '{parents: [{sha: $p}], message: $m}') ;;
  "GET contents/charts?ref="*)
    sha=$(awk -v ref="${path#contents/charts?ref=}" '$1 == ref { print $2 }' <<< "${ENV_CHART_TREES:-}")
    json=$(jq -cn --arg sha "$sha" '[{name: "grifballwebapp", type: "dir", sha: $sha}]') ;;
  "GET contents/charts/grifballwebapp/promoted-images.yaml?ref="*)
    [[ -n "${ENV_IMAGES+set}" ]] || notfound
    json=$(jq -cn --arg c "$(printf '%s\n' "$ENV_IMAGES" | base64)" '{content: $c, encoding: "base64"}') ;;
  "GET compare/"*) json=$(jq -cn --arg s "$(nth "${ENV_COMPARE:-ahead}" '^GET compare/')" '{status: $s}') ;;
  "POST git/trees") json='{"sha":"tree1"}' ;;
  "POST git/commits") json='{"sha":"d3p10y"}' ;;
  "POST git/refs"|"PATCH git/refs/"*) json='{"object":{"sha":"d3p10y"}}' ;;
  "GET releases") json=${ENV_RELEASES:-[]} ;;
  "POST releases/generate-notes") json='{"body":"- the changes"}' ;;
  "POST releases")
    for f in "${fields[@]}"; do [[ "$f" != body=@* ]] || cp "${f#body=@}" "$ENV_BODY"; done
    json='{"id":7}' ;;
  "POST releases/7/assets?name=release.json") cp "$input" "$ENV_ASSET"; json='{}' ;;
  "PATCH releases/7") json='{"html_url":"https://github.com/o/r/releases/tag/x"}' ;;
  "DELETE releases/"*) exit 0 ;;
  *) echo "unexpected gh $method $path" >&2; exit 9 ;;
esac
if [[ -n "$jqx" ]]; then jq -r "$jqx" <<< "$json"; else printf '%s\n' "$json"; fi
GH
cat > "$work/envbin/docker" <<'DOCKER'
#!/usr/bin/env bash
echo "docker $*" >> "$ENV_CALLS"
case "$1 $2 $3" in
  "buildx imagetools inspect") printf '{"config":{"Labels":{%s}}}\n' "${ENV_REVISION:+\"org.opencontainers.image.revision\":\"$ENV_REVISION\"}" ;;
  "buildx imagetools create") ;;
  *) echo "unexpected docker $*" >&2; exit 9 ;;
esac
DOCKER
chmod +x "$work/envbin/gh" "$work/envbin/docker"
run_url=https://github.com/o/r/actions/runs/9
backend_ref=ghcr.io/playgrifball/grifballwebappserver@sha256:aaa frontend_ref=ghcr.io/playgrifball/grifballwebappclient@sha256:bbb
env_run() { # env_run <script> <args...>: exit code; calls in $work/calls, outputs in $work/envout, stdout+stderr in $work/out
  : > "$work/calls"; : > "$work/envout"; rm -f "$work/body" "$work/asset"
  (ENV_CALLS="$work/calls" ENV_BODY="$work/body" ENV_ASSET="$work/asset" ENV_REVISION="${ENV_REVISION-c0ffee}" \
    GITHUB_REPOSITORY=o/r GITHUB_OUTPUT="$work/envout" DEPLOY_SETTLE_SECONDS=0 RUN_URL=$run_url \
    PATH="$work/envbin:$PATH" "$scripts/$1" "${@:2}") > "$work/out" 2>&1
}
deploy() { env_run env-deploy.sh "$1" "$backend_ref" "$frontend_ref"; }
# The tree and commit bodies the script POSTed (the line after each call)
posted() { grep -A1 -xF "POST git/$1" "$work/calls" | sed -n 2p; }
images_file() { posted trees | jq -r '.tree[] | select(.path == "charts/grifballwebapp/promoted-images.yaml") | .content'; }
refcalls() { grep -E '^(POST git/refs|PATCH git/refs/)' "$work/calls" || true; }
promoted() { # promoted <environment>: the promoted-images.yaml env-deploy.sh writes for these images
  printf '%s\n' "# The images deployed to $1 with this chart (env-deploy.sh), by digest." \
    'backend:' '  image:' '    repository: ghcr.io/playgrifball/grifballwebappserver' "    tag: $1@sha256:aaa" \
    'frontend:' '  image:' '    repository: ghcr.io/playgrifball/grifballwebappclient' "    tag: $1@sha256:bbb"
}
today=$(date -u +%Y-%m-%d)
if deploy staging && [[ "$(posted trees | jq -r '.base_tree, (.tree | length), .tree[0].mode')" = "$(printf 'tree0\n1\n100644')" ]] \
  && [[ "$(images_file)" = "$(promoted staging)" ]]
then ok "env-deploy: the chart at the images' commit, with promoted-images.yaml naming them by digest"
else bad "env-deploy: the deploy tree:"; cat "$work/out" "$work/calls"; fi
if [[ "$(posted commits | jq -c '{tree, parents}')" = '{"tree":"tree1","parents":["c0ffee"]}' ]] \
  && posted commits | jq -e --arg run "$run_url" '(.message | startswith("Deploy staging: c0ffee")) and (.message | split("\n") | index("Run: " + $run))' > /dev/null
then ok "env-deploy: one commit on top of the images' commit, naming the run that made it"
else bad "env-deploy: the deploy commit:"; cat "$work/calls"; fi
if [[ "$(refcalls)" = "$(printf '%s\n' "POST git/refs ref=refs/tags/env/staging/$today sha=d3p10y" \
    'POST git/refs ref=refs/tags/env/staging/current sha=d3p10y')" ]] \
  && [[ "$(cat "$work/envout")" = "$(printf '%s\n' commit=c0ffee frontend_commit=c0ffee deploy_commit=d3p10y "deploy_tag=env/staging/$today")" ]]
then ok "env-deploy: the first time, makes env/staging/<date> and env/staging/current, and outputs them and the commits"
else bad "env-deploy: first tags:"; cat "$work/out" "$work/calls" "$work/envout"; fi
if [[ "$(grep -c '^GET git/' "$work/calls")" = 2 ]] && grep -qxF 'GET git/matching-refs/tags/env/staging/' "$work/calls"
then ok "env-deploy: one listing of env/staging/ tags (current and the dated ones), no lookup per tag"
else bad "env-deploy: tag lookups:"; grep '^GET' "$work/calls"; fi
if ENV_REFS=$(printf '%s\n' "env/prod/current cur1" "env/prod/$today cur0" "env/prod/$today.3 cur1" "env/prod/2026-01-01.9 x") \
  ENV_IMAGES=old ENV_PARENT=p0 deploy prod \
  && [[ "$(refcalls)" = "$(printf '%s\n' "POST git/refs ref=refs/tags/env/prod/$today.4 sha=d3p10y" \
    'PATCH git/refs/tags/env/prod/current sha=d3p10y force=true')" ]] \
  && grep -qxF 'GET compare/p0...c0ffee' "$work/calls" && images_file | grep -qx '    tag: prod@sha256:aaa'
then ok "env-deploy: a later deploy that day gets the next free env/prod/<date>.N, and env/prod/current moves; no dated tag moves"
else bad "env-deploy: moving env/prod:"; cat "$work/out" "$work/calls"; fi
if ENV_REFS="env/prod/current cur1" ENV_IMAGES=old ENV_PARENT=p0 ENV_COMPARE=behind deploy prod \
  && refcalls | grep -qxF 'PATCH git/refs/tags/env/prod/current sha=d3p10y force=true' \
  && grep -qF '::notice::env/prod/current moves back' "$work/out"
then ok "env-deploy: prod can move back (promoting older images), with a notice"
else bad "env-deploy: prod back:"; cat "$work/out" "$work/calls"; fi
if deploy test && [[ "$(refcalls)" = 'POST git/refs ref=refs/tags/env/test/current sha=d3p10y' ]] \
  && grep -qx 'deploy_tag=' "$work/envout" && grep -qx 'deploy_commit=d3p10y' "$work/envout"
then ok "env-deploy: test gets env/test/current only, no dated tag"
else bad "env-deploy: test tags:"; cat "$work/out" "$work/calls" "$work/envout"; fi
for status in behind diverged; do
  if ENV_REFS="env/test/current cur1" ENV_IMAGES=old ENV_PARENT=p9 ENV_COMPARE=$status deploy test \
    && [[ -z "$(refcalls)" ]] && ! grep -q '^POST' "$work/calls" && [[ ! -s "$work/envout" ]] \
    && grep -qF "::notice::env/test/current stays on p9" "$work/out"
  then ok "env-deploy: test never moves back: a commit $status of the deployed one changes nothing, outputs nothing"
  else bad "env-deploy: test $status:"; cat "$work/out" "$work/calls" "$work/envout"; fi
done
if ENV_REFS="env/test/current cur1" ENV_IMAGES=old ENV_PARENT=p0 ENV_SETTLED="0lder d3p10y" deploy test \
  && [[ "$(refcalls)" = "$(printf '%s\n' 'PATCH git/refs/tags/env/test/current sha=d3p10y force=true' \
    'PATCH git/refs/tags/env/test/current sha=d3p10y force=true')" ]]
then ok "env-deploy: an older test deploy landing after this one is moved forward again"
else bad "env-deploy: test, older landed after:"; cat "$work/out" "$work/calls"; fi
if ENV_REFS="env/test/current cur1" ENV_IMAGES=old ENV_PARENT=p0 ENV_SETTLED="n3wer" ENV_COMPARE="ahead behind" deploy test \
  && [[ "$(refcalls)" = 'PATCH git/refs/tags/env/test/current sha=d3p10y force=true' ]] && grep -qF 'n3wer' "$work/out"
then ok "env-deploy: a newer test deploy landing after this one is left there"
else bad "env-deploy: test, newer landed after:"; cat "$work/out" "$work/calls"; fi
if ENV_REFS=$(printf '%s\n' "env/staging/current cur1" "env/staging/2026-11-01 cur1") ENV_IMAGES=$(promoted staging) deploy staging \
  && ! grep -qE '^POST|^PATCH' "$work/calls" \
  && [[ "$(cat "$work/envout")" = "$(printf '%s\n' commit=c0ffee frontend_commit=c0ffee deploy_commit=cur1 deploy_tag=env/staging/2026-11-01)" ]]
then ok "env-deploy: env/staging/current already deploying these images (a re-run) is reused, with its dated tag"
else bad "env-deploy: reuse:"; cat "$work/out" "$work/calls" "$work/envout"; fi
if ENV_REFS="env/test/current cur1" ENV_IMAGES=$(promoted test) deploy test && ! grep -qE '^POST|^PATCH' "$work/calls" \
  && grep -qx 'deploy_commit=cur1' "$work/envout"
then ok "env-deploy: test already deploying these images: nothing to do"
else bad "env-deploy: test reuse:"; cat "$work/out" "$work/calls" "$work/envout"; fi
if ENV_REVISION="" deploy staging; then bad "env-deploy: an image without a revision label passed"
elif grep -qF 'has no org.opencontainers.image.revision label' "$work/out" && ! grep -q 'git/' "$work/calls"
then ok "env-deploy: an image without a revision label fails before writing anything"
else bad "env-deploy: no label:"; cat "$work/out" "$work/calls"; fi

# env-run-images.sh: on a re-run of a promotion, the images its first attempt deployed (env/<env>/current's
# promoted-images.yaml, when this run's deploy commit is still current); nothing otherwise
if ENV_REFS="env/prod/current cur1" ENV_MESSAGE=$'Deploy prod: c0ffee\n\nRun: '"$run_url" ENV_IMAGES=$(promoted prod) \
  env_run env-run-images.sh prod && [[ "$(cat "$work/out")" = "$(printf 'backend=%s\nfrontend=%s' "$backend_ref" "$frontend_ref")" ]]
then ok "env-run-images: the images this run already deployed, by digest"
else bad "env-run-images: this run's deploy:"; cat "$work/out" "$work/calls"; fi
if ENV_REFS="env/prod/current cur1" ENV_MESSAGE=$'Deploy prod: c0ffee\n\nRun: '"${run_url}0" ENV_IMAGES=$(promoted prod) \
  env_run env-run-images.sh prod && [[ ! -s "$work/out" ]]
then ok "env-run-images: another run's deploy: nothing"
else bad "env-run-images: another run's:"; cat "$work/out"; fi
if env_run env-run-images.sh prod && [[ ! -s "$work/out" ]]
then ok "env-run-images: no deploy yet: nothing"
else bad "env-run-images: none:"; cat "$work/out"; fi

# env-release.sh: the promotion's release, from the commits env-deploy.sh output; a re-run doesn't release twice
release_env() {
  COMMIT=c0ffee FRONTEND_COMMIT=c0ffee DEPLOY_COMMIT=d3p10y DEPLOY_TAG="env/staging/$today" FROM=test ACTOR=noah \
    env_run env-release.sh staging "$backend_ref" "$frontend_ref"
}
other_run='[{"id":3,"tag_name":"staging-2026-11-01","draft":false,"created_at":"2026-11-01T00:00:00Z","body":"([run](https://github.com/o/r/actions/runs/90))"}]'
if ENV_RELEASES=$other_run release_env && ! grep -q 'imagetools inspect' "$work/calls" \
  && grep -qE "^POST releases tag_name=staging-$today target_commitish=c0ffee " "$work/calls"
then ok "env-release: tagged at the commit env-deploy.sh output, without reading the images' labels again"
else bad "env-release: commits:"; cat "$work/out" "$work/calls"; fi
if grep -qF "tagged \`env/staging/$today\`:" "$work/body" && ! grep -qF 'env/staging/current' "$work/body" \
  && [[ "$(jq -c .deploy "$work/asset")" = "{\"commit\":\"d3p10y\",\"tag\":\"env/staging/$today\"}" ]]
then ok "env-release: names only the deploy's dated tag, never env/staging/current (which moves)"
else bad "env-release: deploy tag:"; cat "$work/body" "$work/asset"; fi
this_run() { echo "[{\"id\":3,\"tag_name\":\"staging-$today\",\"draft\":$1,\"created_at\":\"2026-11-17T00:00:00Z\",\"body\":\"by @noah ([run]($run_url)).\"}]"; }
if ENV_RELEASES=$(this_run false) release_env && grep -qF "already released" "$work/out" \
  && ! grep -qE '^POST releases|^docker buildx imagetools create' "$work/calls"
then ok "env-release: a re-run after this run's release was published releases nothing"
else bad "env-release: published re-run:"; cat "$work/out" "$work/calls"; fi
if ENV_RELEASES=$(this_run true) release_env \
  && [[ "$(grep -E '^(DELETE releases/[0-9]+|POST releases )' "$work/calls" | cut -d' ' -f1-2)" = "$(printf 'DELETE releases/3\nPOST releases')" ]]
then ok "env-release: a re-run deletes this run's unfinished draft, then releases"
else bad "env-release: draft re-run:"; cat "$work/out" "$work/calls"; fi
# The Chart section: the chart at the images' commit, and how it compares with the newest published version that
# commit includes (version order: 0.1.512 before 0.1.99; a version after the commit is skipped)
chart_release() { ENV_RELEASES=$other_run release_env; }
if ENV_REFS=$'grifballwebapp-0.1.99 old\ngrifballwebapp-0.1.512 pub' ENV_COMPARE=ahead \
  ENV_CHART_TREES=$'c0ffee t1\ngrifballwebapp-0.1.512 t1' chart_release \
  && grep -qx '### Chart' "$work/body" \
  && grep -qF '`charts/grifballwebapp` at [`c0ffee`](https://github.com/o/r/commit/c0ffee)' "$work/body" \
  && grep -qF 'The same chart as the published `grifballwebapp-0.1.512`' "$work/body" \
  && grep -qF 'oci://ghcr.io/playgrifball/charts/grifballwebapp --version 0.1.512' "$work/body" \
  && grep -qF "git checkout env/staging/$today" "$work/body" \
  && [[ "$(jq -c .chart "$work/asset")" = '{"commit":"c0ffee","published":"0.1.512","same_as_published":true}' ]]
then ok "env-release: the chart, the same as its newest published version"
else bad "env-release: chart, same:"; cat "$work/out" "$work/body" "$work/asset"; fi
if ENV_REFS=$'grifballwebapp-0.1.512 pub' ENV_COMPARE=ahead ENV_CHART_TREES=$'c0ffee t2\ngrifballwebapp-0.1.512 t1' \
  chart_release && grep -qF 'Changed since the published `grifballwebapp-0.1.512`' "$work/body" \
  && grep -qF 'https://github.com/o/r/compare/grifballwebapp-0.1.512...c0ffee' "$work/body" \
  && [[ "$(jq -c .chart.same_as_published "$work/asset")" = false ]]
then ok "env-release: the chart, changed since its newest published version"
else bad "env-release: chart, changed:"; cat "$work/out" "$work/body" "$work/asset"; fi
if ENV_REFS=$'grifballwebapp-0.1.512 new\ngrifballwebapp-0.1.509 pub' ENV_COMPARE='behind ahead' \
  ENV_CHART_TREES=$'c0ffee t1\ngrifballwebapp-0.1.509 t1' chart_release \
  && grep -qF 'The same chart as the published `grifballwebapp-0.1.509`' "$work/body"
then ok "env-release: a chart version published after the commit isn't the one it's compared with"
else bad "env-release: chart, later version:"; cat "$work/out" "$work/body"; fi
if ENV_REFS='' chart_release && grep -qF 'No chart version was published before this commit' "$work/body" \
  && [[ "$(jq -c .chart "$work/asset")" = '{"commit":"c0ffee","published":null,"same_as_published":false}' ]]
then ok "env-release: the chart, with no published version before it"
else bad "env-release: chart, none:"; cat "$work/out" "$work/body" "$work/asset"; fi

# add-migration.sh: its own file (throwaway repositories, dotnet and gh stubbed)
if bash "$here/add-migration.sh" > "$work/out" 2>&1; then ok "add-migration: the scripts of the Add migration workflow"
else bad "add-migration failed:"; sed 's/^/  | /' "$work/out"; fi

# workflows.sh: the repository's workflows pass; each broken copy fails, in the check that should catch it
if bash "$here/workflows.sh" > "$work/out" 2>&1; then ok "workflows: the repository's workflows pass"
else bad "workflows:"; grep -v '^ok: ' "$work/out"; fi
broken() { # broken <what> <workflow file> <yq edit> <the start of the FAIL line it must give>
  local what=$1 file=$2 edit=$3 expect=$4 workflows
  workflows=$(dirname "$scripts")/workflows
  rm -rf "$work/wf"; cp -r "$workflows" "$work/wf"
  yq -i "$edit" "$work/wf/$file"
  if cmp -s "$workflows/$file" "$work/wf/$file"; then bad "workflows: $what: the edit changed nothing"
  elif bash "$here/workflows.sh" "$work/wf" > "$work/out" 2>&1; then bad "workflows: $what passed"
  elif grep -qF "FAIL: $expect" "$work/out"; then ok "workflows: $what fails"
  else bad "workflows: $what failed, but not in \"$expect\":"; grep -A3 '^FAIL' "$work/out"; fi
}
broken "deploy-test without release in needs" docker-publish.yml '.jobs["deploy-test"].needs = "build-backend"' \
  "docker-publish.yml: every needs"
# shellcheck disable=SC2016 # a workflow expression in a yq edit
broken "deploy-test not waiting for release to move :test" docker-publish.yml \
  '.jobs["deploy-test"].if = "${{ !failure() && !cancelled() }}"' "docker-publish: deploy-test needs release"
# shellcheck disable=SC2016 # a workflow expression in a yq edit
broken "release (and so deploy-test) off master" docker-publish.yml '.jobs.release.if = "${{ !failure() && !cancelled() }}"' \
  "docker-publish: deploy-test needs release"
broken "release able to write the repository" docker-publish.yml '.jobs.release.permissions.contents = "write"' \
  "docker-publish: only deploy-test"
broken "a job with the token's default permissions" docker-publish.yml 'del(.jobs.changes.permissions)' \
  "docker-publish: only deploy-test"
broken "a release output renamed" docker-publish.yml '.jobs.release.outputs |= with_entries(.key |= sub("^backend$"; "image"))' \
  "docker-publish: deploy-test reads release outputs"
broken "release's step never writing moved" docker-publish.yml \
  '(.jobs.release.steps[] | select(.id == "retag") | .run) |= sub("moved="; "move=")' "docker-publish: deploy-test reads release outputs"
broken "Release before Deploy (a step reading a later one)" promote.yml '.jobs.promote.steps |= (.[0:4] + [.[5], .[4]])' "promote.yml: every needs"
broken "Release before Deploy" promote.yml '.jobs.promote.steps |= (.[0:4] + [.[5], .[4]])' "promote: promote chooses"
broken "a re-run retagging :from's images, not its deploy's" promote.yml \
  '(.jobs.promote.steps[] | select(.id == "promote") | .run) |= sub("env-run-images.sh"; "true")' "promote: promote chooses"
# shellcheck disable=SC2016 # a workflow expression in a yq edit
broken "Deploy not given the promoted images" promote.yml \
  '(.jobs.promote.steps[] | select(.id == "deploy") | .env.BACKEND) = "${{ env.REGISTRY }}/${{ env.IMAGE_NAME_BACKEND }}:${{ inputs.to }}"' \
  "promote: promote chooses"
broken "the deploy step's id changed" promote.yml '(.jobs.promote.steps[] | select(.id == "deploy") | .id) = "deployed"' \
  "promote.yml: every needs"
broken "Release missing a deploy output" promote.yml \
  'del(.jobs.promote.steps[] | select(.name == "Release*") | .env.DEPLOY_TAG)' "promote: Release gets every deploy output"
broken "the promotion with more permissions" promote-to-prod.yml '.jobs.promote.permissions["id-token"] = "write"' \
  "promote-to-prod.yml: the promotion has"
broken "the chart release without its if" helm-chart.yml 'del(.jobs.release.if)' "helm-chart: release needs publish"
broken "the chart release on its output alone (no status check)" helm-chart.yml \
  '.jobs.release.if = "${{ needs.publish.outputs.digest != '"''"' }}"' "helm-chart: release needs publish"
broken "publish able to write the repository" helm-chart.yml '.jobs.publish.permissions.contents = "write"' \
  "helm-chart: only release"
# shellcheck disable=SC2016 # a workflow expression in a yq edit
broken "the chart release reading an output publish doesn't declare" helm-chart.yml \
  '(.jobs.release.steps[] | select(.name == "Release*") | .env.DIGEST) = "${{ needs.publish.outputs.sha }}"' \
  "helm-chart.yml: every needs"
broken "the migration build able to write the repository" add-migration.yml '.jobs.make.permissions.contents = "write"' \
  "add-migration: only the commit job"
broken "the migration commit without its changed check" add-migration.yml 'del(.jobs.commit.if)' "add-migration: only the commit job"
# shellcheck disable=SC2016 # a workflow expression in a yq edit
broken "the migration commit's scripts from the branch" add-migration.yml '(.jobs.commit.steps[] | select(.uses // "" | test("checkout")) | .with.ref) = "${{ github.workflow_sha }}"' "add-migration: only the commit job"

# historical-archive-regressions.sh: a check that passed on the base and fails on the head is a regression; the known
# gaps (failing on both sides), a check the change adds that fails, and one it removes are not.
trx() { # trx <file> <outcome:name>...: a trx with those results
  { echo '<TestRun><Results>'
    for r in "${@:2}"; do echo "<UnitTestResult executionId=\"x\" testName=\"${r#*:}\" computerName=\"c\" outcome=\"${r%%:*}\" testListId=\"y\" />"; done
    echo '</Results></TestRun>'; } > "$1"
}
regressions() { "$scripts/historical-archive-regressions.sh" "$work/base.trx" "$work/head.trx" > "$work/regout"; }
trx "$work/base.trx" Passed:Kept Passed:Broken Failed:KnownGap 'Passed:ByLeague(&quot;IGL&quot;)' Passed:Skipped Passed:Removed
trx "$work/head.trx" Passed:Kept Failed:Broken Failed:KnownGap 'Failed:ByLeague(&quot;IGL&quot;)' NotExecuted:Skipped Failed:Added
if regressions; then bad "regressions: a check that broke passes the gate"
elif [[ "$(sort "$work/regout")" == "$(printf 'Broken\nByLeague("IGL")\nSkipped\n' | sort)" ]]; then ok "regressions: the checks that passed and now fail or didn't run, a case of a parameterized test its own"
else bad "regressions: listed $(tr '\n' ' ' < "$work/regout")"; fi
trx "$work/head.trx" Passed:Kept Passed:Broken Failed:KnownGap 'Passed:ByLeague(&quot;IGL&quot;)' Passed:Skipped Failed:Added
if regressions && [[ ! -s "$work/regout" ]]; then ok "regressions: the known gaps, a new failing check and a removed one are none"
else bad "regressions: none expected, listed $(tr '\n' ' ' < "$work/regout")"; fi


# pin-image-digests.sh: each unpinned base image pinned to its tag's digest (docker stubbed: a digest per image, each
# lookup logged); pinned images, earlier stages, build arguments and scratch untouched; a Dockerfile with nothing to pin
# not rewritten; no digest is an error that leaves the file as it was.
mkdir -p "$work/pinbin" "$work/pin"
cat > "$work/pinbin/docker" <<'DOCKER'
#!/usr/bin/env bash
[[ "$1 $2 $3 $5" == "buildx imagetools inspect --format" ]] || { echo "unexpected: $*" >&2; exit 2; }
echo "$4" >> "$PIN_CALLS"
case "$4" in
  mcr.microsoft.com/dotnet/sdk:11.0-alpine) printf 'sha256:%064d' 1 ;;
  mcr.microsoft.com/dotnet/aspnet:11.0-alpine) printf 'sha256:%064d' 2 ;;
  *) echo "ERROR: $4: not found" >&2; exit 1 ;;
esac
DOCKER
chmod +x "$work/pinbin/docker"
pin() { PIN_CALLS="$work/pin/calls" PATH="$work/pinbin:$PATH" "$scripts/pin-image-digests.sh" "$@"; }
P1=$(printf 'sha256:%064d' 1) P2=$(printf 'sha256:%064d' 2) OLD=sha256:$(printf '%064d' 9)
cat > "$work/pin/Dockerfile" <<DF
ARG BASE=alpine
FROM --platform=\$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0-alpine AS build
FROM mcr.microsoft.com/dotnet/aspnet:11.0-alpine AS base
FROM node:26-alpine@$OLD AS client
FROM \$BASE AS fromarg
FROM scratch AS empty
FROM Build AS publish
FROM base AS final
DF
cat > "$work/pin/want" <<DF
ARG BASE=alpine
FROM --platform=\$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0-alpine@$P1 AS build
FROM mcr.microsoft.com/dotnet/aspnet:11.0-alpine@$P2 AS base
FROM node:26-alpine@$OLD AS client
FROM \$BASE AS fromarg
FROM scratch AS empty
FROM Build AS publish
FROM base AS final
DF
: > "$work/pin/calls"
if pin "$work/pin/Dockerfile" > "$work/pin/out" 2>&1 && diff -u "$work/pin/want" "$work/pin/Dockerfile" > "$work/pin/diff" \
  && [[ "$(cat "$work/pin/calls")" == $'mcr.microsoft.com/dotnet/sdk:11.0-alpine\nmcr.microsoft.com/dotnet/aspnet:11.0-alpine' ]]
then ok "pin-image-digests: the unpinned images pinned to their tag's digest; pinned ones, stages, \$ARGs and scratch left alone"
else bad "pin-image-digests: pinning"; cat "$work/pin/out" "$work/pin/diff" "$work/pin/calls"; fi

touch -d '2000-01-01' "$work/pin/Dockerfile"; : > "$work/pin/calls"
if pin "$work/pin/Dockerfile" > "$work/pin/out" 2>&1 && [[ ! -s "$work/pin/calls" && ! -s "$work/pin/out" ]] \
  && [[ "$(date -r "$work/pin/Dockerfile" +%Y)" == 2000 ]]
then ok "pin-image-digests: an all-pinned Dockerfile: no lookups, not rewritten"
else bad "pin-image-digests: all pinned"; cat "$work/pin/out" "$work/pin/calls"; fi

printf 'FROM mcr.microsoft.com/dotnet/aspnet:12.0-alpine AS base\n' > "$work/pin/Missing"
cp "$work/pin/Missing" "$work/pin/missing.before"
if pin "$work/pin/Missing" > "$work/pin/out" 2>&1; then bad "pin-image-digests: an image with no digest passed"
elif grep -q '^::error::No digest for mcr.microsoft.com/dotnet/aspnet:12.0-alpine' "$work/pin/out" && cmp -s "$work/pin/Missing" "$work/pin/missing.before"
then ok "pin-image-digests: an image with no digest fails, naming it, the Dockerfile unchanged"
else bad "pin-image-digests: no digest"; cat "$work/pin/out"; fi

# Instructions are case-insensitive: a lowercase from is pinned too
printf 'from mcr.microsoft.com/dotnet/sdk:11.0-alpine as build\nfrom build as publish\n' > "$work/pin/Lower"
if pin "$work/pin/Lower" > "$work/pin/out" 2>&1 \
  && [[ "$(cat "$work/pin/Lower")" == "from mcr.microsoft.com/dotnet/sdk:11.0-alpine@$P1 as build"$'\n'"from build as publish" ]]
then ok "pin-image-digests: a lowercase from is pinned, its stages known"
else bad "pin-image-digests: lowercase"; cat "$work/pin/out" "$work/pin/Lower"; fi

# An image with no tag: pinning it would drop the implicit :latest, leaving Renovate no tag to follow. Refused.
printf 'FROM alpine AS a\n' > "$work/pin/Untagged"; cp "$work/pin/Untagged" "$work/pin/untagged.before"; : > "$work/pin/calls"
if pin "$work/pin/Untagged" > "$work/pin/out" 2>&1; then bad "pin-image-digests: an untagged image passed"
elif grep -q '^::error::alpine has no tag' "$work/pin/out" && cmp -s "$work/pin/Untagged" "$work/pin/untagged.before" && [[ ! -s "$work/pin/calls" ]]
then ok "pin-image-digests: an image with no tag fails, naming it, the Dockerfile unchanged"
else bad "pin-image-digests: untagged"; cat "$work/pin/out" "$work/pin/Untagged"; fi

# A failure in a later file leaves the earlier ones as they were too (every lookup first, then the writes), and no
# temporary files behind
printf 'FROM mcr.microsoft.com/dotnet/sdk:11.0-alpine AS build\n' > "$work/pin/First"; cp "$work/pin/First" "$work/pin/first.before"
mkdir -p "$work/pin/tmp"
if TMPDIR="$work/pin/tmp" pin "$work/pin/First" "$work/pin/Missing" > "$work/pin/out" 2>&1; then bad "pin-image-digests: a later missing digest passed"
elif cmp -s "$work/pin/First" "$work/pin/first.before" && cmp -s "$work/pin/Missing" "$work/pin/missing.before" && [[ -z "$(ls -A "$work/pin/tmp")" ]]
then ok "pin-image-digests: a failure in a later Dockerfile leaves every file unchanged, no temporary files left"
else bad "pin-image-digests: a later failure"; cat "$work/pin/out" "$work/pin/First"; ls -A "$work/pin/tmp"; fi

( cd "$work/pin" && git init -q . && mkdir -p sub && cp want sub/Dockerfile && cp want other.Dockerfile && git add sub/Dockerfile other.Dockerfile \
  && sed -i "s/@$P1//" sub/Dockerfile other.Dockerfile && : > calls && PIN_CALLS="$work/pin/calls" PATH="$work/pinbin:$PATH" "$scripts/pin-image-digests.sh" > out 2>&1 ) \
  && diff -q "$work/pin/want" "$work/pin/sub/Dockerfile" > /dev/null && grep -q "sdk:11.0-alpine AS build" "$work/pin/other.Dockerfile" \
  && ok "pin-image-digests: no arguments: every file named Dockerfile, not other.Dockerfile (as Renovate pins)" \
  || { bad "pin-image-digests: default files"; cat "$work/pin/out"; }

# check-spelling.mjs: in a repository with fixtures/spelling's word list, what is clean, allowed, binary or ignored
# passes; each British spelling fails on its own line, in any case and inside names; an allowance left unused fails.
sp=$work/spelling
spell() { (cd "$sp" && git ls-files -z --cached --others --exclude-standard | node "$scripts/check-spelling.mjs") > "$work/out" 2>&1; }
git init -q -b master "$sp"
mkdir -p "$sp/.github/spelling" "$sp/lib/vendor"
cp "$here/fixtures/spelling/banned.txt" "$here/fixtures/spelling/allowed.txt" "$sp/.github/spelling/"
cp "$here/fixtures/spelling/clean.ts" "$here/fixtures/spelling/page.html" "$sp/"
cp "$here/fixtures/spelling/lib/vendor/theirs.js" "$sp/lib/vendor/"
{ printf '\0'; cat "$here/fixtures/spelling/bad.ts"; } > "$sp/binary.bin"
cp "$here/fixtures/spelling/bad.ts" "$sp/ignored.ts"; echo ignored.ts > "$sp/.gitignore"
git -C "$sp" add -A
if spell; then ok "check-spelling: American, allowed, binary and ignored files pass"
else bad "check-spelling: a clean repository failed:"; sed 's/^/  | /' "$work/out"; fi
cp "$here/fixtures/spelling/bad.ts" "$sp/" # new, not yet added: still read
cp "$here/fixtures/spelling/odd.ts" "$sp/odd,name:x.ts" # its annotation escapes the comma and colon
if spell; then bad "check-spelling: British spellings passed"
else
  sed -n 's/^::error file=\([^,]*\),line=\([0-9]*\),title=British spelling::"\([A-Za-z]*\)".*/\1:\2 \3/p' "$work/out" > "$work/listed"
  if diff -u "$here/fixtures/spelling/bad.expect" "$work/listed" > "$work/diff"; then ok "check-spelling: each British spelling, any case, inside names, not inside an allowance"
  else bad "check-spelling listed:"; cat "$work/diff"; fi
  grep -qF 'title=British spelling::"analyser" is British spelling; use the American (analyze)' "$work/out" \
    && ok "check-spelling: names the word found and the American spelling" || { bad "check-spelling: message:"; sed 's/^/  | /' "$work/out"; }
fi
rm "$sp/bad.ts" "$sp/odd,name:x.ts"
cp "$here/fixtures/spelling/allowed-stale.txt" "$sp/.github/spelling/allowed.txt"
if spell; then bad "check-spelling: an unused allowance passed"
elif grep -q '^::error file=.github/spelling/allowed.txt,line=4,title=Spelling allowance unused::' "$work/out"; then ok "check-spelling: an unused allowance fails"
else bad "check-spelling: unused allowance:"; sed 's/^/  | /' "$work/out"; fi
if (cd "$sp" && printf 'clean.ts\0../outside.ts\0' | node "$scripts/check-spelling.mjs") > "$work/out" 2>&1; then bad "check-spelling: a path outside the repository passed"
elif grep -q 'paths outside the repository: ../outside.ts$' "$work/out"; then ok "check-spelling: a path outside the repository fails"
else bad "check-spelling: outside path:"; sed 's/^/  | /' "$work/out"; fi

if [[ "$failures" != 0 ]]; then echo "$failures failure(s)"; exit 1; fi
echo "All .github/scripts tests passed."
