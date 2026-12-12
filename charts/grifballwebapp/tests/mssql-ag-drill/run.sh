#!/bin/bash
# A failure drill: the controller (files/mssql-ag-controller.sh) running a real group - two SQL Servers and a
# configuration-only witness in Docker - while the primary is broken on purpose:
#   1. frozen mid-pass, as the controller reads which standbys are synchronized, and then again wherever its passes
#      are: each time the standby takes over, and the old primary rejoins;
#   2. the outage of 2026-12-09: a standby that fell behind but is still labeled synchronized, and the primary back
#      with no labels. SQL Server must refuse the standby, and the controller must promote the copy with every commit;
#   3. dropping out again and again, too briefly to fail over: the controller restarts it, and (its pod terminating,
#      as in Kubernetes) hands the role over to the standby before it stops;
#   4. left alone, it starts no seeding operations.
# Its metrics (METRICS_DIR) must say what it did: the promotion, the queries that got no answer, the drops and restart.
# Needs Docker and yq (mikefarah). About a quarter of an hour.
#   bash charts/grifballwebapp/tests/mssql-ag-drill/run.sh
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
chart="$here/../.."
image=$(yq '.mssql.image.repository + ":" + .mssql.image.tag' "$chart/values.yaml")
net=ag-drill
pw="Sa1-$(openssl rand -hex 12)"
pods=(grif-mssql-0 grif-mssql-1 grif-mssql-w-0)
failures=0

cleanup() {
  # A pass held (step 1) let go first, should the controller outlive this script (it is removed next).
  docker exec controller touch /state/release >/dev/null 2>&1 || true
  docker rm -f "${pods[@]}" controller >/dev/null 2>&1 || true
  docker volume rm -f ag-drill-state >/dev/null 2>&1 || true
  docker network rm "$net" >/dev/null 2>&1 || true
}
trap cleanup EXIT
ok() { echo "ok: $1"; }
fail() { echo "FAIL: $1"; failures=$((failures + 1)); }
die() {
  echo "FAIL: $1"
  local p
  # A SQL Server that stopped: how (its exit code, an OOM kill), and the last of its log.
  for p in "${pods[@]}"; do
    docker inspect "$p" >/dev/null 2>&1 || { echo "--- $p: not created"; continue; }
    echo "--- $p: $(state "$p")"
    [[ "$(docker inspect -f "{{.State.Running}}" "$p" 2>/dev/null)" = true ]] || { docker logs -t "$p" 2>&1 | tail -60 | cut -c1-300 || true; }
  done
  for p in grif-mssql-0 grif-mssql-1; do
    echo "--- $p: role $(role "$p"), labels $(label_of "$p" mssql-role)/$(label_of "$p" mssql-synchronized), rows $(rows "$p" 2>&1 | head -1)"
    sql "$p" "SELECT a.replica_server_name, c.database_name, c.is_failover_ready FROM sys.dm_hadr_database_replica_cluster_states c JOIN sys.availability_replicas a ON a.replica_id = c.replica_id" 2>&1 || true
  done
  echo "--- positions the controller reads"
  for p in grif-mssql-0 grif-mssql-1; do
    echo "$p:"; sql "$p" "SELECT name, state_desc FROM sys.databases WHERE name = N'Drill'; SELECT drs.last_hardened_lsn FROM sys.dm_hadr_database_replica_states drs WHERE drs.is_local = 1; SELECT ls.log_end_lsn FROM sys.dm_db_log_stats(DB_ID(N'Drill')) ls" 2>&1 | head -12 || true
  done
  echo "--- deletions (the stand-in API's)"
  docker exec controller cat /state/deletions.log 2>/dev/null || true
  echo "--- controller"
  docker logs -t controller 2>&1 | tail -150 | cut -c1-400
  # A pass that is stuck shows here: the query it waits on, for how long (seconds)
  echo "--- the controller's queries running"
  docker exec controller ps -eo etimes,args 2>/dev/null | grep '[s]qlcmd' | sed "s/$pw/***/g" | cut -c1-400 || true
  exit 1
}

# A container's state, for the diagnostics.
state() { docker inspect -f "{{.State.Status}}, exit code {{.State.ExitCode}}, OOM killed {{.State.OOMKilled}}, started {{.State.StartedAt}}, finished {{.State.FinishedAt}}{{if .State.Error}}, error {{.State.Error}}{{end}}" "$1" 2>&1; }
sql() { docker exec "$1" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$pw" -b -h -1 -W -l 10 -t 30 -Q "SET NOCOUNT ON; $2"; }
# The stand-in API's pods (pods.sh, in the controller's container): a label of a pod's current incarnation, a PATCH.
standin() { docker exec controller bash /drill/pods.sh "$@"; }
label_of() { docker exec controller cat "/state/pods/$1/labels/$2" 2>/dev/null || true; }
set_label() { standin label "$1" "$2" "$3" >/dev/null; }
# The sum of the controller's metric $1 (mssql_ag_controller_ left off) over the series whose labels match regex $2.
metric() {
  docker exec controller cat /tmp/metrics/metrics.prom 2>/dev/null \
    | awk -v n="mssql_ag_controller_$1" -v re="${2:-}" 'index($1, n) == 1 && substr($1, length(n) + 1, 1) ~ /^(\{|)$/ && $1 ~ re { s += $2 } END { print s + 0 }'
}
# Whether metric $1 (labels matching $2) is at least $3.
metric_ge() { (($(metric "$1" "${2:-}") >= $3)); }
role() { sql "$1" "SELECT role_desc FROM sys.dm_hadr_availability_replica_states WHERE is_local = 1" 2>/dev/null || true; }
primary() { local p; for p in grif-mssql-0 grif-mssql-1; do [[ "$(role "$p")" = PRIMARY ]] && { echo "$p"; return; }; done; }
other() { [[ "$1" = grif-mssql-0 ]] && echo grif-mssql-1 || echo grif-mssql-0; }

# The chart's preStop, for a data replica with automatic failover: a primary waits (up to half the grace period) for
# the controller to hand its role over, then SQL Server shuts down. The witness just shuts down.
prestop() {
  local wait=$(($2 / 2)) script
  # shellcheck disable=SC2016 # expanded in the container
  script='export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; i=0; while [ "$i" -lt '"$wait"' ] && /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -h -1 -W -b -Q "SET NOCOUNT ON; SELECT role_desc FROM sys.dm_hadr_availability_replica_states WHERE is_local = 1" | grep -qx PRIMARY; do sleep 2; i=$((i + 2)); done; /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b -Q "SHUTDOWN"'
  # shellcheck disable=SC2016
  [[ "$1" = grif-mssql-w-0 ]] && script='SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b -Q "SHUTDOWN"'
  timeout "$2" docker exec "$1" sh -c "$script" >/dev/null 2>&1 || true
}
# The kubelet and the StatefulSet, for each pod whose incarnation is terminating: its preStop and the stop within its
# grace period, its container started again, then the next incarnation (a new uid, no labels). Each served once: the
# incarnation it served is no longer current, and a DELETE of it is never served again.
serve_deletes() {
  local p uid grace
  for p in "${pods[@]}"; do
    read -r uid grace <<< "$(standin deleting "$p" 2>/dev/null)"
    [[ -n "${uid:-}" ]] || continue
    echo "(the controller deleted $p: incarnation $uid stops within ${grace}s, and the next starts)"
    prestop "$p" "$grace"
    docker restart -t "$grace" "$p" >/dev/null
    standin replace "$p" "$uid" served || die "incarnation $uid of $p was served, but another was current"
  done
}
# Every deletion the stand-in was asked for served exactly once (deletions.log: "<uid> asked", "<uid> served").
deletions_served() {
  local log uid bad=""
  serve_deletes
  log=$(docker exec controller cat /state/deletions.log 2>/dev/null || true)
  echo "--- deletions"; printf '%s\n' "$log"
  for uid in $(awk '$2 == "asked" { print $1 }' <<< "$log"); do
    [[ "$(awk -v u="$uid" '$1 == u && ($2 == "served" || $2 == "replaced") { n++ } END { print n + 0 }' <<< "$log")" = 1 ]] || bad="$bad $uid"
  done
  [[ -z "$bad" ]] && ok "every deletion served exactly once" || fail "deletions not served exactly once:$bad"
}
# wait_for <seconds> <what> <command...>: until the command succeeds, restarting deleted pods meanwhile.
wait_for() {
  local end=$((SECONDS + $1)) what=$2; shift 2
  while ((SECONDS < end)); do
    serve_deletes
    "$@" && { ok "$what"; return 0; }
    sleep 3
  done
  die "$what (not within the time)"
}
healthy() {
  local p s
  p=$(primary); [[ -n "$p" ]] || return 1
  s=$(other "$p")
  [[ "$(label_of "$p" mssql-role)" = primary && "$(label_of "$s" mssql-synchronized)" = true ]] || return 1
  [[ "$(sql "$p" "SELECT COUNT(*) FROM sys.dm_hadr_database_replica_states WHERE synchronization_state = 2" 2>/dev/null)" = 2 ]] || return 1
  # And the standby says so itself: the primary's view and the labels can be seconds old, and once they passed for a
  # standby whose container had just been restarted, which step 2 then paused as it started (it never came back).
  [[ "$(sql "$s" "SELECT CASE WHEN COUNT(*) > 0 AND MIN(synchronization_state) = 2 THEN 1 ELSE 0 END FROM sys.dm_hadr_database_replica_states WHERE is_local = 1" 2>/dev/null)" = 1 ]]
}
is_primary() { [[ "$(role "$1")" = PRIMARY ]]; }
rows() { sql "$1" "SELECT COUNT(*) FROM Drill.dbo.T"; }
# A write as the app makes one: tried until it is taken (a database takes a moment to open after a failover).
insert() { sql "$1" "INSERT Drill.dbo.T VALUES ($2)" >/dev/null 2>&1; }

start_controller() {
  docker rm -f controller >/dev/null 2>&1 || true
  docker volume create ag-drill-state >/dev/null
  docker create --name controller --network "$net" -v ag-drill-state:/state --user root --entrypoint bash \
    -e STS=grif-mssql -e SVC=sqlserver-replicas -e NAMESPACE=drill -e AG=grif -e MODE=SYNCHRONOUS_COMMIT \
    -e LABEL=grif.playgrifball.com/mssql-role -e SA_PASSWORD="$pw" -e REPLICAS=2 -e AUTO=1 -e AFTER="$1" \
    -e WITNESS=grif-mssql-w-0 -e WITNESS_SVC=witness -e INTERVAL=5 -e SICK_INTERVAL=60 -e METRICS_DIR=/tmp/metrics \
    "$image" /drill/controller.sh >/dev/null
  docker cp "$here/." controller:/drill
  docker cp "$chart/files/mssql-ag-controller.sh" controller:/drill/
  docker start controller >/dev/null
}
start_sql() {
  local svc=sqlserver-replicas
  [[ "$1" = grif-mssql-w-0 ]] && svc=witness
  docker run -d --name "$1" --hostname "$1" --network "$net" --network-alias "$1.$svc.drill.svc.cluster.local" \
    -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD="$pw" -e MSSQL_PID="$2" -e MSSQL_ENABLE_HADR=1 --memory 3g "$image" >/dev/null
}

docker network create "$net" >/dev/null
docker volume rm -f ag-drill-state >/dev/null 2>&1 || true
# One at a time, each once the one before answers: three 3 GB SQL Servers starting at once on a CI runner sometimes
# crashed one in SQLPAL ("Failed to load LSA: 0xc0070102", a wait that timed out), and it never started.
for p in "${pods[@]}"; do
  [[ "$p" = grif-mssql-w-0 ]] && edition=Express || edition=Developer
  start_sql "$p" "$edition"
  for i in $(seq 1 90); do
    sql "$p" "SELECT 1" >/dev/null 2>&1 && break
    if [[ $i = 90 || "$(docker inspect -f '{{.State.Running}}' "$p" 2>/dev/null)" != true ]]; then
      # die shows the log of one that stopped; of one still running (it never answered), it is shown here.
      [[ "$(docker inspect -f '{{.State.Running}}' "$p" 2>/dev/null)" = true ]] && { echo "--- $p's log"; docker logs "$p" 2>&1 | tail -60 || true; }
      die "$p didn't start"
    fi
    sleep 2
  done
done
start_controller 20

echo "--- the controller makes the group"
wait_for 240 "a primary, labeled" is_primary grif-mssql-0
sql grif-mssql-0 "CREATE DATABASE Drill"
wait_for 240 "the database in the group, the standby synchronized" healthy
sql grif-mssql-0 "CREATE TABLE Drill.dbo.T (i int)"
wait_for 60 "a row written" insert grif-mssql-0 1

echo "--- 1. the primary freezes, mid-pass"
# Frozen as the controller asks it which standbys are synchronized: that query fails, and the standby's label must stay
# as the last answer left it (synchronized), not be read as "not synchronized". Frozen at a random point, the drill
# sometimes landed there (2026-12-12): the controller then saw no synchronized standby and promoted none.
p=$(primary); s=$(other "$p")
held() { docker exec controller test -e /state/held; }
docker exec controller bash -c 'rm -f /state/held /state/release; echo synchronization > /state/hold'
wait_for 60 "a pass reaches the standbys' synchronization" held
docker pause "$p" >/dev/null
docker exec controller touch /state/release
wait_for 180 "the standby takes over" is_primary "$s"
logs=$(docker logs controller 2>&1)
grep -q "can't be read on $p; their labels stay as read" <<< "$logs" \
  && ok "the controller says the synchronization couldn't be read, and kept the labels" \
  || fail "no message that the synchronization couldn't be read and the labels were kept"
wait_for 90 "the new primary takes writes" insert "$s" 2
wait_for 60 "metrics: the promotion counted" metric_ge promotions_total "replica=\"$s\",trigger=\"failover\",result=\"promoted\"" 1
wait_for 30 "metrics: queries to the frozen primary that failed or got no answer" metric_ge queries_total "replica=\"$p\",result=\"(no_answer|connection_error)\"" 1
wait_for 30 "metrics: passes finishing" metric_ge passes_total "" 3
docker unpause "$p" >/dev/null
wait_for 300 "the old primary rejoins, synchronized" healthy
[[ "$(rows "$s")" = 2 ]] && ok "no row lost" || fail "rows: $(rows "$s")"

echo "--- 1b. the primary freezes again, wherever the controller's passes are"
# Not held: between passes or in one, as a real freeze lands.
p=$(primary); s=$(other "$p")
serves() { [[ "$(rows "$1")" = "$2" ]]; }
docker pause "$p" >/dev/null
wait_for 180 "the standby takes over" is_primary "$s"
wait_for 90 "the new primary serves every row" serves "$s" 2
docker unpause "$p" >/dev/null
wait_for 300 "the old primary rejoins, synchronized" healthy

echo "--- 2. a standby behind but labeled synchronized, the primary back with no labels"
# A failover delay longer than the primary's restart: both answer when the controller has to choose, as after the
# outage of 2026-12-09, and their logs can be compared. (With the primary still down it can't be: the standby is
# promoted on its label, and SQL Server accepts it whether or not it has every commit.)
start_controller 120
p=$(primary); s=$(other "$p")
echo "($p: $(state "$p"); $s: $(state "$s"); pausing $s at $(date +%T))"
docker pause "$s" >/dev/null
sleep 25
wait_for 60 "the primary commits without its standby" insert "$p" 3
docker stop -t 30 "$p" >/dev/null
docker unpause "$s" >/dev/null
echo "($p stopped, $s unpaused at $(date +%T): $(state "$s"))"
set_label "$s" mssql-synchronized true
# The pod made again, as after the outage: its next incarnation, with no labels.
standin replace "$p" "$(standin uid "$p")" replaced
docker start "$p" >/dev/null
# What SQL Server reports of the restarted primary, while it is RESOLVING and the standby is not: for the controller's choice.
for i in 1 2 3; do
  sleep 20
  for h in "$p" "$s"; do
    [[ "$(docker inspect -f "{{.State.Running}}" "$h" 2>/dev/null)" = true ]] || die "$h stopped (probe $i)"
    echo "probe $i, $h ($(role "$h")):"
    sql "$h" "SELECT drs.last_hardened_lsn, drs.end_of_log_lsn, drs.recovery_lsn, drs.last_received_lsn, drs.last_redone_lsn, drs.synchronization_state FROM sys.dm_hadr_database_replica_states drs WHERE drs.is_local = 1; SELECT ls.log_end_lsn FROM sys.dm_db_log_stats(DB_ID(N'Drill')) ls; SELECT TOP 1 vlf_sequence_number, vlf_active FROM sys.dm_db_log_info(DB_ID(N'Drill')) ORDER BY vlf_sequence_number DESC; SELECT N'group state:', primary_replica, primary_recovery_health_desc, synchronization_health_desc FROM sys.dm_hadr_availability_group_states" 2>&1 | head -10 || true
  done
done
wait_for 400 "the copy with every commit is primary again" is_primary "$p"
[[ "$(rows "$p")" = 3 ]] && ok "no row lost" || fail "rows: $(rows "$p")"
start_controller 20
wait_for 300 "healthy again" healthy

echo "--- 3. the primary keeps dropping out, too briefly to fail over: three drops, the controller restarts it"
# The controller counts a drop on a pass that the drop stalls, once its queries to the primary fail, and at most one
# every 30 s; it logs each ("dropped out: <n> of 3"). Drops on a fixed clock were counted or not by where they fell in
# its passes. So each drop here is repeated until the controller has counted it, and the next waits until the group is
# healthy again. A drop lasts 30 s, as before: one held until counted could leave a pass waiting on a query to the
# frozen server, which never ends. The three drops and the recoveries between them share one deadline of 10 minutes
# (they take about 2), so a drill that keeps failing to count them still fails, with its diagnostics, well inside the
# job's 40.
start_controller 600
wait_for 120 "healthy under the new controller" healthy
p=$(primary)
drops() { docker logs controller 2>&1 | grep -c "$p, the primary, dropped out" || true; }
restarted() { local logs; logs=$(docker logs controller 2>&1); grep -q "Restarting $p, the primary" <<< "$logs"; }
end=$((SECONDS + 600))
for n in 1 2 3; do
  tries=0
  until (($(drops) >= n)); do
    ((SECONDS < end)) || die "drop $n counted (not within the time, $tries drops)"
    tries=$((tries + 1))
    docker pause "$p" >/dev/null; echo "(drop $n, try $tries, $(date +%T))"; sleep 30; docker unpause "$p" >/dev/null
    # The pass it stalled ends in its timeouts, and counts it
    for i in $(seq 1 20); do (($(drops) >= n)) && break; sleep 3; done
  done
  ok "drop $n counted"
  # What is left of the deadline (none left: wait_for fails at once, naming the wait)
  [[ $n = 3 ]] || wait_for $((end - SECONDS)) "healthy again after drop $n" healthy
done
wait_for 120 "the controller restarts it" restarted
wait_for 30 "metrics: the three drops counted" metric_ge primary_drops_total "pod=\"$p\"" 3
wait_for 30 "metrics: the restart counted, with its reason" metric_ge pod_deletes_total "pod=\"$p\",reason=\"sick_primary_drops\",result=\"ok\"" 1
# As in Kubernetes: the deleted primary is terminating, its preStop waits for the controller, and the controller hands
# the role over to the synchronized standby before the sick server stops.
wait_for 60 "the role handed over to the standby before the sick primary stopped" metric_ge promotions_total "trigger=\"handover\",result=\"promoted\"" 1
start_controller 20
wait_for 300 "healthy again" healthy
[[ "$(rows "$(primary)")" = 3 ]] && ok "no row lost" || fail "rows: $(rows "$(primary)")"

echo "--- 4. left alone, no seeding operations and no new permission caches"
caches() { sql "$(primary)" "SELECT COUNT(*) FROM sys.dm_os_memory_cache_counters WHERE type = 'USERSTORE_TOKENPERM'"; }
# Which they are, should their number grow.
cache_names() { sql "$(primary)" "SELECT name FROM sys.dm_os_memory_cache_counters WHERE type = 'USERSTORE_TOKENPERM' ORDER BY name" 2>&1 || true; }
seedings() { docker exec "$(primary)" grep -ac 'Transitioning from \[PENDING\]' /var/opt/mssql/log/errorlog || true; }
sleep 30; before=$(seedings); caches_before=$(caches); names_before=$(cache_names); sleep 60; after=$(seedings); caches_after=$(caches)
[[ "$before" = "$after" ]] && ok "no new seeding operations" || fail "seeding operations went from $before to $after in a minute"
# SQL Server's own: its usage data service (SQLServerCEIP, which free editions can't turn off) reads each database
# on its own schedule, and its first read of one leaves an access-check cache for it (ACRUserStore-<id>-<database
# id>-0): after step 3's hand-over, one each for msdb, Drill and the resource database within about 2.5 minutes,
# then no more (sampled every 15 s for 5 minutes). Any other new cache, or a second for a database, is the
# controller's, as when it granted on every pass.
new=$(comm -13 <(sort <<< "$names_before") <(cache_names | sort))
mine=$(grep -vE '^ACRUserStore-[0-9]+-[0-9]+-0$' <<< "$new" || true)
twice=$(grep -E '^ACRUserStore-[0-9]+-[0-9]+-0$' <<< "$new" | cut -d- -f3 | sort | uniq -d || true)
if [[ -z "$mine$twice" ]]; then
  ok "no new permission caches but SQL Server's own (${new:+one a database: }$(paste -sd, <<< "$new"))"
else
  fail "permission caches went from $caches_before to $caches_after in a minute; new: $(paste -sd, <<< "$new")"
fi

deletions_served
[[ $failures -eq 0 ]] || die "$failures failed"
echo "all passed"
