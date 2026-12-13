#!/bin/bash
# A failure drill: the controller (files/mssql-ag-controller.sh) running a real group - two SQL Servers and a
# configuration-only witness in Docker - while the primary is broken on purpose:
#   1. frozen mid-pass, as the controller reads which standbys are synchronized, and then again wherever its passes
#      are: each time the standby takes over, and the old primary rejoins;
#   2. the outage of 2026-12-09: a standby that fell behind but is still labeled synchronized, and the primary back
#      with no labels. SQL Server must refuse the standby, and the controller must promote the copy with every commit;
#   3. dropping out again and again, too briefly to fail over: the controller restarts it, and (its pod terminating,
#      as in Kubernetes) hands the role over to the standby before it stops;
#   4. left alone, it starts no seeding operations and makes no permission caches.
# Its metrics (METRICS_DIR) must say what it did: the promotion, the queries that got no answer, the drops and restart.
# The Kubernetes API is pods.sh's stand-in, and a background kubelet (kubelet) serves its deletions as a cluster
# would: preStop, stop within the grace period, the next incarnation. Each step must ask for exactly the deletions it
# should (deletions_of): the old primary's in steps 1 and 1b, the sick primary's in step 3, none otherwise.
# Tests of the parts that need no SQL Server: unit.sh.
# Needs Docker and yq (mikefarah). About a quarter of an hour.
#   bash charts/grifballwebapp/tests/mssql-ag-drill/run.sh
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
chart="$here/../.."
image=$(yq '.mssql.image.repository + ":" + .mssql.image.tag' "$chart/values.yaml")
net=ag-drill
pw="Sa1-$(openssl rand -hex 12)"
pods=(grif-mssql-0 grif-mssql-1 grif-mssql-w-0)
# The pod's terminationGracePeriodSeconds, and its preStop's wait for the hand-over: half of it, as the chart's.
termination_grace=$(yq '.mssql.terminationGracePeriodSeconds' "$chart/values.yaml")
failures=0
. "$here/checks.sh"
# The kubelet (background, kubelet()): its process, the file it reports a failure in, and the pods' locks (locks/<pod>)
# run.sh holds while it pauses, stops or starts a pod itself.
KUBELET_PID=""
work=$(mktemp -d)
mkdir -p "$work/locks"

cleanup() {
  # The kubelet's whole process group, a serve in progress too, ended before its containers and files go.
  if [[ -n "$KUBELET_PID" ]]; then kill -- -"$KUBELET_PID" 2>/dev/null || true; wait "$KUBELET_PID" 2>/dev/null || true; fi
  # A pass held (step 1) let go first, should the controller outlive this script (it is removed next).
  docker exec controller touch /state/release >/dev/null 2>&1 || true
  docker rm -f "${pods[@]}" controller >/dev/null 2>&1 || true
  docker volume rm -f ag-drill-state >/dev/null 2>&1 || true
  docker network rm "$net" >/dev/null 2>&1 || true
  rm -rf "$work"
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

# The chart's preStop, run as the kubelet runs it but from here, so it runs while run.sh holds the pod paused too:
# for a data replica, files/mssql-prestop.sh itself (a primary waits, up to half the pod's
# terminationGracePeriodSeconds, while it answers PRIMARY or can't be asked, then SHUTDOWN); for the witness
# (templates/mssql-ag.yaml), SHUTDOWN. Its sqlcmd runs in the pod's container (docker exec), and fails at once while
# the container is paused, as a query that can't connect to a frozen server.
prestop() {
  local cmd="$work/sqlcmd-$1"
  printf '#!/bin/sh\nexec docker exec -e SQLCMDPASSWORD="$SQLCMDPASSWORD" %s /opt/mssql-tools18/bin/sqlcmd "$@"\n' "$1" > "$cmd"
  chmod +x "$cmd"
  # timeout --foreground: in the kubelet's process group (timeout otherwise makes its own), so cleanup ends it too.
  if [[ "$1" = grif-mssql-w-0 ]]; then
    SQLCMDPASSWORD=$pw timeout --foreground "$2" "$cmd" -C -S localhost -U sa -b -Q "SHUTDOWN" >/dev/null 2>&1
  else
    SQLCMD=$cmd SA_PASSWORD=$pw timeout --foreground "$2" sh "$chart/files/mssql-prestop.sh" "$((termination_grace / 2))" >/dev/null 2>&1
  fi
}
# The kubelet and the StatefulSet for pod $1, when its incarnation is terminating. As Kubernetes: the preStop starts
# when the kubelet sees the deletion (within a second of it), whatever run.sh is doing with the pod; the preStop and
# the stop share the deletion's grace period; a preStop still running when it runs out is cut off, and the container
# gets SIGTERM and, after a one-off 2 s more, SIGKILL. The stop, the next incarnation (a new uid, no labels) and its
# start wait while run.sh holds the pod (hold, release). Logged: whether the preStop shut SQL Server down ("shut down
# by its preStop") or the kubelet had to stop it.
serve() {
  local p=$1 uid grace start left how rc i fd stopped="stopped by the kubelet"
  read -r uid grace <<< "$(standin deleting "$p" 2>/dev/null)"
  [[ -n "${uid:-}" ]] || return 0
  echo "(kubelet: $p's incarnation $uid deleted, ${grace}s to stop)"
  start=$SECONDS
  if prestop "$p" "$grace"; then how="its preStop done in $((SECONDS - start))s"
  else
    rc=$?
    how="its preStop ended with $rc after $((SECONDS - start))s"
    ((rc != 124)) || how="its preStop cut off at ${grace}s"
  fi
  exec {fd}>"$work/locks/$p"; flock "$fd"
  # SHUTDOWN returns as SQL Server stops: its container exits a moment later.
  for i in 1 2 3 4 5; do
    [[ "$(docker inspect -f '{{.State.Running}}' "$p" 2>/dev/null)" = true ]] || { stopped="shut down by its preStop"; break; }
    sleep 1
  done
  echo "$uid $stopped" >> "$work/served.log"
  left=$((grace - (SECONDS - start)))
  ((left > 0)) || left=2
  docker stop -t "$left" "$p" >/dev/null || { echo "stopping $p failed" > "$work/kubelet-failed"; return 1; }
  standin replace "$p" "$uid" served || { echo "incarnation $uid of $p was served, but another was current" > "$work/kubelet-failed"; return 1; }
  docker start "$p" >/dev/null || { echo "starting $p again failed" > "$work/kubelet-failed"; return 1; }
  echo "(kubelet: $p's incarnation $uid stopped in $((SECONDS - start))s, $how, $stopped; the next started)"
}
# The kubelet, in the background from the controller's start: every second, each pod whose incarnation is terminating
# is served, each pod on its own (as Kubernetes stops each pod independently) and one serve a pod at a time (its
# serving lock), so the grace period runs from the DELETE as in a cluster. Started as its own process group, which
# cleanup ends whole, serves in progress included.
kubelet() {
  local p
  # Its serves in its own process group (job control is on only to start the kubelet).
  set +m
  mkdir -p "$work/serving"
  while :; do
    for p in "${pods[@]}"; do
      ( flock -n 9 || exit 0; serve "$p" ) 9>"$work/serving/$p" &
    done
    sleep 1
  done
}
declare -A HELD=()
hold() { local fd; exec {fd}>"$work/locks/$1"; flock "$fd"; HELD[$1]=$fd; }
release() { local fd=${HELD[$1]}; flock -u "$fd"; exec {fd}>&-; unset "HELD[$1]"; }
# The controller's container running: the stand-in's state is read through it.
controller_up() { [[ "$(docker inspect -f '{{.State.Running}}' controller 2>/dev/null)" = true ]] || die "the controller's container isn't running"; }
# No deletion waiting for the kubelet (the stand-in unreadable is no answer: it ends the drill).
none_pending() {
  local p d
  for p in "${pods[@]}"; do
    d=$(standin deleting "$p") || die "reading $p's deletion from the stand-in"
    [[ -z "$d" ]] || return 1
  done
}
# The deletions step $1 asked for: exactly one of pod $2's incarnations with grace period $3 (none when $2 is empty),
# served once, never asked again, the step's mark in the log (checks.sh); then the next step's mark ($4).
deletions_of() {
  local bad log want=none
  controller_up
  wait_for $((termination_grace + 30)) "step $1's deletions served" none_pending
  log=$(docker exec controller cat /state/deletions.log) || die "reading the deletions log"
  bad=$(step_deletions "$log" "$1" "$2" "${3:-}")
  [[ -z "$2" ]] || want="one of $2, with ${3}s to stop, served once"
  [[ -z "$bad" ]] && ok "step $1's deletions: $want" || fail "step $1's deletions: $bad"
  [[ -z "${4:-}" ]] || standin mark "$4" || die "marking step $4's deletions"
}
# wait_for <seconds> <what> <command...>: until the command succeeds (the kubelet failing ends it).
wait_for() {
  local end=$((SECONDS + $1)) what=$2; shift 2
  while ((SECONDS < end)); do
    [[ ! -s "$work/kubelet-failed" ]] || die "the kubelet: $(<"$work/kubelet-failed")"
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
# After a failover the witness's sessions follow the new primary (the controller resets the members, as Microsoft's
# Pacemaker agent does): no reconnect loop toward the old one. Left alone it retried every 30 s for days, growing memory
# on it and on the replica it called.
witness_loop() {
  local a b
  a=$(docker logs grif-mssql-w-0 2>&1 | grep -c 'Setting Reconnect Delay' || true)
  sleep 120
  b=$(docker logs grif-mssql-w-0 2>&1 | grep -c 'Setting Reconnect Delay' || true)
  echo $((b - a))
}
no_witness_loop() { local n; n=$(witness_loop); [[ "$n" -eq 0 ]] && ok "$1: the witness isn't retrying a dead session" || fail "$1: the witness retried $n times in 2 minutes"; }

# The controller replaced, never while the kubelet serves a deletion (it needs the stand-in, in this container).
start_controller() {
  local q
  for q in "${pods[@]}"; do hold "$q"; done
  docker rm -f controller >/dev/null 2>&1 || true
  docker volume create ag-drill-state >/dev/null
  docker create --name controller --network "$net" -v ag-drill-state:/state --user root --entrypoint bash \
    -e STS=grif-mssql -e SVC=sqlserver-replicas -e NAMESPACE=drill -e AG=grif -e MODE=SYNCHRONOUS_COMMIT \
    -e LABEL=grif.playgrifball.com/mssql-role -e SA_PASSWORD="$pw" -e REPLICAS=2 -e AUTO=1 -e AFTER="$1" \
    -e WITNESS=grif-mssql-w-0 -e WITNESS_SVC=witness -e INTERVAL=5 -e SICK_INTERVAL=60 -e METRICS_DIR=/tmp/metrics \
    -e TERMINATION_GRACE="$termination_grace" \
    "$image" /drill/controller.sh >/dev/null
  docker cp "$here/." controller:/drill
  docker cp "$chart/files/mssql-ag-controller.sh" controller:/drill/
  docker start controller >/dev/null
  for q in "${pods[@]}"; do release "$q"; done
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
standin mark setup || die "marking the setup's deletions"
set -m; kubelet & KUBELET_PID=$!; set +m

echo "--- the controller makes the group"
wait_for 240 "a primary, labeled" is_primary grif-mssql-0
sql grif-mssql-0 "CREATE DATABASE Drill"
wait_for 240 "the database in the group, the standby synchronized" healthy
sql grif-mssql-0 "CREATE TABLE Drill.dbo.T (i int)"
wait_for 60 "a row written" insert grif-mssql-0 1
deletions_of setup "" "" 1

echo "--- 1. the primary freezes, mid-pass"
# Frozen as the controller asks it which standbys are synchronized: that query fails, and the standby's label must stay
# as the last answer left it (synchronized), not be read as "not synchronized". Frozen at a random point, the drill
# sometimes landed there (2026-12-12): the controller then saw no synchronized standby and promoted none.
p=$(primary); s=$(other "$p")
held() { docker exec controller test -e /state/held; }
docker exec controller bash -c 'rm -f /state/held /state/release; echo synchronization > /state/hold'
wait_for 60 "a pass reaches the standbys' synchronization" held
hold "$p"; docker pause "$p" >/dev/null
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
docker unpause "$p" >/dev/null; release "$p"
wait_for 300 "the old primary rejoins, synchronized" healthy
[[ "$(rows "$s")" = 2 ]] && ok "no row lost" || fail "rows: $(rows "$s")"
no_witness_loop "after the freeze"
# The controller restarts the old primary (it still claims the role): its pod, once.
deletions_of 1 "$p" 10 1b

echo "--- 1b. the primary freezes again, wherever the controller's passes are"
# Not held: between passes or in one, as a real freeze lands.
p=$(primary); s=$(other "$p")
serves() { [[ "$(rows "$1")" = "$2" ]]; }
hold "$p"; docker pause "$p" >/dev/null
wait_for 180 "the standby takes over" is_primary "$s"
wait_for 90 "the new primary serves every row" serves "$s" 2
docker unpause "$p" >/dev/null; release "$p"
wait_for 300 "the old primary rejoins, synchronized" healthy
deletions_of 1b "$p" 10 2

echo "--- 2. a standby behind but labeled synchronized, the primary back with no labels"
# A failover delay longer than the primary's restart: both answer when the controller has to choose, as after the
# outage of 2026-12-09, and their logs can be compared. (With the primary still down it can't be: the standby is
# promoted on its label, and SQL Server accepts it whether or not it has every commit.)
start_controller 120
p=$(primary); s=$(other "$p")
# Both pods held from the kubelet while this step pauses, stops and starts them itself.
hold "$p"; hold "$s"
echo "($p: $(state "$p"); $s: $(state "$s"); pausing $s at $(date +%T))"
docker pause "$s" >/dev/null
sleep 25
wait_for 60 "the primary commits without its standby" insert "$p" 3
docker stop -t 30 "$p" >/dev/null
docker unpause "$s" >/dev/null
echo "($p stopped, $s unpaused at $(date +%T): $(state "$s"))"
set_label "$s" mssql-synchronized true || die "labeling $s synchronized"
# The pod made again, as after the outage: its next incarnation, with no labels.
uid=$(standin uid "$p") && standin replace "$p" "$uid" replaced || die "making $p's next incarnation"
docker start "$p" >/dev/null
release "$s"; release "$p"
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
deletions_of 2 "" "" 3
no_witness_loop "after the replay"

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
    hold "$p"; docker pause "$p" >/dev/null; echo "(drop $n, try $tries, $(date +%T))"; sleep 30; docker unpause "$p" >/dev/null; release "$p"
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
# The sick primary's pod deleted once, never again while it stopped.
deletions_of 3 "$p" "$termination_grace" 4
# Cleanly: its preStop waited (through the rest of the drop, while it couldn't ask) for the hand-over, then SHUTDOWN.
last=$(grep "^$p-" "$work/served.log" | tail -1 || true)
[[ "$last" =~ ^$p-[0-9]+\ shut\ down\ by\ its\ preStop$ ]] && ok "the sick primary shut down by its preStop, after the hand-over" \
  || fail "the sick primary was not shut down by its preStop: $last"

echo "--- 4. left alone, no seeding operations and no new permission caches"
cache_names() { sql "$(primary)" "SELECT name FROM sys.dm_os_memory_cache_counters WHERE type = 'USERSTORE_TOKENPERM' ORDER BY name"; }
seedings() { docker exec "$(primary)" grep -ac 'Transitioning from \[PENDING\]' /var/opt/mssql/log/errorlog || true; }
drill_id=$(sql "$(primary)" "SELECT DB_ID(N'Drill')") || die "reading Drill's database id"
sleep 30; before=$(seedings); names_before=$(cache_names) || die "reading the permission caches"
sleep 60; after=$(seedings); names_after=$(cache_names) || die "reading the permission caches"
# The controller still running: a controller gone would also make no seeding, no caches and no deletions.
controller_up
[[ "$before" = "$after" ]] && ok "no new seeding operations" || fail "seeding operations went from $before to $after in a minute"
# Only SQL Server's own: one first-read cache each of msdb (4), Drill and database 32761, never master (checks.sh).
mine=$(new_caches "$names_before" "$names_after" 4 "$drill_id" 32761)
new=$(comm -13 <(sort <<< "$names_before") <(sort <<< "$names_after") | paste -sd,)
[[ -z "$mine" ]] && ok "no new permission caches but SQL Server's own${new:+ ($new)}" \
  || fail "new permission caches in a minute that are not SQL Server's own: $mine (all new: $new)"
deletions_of 4 ""
[[ $failures -eq 0 ]] || die "$failures failed"
echo "all passed"
