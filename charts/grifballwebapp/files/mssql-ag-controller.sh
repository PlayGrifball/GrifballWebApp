#!/bin/bash
# Reconciles an availability group over the StatefulSet's SQL Servers. Clusterless (CLUSTER_TYPE = NONE) by default;
# with AUTO=1 it is CLUSTER_TYPE = EXTERNAL and this is its cluster manager: it promotes a synchronized secondary
# when the primary is gone, with a configuration-only replica (WITNESS) as the third vote.
# Opt-in, after each pass (rebuilds): rebuilding a member asked for with an annotation on its pod (REBUILD), or one
# down on a cordoned node during a node maintenance window that doesn't reuse claims (MAINTENANCE), as CloudNativePG
# does.
# What it does is in its log and, with METRICS_DIR (the chart's controller.metrics), in Prometheus metrics (below).
set -u
SQLCMD=/opt/mssql-tools18/bin/sqlcmd
PW_SQL=${SA_PASSWORD//\'/\'\'}
AUTO=${AUTO:-0}
if [[ "$AUTO" = 1 ]]; then CT=EXTERNAL; FM=EXTERNAL; else CT=NONE; FM=MANUAL; fi
SYNC_LABEL="${LABEL%role}synchronized"

# --- Metrics: what the controller does, for Prometheus (METRICS_DIR set: on) ---
# The chart's metrics sidecar serves METRICS_DIR/metrics.prom, with the queries running now (METRICS_DIR/running, one
# file a query), at /cgi-bin/metrics (files/mssql-ag-metrics.cgi). The counters live in this shell. The steps record
# events, a line each appended to METRICS_DIR/events, so those in subshells ($(...)) and background jobs count too;
# each pass adds them up at its start and its end (metrics_collect) and writes the file whole (metrics_write: a
# temporary file moved over it). Nothing here may fail or hold up a pass: a write that fails is skipped (the next has
# everything), nothing waits, and none of it runs with METRICS_DIR unset.
M_DIR=${METRICS_DIR:-}
M_PREFIX=mssql_ag_controller_
# Counters, gauges, this pass's gauges (M_P, shown as M_PS once the pass ends) and histograms (count, sum in
# milliseconds, buckets), by series (name{labels}).
declare -gA M_C=() M_G=() M_P=() M_PS=() M_HC=() M_HS=() M_HB=()
# Each metric: type, name and help, in the order written. Only these are written.
M_META=(
  "gauge|start_time_seconds|When the controller started, in Unix seconds."
  "gauge|pass_started_timestamp_seconds|When the pass now running (else the last) began, in Unix seconds."
  "gauge|pass_in_progress|1 while a pass runs. With pass_started_timestamp_seconds long ago, the pass is stuck: query_running_since_timestamp_seconds says on what."
  "gauge|pass_finished_timestamp_seconds|When the last pass ended, in Unix seconds (none until the first has)."
  "gauge|pass_last_duration_seconds|How long the last pass took."
  "histogram|pass_duration_seconds|How long passes take (reconcile and rebuilds)."
  "counter|passes_total|Passes ended, by the stage each reached (complete: every step, rebuilds too; else where it stopped, waiting or failing: rebuilds when one due was left undone)."
  "counter|queries_total|Queries to SQL Server by step (op), replica and result: ok, sql_error, connection_error (sqlcmd could not connect or lost the connection), out_of_memory (SQL Server's error 701), no_answer (stopped at its time limit; it may still have run), killed (exit 137 before its limit: the controller's own OOM kill)."
  "histogram|query_duration_seconds|How long queries take, by step (op) and replica."
  "counter|api_requests_total|Kubernetes API requests by method, resource and result: ok, not_found (a 404: the object isn't there, often as expected: a claim probed, a pod already gone, which pod_deletes_total and group_changes_total count as done), http_error (any other error status), failed (no answer, a timeout)."
  "counter|primary_drops_total|Times the primary dropped out (one an episode, at most one in 30 s), as counted towards restarting it."
  "gauge|primary_strikes|Drops of the primary counted now (within the window): it is restarted at the setting sick_strikes."
  "counter|pod_deletes_total|Pods the controller deleted (restarts), by pod, reason and result."
  "counter|promotions_total|Promotions (FAILOVER) by replica, trigger (failover: no primary; handover: the primary stopping) and result: promoted, refused (SQL Server's error), no_answer (it may still happen: pending), or no answer from SQL Server, as queries_total: connection_error, out_of_memory, killed."
  "counter|promotions_blocked_total|Passes that wanted a promotion and made none, by reason: no_safe_replica (a person must choose: the log says how), refused (SQL Server refused every candidate), failed (one at least could not be asked: a connection error, out of memory, a kill), pending_promotion (an unanswered one may still happen), handover_no_synchronized (the stopping primary has no synchronized secondary), handover_unread (the stopping primary could not say which are: the next pass asks again)."
  "gauge|pending_promotion|1 while a promotion that got no answer may still happen: no other replica is promoted meanwhile."
  "gauge|pending_promotion_since_timestamp_seconds|When the pending promotion was made, by replica (only while one is pending)."
  "counter|pending_promotions_settled_total|Pending promotions settled, by outcome: primary, secondary (its role read), restarted (its SQL Server restarted), pod_gone."
  "gauge|no_primary_since_timestamp_seconds|When the group was first seen without a primary, in Unix seconds (automatic failover; only while it has none)."
  "gauge|primaries|Replicas that answered as PRIMARY in the last pass: 0 none, more than 1 split brain."
  "counter|split_brains_total|Passes that found more than one primary, by action: labeled_conflict (a person must demote one), restarted_old (the older restarted), waiting (a sequence number unreadable)."
  "gauge|replica_up|1 when the replica (or the witness) answered the last pass's first query."
  "gauge|replica_role|The role each replica that answered gave in the last pass (role label; 1)."
  "gauge|replica_synchronized|The synchronized label each replica had after the last pass (automatic failover): set from the primary's answer, or, when its query failed (no answer, a connection error, an error), kept for up to the setting sync_label_grace_seconds after the last answer."
  "gauge|synchronization_read_timestamp_seconds|When the primary last said which replicas are synchronized, in Unix seconds (automatic failover; once this controller has read it). time() minus it: the labels' age."
  "counter|witness_recoveries_total|Attempts to recover a stuck witness, by action (repoint, restart) and result: ok; a repoint refused (SQL Server's error), no_answer, connection_error, out_of_memory or killed; a restart failed."
  "gauge|witness_stuck_since_timestamp_seconds|When the witness was first seen stuck, in Unix seconds (only while it is)."
  "counter|group_changes_total|Changes the controller made to the group, by action and result: create_certificate, copy_certificate, create_group, join, add_replica, remove_replica, add_witness, join_witness, resume_database, grant_seeding, add_database, delete_claim."
  "gauge|database_adds_running|Databases being added (their full backup, in the background)."
  "counter|rebuilds_total|Members rebuilt, by member, reason (requested, maintenance) and result."
  "gauge|setting|The controller's settings (seconds, counts; 1 or 0 for switches), by setting. Automatic failover's own (failover_after_seconds, promotion_timeout_seconds, pending_restart_after_seconds, sick_*, witness_recovery_*, sync_label_grace_seconds) only while it is on."
  "gauge|info|The group the controller manages: its name, availability mode and cluster type (1)."
  "gauge|metrics_write_failures|Writes of this file that failed since the start (the file is then the one before)."
)
# Histogram buckets, in milliseconds.
declare -gA M_BK=([pass_duration_seconds]="1000 2000 5000 10000 30000 60000 120000 300000 600000 1800000 3600000"
  [query_duration_seconds]="100 500 1000 5000 15000 30000 60000 300000")
M_WRITE_FAILURES=0

# metric <c|g|p|o> <name> <value> [label=value ...]: an event. c: a counter, plus value; g: a gauge's value; p: a gauge
# of this pass (shown once it ends, until the next ends); o: an observation of a histogram, in milliseconds. Label
# values keep only characters that need no escaping.
metric() {
  [[ -n "$M_DIR" ]] || return 0
  local t=$1 n=$2 v=$3 M_KEY; shift 3
  m_key "$n" "$@"
  { printf '%s %s %s\n' "$t" "$M_KEY" "$v" >> "$M_DIR/events"; } 2>/dev/null
  return 0
}
# m_key <name> [label=value ...]: the series' name as written (prefixed, labels in that order), into M_KEY.
m_key() {
  local kv lv l=""
  M_KEY=$M_PREFIX$1; shift
  for kv in "$@"; do
    lv=${kv#*=}; lv=${lv//[^A-Za-z0-9_.:-]/_}
    l+="${l:+,}${kv%%=*}=\"${lv:-none}\""
  done
  [[ -n "$l" ]] && M_KEY+="{$l}"
  return 0
}
# m_zero <name> [label=value ...]: a counter's series at 0 unless it has a value: the event counters an alert or a
# dashboard takes increase() or rate() of, with the labels known before their first event. Prometheus needs a sample
# before an event to count it: a series that first appears at 1 has none, so its first event would never count. A
# restarted controller's start at 0 again is a counter reset, which increase() and rate() handle.
m_zero() {
  local M_KEY
  m_key "$@"
  [[ -n "${M_C[$M_KEY]+set}" ]] || M_C[$M_KEY]=0
}
# The steps (queries_total's op) that query SQL Server: the stages of reconcile_pass that query it themselves, and the
# functions that do (q or qx; their name is the step). Any of them may ask any data replica: the primary, a secondary,
# the certificate's source. With automatic failover only (M_Q_OPS_AUTO), with rebuilds or maintenance only
# (M_Q_OPS_REBUILD), and those that ask the witness (automatic failover: M_Q_OPS_WITNESS). Not add_database: its limit
# is hours, and running out of it is no sign of a sick server. The tests check these against the code.
M_Q_OPS="probe certificate cert_hex key_hex endpoint group roles split_brain membership add_member remove_replica resume add_databases grant_seeding logins"
M_Q_OPS_AUTO="witness read_synchronization promote lsns named_view witness_recovery members keep_rsstc member_reset member_rejoin role_of_host seq_of"
M_Q_OPS_REBUILD="rebuild group_not_ready"
M_Q_OPS_WITNESS="probe endpoint witness witness_recovery"
# The counters known at the start (metrics_init), at 0: only the label values these settings can produce.
metrics_zero() {
  local i o r p a reason trigger results=(no_answer connection_error out_of_memory killed) ops=$M_Q_OPS
  # Every step's no_answer and out_of_memory, on each replica it can ask: written now, not at its first query, whose
  # failure would reach the file with the 0 (both are added up at the pass's end) and so not be counted.
  [[ "$AUTO" = 1 ]] && ops+=" $M_Q_OPS_AUTO"
  [[ "${REBUILD:-}" = 1 || "${MAINTENANCE:-}" = 1 ]] && ops+=" $M_Q_OPS_REBUILD"
  for i in $(pods); do for o in $ops; do m_q_zero "$o" "$STS-$i"; done; done
  if [[ "$AUTO" = 1 && -n "${WITNESS:-}" ]]; then for o in $M_Q_OPS_WITNESS; do m_q_zero "$o" "$WITNESS"; done; fi
  m_zero split_brains_total action=labeled_conflict
  if [[ "$AUTO" = 1 ]]; then
    for reason in no_safe_replica refused failed pending_promotion handover_no_synchronized handover_unread; do
      m_zero promotions_blocked_total reason=$reason
    done
    for a in restarted_old waiting; do m_zero split_brains_total action=$a; done
    for a in primary secondary restarted pod_gone; do m_zero pending_promotions_settled_total outcome=$a; done
    for i in $(pods); do
      m_zero primary_drops_total pod="$STS-$i"
      for trigger in failover handover; do
        for r in promoted refused "${results[@]}"; do m_zero promotions_total replica="$STS-$i" trigger=$trigger result=$r; done
      done
      for reason in sick_primary_drops sick_primary_silent pending_promotion old_primary; do
        for r in ok failed; do m_zero pod_deletes_total pod="$STS-$i" reason=$reason result=$r; done
      done
    done
    if [[ -n "${WITNESS:-}" ]]; then
      for r in ok refused "${results[@]}"; do m_zero witness_recoveries_total action=repoint result=$r; done
      for r in ok failed; do
        m_zero witness_recoveries_total action=restart result=$r
        m_zero pod_deletes_total pod="$WITNESS" reason=witness_stuck result=$r
      done
    fi
  fi
  for p in $(members); do
    for r in ok failed; do
      [[ "${REBUILD:-}" = 1 ]] && m_zero rebuilds_total member="$p" reason=requested result=$r
      [[ "${MAINTENANCE:-}" = 1 ]] && m_zero rebuilds_total member="$p" reason=maintenance result=$r
      [[ "${REBUILD:-}" = 1 || "${MAINTENANCE:-}" = 1 ]] && m_zero pod_deletes_total pod="$p" reason=rebuild result=$r
    done
  done
  return 0
}
# A step's (op $1) queries to replica $2 that got no answer or ran out of memory (what a frozen or sick server does), at 0.
m_q_zero() { local r; for r in no_answer out_of_memory; do m_zero queries_total op="$1" replica="$2" result=$r; done; }
# Now, in milliseconds, into M_NOW.
m_now() { local t=${EPOCHREALTIME/[.,]/}; M_NOW=$((10#$t / 1000)); }
# Milliseconds $2 as seconds, into the variable named $1.
m_sec() { printf -v "$1" '%d.%03d' $(($2 / 1000)) $(($2 % 1000)); }
# The events so far, added up into this shell's metrics.
metrics_collect() {
  [[ -n "$M_DIR" ]] || return 0
  local f="$M_DIR/events.reading" t k v b base
  mv -f "$M_DIR/events" "$f" 2>/dev/null || return 0
  while read -r t k v; do
    [[ "$v" =~ ^[0-9]+$ && "$k" = "$M_PREFIX"* ]] || continue
    case $t in
      c) M_C[$k]=$((${M_C[$k]:-0} + v)) ;;
      g) M_G[$k]=$v ;;
      p) M_P[$k]=$v ;;
      o)
        M_HC[$k]=$((${M_HC[$k]:-0} + 1)); M_HS[$k]=$((${M_HS[$k]:-0} + v))
        base=${k%%\{*}; base=${base#"$M_PREFIX"}
        for b in ${M_BK[$base]:-}; do ((v <= b)) && M_HB[$k|$b]=$((${M_HB[$k|$b]:-0} + 1)); done ;;
      *) ;;
    esac
  done < "$f" 2>/dev/null
  rm -f "$f" 2>/dev/null
  return 0
}
# The metrics, in Prometheus' text format: every series of a metric together, after its HELP and TYPE.
metrics_render() {
  local e type name help full k b labels sec arr
  for e in "${M_META[@]}"; do
    IFS='|' read -r type name help <<< "$e"
    full=$M_PREFIX$name
    printf '# HELP %s %s\n# TYPE %s %s\n' "$full" "$help" "$full" "$type"
    if [[ "$type" = histogram ]]; then
      for k in "${!M_HC[@]}"; do
        [[ "$k" = "$full" || "$k" = "$full{"* ]] || continue
        labels=""
        [[ "$k" = *"{"* ]] && { labels=${k#*\{}; labels="${labels%\}},"; }
        for b in ${M_BK[$name]:-}; do
          m_sec sec "$b"
          printf '%s_bucket{%sle="%s"} %s\n' "$full" "$labels" "$sec" "${M_HB[$k|$b]:-0}"
        done
        printf '%s_bucket{%sle="+Inf"} %s\n' "$full" "$labels" "${M_HC[$k]}"
        m_sec sec "${M_HS[$k]}"
        labels=${labels%,}
        [[ -n "$labels" ]] && labels="{$labels}"
        printf '%s_sum%s %s\n%s_count%s %s\n' "$full" "$labels" "$sec" "$full" "$labels" "${M_HC[$k]}"
      done
      continue
    fi
    for arr in M_C M_G M_S M_PS; do
      local -n m=$arr
      for k in "${!m[@]}"; do [[ "$k" = "$full" || "$k" = "$full{"* ]] && printf '%s %s\n' "$k" "${m[$k]}"; done
      unset -n m
    done
  done
}
# The state this shell keeps (M_S), as gauges, made again for every write.
declare -gA M_S=()
metrics_state() {
  local i n=0
  M_S=()
  M_S[${M_PREFIX}pending_promotion]=0
  if [[ -n "${PENDING_PROMOTION:-}" ]]; then
    M_S[${M_PREFIX}pending_promotion]=1
    [[ "${PENDING_AT:-}" =~ ^[0-9]+$ ]] && M_S[${M_PREFIX}pending_promotion_since_timestamp_seconds{replica=\"$STS-${PENDING_PROMOTION//[^0-9]/}\"}]=$PENDING_AT
  fi
  [[ "${NO_PRIMARY_SINCE:-}" =~ ^[0-9]+$ ]] && M_S[${M_PREFIX}no_primary_since_timestamp_seconds]=$NO_PRIMARY_SINCE
  [[ "${WITNESS_BAD_SINCE:-}" =~ ^[0-9]+$ ]] && M_S[${M_PREFIX}witness_stuck_since_timestamp_seconds]=$WITNESS_BAD_SINCE
  [[ "${SYNC_READ_AT:-}" =~ ^[0-9]+$ ]] && M_S[${M_PREFIX}synchronization_read_timestamp_seconds]=$SYNC_READ_AT
  M_S[${M_PREFIX}primary_strikes]=${#SICK_TIMES[@]}
  for i in "${ADDING[@]}"; do kill -0 "$i" 2>/dev/null && n=$((n + 1)); done
  M_S[${M_PREFIX}database_adds_running]=$n
  M_S[${M_PREFIX}metrics_write_failures]=$M_WRITE_FAILURES
  return 0
}
# The file, written whole: a temporary file, then moved over the old.
metrics_write() {
  [[ -n "$M_DIR" ]] || return 0
  metrics_state
  if ! (metrics_render > "$M_DIR/.metrics.prom.tmp" && mv -f "$M_DIR/.metrics.prom.tmp" "$M_DIR/metrics.prom") 2>/dev/null; then
    M_WRITE_FAILURES=$((M_WRITE_FAILURES + 1))
  fi
  return 0
}
# At start: what an earlier run of the container left (the volume outlives it) cleared, the settings recorded.
metrics_init() {
  [[ -n "$M_DIR" ]] || return 0
  { mkdir -p "$M_DIR/running"; rm -f "$M_DIR/events" "$M_DIR/events.reading" "$M_DIR"/running/*; } 2>/dev/null
  local s v k
  M_G[${M_PREFIX}start_time_seconds]=$EPOCHSECONDS
  k="${M_PREFIX}info{ag=\"${AG//[^A-Za-z0-9_.:-]/_}\",availability_mode=\"${MODE//[^A-Za-z0-9_.:-]/_}\",cluster_type=\"$CT\"}"
  M_G[$k]=1
  local settings=("replicas ${REPLICAS:-0}" "interval_seconds ${INTERVAL:-20}" "query_timeout_seconds ${Q_LIMIT:-60}"
    "add_database_timeout_seconds ${ADD_DATABASE_TIMEOUT:-21600}"
    "automatic_failover $([[ "$AUTO" = 1 ]] && echo 1 || echo 0)" "rebuild $([[ "${REBUILD:-}" = 1 ]] && echo 1 || echo 0)"
    "maintenance $([[ "${MAINTENANCE:-}" = 1 ]] && echo 1 || echo 0)")
  # Automatic failover's own settings only with it on (the switch says it is off): none of them applies without it.
  [[ "$AUTO" = 1 ]] && settings+=("failover_after_seconds ${AFTER:-30}" "promotion_timeout_seconds $PROMOTION_TIMEOUT"
    "pending_restart_after_seconds ${PENDING_RESTART_AFTER:-300}" "sick_strikes ${SICK_STRIKES:-3}"
    "sick_window_seconds ${SICK_WINDOW:-3600}" "sick_recent_seconds ${SICK_RECENT:-300}"
    "sick_after_seconds ${SICK_AFTER:-$((${AFTER:-30} + 270))}" "sick_interval_seconds ${SICK_INTERVAL:-3600}"
    "witness_recovery_after_seconds ${WITNESS_RECOVERY_AFTER:-120}" "witness_recovery_interval_seconds ${WITNESS_RECOVERY_INTERVAL:-600}"
    "sync_label_grace_seconds ${SYNC_GRACE:-300}")
  for s in "${settings[@]}"; do
    v=${s#* }
    [[ "$v" =~ ^[0-9]+$ ]] && M_G[${M_PREFIX}setting{setting=\"${s%% *}\"}]=$v
  done
  metrics_zero
  metrics_write
}
# A pass's start: queries a killed process left as running cleared, then the file (pass_in_progress 1).
M_PASS_MS=""
M_STAGE=""
metrics_pass_start() {
  [[ -n "$M_DIR" ]] || return 0
  local f M_NOW
  for f in "$M_DIR"/running/*; do
    [[ -e "$f" ]] || continue
    kill -0 "${f##*/}" 2>/dev/null || rm -f "$f" 2>/dev/null
  done
  m_now; M_PASS_MS=$M_NOW; M_STAGE=start
  M_G[${M_PREFIX}pass_started_timestamp_seconds]=$((M_PASS_MS / 1000))
  M_G[${M_PREFIX}pass_in_progress]=1
  M_P=()
  metrics_collect
  metrics_write
}
# A pass's end: its duration and the stage it reached; its gauges shown in place of the last pass's.
metrics_pass_end() {
  [[ -n "$M_DIR" && -n "$M_PASS_MS" ]] || return 0
  local ms k M_NOW sec
  m_now; ms=$((M_NOW - M_PASS_MS))
  # The clock set back: no negative duration (an invalid sample would fail the scrape).
  ((ms < 0)) && ms=0
  metric o pass_duration_seconds "$ms"
  metric c passes_total 1 stage="${M_STAGE:-start}"
  metrics_collect
  M_PS=()
  for k in "${!M_P[@]}"; do M_PS[$k]=${M_P[$k]}; done
  M_P=()
  m_sec sec "$ms"
  M_G[${M_PREFIX}pass_finished_timestamp_seconds]=$((M_NOW / 1000))
  M_G[${M_PREFIX}pass_last_duration_seconds]=$sec
  M_G[${M_PREFIX}pass_in_progress]=0
  M_PASS_MS=""
  metrics_write
}
# The stage a pass has reached (passes_total).
stage() { M_STAGE=$1; }
# A step's result as a metric label: ok or failed, from exit code $1.
m_ok() { [[ "$1" = 0 ]] && echo ok || echo failed; }
# A failed statement's result, from q's (Q_RESULT, cleared before it ran): refused (SQL Server's error), else how it
# failed to get SQL Server's answer: no_answer, connection_error, out_of_memory or killed.
m_failure() { case ${Q_RESULT:-sql_error} in sql_error|ok) echo refused ;; *) echo "$Q_RESULT" ;; esac; }

# q <host> <sql>: the query's rows, trimmed. On failure (sqlcmd's exit code) it logs the step (STEP, else where it
# was called from) and SQL Server's errors (sqlcmd_errors), never the output: it can hold result rows (password
# hashes, SIDs, keys) or, from a crashing sqlcmd, anything.
# Every query has a wall-clock limit: QUERY_TIMEOUT seconds, else Q_LIMIT (60); then sqlcmd is killed and q returns
# 124: no answer, unknown (the statement may still have run), which callers never read as "not there". Not sqlcmd's
# -t: a frozen server (a paused container, a hung process) holds a query whose login it took until it thaws, -t or
# not (the cancel waits for the server to acknowledge it), and when -t does fire sqlcmd prints "Timeout expired" and
# exits 0, as if that were the result. Nor SIGTERM, which sqlcmd ignores while it waits: SIGKILL. -l bounds the login.
# Metrics: each query's step (op: OP, else the function that asked), replica (the host's first name), result and
# duration; while it runs, a file in METRICS_DIR/running says what it is and since when.
Q_RESULT=""
q() {
  local out rc limit=${QUERY_TIMEOUT:-${Q_LIMIT:-60}} start=$SECONDS t0=${EPOCHREALTIME/[.,]/} op=${OP:-} running=""
  if [[ -n "$M_DIR" ]]; then
    [[ -n "$op" ]] || { op=${FUNCNAME[1]:-main}; [[ "$op" = qx ]] && op=${FUNCNAME[2]:-main}; }
    [[ "$op" = reconcile_pass ]] && op=${M_STAGE:-reconcile_pass}
    running="$M_DIR/running/$BASHPID"
    { printf '%s %s %s\n' "${op//[^A-Za-z0-9_.:-]/_}" "${1%%.*}" "${t0:0:${#t0}-6}" > "$running"; } 2>/dev/null
  fi
  out=$(timeout -s KILL "$limit" "$SQLCMD" -C -S "$1" -U sa -P "$SA_PASSWORD" -y 0 -b -l 10 -Q "SET NOCOUNT ON; $2" 2>&1); rc=$?
  # Its result, in Q_RESULT too (metrics or not): a step that ran q in this shell (promote, the witness's re-pointing)
  # tells SQL Server's refusal (sql_error) from a failure to get its answer by it.
  Q_RESULT=ok
  if [[ $rc -eq 124 ]] || [[ $rc -eq 137 && $((SECONDS - start)) -ge $limit ]]; then Q_RESULT=no_answer
  elif [[ $rc -eq 137 ]]; then Q_RESULT=killed
  elif [[ $rc -ne 0 && "$out" == *"Sqlcmd:"* ]]; then Q_RESULT=connection_error
  elif [[ $rc -ne 0 && "$out" == *"insufficient system memory"* ]]; then Q_RESULT=out_of_memory
  elif [[ $rc -ne 0 ]]; then Q_RESULT=sql_error
  fi
  if [[ -n "$running" ]]; then
    local t1=${EPOCHREALTIME/[.,]/}
    rm -f "$running" 2>/dev/null
    metric c queries_total 1 op="$op" replica="${1%%.*}" result="$Q_RESULT"
    metric o query_duration_seconds $(((10#$t1 - 10#$t0) / 1000)) op="$op" replica="${1%%.*}"
  fi
  # timeout's: 124, or 137 (128 + SIGKILL) as the kill lands. A 137 before the limit is another kill (the OOM killer
  # in this container): a failure like any other, not the server's silence.
  if [[ "$Q_RESULT" = no_answer ]]; then
    local f=1
    [[ "${FUNCNAME[1]:-}" = qx ]] && f=2
    # A server that doesn't answer is a sick one.
    [[ -n "${FAIL_LOG:-}" ]] && echo "$1" >> "$FAIL_LOG"
    printf '%s on %s: no answer within %ss; stopped (it may still have run)\n' \
      "${STEP:-"query from ${FUNCNAME[f]:-main} line ${BASH_LINENO[f - 1]}"}" "$1" "$limit" >&2
    return 124
  fi
  if [[ $rc -ne 0 ]]; then
    local f=1 errors
    [[ "${FUNCNAME[1]:-}" = qx ]] && f=2
    errors=$(sqlcmd_errors <<< "$out")
    # Only what a sick server does: a connection that fails or times out, or out of memory. Not any SQL error.
    [[ -n "${FAIL_LOG:-}" && ( "$out" == *"Sqlcmd:"* || "$out" == *"insufficient system memory"* ) ]] && echo "$1" >> "$FAIL_LOG"
    printf '%s on %s failed (sqlcmd exit %s)%s\n' "${STEP:-"query from ${FUNCNAME[f]:-main} line ${BASH_LINENO[f - 1]}"}" \
      "$1" "$rc" "${errors:+: $errors}" >&2
    return $rc
  fi
  # -y 0 keeps long values whole (and prints no header); -h -1 can't go with it.
  printf '%s\n' "$out" | sed 's/[[:space:]]*$//; s/^[[:space:]]*//' | sed '/^$/d'
}
# SQL Server's and sqlcmd's error messages in sqlcmd's output on stdin, for the log, on one line: the first three,
# each cut to 200 characters, with long hex values (hashes, SIDs, keys: redact_hex) and the sa password redacted.
# Nothing else of the output: no result rows, statements or crash dumps.
sqlcmd_errors() {
  local line text=0 n=0 out=()
  while IFS= read -r line; do
    line=${line%$'\r'}
    if [[ $text = 1 ]]; then text=0
    elif [[ "$line" =~ ^Msg\ [0-9]+,\ Level\ [0-9]+ ]]; then n=$((n + 1)); text=1
    elif [[ "$line" = "Sqlcmd: "* ]]; then n=$((n + 1))
    else continue
    fi
    [[ $n -gt 3 ]] && { out+=("(more not shown)"); break; }
    if [[ -n "${SA_PASSWORD:-}" ]]; then
      line=${line//"${PW_SQL:-$SA_PASSWORD}"/<redacted>}
      line=${line//"$SA_PASSWORD"/<redacted>}
    fi
    line=$(redact_hex "$line")
    out+=("${line:0:200}")
  done
  local IFS=' '
  echo "${out[*]}"
}
# $1 with each run of 16 or more hex digits that is a 0x value or has a letter in it (a hash, a SID, a key) replaced
# by <redacted>. Shorter codes (Error code 0x2749) and decimal numbers (log positions) stay.
redact_hex() {
  local rest=$1 kept="" m
  while [[ "$rest" =~ [0-9A-Fa-f]{16,} ]]; do
    m=${BASH_REMATCH[0]}
    kept+=${rest%%"$m"*}
    rest=${rest#*"$m"}
    if [[ "$kept" = *0[xX] || "$m" = *[A-Fa-f]* ]]; then kept+="<redacted>"; else kept+=$m; fi
  done
  echo "$kept$rest"
}
# As the group's cluster manager: SQL Server refuses role changes on an EXTERNAL group from any other session.
qx() { q "$1" "EXEC sp_set_session_context @key = N'external_cluster', @value = N'yes'; $2"; }
host() { echo "$STS-$1.$SVC.$NAMESPACE.svc.cluster.local"; }
whost() { echo "$WITNESS.$WITNESS_SVC.$NAMESPACE.svc.cluster.local"; }
pods() { seq 0 $((REPLICAS - 1)); }

# api METHOD <pod> | <resource>/<name> | /nodes/<name> [wget options]: the namespace's pods by default; a path
# starting with / is cluster-scoped. One try of 30 s at most (GNU wget's own: 900 s a read, 20 tries); the next pass
# asks again.
# Its answer on stdout: the object; on an error status, the API's Status only with --content-on-error (as wget).
# Metrics: by method, resource and result: ok; not_found, a 404 (the object isn't there: often expected, as a claim
# probed or a pod already gone, which the steps count as they see fit); http_error, any other error status; failed,
# no answer.
api() {
  local method=$1 path=$2 out rc resource; shift 2
  if [[ "$path" != /* ]]; then
    [[ "$path" = */* ]] || path="pods/$path"
    path="/namespaces/$NAMESPACE/$path"
  fi
  # The error's body too, to tell a 404 from another error status (wget's exit code is 8 for any).
  out=$(wget -q -O - --ca-certificate=/var/run/secrets/kubernetes.io/serviceaccount/ca.crt \
    --header="Authorization: Bearer $(cat /var/run/secrets/kubernetes.io/serviceaccount/token)" \
    --method="$method" --max-redirect=0 --timeout=30 --tries=1 --content-on-error "$@" \
    "https://kubernetes.default.svc/api/v1$path"); rc=$?
  [[ -n "$out" ]] && [[ $rc -eq 0 || " $* " = *" --content-on-error "* ]] && printf '%s\n' "$out"
  if [[ -n "$M_DIR" ]]; then
    local result=failed
    case $rc in
      0) result=ok ;;
      8) result=http_error
        flat <<< "$out" | grep -q '"kind": *"Status".*"code": *404' && result=not_found ;;
      *) ;;
    esac
    resource=${path#/namespaces/*/}; resource=${resource#/}
    metric c api_requests_total 1 method="$method" resource="${resource%%/*}" result="$result"
  fi
  return $rc
}
setlabel() { api PATCH "$1" --header="Content-Type: application/merge-patch+json" --body-data="{\"metadata\":{\"labels\":{\"$2\":\"$3\"}}}" >/dev/null; }
label() { setlabel "$1" "$LABEL" "$2"; }
# A pod's label value, or nothing.
getlabel() { api GET "$1" 2>/dev/null | grep -o "\"$2\": *\"[a-z]*\"" | head -1 | sed 's/.*: *"//; s/"$//'; }
terminating() { api GET "$1" 2>/dev/null | grep -q '"deletionTimestamp"'; }

cert_hex() { q "$1" "SELECT CONVERT(varchar(max), CERTENCODED(CERT_ID('ag_cert')), 1)"; }
key_hex() { q "$1" "SELECT CONVERT(varchar(max), CERTPRIVATEKEY(CERT_ID('ag_cert'), '$PW_SQL'), 1)"; }

# The certificate (copied from host $1), its login and the mirroring endpoint on host $2, with endpoint role $3.
# The connect permission only when missing: SQL Server keeps a new permission cache for every GRANT, and never frees it.
endpoint() {
  local src=$1 h=$2 role=$3 cert key n rc
  # Copied only on an answer that it has none: a query that failed says nothing.
  n=$(q "$h" "SELECT COUNT(*) FROM sys.certificates WHERE name = 'ag_cert'") || return
  [[ "$n" = 0 || "$n" = 1 ]] || return 1
  if [[ "$n" = 0 ]]; then
    cert=$(STEP="reading the certificate" cert_hex "$src") && key=$(STEP="reading the certificate's key" key_hex "$src") || return
    STEP="copying the certificate" q "$h" "IF NOT EXISTS (SELECT 1 FROM sys.symmetric_keys WHERE name = '##MS_DatabaseMasterKey##') CREATE MASTER KEY ENCRYPTION BY PASSWORD = '$PW_SQL'; CREATE CERTIFICATE ag_cert FROM BINARY = $cert WITH PRIVATE KEY (BINARY = $key, DECRYPTION BY PASSWORD = '$PW_SQL')"; rc=$?
    metric c group_changes_total 1 action=copy_certificate result="$(m_ok $rc)"
    [[ $rc -eq 0 ]] || return $rc
  fi
  q "$h" "IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = 'ag_login') CREATE LOGIN ag_login FROM CERTIFICATE ag_cert;
IF NOT EXISTS (SELECT 1 FROM sys.database_mirroring_endpoints) CREATE ENDPOINT Hadr_endpoint STATE = STARTED AS TCP (LISTENER_PORT = 5022) FOR DATABASE_MIRRORING (ROLE = $role, AUTHENTICATION = CERTIFICATE ag_cert, ENCRYPTION = REQUIRED ALGORITHM AES);
IF NOT EXISTS (SELECT 1 FROM sys.server_permissions p JOIN sys.endpoints e ON e.endpoint_id = p.major_id JOIN sys.server_principals s ON s.principal_id = p.grantee_principal_id WHERE p.class = 105 AND p.permission_name = 'CONNECT' AND p.state = 'G' AND e.name = 'Hadr_endpoint' AND s.name = 'ag_login') GRANT CONNECT ON ENDPOINT::Hadr_endpoint TO ag_login"
}

# The role label for a replica in role $1: primary, secondary, or unknown (no role, RESOLVING, a failed join),
# which neither Service selects. AUTO: nothing for RESOLVING or a role that couldn't be read, so a restarted primary keeps its label until it has a
# role again (pick_candidate looks for it).
role_label() {
  case "$1" in
    PRIMARY) echo primary ;;
    SECONDARY) echo secondary ;;
    *) [[ "$AUTO" = 1 && ( "$1" = RESOLVING || -z "$1" ) ]] || echo unknown ;;
  esac
}

# Each AG database's log position on replica $1, as "db|lsn" lines (a restarted, RESOLVING replica has them too).
# The hardened log position, one unit for every replica; a restarted primary reports none, so then the log's own end,
# as the numeric LSN the hardened one is
# (virtual log file, block and slot: dm_db_log_stats gives them in hex); else the hardened position.
lsns() { QUERY_TIMEOUT=30 q "$(host "$1")" "SELECT CONCAT(DB_NAME(drs.database_id), '|', COALESCE(NULLIF(CAST(CAST(drs.last_hardened_lsn AS decimal(25,0)) AS varchar(30)), '0'), (SELECT CAST(CAST(CAST(CONVERT(varbinary(4), '0x' + SUBSTRING(ls.log_end_lsn, 1, 8), 1) AS int) AS decimal(25,0)) * 1000000000000000 + CAST(CAST(CONVERT(varbinary(4), '0x' + SUBSTRING(ls.log_end_lsn, 10, 8), 1) AS int) AS decimal(25,0)) * 100000 + CAST(CAST(CONVERT(varbinary(4), '0x' + SUBSTRING(ls.log_end_lsn, 19, 4), 1) AS int) AS decimal(25,0)) AS varchar(30)) FROM sys.dm_db_log_stats(drs.database_id) ls), '0')) FROM sys.dm_hadr_database_replica_states drs WHERE drs.is_local = 1"; }

# Whether log position $1 >= $2: decimal numbers of any length (an LSN is numeric(25,0)); empty is the lowest.
lsn_ge() {
  local a=${1:-} b=${2:-}
  [[ -z "$b" ]] && return 0
  [[ -z "$a" ]] && return 1
  [[ ${#a} -ne ${#b} ]] && { [[ ${#a} -gt ${#b} ]]; return; }
  [[ ! "$a" < "$b" ]]
}

# The primary SQL Server last knew, as each of the up replicas ($@) names it (the group's primary_replica, which a
# restarted replica keeps while it resolves): the ordinal of the one all of them name, when it is up; else nothing.
# Only the primary writes, so it has every commit even when a standby is behind and its own log can't be read yet.
named_view() { QUERY_TIMEOUT=30 q "$(host "$1")" "SELECT ISNULL(primary_replica, '') FROM sys.dm_hadr_availability_group_states"; }
named_primary() {
  local i name="" view
  # Only with every replica up: with one down, the one that answers may not know of a failover its partner took.
  [[ $# -eq $REPLICAS ]] || return 1
  for i in "$@"; do
    view=$(named_view "$i") || return 1
    [[ -n "$view" ]] || return 1
    [[ -z "$name" || "$view" = "$name" ]] || return 1
    name=$view
  done
  [[ -n "$name" && "$name" = "$STS"-* ]] || return 1
  i=${name#"$STS"-}
  [[ " $* " = *" $i "* ]] || return 1
  echo "$i"
}

# AUTO, no primary: the up replicas ($@) that may be promoted, best first, one a line; nothing when none may be. With
# every replica up their logs can be compared, so only those whose log is as long as any other's, in every database
# (a label can be out of date: SQL Server promoted a standby that was behind but didn't know it, and a committed row
# was lost); among them the last primary, then one last seen synchronized, then the rest. With a replica down (it may
# be ahead) or a log position unreadable, the last primary, else one last seen synchronized, and else none, never one
# whose log is shown to be behind another's: promoting a replica that might be behind loses commits, so it waits for a
# person.
candidates() {
  local i x c db v ok out dbs=() eligible=() named all=""
  # The last primary SQL Server names, when it is up: it has every commit, and nothing else can be shown to.
  if named=$(named_primary "$@") && [[ -n "$named" ]]; then echo "$named"; return; fi
  # all: every replica up and every log position read. One that can't be read (a query cut off) is unknown, not
  # empty: compared as empty, a replica behind it would count as having the longest log. Without all, the labels
  # decide among the replicas not shown to be behind: those whose position can't be read, and those no readable one
  # is ahead of. So with 3 or more replicas, one unreadable or down, one known to be behind another is still never
  # promoted, whatever its label says.
  [[ $# -eq $REPLICAS ]] && all=1
  local readable=() unread=() keep=()
  declare -A lsn
  for i in "$@"; do
    if ! out=$(lsns "$i"); then
      echo "the log position of $STS-$i can't be read: choosing by the labels, as with a replica down" >&2
      all=""; unread+=("$i"); continue
    fi
    readable+=("$i")
    while IFS='|' read -r db v; do
      [[ -z "$db" ]] && continue
      lsn[$i|$db]=$v
      [[ " ${dbs[*]} " = *" $db "* ]] || dbs+=("$db")
    done <<< "$out"
  done
  for c in "${readable[@]}"; do
    ok=1
    for db in "${dbs[@]}"; do
      for x in "${readable[@]}"; do lsn_ge "${lsn[$c|$db]:-}" "${lsn[$x|$db]:-}" || ok=""; done
    done
    [[ -n "$ok" ]] && eligible+=("$c")
  done
  # The unreadable ones too, in the order given.
  for i in "$@"; do [[ " ${eligible[*]} ${unread[*]} " = *" $i "* ]] && keep+=("$i"); done
  eligible=("${keep[@]}")
  for i in "${eligible[@]}"; do [[ "$(getlabel "$STS-$i" "$LABEL")" = primary ]] && echo "$i"; done
  for i in "${eligible[@]}"; do
    [[ "$(getlabel "$STS-$i" "$LABEL")" != primary && "$(getlabel "$STS-$i" "$SYNC_LABEL")" = true ]] && echo "$i"
  done
  [[ -n "$all" ]] || return 0
  for i in "${eligible[@]}"; do
    [[ "$(getlabel "$STS-$i" "$LABEL")" != primary && "$(getlabel "$STS-$i" "$SYNC_LABEL")" != true ]] && echo "$i"
  done
}
# The first of candidates.
pick_candidate() { candidates "$@" | head -1; }

# The group's data replicas ($2...) against the StatefulSet's (REPLICAS), with the primary's ordinal $1: "add <i>"
# for a pod the group lacks (scaled up), "remove <name>" for one it lists past the last pod (scaled down). Never the
# primary: "primary <name>" when it is among the removed (fail over first). Names it doesn't own (the witness,
# others) are left alone.
replica_changes() {
  local primary=$1 name i n; shift
  # No names: the listing failed (a group always lists its primary), so nothing to change.
  [[ $# -eq 0 ]] && return 0
  declare -A listed
  for name in "$@"; do
    [[ "$name" =~ ^$STS-([0-9]+)$ ]] || continue
    n=${BASH_REMATCH[1]}
    listed[$n]=1
    if [[ "$n" -ge "$REPLICAS" ]]; then
      if [[ "$n" = "$primary" ]]; then echo "primary $name"; else echo "remove $name"; fi
    fi
  done
  for i in $(pods); do [[ -n "${listed[$i]:-}" ]] || echo "add $i"; done
}

# Takes replica $1 (scaled away) out of the group, then deletes its data claim: it only held a copy, and one added
# later must start empty. Only once SQL Server accepted the removal, so never the primary's, and never on a scale to
# 0 (the replica count stays). Its backup claim (without a shared one) is left: it may hold the only backups.
# A claim that fails to delete is reported, and sweep_claims tries again on the next passes.
remove_replica() {
  local rc
  echo "Removing replica $1 (past mssql.availabilityGroup.replicas)"
  qx "$ph" "ALTER AVAILABILITY GROUP [$AG] REMOVE REPLICA ON N'$1'"; rc=$?
  metric c group_changes_total 1 action=remove_replica result="$(m_ok $rc)"
  [[ $rc -eq 0 ]] || { echo "removing $1 failed: its volumes stay"; return 1; }
  delete_claim "mssql-data-$1" || { echo "deleting its data claim mssql-data-$1 failed; trying again next pass"; return 1; }
  return 0
}

# The SQL that puts the primary's SQL login $1 (SID $2, password hash $3; password policy $4, expiration $5 and
# disabled $6: 1 or 0) on a secondary. Missing: created with that SID. There with another SID: an error, left alone
# (its database user maps by SID, and dropping a login in use isn't for a loop to do). There with another password:
# expiration and policy off first, in one statement (SQL Server refuses a hashed password on a login with CHECK_POLICY
# on, as the migration Job makes them where it ran while that replica was primary, and the policy can't go off while
# expiration is on), then the hash. Then, on the login with the primary's SID only (RAISERROR doesn't stop the batch),
# its expiration, policy and enabled state set to the primary's, either way: expiration off before the policy, on after
# it (it needs it), so a login disabled on the primary isn't usable after a failover. The name is escaped for
# literals and brackets.
login_copy_sql() {
  local lit=${1//\'/\'\'} id=${1//]/]]} s
  local sl="FROM sys.sql_logins WHERE name = N'$lit'"
  echo "IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'$lit') CREATE LOGIN [$id] WITH PASSWORD = $3 HASHED, SID = $2, CHECK_POLICY = OFF;" \
    "ELSE IF SUSER_SID(N'$lit') <> $2 RAISERROR(N'login %s has another SID on this replica: drop it here and the controller makes it again', 16, 1, N'$lit');" \
    "ELSE IF ISNULL((SELECT password_hash $sl), 0x) <> $3" \
    "BEGIN ALTER LOGIN [$id] WITH CHECK_EXPIRATION = OFF, CHECK_POLICY = OFF; ALTER LOGIN [$id] WITH PASSWORD = $3 HASHED; END"
  [[ "${5:-0}" = 1 ]] || s="IF (SELECT is_expiration_checked $sl) = 1 ALTER LOGIN [$id] WITH CHECK_EXPIRATION = OFF; "
  if [[ "${4:-0}" = 1 ]]; then
    s="${s:-}IF (SELECT is_policy_checked $sl) = 0 ALTER LOGIN [$id] WITH CHECK_POLICY = ON;"
  else
    s="${s:-}IF (SELECT is_policy_checked $sl) = 1 ALTER LOGIN [$id] WITH CHECK_POLICY = OFF;"
  fi
  [[ "${5:-0}" = 1 ]] && s="$s IF (SELECT is_expiration_checked $sl) = 0 ALTER LOGIN [$id] WITH CHECK_EXPIRATION = ON;"
  if [[ "${6:-0}" = 1 ]]; then
    s="$s IF (SELECT is_disabled FROM sys.server_principals WHERE name = N'$lit') = 0 ALTER LOGIN [$id] DISABLE;"
  else
    s="$s IF (SELECT is_disabled FROM sys.server_principals WHERE name = N'$lit') = 1 ALTER LOGIN [$id] ENABLE;"
  fi
  echo "; IF SUSER_SID(N'$lit') = $2 BEGIN $s END"
}

# The replica clause for pod $1 in CREATE / ADD REPLICA.
replica_spec() { echo "N'$STS-$1' WITH (ENDPOINT_URL = N'TCP://$(host "$1"):5022', AVAILABILITY_MODE = $MODE, FAILOVER_MODE = $FM, SEEDING_MODE = AUTOMATIC, SECONDARY_ROLE (ALLOW_CONNECTIONS = ALL))"; }

# What it tells a person when no replica is safe to promote: the command, as the cluster manager.
stuck_message() {
  echo "no primary, and ${1:-no replica known to be synchronized}. Promote the one with the latest data by hand (README," \
    "Automatic failover): sqlcmd -C -S localhost -U sa -Q \"EXEC sp_set_session_context @key = N'external_cluster'," \
    "@value = N'yes'; ALTER AVAILABILITY GROUP [$AG] FAILOVER\""
}

# When the group was first seen with no primary (AUTO), in epoch seconds; empty while it has one.
NO_PRIMARY_SINCE=""

# Rebuilding a member (REBUILD, MAINTENANCE): reconcile sets these when the group has a healthy primary (one that
# answers and isn't shutting down): its ordinal, the replicas that answer, and whether the witness does.
HEALTHY=""
UP=()
WUP=""

# One line of JSON, whatever the API's formatting, so fields can be cut out of it.
flat() { tr -d '\n\r' | sed 's/[[:space:]][[:space:]]*/ /g'; }
# The first string field $1 of the JSON on stdin; nothing if none.
jstr() { grep -o "\"${1//./\\.}\": *\"[^\"]*\"" | head -1 | sed 's/^"[^"]*": *"//; s/"$//'; }

# api_call METHOD <path> [wget options]: as api, with its answer told apart: 0 done (the object on stdout), 1 not
# found (404: the API's Status), 2 any other failure (no answer, a refusal, a timeout).
api_call() {
  local out
  if out=$(api "$@" --content-on-error 2>/dev/null); then printf '%s\n' "$out"; return 0; fi
  flat <<< "$out" | grep -q '"kind": *"Status".*"code": *404' && return 1
  return 2
}
# A pod deleted (restarted: its StatefulSet makes it again), for the metrics: pod $1, reason $2, api_call's code $3
# (2 failed; 1, gone already, is done).
m_deleted() {
  local result=ok
  [[ "$3" = 2 ]] && result=failed
  metric c pod_deletes_total 1 pod="$1" reason="$2" result="$result"
}
# Deletes claim $1 (a 404 is done), counted; fails when it couldn't be deleted.
delete_claim() {
  local rc result=ok
  api_call DELETE "persistentvolumeclaims/$1" >/dev/null; rc=$?
  [[ $rc -eq 2 ]] && result=failed
  metric c group_changes_total 1 action=delete_claim result="$result"
  [[ $rc -ne 2 ]]
}

# The group's members this may rebuild: every data replica (the primary too, to say why not) and the witness.
members() {
  local i
  for i in $(pods); do echo "$STS-$i"; done
  [[ -n "${WITNESS:-}" ]] && echo "$WITNESS"
  return 0
}

# Whether member $1's SQL Server answered this pass.
is_up() {
  if [[ "$1" = "${WITNESS:-}" ]]; then [[ -n "$WUP" ]]; return; fi
  [[ " ${UP[*]} " = *" ${1#"$STS"-} "* ]]
}

# Whether a pod (flat JSON $1) asks to be rebuilt (REBUILD and the annotation "true").
rebuild_requested() { [[ "${REBUILD:-}" = 1 ]] && grep -q "\"${REBUILD_ANNOTATION//./\\.}\": *\"true\"" <<< "$1"; }

# Why member $1 is to be rebuilt, or nothing; its pod is $2 (flat JSON, or "gone"). The rebuild annotation on its pod
# (REBUILD); or (MAINTENANCE: a node maintenance window without reusing claims) it is down and stopped on a cordoned
# node: not answering, and its pod gone, terminating or not scheduled (a drained pod, or its replacement Pending on
# a node-local volume). A pod still running there is left until the drain stops it: one failed probe is not enough.
rebuild_reason() {
  local node
  if rebuild_requested "$2"; then
    echo "asked for ($REBUILD_ANNOTATION on its pod)"
    return
  fi
  [[ "${MAINTENANCE:-}" = 1 ]] || return 0
  is_up "$1" && return 0
  [[ "$2" = gone ]] || node=$(jstr nodeName <<< "$2")
  # A pod on a node and not terminating is running (or starting) there.
  [[ -n "${node:-}" && "$2" != *'"deletionTimestamp"'* ]] && return 0
  # Its node: the pod's, else the one its data claim's volume was made on (a node-local volume pins the pod there).
  [[ -z "${node:-}" ]] && node=$(api_call GET "persistentvolumeclaims/mssql-data-$1" | flat | jstr volume.kubernetes.io/selected-node)
  [[ -z "$node" ]] && return 0
  if api_call GET "/nodes/$node" | flat | grep -q '"unschedulable": *true'; then
    echo "down on the cordoned node $node (node maintenance window, reusePVC false)"
  fi
}

# Why the group isn't ready to lose member $1 for a rebuild, or nothing: every other data replica must be in the
# group, connected, and have every database synchronized (SYNCHRONIZING with asynchronous commit, which never gets
# further), and the witness in it and connected. So a member being rebuilt (or added, or seeded) holds back the next:
# the primary is never left as the only copy. The primary's view, as name|availability mode|connected|databases in a
# good state|databases lines.
group_not_ready() {
  local target=$1 states=2 rows name mode conn ok total i
  [[ "$MODE" = SYNCHRONOUS_COMMIT ]] || states="1, 2"
  rows=$(q "$(host "$HEALTHY")" "SELECT CONCAT(ar.replica_server_name, '|', ar.availability_mode, '|', ISNULL(ars.connected_state, 0), '|', (SELECT COUNT(*) FROM sys.dm_hadr_database_replica_states drs WHERE drs.replica_id = ar.replica_id AND drs.synchronization_state IN ($states)), '|', (SELECT COUNT(*) FROM sys.availability_databases_cluster adc WHERE adc.group_id = g.group_id)) FROM sys.availability_replicas ar JOIN sys.availability_groups g ON g.group_id = ar.group_id LEFT JOIN sys.dm_hadr_availability_replica_states ars ON ars.replica_id = ar.replica_id WHERE g.name = '$AG'") \
    || { echo "the group's state can't be read"; return; }
  declare -A seen
  while IFS='|' read -r name mode conn ok total; do
    [[ -z "$name" ]] && continue
    seen[$name]=1
    [[ "$name" = "$target" || "$name" = "$STS-$HEALTHY" ]] && continue
    [[ "$conn" = 1 ]] || { echo "$name is not connected"; return; }
    [[ "$mode" = 4 || "$ok" = "$total" ]] || { echo "$name is not synchronized"; return; }
  done <<< "$rows"
  [[ -n "${seen[$STS-$HEALTHY]:-}" ]] || { echo "the group's state can't be read"; return; }
  for i in $(pods); do
    [[ "$STS-$i" = "$target" || -n "${seen[$STS-$i]:-}" ]] || { echo "$STS-$i is not in the group"; return; }
  done
  if [[ -n "${WITNESS:-}" && "$WITNESS" != "$target" && -z "${seen[$WITNESS]:-}" ]]; then echo "$WITNESS is not in the group"; fi
}

# Rebuilds member $1 (for reason $2) from nothing, as CloudNativePG's destroy does: out of the group, then its data
# claim (and with REBUILD_BACKUP a replica's own backup claim), then its pod, force-deleted (its node may be gone).
# The StatefulSet makes the pod again, with an empty volume on a node it can schedule on, and the next passes give it
# the certificate, add it back and seed it (the witness: as the configuration-only replica). Each step is safe to
# repeat: a failed one stops it, and the next pass starts again. Gone already (404) counts as done.
rebuild() {
  local name=$1 ph listed claim rc
  ph=$(host "$HEALTHY")
  echo "Rebuilding $name: $2"
  listed=$(q "$ph" "SELECT COUNT(*) FROM sys.availability_replicas ar JOIN sys.availability_groups g ON g.group_id = ar.group_id WHERE g.name = '$AG' AND ar.replica_server_name = N'$name'") \
    || { echo "rebuilding $name: listing the group failed; trying again next pass"; return 1; }
  if [[ "$listed" != 0 ]]; then
    qx "$ph" "ALTER AVAILABILITY GROUP [$AG] REMOVE REPLICA ON N'$name'"; rc=$?
    metric c group_changes_total 1 action=remove_replica result="$(m_ok $rc)"
    [[ $rc -eq 0 ]] || { echo "rebuilding $name: removing it from the group failed; its pod and volumes are left as they are"; return 1; }
  fi
  local claims=("mssql-data-$name")
  [[ "${REBUILD_BACKUP:-}" = 1 && "$name" != "${WITNESS:-}" ]] && claims+=("backup-$name")
  for claim in "${claims[@]}"; do
    # Still there, the pod would come back on the old volume.
    delete_claim "$claim" || { echo "rebuilding $name: deleting the claim $claim failed; its pod is left, trying again next pass"; return 1; }
  done
  # Force-deleted (no grace) on purpose: the member is already out of the group and its volume gone.
  api_call DELETE "$name" --header="Content-Type: application/json" --body-data='{"kind":"DeleteOptions","apiVersion":"v1","gracePeriodSeconds":0}' >/dev/null; rc=$?
  m_deleted "$name" rebuild $rc
  case $rc in
    1) echo "rebuilding $name: its pod was already gone" ;;
    2) echo "rebuilding $name: force-deleting its pod failed; trying again next pass"; return 1 ;;
    *) ;;
  esac
  echo "$name is out of the group with its data claim deleted; the StatefulSet makes it again, and it is added back and seeded"
}

# The members asked for or due a rebuild: never the primary, only while the group has a healthy one, and only once
# every other member is in the group and synchronized (group_not_ready). One a pass. Fails (1) when something due was
# left undone this pass (a pod unread, a rebuild waiting, refused or failed), so the pass doesn't count as complete.
rebuilds() {
  [[ "${REBUILD:-}" = 1 || "${MAINTENANCE:-}" = 1 ]] || return 0
  local name pod why rc left=""
  for name in $(members); do
    pod=$(api_call GET "$name"); rc=$?
    pod=$(flat <<< "$pod")
    case $rc in
      1) pod=gone ;;
      2) echo "rebuilds: reading the pod $name failed; trying again next pass"; left=1; continue ;;
      *) ;;
    esac
    why=$(rebuild_reason "$name" "$pod")
    [[ -z "$why" ]] && continue
    left=1
    if [[ -z "$HEALTHY" ]]; then
      echo "not rebuilding $name ($why): the group has no healthy primary"
    elif [[ "$name" = "$STS-$HEALTHY" ]]; then
      echo "not rebuilding $name ($why): it is the primary; fail over first"
    else
      local wait
      wait=$(group_not_ready "$name")
      if [[ -n "$wait" ]]; then
        echo "not rebuilding $name ($why) yet: $wait"
        return 1
      fi
      local reason=maintenance
      [[ "$why" = "asked for"* ]] && reason=requested
      rebuild "$name" "$why"; rc=$?
      metric c rebuilds_total 1 member="$name" reason="$reason" result="$(m_ok $rc)"
      [[ $rc -eq 0 ]]
      return
    fi
  done
  [[ -z "$left" ]]
}

# Adds replica $1, which the group lacks, once its SQL Server is up (up: reconcile's), unless it is marked for a
# rebuild: one removed with its claim not yet deleted would come back on its old data.
add_member() {
  [[ " ${up[*]} " = *" $1 "* ]] || return 0
  if rebuild_requested "$(api_call GET "$STS-$1" | flat)"; then
    echo "not adding $STS-$1 back: it is marked for a rebuild"
    return 0
  fi
  echo "Adding replica $STS-$1"
  qx "$ph" "ALTER AVAILABILITY GROUP [$AG] ADD REPLICA ON $(replica_spec "$1")"
  metric c group_changes_total 1 action=add_replica result="$(m_ok $?)"
}

# A data claim of a replica past the replicas (REPLICAS up to the most, 9) that is no longer in the group (names $@,
# the primary's listing): one whose delete failed after its removal (remove_replica), deleted on a later pass, so a
# later scale-up starts empty. Nothing when the listing failed.
sweep_claims() {
  [[ $# -eq 0 ]] && return 0
  local n claim
  for ((n = REPLICAS; n < 9; n++)); do
    [[ " $* " = *" $STS-$n "* ]] && continue
    claim="mssql-data-$STS-$n"
    api_call GET "persistentvolumeclaims/$claim" >/dev/null || continue
    echo "Deleting $claim: $STS-$n was scaled away and left the group"
    delete_claim "$claim" || echo "deleting $claim failed; trying again next pass"
  done
  return 0
}

# The witness's recovery (AUTO). After a failover the witness can keep its session pointed at the old primary: it times
# out every 40 s and never connects to the new one, and its memory grows until SQL Server runs out and stops answering.
# So when, for WITNESS_RECOVERY_AFTER seconds (120), while its pod is Running, either the primary ($1) sees it
# disconnected with a connection error other than -1 (-1 is an idle connection, not a failure), or it doesn't answer
# the controller's SELECT 1 ($2 empty) and the primary doesn't see it connected either: first, if it answers, it is
# told to take the secondary role again, on the witness, as its cluster manager (SET (ROLE = SECONDARY), documented
# for distributed groups only: none is documented to re-point a configuration-only replica, so a try); if that is
# refused, or it is still stuck at the next attempt, its pod is deleted (a 10 s grace period: its preStop's SHUTDOWN
# can't log in either) and the StatefulSet makes it again. A witness the primary sees connected is never touched.
# With no primary ($1 empty: promotion needs the witness's vote) only "doesn't answer" counts, and only the restart.
# At most one attempt every WITNESS_RECOVERY_INTERVAL seconds (600); its statements time out after 30 s, and reconcile
# runs it after the failover steps, so a hung witness never holds them up. Only ever the witness: never a data replica.
WITNESS_BAD_SINCE=""
WITNESS_ACTED_AT=""
WITNESS_LAST_ACTION=""
now_s() { date +%s; }
witness_recovery() {
  local ph=$1 answers=$2 state="" conn="" err="" why="" now pod after=${WITNESS_RECOVERY_AFTER:-120} interval=${WITNESS_RECOVERY_INTERVAL:-600}
  [[ -n "${WITNESS:-}" ]] || return 0
  if [[ -n "$ph" ]]; then
    state=$(QUERY_TIMEOUT=30 q "$ph" "SELECT CONCAT(ISNULL(rs.connected_state, 0), '|', ISNULL(CAST(rs.last_connect_error_number AS varchar(12)), 'NULL')) FROM sys.dm_hadr_availability_replica_states rs JOIN sys.availability_replicas ar ON ar.replica_id = rs.replica_id JOIN sys.availability_groups g ON g.group_id = ar.group_id WHERE g.name = '$AG' AND ar.replica_server_name = N'$WITNESS'") \
      || return 0
    IFS='|' read -r conn err <<< "$state"
  fi
  if [[ "$conn" = 1 ]]; then
    :
  elif [[ -z "$ph" ]]; then
    [[ -z "$answers" ]] && why="it doesn't answer, and there is no primary (promotion needs its vote)"
  elif [[ -n "$err" && "$err" != NULL && "$err" != -1 ]]; then
    why="the primary sees it disconnected with connection error $err"
  elif [[ -z "$answers" ]]; then
    why="it doesn't answer, and the primary sees it disconnected"
  fi
  if [[ -z "$why" ]]; then WITNESS_BAD_SINCE=""; WITNESS_LAST_ACTION=""; return 0; fi
  # A pod that isn't Running (starting, unscheduled, gone) is the StatefulSet's to bring back.
  pod=$(api_call GET "$WITNESS" | flat)
  if ! grep -q '"phase": *"Running"' <<< "$pod"; then WITNESS_BAD_SINCE=""; return 0; fi
  now=$(now_s)
  WITNESS_BAD_SINCE=${WITNESS_BAD_SINCE:-$now}
  if ((now - WITNESS_BAD_SINCE < after)); then
    echo "the witness $WITNESS looks stuck ($why) for $((now - WITNESS_BAD_SINCE))s; recovering it after ${after}s"
    return 0
  fi
  if [[ -n "$WITNESS_ACTED_AT" ]] && ((now - WITNESS_ACTED_AT < interval)); then
    echo "the witness $WITNESS is still stuck ($why); next recovery after $((WITNESS_ACTED_AT + interval - now))s"
    return 0
  fi
  WITNESS_ACTED_AT=$now
  if [[ -n "$ph" && -n "$answers" && "$WITNESS_LAST_ACTION" != role ]]; then
    echo "Re-pointing the witness $WITNESS ($why): SET (ROLE = SECONDARY) on it, so it connects to the current primary"
    Q_RESULT=""
    if QUERY_TIMEOUT=30 qx "$(whost)" "ALTER AVAILABILITY GROUP [$AG] SET (ROLE = SECONDARY)"; then
      metric c witness_recoveries_total 1 action=repoint result=ok
      WITNESS_LAST_ACTION=role; return 0
    fi
    local result
    result=$(m_failure)
    metric c witness_recoveries_total 1 action=repoint result="$result"
    if [[ "$result" = refused ]]; then
      echo "re-pointing the witness $WITNESS was refused; restarting it instead"
    else
      echo "re-pointing the witness $WITNESS failed ($result); restarting it instead"
    fi
  fi
  echo "Restarting the witness $WITNESS ($why): deleting its pod, which the StatefulSet makes again"
  WITNESS_LAST_ACTION=restart
  # 10 s on purpose: the witness holds no data, and its preStop (SHUTDOWN) can't log in to a stuck server.
  api_call DELETE "$WITNESS" --header="Content-Type: application/json" --body-data='{"kind":"DeleteOptions","apiVersion":"v1","gracePeriodSeconds":10}' >/dev/null
  local rc=$?
  m_deleted "$WITNESS" witness_stuck $rc
  metric c witness_recoveries_total 1 action=restart result="$([[ $rc -eq 2 ]] && echo failed || echo ok)"
  [[ $rc -eq 2 ]] && echo "restarting the witness $WITNESS failed; trying again in ${interval}s"
  return 0
}

# AUTO: promote replica $1 (FAILOVER, never the forced kind) and move the labels. 1: refused (SQL Server's error);
# 3: failed without SQL Server's answer (connection_error, out_of_memory, killed: promotions_total's result); 2: no
# answer within its limit (PROMOTION_TIMEOUT, for a role change that waits on the log), so it may still happen: no
# label is moved, and it is remembered as pending (pending_promotion) until its role has been read or its SQL Server
# restarted.
PROMOTION_TIMEOUT=300
promote() {
  local c=$1 i rc result=promoted
  echo "Promoting $STS-$c"
  Q_RESULT=""
  QUERY_TIMEOUT=$PROMOTION_TIMEOUT qx "$(host "$c")" "ALTER AVAILABILITY GROUP [$AG] FAILOVER"; rc=$?
  case $rc in 0) ;; 124) result=no_answer ;; *) result=$(m_failure) ;; esac
  # TRIGGER: handover (the primary stopping); else a failover (no primary).
  metric c promotions_total 1 replica="$STS-$c" trigger="${TRIGGER:-failover}" result="$result"
  if [[ $rc -eq 124 ]]; then
    echo "promoting $STS-$c got no answer in time: it may still happen; no other replica is promoted until its role has been read"
    PENDING_PROMOTION=$c; PENDING_AT=$(now_s); PENDING_RESTARTED=""
    PENDING_POD=$(pod_identity "$c") || PENDING_POD=""
    return 2
  fi
  if [[ $rc -ne 0 ]]; then
    echo "promoting $STS-$c failed ($result)"
    [[ "$result" = refused ]] && return 1
    return 3
  fi
  for i in $(pods); do
    [[ "$i" = "$c" ]] && continue
    [[ "$(getlabel "$STS-$i" "$LABEL")" = primary ]] && label "$STS-$i" unknown
  done
  label "$STS-$c" primary
  NO_PRIMARY_SINCE=""
}

# A promotion that got no answer (promote's 2): the FAILOVER may still run, on a frozen server when it thaws, so no
# other replica is promoted (promote_any, the handover) while it is pending. PENDING_PROMOTION: the replica's ordinal;
# PENDING_AT: when; PENDING_POD: its pod's identity then (pod_identity); PENDING_RESTARTED: its pod was restarted for it.
PENDING_PROMOTION=""
PENDING_AT=""
PENDING_POD=""
PENDING_RESTARTED=""
# Replica $1's pod as "uid|restarts" (its containers' restart counts added up), which changes when its SQL Server
# restarts; 1: the pod is gone (404); 2: it can't be read.
pod_identity() {
  local json n total=0 rc
  json=$(api_call GET "$STS-$1"); rc=$?
  [[ $rc -eq 0 ]] || return $rc
  json=$(flat <<< "$json")
  for n in $(grep -o '"restartCount": *[0-9]*' <<< "$json" | grep -o '[0-9]*$'); do total=$((total + n)); done
  # The pod's own uid comes first (metadata before its ownerReferences').
  echo "$(jstr uid <<< "$json")|$total"
}
# Settles a pending promotion, given its replica's role this pass ($1: empty when it wasn't read). PRIMARY or
# SECONDARY: settled. Its SQL Server restarted, or its pod gone or made again: the statement died with it, settled.
# Otherwise still pending; and so it can't hold off every promotion for ever (a frozen replica that never thaws), once
# it has had no role for PENDING_RESTART_AFTER seconds (300) more its pod is deleted, once (30 s grace period): that
# ends the statement, and the pod the StatefulSet makes settles it. Only that replica's pod, and never one already
# being deleted.
pending_promotion() {
  local c=$PENDING_PROMOTION role=$1 id rc json now after=${PENDING_RESTART_AFTER:-300}
  [[ -n "$c" ]] || return 0
  if [[ "$role" = PRIMARY || "$role" = SECONDARY ]]; then
    echo "$STS-$c's role is $role: its promotion is settled"
    metric c pending_promotions_settled_total 1 outcome="${role,,}"
    PENDING_PROMOTION=""; return 0
  fi
  id=$(pod_identity "$c"); rc=$?
  if [[ $rc -eq 1 ]]; then
    echo "$STS-$c's pod is gone: its promotion can't happen any more"
    metric c pending_promotions_settled_total 1 outcome=pod_gone
    PENDING_PROMOTION=""; return 0
  fi
  if [[ $rc -eq 0 ]]; then
    if [[ -n "$PENDING_POD" && "$id" != "$PENDING_POD" ]]; then
      echo "$STS-$c's SQL Server restarted: its promotion can't happen any more"
      metric c pending_promotions_settled_total 1 outcome=restarted
      PENDING_PROMOTION=""; return 0
    fi
    PENDING_POD=${PENDING_POD:-$id}
  fi
  now=$(now_s)
  echo "$STS-$c's promotion got no answer and its role isn't known yet; no other replica is promoted until it is${PENDING_RESTARTED:+ (its pod was deleted for it: if that never finishes, a node lost, force-delete the pod)}"
  [[ $rc -eq 0 && -z "$PENDING_RESTARTED" ]] && ((now - PENDING_AT >= after)) || return 0
  json=$(api_call GET "$STS-$c" | flat)
  grep -q '"phase": *"Running"' <<< "$json" || return 0
  grep -q '"deletionTimestamp"' <<< "$json" && return 0
  echo "Restarting $STS-$c: no role for $((now - PENDING_AT))s after its promotion got no answer, which may still happen while it runs"
  # 30 s: a replica with no role has nothing to hand over, and no replica can be promoted until its pod is gone. Its
  # preStop goes straight to SHUTDOWN if the server answers; if it can't be asked, the preStop keeps waiting and is
  # cut off at 30 s, and a server that ignores SIGTERM is killed at about 32 s.
  api_call DELETE "$STS-$c" --header="Content-Type: application/json" --body-data='{"kind":"DeleteOptions","apiVersion":"v1","gracePeriodSeconds":30}' >/dev/null; rc=$?
  m_deleted "$STS-$c" pending_promotion $rc
  if [[ $rc -eq 2 ]]; then echo "restarting $STS-$c failed; trying again next pass"; return 0; fi
  PENDING_RESTARTED=1
}

# Adds the primary's ($1) databases that aren't in the group yet. Each first takes a full backup (to NUL), which reads
# the whole database and can take hours, so it runs in the background: the loop goes on (a primary frozen meanwhile is
# still failed over), and a pass while it runs doesn't start it again. Its own limit, ADD_DATABASE_TIMEOUT seconds
# (6 h); running out of it is no sign of a sick primary, so it isn't counted (FAIL_LOG). One that ends unfinished
# (stopped, refused, the primary changed) is started again by a later pass; each step is safe to repeat.
declare -gA ADDING=()
add_databases() {
  local ph=$1 db
  for db in $(q "$ph" "SELECT name FROM sys.databases WHERE database_id > 4 AND state = 0 AND is_read_only = 0 AND name NOT IN (SELECT database_name FROM sys.availability_databases_cluster)"); do
    if [[ -n "${ADDING[$db]:-}" ]] && kill -0 "${ADDING[$db]}" 2>/dev/null; then continue; fi
    echo "Adding $db"
    (FAIL_LOG="" QUERY_TIMEOUT=${ADD_DATABASE_TIMEOUT:-21600} STEP="adding $db" OP=add_database q "$ph" "ALTER DATABASE [$db] SET RECOVERY FULL; BACKUP DATABASE [$db] TO DISK = N'NUL'; ALTER AVAILABILITY GROUP [$AG] ADD DATABASE [$db]" >/dev/null
      metric c group_changes_total 1 action=add_database result="$(m_ok $?)") &
    ADDING[$db]=$!
  done
}

# Lets the replica at host $1 take databases by automatic seeding, when it needs to: just joined ($2), or lacking one
# of the group's. Not every pass: each grant starts a seeding operation on the primary, thousands a day.
grant_seeding() {
  local missing=0
  [[ -n "$2" ]] || missing=$(q "$1" "SELECT COUNT(*) FROM sys.availability_databases_cluster c WHERE NOT EXISTS (SELECT 1 FROM sys.dm_hadr_database_replica_states s WHERE s.is_local = 1 AND s.group_database_id = c.group_database_id)")
  [[ -n "$2" || "$missing" =~ ^[1-9] ]] || return 0
  q "$1" "ALTER AVAILABILITY GROUP [$AG] GRANT CREATE ANY DATABASE" >/dev/null
  metric c group_changes_total 1 action=grant_seeding result="$(m_ok $?)"
}


# As Microsoft's Pacemaker agent for availability groups (mssql-server-ha) does, around a promotion:
# - after it, every other member takes its copy of the group offline and comes back as a secondary (the agent's
#   post-promote OFFLINE, then its monitor's SET (ROLE = SECONDARY) on a RESOLVING replica), which rebuilds its sessions
#   toward the new primary. Left alone, a witness kept calling the old primary every 30 s for days, and memory outside
#   the engine grew on it and on the replica it called until SQL Server ran out (error 701);
# - on every pass, a member that is RESOLVING while there is a primary (a restarted old primary) is set to SECONDARY;
# - only a replica whose copy of the group's configuration is the newest is promoted (config_newest);
# - REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT is kept at the agent's value (keep_rsstc).
# OFFLINE and SET (ROLE = SECONDARY) go without the cluster-manager session context, as the agent sends them (it sets
# external_cluster for FAILOVER only). When the controller starts it doesn't know whether a promotion went by
# unnoticed, so it resets the witness, which holds no data. Members are reset as they answer; one that fails is tried
# again on the next pass. Only with automatic failover (CLUSTER_TYPE = EXTERNAL), where the controller is the cluster
# manager.
LAST_PRIMARY=""
declare -gA RESET_TODO=()
member_host() { if [[ "$1" = "${WITNESS:-}" ]]; then whost; else host "${1##*-}"; fi; }
role_of_host() { QUERY_TIMEOUT=15 q "$1" "SELECT ISNULL((SELECT r.role_desc FROM sys.dm_hadr_availability_replica_states r JOIN sys.availability_groups g ON g.group_id = r.group_id WHERE r.is_local = 1 AND g.name = '$AG'), 'NONE')"; }
# SET (ROLE = SECONDARY) on member $2 (host $1). 41104 (the agent's "failover failed", a role change already under
# way) is no failure.
member_rejoin() {
  local errf rc
  errf=$(mktemp)
  echo "Setting $2 to SECONDARY"
  QUERY_TIMEOUT=60 q "$1" "ALTER AVAILABILITY GROUP [$AG] SET (ROLE = SECONDARY)" >/dev/null 2>"$errf"; rc=$?
  if [[ $rc -ne 0 ]] && grep -q 'Msg 41104,' "$errf"; then rc=0; fi
  [[ $rc -eq 0 ]] || cat "$errf" >&2
  rm -f "$errf"
  metric c member_role_changes_total 1 replica="$2" action=secondary result="$(m_ok $rc)"
  return $rc
}
# Member $2 (host $1): OFFLINE; then SECONDARY right away if it is RESOLVING already, else on a later pass
# (after_promotion sets a RESOLVING member to SECONDARY), as the agent splits it between post-promote and monitor. No
# waiting here, so a slow server never holds up the loop.
member_reset() {
  local rc
  echo "Resetting $2: its copy of the group offline, then secondary, so its sessions go to the current primary"
  QUERY_TIMEOUT=30 q "$1" "ALTER AVAILABILITY GROUP [$AG] OFFLINE" >/dev/null; rc=$?
  metric c member_role_changes_total 1 replica="$2" action=offline result="$(m_ok $rc)"
  [[ $rc -eq 0 ]] || return 1
  [[ "$(role_of_host "$1" 2>/dev/null)" = RESOLVING ]] && { member_rejoin "$1" "$2" || true; }
  return 0
}
# AUTO, the primary known ($1), whether the witness answers ($2), the replicas that answer (the rest).
after_promotion() {
  local p=$1 wup=$2 i name h role members=()
  shift 2
  [[ "$AUTO" = 1 ]] || return 0
  if [[ "$p" != "$LAST_PRIMARY" ]]; then
    if [[ -z "$LAST_PRIMARY" ]]; then
      [[ -n "${WITNESS:-}" ]] && RESET_TODO[$WITNESS]=1
    else
      echo "$STS-$p is the new primary: resetting the other members"
      for i in $(pods); do [[ "$i" = "$p" ]] || RESET_TODO[$STS-$i]=1; done
      [[ -n "${WITNESS:-}" ]] && RESET_TODO[$WITNESS]=1
    fi
    LAST_PRIMARY=$p
  fi
  for i in "$@"; do [[ "$i" = "$p" ]] || members+=("$STS-$i"); done
  [[ -n "$wup" && -n "${WITNESS:-}" ]] && members+=("$WITNESS")
  for name in "${members[@]}"; do
    h=$(member_host "$name")
    if [[ -n "${RESET_TODO[$name]:-}" ]]; then
      member_reset "$h" "$name" && unset "RESET_TODO[$name]"
      continue
    fi
    role=$(role_of_host "$h") || continue
    [[ "$role" = RESOLVING ]] && { member_rejoin "$h" "$name" || true; }
  done
  return 0
}

# The group's configuration version on host $1 (sys.availability_groups.sequence_number), or 1.
seq_of() {
  local s
  s=$(QUERY_TIMEOUT=15 q "$1" "SELECT sequence_number FROM sys.availability_groups WHERE name = '$AG'") || return 1
  [[ "$s" =~ ^[0-9]+$ ]] || return 1
  echo "$s"
}
# Whether replica $1 may be promoted, the replicas that answer the rest ($2...), as the agent decides it: its copy of
# the group's configuration is the newest any voter reports, and not 0, and a majority of the voters (the synchronous
# replicas and the witness: floor(n / 2) + 1) reported theirs. A replica a failover went past doesn't know it was
# left behind; SQL Server can accept its FAILOVER all the same. 1, saying why, if not.
config_newest() {
  local c=$1 i s n need count=0 max=0 mine=""
  shift
  n=$((REPLICAS + (${#WITNESS} > 0)))
  for i in "$@"; do
    s=$(seq_of "$(host "$i")") || continue
    count=$((count + 1)); ((s > max)) && max=$s
    [[ "$i" = "$c" ]] && mine=$s
  done
  if [[ -n "${WITNESS:-}" ]] && s=$(seq_of "$(whost)"); then count=$((count + 1)); ((s > max)) && max=$s; fi
  need=$((n / 2 + 1))
  if ((count < need)); then echo "only $count of the $n voters reported their configuration version (it needs $need)"; return 1; fi
  if [[ -z "$mine" || "$mine" -eq 0 ]]; then echo "$STS-$c's configuration version is ${mine:-unknown}"; return 1; fi
  if ((mine < max)); then echo "$STS-$c's configuration version $mine is behind the newest ($max)"; return 1; fi
  return 0
}

# REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT for $1 synchronous replicas, as the agent works it out: a majority less
# the primary as it rounds it (half the replicas, rounded down), but 0 for two (one secondary down mustn't stop the
# primary's writes).
rsstc_for() { if (($1 == 2)); then echo 0; else echo $(($1 / 2)); fi; }
# On the primary (host $1), set only when it differs, as the agent does on every monitor.
keep_rsstc() {
  local want
  want=$(rsstc_for "$REPLICAS")
  QUERY_TIMEOUT=30 q "$1" "IF NOT EXISTS (SELECT 1 FROM sys.availability_groups WHERE name = '$AG' AND required_synchronized_secondaries_to_commit = $want) ALTER AVAILABILITY GROUP [$AG] SET (REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT = $want)" >/dev/null || true
}

# AUTO, no primary: promotes one of the up replicas ($@), the first of candidates that SQL Server accepts. Never a pod being
# deleted (a sick one still answers for its grace period). A promotion with no answer may still happen: no other is
# tried after it, or two could end up primary.
promote_any() {
  local o rc live=() tried="" failed="" stale="" why=""
  if [[ -n "$PENDING_PROMOTION" ]]; then
    echo "not promoting any replica: $STS-$PENDING_PROMOTION's promotion got no answer and may still happen"
    metric c promotions_blocked_total 1 reason=pending_promotion
    return 1
  fi
  for o in "$@"; do terminating "$STS-$o" || live+=("$o"); done
  for o in $(candidates "${live[@]}"); do
    if ! why=$(config_newest "$o" "$@"); then
      echo "not promoting $STS-$o: $why"
      stale=1
      continue
    fi
    promote "$o"; rc=$?
    [[ $rc -eq 0 ]] && return 0
    if [[ $rc -eq 2 ]]; then
      echo "not trying another replica while $STS-$o's promotion is unknown; the next pass reads the roles"
      return 1
    fi
    tried=1
    [[ $rc -eq 3 ]] && failed=1
  done
  # Blocked: no candidate (no_safe_replica); each one SQL Server refused (refused); or one at least it couldn't be
  # asked (failed: a connection error, out of memory, a kill).
  local reason=no_safe_replica
  if [[ -z "$tried" && -n "$stale" ]]; then
    reason=stale_configuration
    stuck_message "no candidate has the newest group configuration (above)"
  elif [[ -n "$failed" ]]; then
    reason=failed
    stuck_message "the promotion failed (the errors above say why)"
  elif [[ -n "$tried" ]]; then
    reason=refused
    stuck_message "SQL Server refused the promotion (the error above says why)"
  else
    stuck_message
  fi
  metric c promotions_blocked_total 1 reason="$reason"
  return 1
}

# A sick primary (AUTO, no primary seen; $1: this episode just began; then the replicas that answer): one that keeps dropping out, or stays silent,
# and would otherwise never be restarted (SQL Server out of memory keeps running). The pod labeled primary is deleted
# when it has dropped out SICK_STRIKES (3) times within SICK_WINDOW (an hour), the last of them within SICK_RECENT
# (five minutes: time for the standby to reconnect, not an hour of health since), and a standby that isn't shutting
# down was last seen synchronized; or when it has not answered, every other replica answering, for SICK_AFTER
# (afterSeconds + 270 s).
# One that answers is left to promotion: deleting it would lose the label saying it has every commit. At most once in
# SICK_INTERVAL (an hour).
SICK_POD=""
SICK_TIMES=()
SICK_ACTED_AT=""
sick_primary() {
  local i t new=$1 pod="" standby="" why="" json now recent=() answering; shift
  answering=" $* "
  local strikes=${SICK_STRIKES:-3} window=${SICK_WINDOW:-3600} last=${SICK_RECENT:-300} after=${SICK_AFTER:-$((${AFTER:-30} + 270))} interval=${SICK_INTERVAL:-3600}
  for i in $(pods); do [[ "$(getlabel "$STS-$i" "$LABEL")" = primary ]] && pod=$STS-$i; done
  [[ -n "$pod" ]] || return 1
  now=$(now_s)
  [[ "$pod" = "$SICK_POD" ]] || { SICK_POD=$pod; SICK_TIMES=(); }
  for t in "${SICK_TIMES[@]}"; do ((now - t < window)) && recent+=("$t"); done
  # One episode, however many queries it failed.
  # Logged: the drill (tests/mssql-ag-drill) drops the primary again once a drop is counted.
  if [[ -n "$new" ]] && { [[ ${#recent[@]} -eq 0 ]] || ((now - recent[-1] >= 30)); }; then
    recent+=("$now")
    echo "$pod, the primary, dropped out: ${#recent[@]} of $strikes within ${window}s"
    metric c primary_drops_total 1 pod="$pod"
  fi
  SICK_TIMES=("${recent[@]}")
  for i in $(pods); do
    # A terminating standby still answers, labeled synchronized, but can't take over.
    [[ "$STS-$i" != "$pod" && "$(getlabel "$STS-$i" "$SYNC_LABEL")" = true ]] && ! terminating "$STS-$i" && standby=1
  done
  local reason=sick_primary_drops
  if [[ ${#recent[@]} -ge $strikes && -n "$standby" ]] && ((now - recent[-1] < last)); then
    why="it dropped out ${#recent[@]} times within ${window}s"
  elif [[ -n "$NO_PRIMARY_SINCE" ]] && ((now - NO_PRIMARY_SINCE >= after)) && [[ "$answering" != *" ${pod##*-} "* && $# -eq $((REPLICAS - 1)) ]]; then
    why="not answering, no primary for $((now - NO_PRIMARY_SINCE))s"
    reason=sick_primary_silent
  else
    return 1
  fi
  [[ -n "$SICK_ACTED_AT" ]] && ((now - SICK_ACTED_AT < interval)) && return 1
  json=$(api_call GET "$pod" | flat)
  grep -q '"phase": *"Running"' <<< "$json" || return 1
  grep -q '"deletionTimestamp"' <<< "$json" && return 1
  echo "Restarting $pod, the primary: $why"
  # Dropping out (a standby synchronized): the pod's own grace period (terminationGracePeriodSeconds, 120 s by
  # default), as its preStop waits up to half of it for the hand-over, then shuts SQL Server down; a shorter one
  # would cut that off. Silent: 30 s. There is no primary, so no hand-over; against a server that can't be asked the
  # preStop keeps waiting and is cut off at 30 s, and a server that ignores SIGTERM (frozen, stuck on I/O) is then
  # killed at about 32 s, not after the pod's 120 s while the group has no primary.
  local body='{"kind":"DeleteOptions","apiVersion":"v1"}'
  [[ "$reason" = sick_primary_silent ]] && body='{"kind":"DeleteOptions","apiVersion":"v1","gracePeriodSeconds":30}'
  api_call DELETE "$pod" --header="Content-Type: application/json" --body-data="$body" >/dev/null
  local rc=$?
  m_deleted "$pod" "$reason" $rc
  [[ $rc -eq 2 ]] && { echo "restarting $pod failed; trying again next pass"; return 1; }
  SICK_ACTED_AT=$now
  SICK_TIMES=()
  return 0
}

# The synchronized labels (SYNC_LABEL, AUTO): which replicas may be promoted when the primary is lost.
# sync_label <ordinal> <true|false>: the label set, its value kept for the metric (SYNC_SEEN), and the metric.
declare -gA SYNC_SEEN=()
SYNC_READ_AT=""
SYNC_CANDIDATE=""
sync_label() {
  setlabel "$STS-$1" "$SYNC_LABEL" "$2"
  SYNC_SEEN[$1]=$2
  metric p replica_synchronized "$([[ "$2" = true ]] && echo 1 || echo 0)" replica="$STS-$1"
}
# read_synchronization <primary's host> <primary's ordinal> <the up replicas...>: labels each up secondary
# synchronized when the primary says it is connected with every database SYNCHRONIZED, else not; SYNC_CANDIDATE: the
# first synchronized one (for a hand-over), and SYNC_READ_AT: when they were last read.
# Its query failing (no answer, a connection error, an error: any failure) is no answer, so not "none synchronized":
# read that way, a primary that froze as it was asked left its synchronized standby labeled unsynchronized, and with
# the primary gone no replica could be promoted (the drill, 2026-12-12). The labels stay as the last answer left them
# for SYNC_GRACE seconds (300) after it; past that, or when this controller never read them (its age unknown), they
# are unknown, so not synchronized: a standby that has fallen behind meanwhile is never promoted on an old label.
# The grace has only to cover a pass that stalls on the primary before its question: the interval, and queries before
# it that wait out their limits (two of 60 s after the roles are read). It doesn't run while there is no primary: a
# pass without one never reaches this, so a primary lost for afterSeconds is failed over on the labels its last pass
# left, whatever the grace. Returns 1 when they couldn't be read.
read_synchronization() {
  local ph=$1 primary=$2 rows name bad i sync now age grace=${SYNC_GRACE:-300}; shift 2
  local -A notSync=()
  SYNC_CANDIDATE=""
  now=$(now_s)
  if rows=$(q "$ph" "SELECT CONCAT(ar.replica_server_name, '|', SUM(CASE WHEN ars.connected_state = 1 AND (drs.database_id IS NULL OR drs.synchronization_state = 2) THEN 0 ELSE 1 END)) FROM sys.availability_replicas ar JOIN sys.availability_groups g ON g.group_id = ar.group_id LEFT JOIN sys.dm_hadr_availability_replica_states ars ON ars.replica_id = ar.replica_id LEFT JOIN sys.dm_hadr_database_replica_states drs ON drs.replica_id = ar.replica_id WHERE g.name = '$AG' AND ar.availability_mode <> 4 GROUP BY ar.replica_server_name"); then
    SYNC_READ_AT=$now
    while IFS='|' read -r name bad; do
      [[ -n "$name" ]] && notSync[$name]=$bad
    done <<< "$rows"
    for i in "$@"; do
      [[ "$i" = "$primary" ]] && continue
      if [[ "${notSync[$STS-$i]:-1}" = 0 ]]; then sync=true; SYNC_CANDIDATE=${SYNC_CANDIDATE:-$i}; else sync=false; fi
      sync_label "$i" "$sync"
    done
    return 0
  fi
  if [[ -n "$SYNC_READ_AT" ]] && age=$((now - SYNC_READ_AT)) && ((age <= grace)); then
    echo "which standbys are synchronized can't be read on $STS-$primary; their labels stay as read ${age}s ago (for up to ${grace}s)"
    for i in "$@"; do
      [[ "$i" = "$primary" ]] && continue
      # The metric from the value this controller set; one it didn't (set before it started) read once.
      [[ -n "${SYNC_SEEN[$i]:-}" ]] || SYNC_SEEN[$i]=$(getlabel "$STS-$i" "$SYNC_LABEL")
      metric p replica_synchronized "$([[ "${SYNC_SEEN[$i]}" = true ]] && echo 1 || echo 0)" replica="$STS-$i"
    done
  else
    if [[ -n "$SYNC_READ_AT" ]]; then
      echo "which standbys are synchronized can't be read on $STS-$primary, and was not read for ${age}s (more than ${grace}s): labeled not synchronized"
    else
      echo "which standbys are synchronized can't be read on $STS-$primary, and was not read since the controller started: labeled not synchronized"
    fi
    for i in "$@"; do
      [[ "$i" = "$primary" ]] || sync_label "$i" false
    done
  fi
  return 1
}

# Failed queries are logged by host (FAIL_LOG) during a pass. A pause that begins after the up check stalls the pass in
# its own timeouts, so a sick primary is never seen missing: a pass in which the primary's queries failed counts as an
# episode, and so many in an hour restart it (sick_primary).
# With that many, later passes ask again without trouble of their own: a drop that begins mid-pass is counted by a pass
# that has just labeled the reconnecting standby unsynchronized, so the restart waits until one is synchronized.
# A restart ends the group's health for the pass (HEALTHY): the pod still answers while it stops, and rebuilds must
# not take a standby out then.
FAIL_LOG=${FAIL_LOG-/tmp/ag-failed-hosts}
note_trouble() {
  local i pod="" h="" strikes=${SICK_STRIKES:-3}
  [[ "$AUTO" = 1 ]] || return 0
  [[ -s "${FAIL_LOG:-}" ]] || ((${#SICK_TIMES[@]} >= strikes)) || return 0
  for i in $(pods); do
    [[ "$(getlabel "$STS-$i" "$LABEL")" = primary ]] && { pod=$STS-$i; h=$(host "$i"); }
  done
  # sick_primary forgets the strikes when another pod is primary, and lets old ones expire.
  if [[ -n "$pod" ]]; then
    if [[ -s "${FAIL_LOG:-}" ]] && grep -qxF "$h" "$FAIL_LOG"; then
      sick_primary 1 && HEALTHY=""
    else
      sick_primary "" && HEALTHY=""
    fi
  fi
  [[ -n "${FAIL_LOG:-}" ]] && : > "$FAIL_LOG"
  return 0
}
reconcile() {
  [[ -n "${FAIL_LOG:-}" ]] && : > "$FAIL_LOG"
  reconcile_pass
  note_trouble
}
# One pass: the reconcile, then rebuilds; the metrics written at its start and its end.
pass() {
  HEALTHY=""; UP=(); WUP=""
  metrics_pass_start
  reconcile
  # A pass the reconcile got through ends at rebuilds (passes_total) until they have done what was due; one it stopped
  # in keeps that stage.
  if [[ "$M_STAGE" = complete ]]; then
    stage rebuilds
    rebuilds && stage complete
  else
    rebuilds
  fi
  metrics_pass_end
}

# Its stages (stage): where a pass ended (passes_total), and the step (op) of the queries it makes itself.
reconcile_pass() {
  local i h db up=()
  stage probe
  for i in $(pods); do
    h=$(host "$i")
    if QUERY_TIMEOUT=15 q "$h" "SELECT 1" >/dev/null; then up+=("$i"); metric p replica_up 1 replica="$STS-$i"
    else metric p replica_up 0 replica="$STS-$i"; fi
  done
  # With none up nothing can be done, so the time without a primary starts over.
  [[ ${#up[@]} -eq 0 ]] && { NO_PRIMARY_SINCE=""; echo "no SQL Server is up"; stage no_server_up; return; }
  # wprobe: the witness answers a query (10 s at most); wup: and its endpoint is set up (below).
  local wup="" wprobe=""
  if [[ "$AUTO" = 1 ]] && QUERY_TIMEOUT=10 q "$(whost)" "SELECT 1" >/dev/null; then wup=1; wprobe=1; fi
  [[ "$AUTO" = 1 ]] && metric p replica_up "${wprobe:-0}" replica="$WITNESS"
  stage certificate

  # Certificate: made once, then copied to every replica; it authenticates the mirroring endpoints.
  # Made only when every replica answered and said it has none: one whose query failed, or that didn't answer at all,
  # may have it, and a second certificate would lock the endpoints out of each other.
  local src="" nocert="" n
  for i in "${up[@]}"; do
    n=$(q "$(host "$i")" "SELECT COUNT(*) FROM sys.certificates WHERE name = 'ag_cert'") || { nocert=unknown; continue; }
    [[ "$n" = 1 ]] && { src=$i; break; }
    [[ "$n" = 0 ]] || nocert=unknown
  done
  if [[ -z "$src" ]]; then
    [[ -z "$nocert" ]] || { echo "the certificate can't be seen on every replica that answers; not making it"; return; }
    # Nor while a replica doesn't answer: it may hold the only one (the others rebuilt). A first deploy waits for all.
    [[ ${#up[@]} -eq $REPLICAS ]] || { echo "no replica that answers has the certificate, and not every replica answers (one that doesn't may have it); not making it"; return; }
    [[ "${up[0]}" = 0 ]] || { echo "waiting for $STS-0 to make the certificate"; return; }
    q "$(host 0)" "IF NOT EXISTS (SELECT 1 FROM sys.symmetric_keys WHERE name = '##MS_DatabaseMasterKey##') CREATE MASTER KEY ENCRYPTION BY PASSWORD = '$PW_SQL'; CREATE CERTIFICATE ag_cert WITH SUBJECT = 'availability group', EXPIRY_DATE = '2099-01-01'"
    local rc=$?
    metric c group_changes_total 1 action=create_certificate result="$(m_ok $rc)"
    [[ $rc -eq 0 ]] || return
    src=0
  fi
  for i in "${up[@]}"; do
    # One that fails (a sick server) must not end the pass before the failover steps.
    endpoint "$(host "$src")" "$(host "$i")" ALL || true
  done
  # The witness holds no databases (Express): its endpoint is a witness's.
  if [[ -n "$wup" ]]; then QUERY_TIMEOUT=30 endpoint "$(host "$src")" "$(whost)" WITNESS || wup=""; fi

  # The group: created on the first replica, joined by the others.
  stage group
  local replicas="" exists="" unknown="" n
  for i in $(pods); do
    replicas="$replicas${replicas:+, }$(replica_spec "$i")"
  done
  for i in "${up[@]}"; do
    n=$(q "$(host "$i")" "SELECT COUNT(*) FROM sys.availability_groups WHERE name = '$AG'") || { unknown=1; continue; }
    case "$n" in 1) exists=1 ;; 0) ;; *) unknown=1 ;; esac
  done
  if [[ -z "$exists" ]]; then
    # Made only when every replica that answered said it has none: one whose query failed may be the primary.
    [[ -z "$unknown" ]] || { echo "the group can't be seen on every replica that answers; not making it"; return; }
    [[ "${up[0]}" = 0 ]] || return
    q "$(host 0)" "CREATE AVAILABILITY GROUP [$AG] WITH (CLUSTER_TYPE = $CT) FOR REPLICA ON $replicas"
    local rc=$?
    metric c group_changes_total 1 action=create_group result="$(m_ok $rc)"
    [[ $rc -eq 0 ]] || return
  fi
  for i in "${up[@]}"; do
    h=$(host "$i")
    local joined=""
    # One that doesn't answer (a primary pausing) is asked again next pass, not told to join a group it may be in.
    n=$(q "$h" "SELECT COUNT(*) FROM sys.availability_groups WHERE name = '$AG'") || continue
    if [[ "$n" = 0 ]]; then
      q "$h" "ALTER AVAILABILITY GROUP [$AG] JOIN WITH (CLUSTER_TYPE = $CT)"
      local rc=$?
      metric c group_changes_total 1 action=join result="$(m_ok $rc)"
      [[ $rc -eq 0 ]] || continue
      joined=1
    fi
    grant_seeding "$h" "$joined"
  done
  if [[ "$AUTO" = 1 ]]; then
    # The type is fixed when the group is made: one made before automatic failover was on stays manual.
    local ct
    ct=$(q "$(host "${up[0]}")" "SELECT cluster_type_desc FROM sys.availability_groups WHERE name = '$AG'")
    if [[ -n "$ct" && "${ct^^}" != "$CT" ]]; then
      echo "the group's cluster type is $ct, not $CT: automatic failover needs the group made again (see the chart's README)"
      return
    fi
  fi

  # Roles, and the label the Services select on.
  stage roles
  local primary="" role seq primaries=()
  declare -A roleOf seqOf
  for i in "${up[@]}"; do
    role=$(QUERY_TIMEOUT=30 q "$(host "$i")" "SELECT role_desc FROM sys.dm_hadr_availability_replica_states WHERE is_local = 1")
    roleOf[$i]=$role
    metric p replica_role 1 replica="$STS-$i" role="${role,,}"
    if [[ "$role" = PRIMARY ]]; then primary=$i; primaries+=("$i"); fi
  done
  metric p primaries ${#primaries[@]}
  # A promotion an earlier pass got no answer to: settled by its replica's role, else still pending.
  if [[ "$AUTO" = 1 && -n "$PENDING_PROMOTION" ]]; then pending_promotion "${roleOf[$PENDING_PROMOTION]:-}"; fi
  if [[ ${#primaries[@]} -gt 1 ]]; then
    # Two replicas claiming PRIMARY: a forced failover while the old primary was up (by hand), or (AUTO) an old
    # primary cut off while another was promoted. The newer configuration has the higher sequence number; the old
    # primary can't commit without a majority, and restarted it rejoins as a secondary.
    local best="" bestSeq=-1 tie=""
    for i in "${primaries[@]}"; do
      seq=$(q "$(host "$i")" "SELECT sequence_number FROM sys.availability_groups WHERE name = '$AG'") || seq=""
      # One that can't be read may be the newer: nothing is restarted on a guess. Manual mode never restarts, so it
      # needs no number: both are labeled conflict below all the same.
      if [[ ! "$seq" =~ ^[0-9]+$ ]]; then
        if [[ "$AUTO" = 1 ]]; then
          echo "${#primaries[@]} primaries, and the sequence number of $STS-$i can't be read; asking again next pass"
          metric c split_brains_total 1 action=waiting
          stage split_brain
          return
        fi
        continue
      fi
      seqOf[$i]=$seq
      if [[ "${seqOf[$i]}" -gt "$bestSeq" ]]; then best=$i; bestSeq=${seqOf[$i]}; tie=""
      elif [[ "${seqOf[$i]}" -eq "$bestSeq" ]]; then tie=1; fi
    done
    if [[ "$AUTO" != 1 || -n "$tie" ]]; then
      echo "split brain: ${#primaries[@]} primaries; demote all but one with ALTER AVAILABILITY GROUP [$AG] SET (ROLE = SECONDARY)"
      for i in "${up[@]}"; do label "$STS-$i" conflict; done
      metric c split_brains_total 1 action=labeled_conflict
      stage split_brain
      return
    fi
    metric c split_brains_total 1 action=restarted_old
    for i in "${primaries[@]}"; do
      [[ "$i" = "$best" ]] && continue
      roleOf[$i]=RESOLVING
      terminating "$STS-$i" && continue
      echo "Restarting $STS-$i: an old primary (sequence ${seqOf[$i]}; $STS-$best has $bestSeq)"
      label "$STS-$i" unknown
      sync_label "$i" false
      # A short grace period: its preStop would otherwise wait for a handover that never comes (it still sees
      # itself as primary). What it has that the others don't was never committed, so a crash recovery loses nothing.
      api_call DELETE "$STS-$i" --header="Content-Type: application/json" --body-data='{"kind":"DeleteOptions","apiVersion":"v1","gracePeriodSeconds":10}' >/dev/null
      m_deleted "$STS-$i" old_primary $?
    done
    primary=$best
  fi
  local l
  for i in "${up[@]}"; do
    l=$(role_label "${roleOf[$i]}")
    [[ -n "$l" ]] && label "$STS-$i" "$l"
  done

  if [[ "$AUTO" = 1 ]]; then
    # A replica that isn't up hasn't got the latest commits, as far as anyone can tell.
    for i in $(pods); do
      [[ " ${up[*]} " = *" $i "* ]] || sync_label "$i" false 2>/dev/null
    done
    if [[ -z "$primary" ]]; then
      stage failover
      local now new=""; now=$(now_s)
      [[ -z "$NO_PRIMARY_SINCE" ]] && new=1
      NO_PRIMARY_SINCE=${NO_PRIMARY_SINCE:-$now}
      sick_primary "$new" "${up[@]}" && return
      if [[ $((now - NO_PRIMARY_SINCE)) -lt "$AFTER" ]]; then
        echo "no primary for $((now - NO_PRIMARY_SINCE))s; failing over after ${AFTER}s"
        return
      fi
      [[ -z "$wup" ]] && echo "the witness is down: a promotion needs it unless every replica is up"
      if ! promote_any "${up[@]}"; then
        # No promotion: if it lacks the witness's vote, a witness that doesn't answer on a Running pod is restarted.
        witness_recovery "" "$wprobe"
      fi
      return
    fi
    NO_PRIMARY_SINCE=""
  fi
  [[ -z "$primary" ]] && { echo "no primary"; stage no_primary; return; }
  local ph; ph=$(host "$primary")
  stage membership

  # Scaled up or down: the group's list follows the StatefulSet. A new replica is added once its SQL Server is up
  # (its endpoint exists), and joins on the next pass; a removed one leaves the group, then its data claim goes
  # (remove_replica). Nothing when the listing fails.
  local change arg listing
  if listing=$(q "$ph" "SELECT ar.replica_server_name FROM sys.availability_replicas ar JOIN sys.availability_groups g ON g.group_id = ar.group_id WHERE g.name = '$AG'"); then
    while read -r change arg; do
      case "$change" in
        add) add_member "$arg" ;;
        remove) remove_replica "$arg" || true ;;
        primary)
          echo "the primary $arg is past mssql.availabilityGroup.replicas: fail over to another replica first" ;;
      esac
    done <<< "$(replica_changes "$primary" $listing)"
    sweep_claims $listing
  fi

  stage witness
  if [[ -n "$wup" ]]; then
    # The witness joins once there is a group; adding it needs the primary. Only on an answer that it isn't there: a
    # query that failed says nothing.
    local wn
    if wn=$(q "$ph" "SELECT COUNT(*) FROM sys.availability_replicas ar JOIN sys.availability_groups g ON g.group_id = ar.group_id WHERE g.name = '$AG' AND ar.replica_server_name = N'$WITNESS'") && [[ "$wn" = 0 ]]; then
      echo "Adding the witness $WITNESS"
      qx "$ph" "ALTER AVAILABILITY GROUP [$AG] ADD REPLICA ON N'$WITNESS' WITH (ENDPOINT_URL = N'TCP://$(whost):5022', AVAILABILITY_MODE = CONFIGURATION_ONLY)"
      metric c group_changes_total 1 action=add_witness result="$(m_ok $?)"
    fi
    if wn=$(QUERY_TIMEOUT=30 q "$(whost)" "SELECT COUNT(*) FROM sys.availability_groups WHERE name = '$AG'") && [[ "$wn" = 0 ]]; then
      QUERY_TIMEOUT=30 q "$(whost)" "ALTER AVAILABILITY GROUP [$AG] JOIN WITH (CLUSTER_TYPE = $CT)"
      metric c group_changes_total 1 action=join_witness result="$(m_ok $?)"
    fi
  fi

  if [[ "$AUTO" = 1 ]]; then
    # Which secondaries have every commit, as the primary sees it (read_synchronization). Only those are promoted when
    # the primary is lost.
    stage synchronization
    local c="" unread=""
    sync_label "$primary" true
    read_synchronization "$ph" "$primary" "${up[@]}" || unread=1
    c=$SYNC_CANDIDATE
    # A primary that is shutting down (a drain, an update) hands over first; its preStop waits for this.
    if terminating "$STS-$primary"; then
      stage handover
      if [[ -n "$PENDING_PROMOTION" ]]; then
        echo "$STS-$primary is stopping; not handing over while $STS-$PENDING_PROMOTION's promotion may still happen"
        metric c promotions_blocked_total 1 reason=pending_promotion
      elif [[ -n "$unread" ]]; then
        # No hand-over on a label not read this pass: the next pass asks again.
        echo "$STS-$primary is stopping; not handing over this pass, as which secondaries are synchronized can't be read"
        metric c promotions_blocked_total 1 reason=handover_unread
      elif [[ -n "$c" ]]; then
        echo "$STS-$primary is stopping"
        # No answer (2): promote remembers it, and no other replica is promoted after it.
        TRIGGER=handover promote "$c"
      else
        echo "$STS-$primary is stopping, and no secondary is synchronized to take over"
        metric c promotions_blocked_total 1 reason=handover_no_synchronized
      fi
      return
    fi
  fi

  if [[ "$AUTO" = 1 ]]; then
    stage members
    keep_rsstc "$ph"
    after_promotion "$primary" "$wup" "${up[@]}"
  fi

  # A healthy primary (one not shutting down): rebuilds, after this pass, may go ahead.
  if [[ "${REBUILD:-}" = 1 || "${MAINTENANCE:-}" = 1 ]] && ! terminating "$STS-$primary"; then
    HEALTHY=$primary; UP=("${up[@]}"); WUP=$wup
  fi

  # A secondary's databases stop after a failover until they're resumed.
  stage resume
  for i in "${up[@]}"; do
    [[ "$i" = "$primary" ]] && continue
    for db in $(q "$(host "$i")" "SELECT DB_NAME(database_id) FROM sys.dm_hadr_database_replica_states WHERE is_local = 1 AND is_suspended = 1"); do
      echo "Resuming $db on $STS-$i"
      q "$(host "$i")" "ALTER DATABASE [$db] SET HADR RESUME" >/dev/null
      metric c group_changes_total 1 action=resume_database result="$(m_ok $?)"
    done
  done

  # New databases join the group (add_databases).
  stage add_databases
  add_databases "$ph"

  # SQL logins (and their server roles) live in master, outside the group: copy them, with their SIDs, so a
  # database user still maps to its login after a failover.
  # Fields split on CHAR(31) (unit separator), which no name holds, and rows read whole (names may have spaces).
  stage logins
  local rows roles sid hash policy expiration disabled role member us=$'\x1f'
  rows=$(STEP="reading the primary's logins" q "$ph" "SELECT CONCAT(name, CHAR(31), CONVERT(varchar(max), sid, 1), CHAR(31), CONVERT(varchar(max), password_hash, 1), CHAR(31), CAST(is_policy_checked AS int), CHAR(31), CAST(is_expiration_checked AS int), CHAR(31), CAST(is_disabled AS int)) FROM sys.sql_logins WHERE name NOT LIKE '##%' AND name <> 'sa' AND password_hash IS NOT NULL")
  roles=$(STEP="reading the primary's server roles" q "$ph" "SELECT CONCAT(r.name, CHAR(31), m.name) FROM sys.server_role_members rm JOIN sys.server_principals r ON r.principal_id = rm.role_principal_id JOIN sys.server_principals m ON m.principal_id = rm.member_principal_id WHERE m.type = 'S' AND m.name NOT LIKE '##%' AND m.name <> 'sa'")
  for i in "${up[@]}"; do
    [[ "$i" = "$primary" ]] && continue
    h=$(host "$i")
    while IFS="$us" read -r name sid hash policy expiration disabled; do
      [[ -z "$name" ]] && continue
      STEP="copying login $name" q "$h" "$(login_copy_sql "$name" "$sid" "$hash" "$policy" "$expiration" "$disabled")" >/dev/null
    done <<< "$rows"
    while IFS="$us" read -r role member; do
      [[ -z "$role" ]] && continue
      STEP="adding $member to $role" q "$h" "ALTER SERVER ROLE [${role//]/]]}] ADD MEMBER [${member//]/]]}]" >/dev/null
    done <<< "$roles"
  done

  # A witness stuck on an old primary (after a failover) or no longer answering: re-pointed, else restarted. Last,
  # after the handover, promotion and labels, so a hung witness never holds them up.
  stage witness_recovery
  if [[ "$AUTO" = 1 ]]; then witness_recovery "$ph" "$wprobe"; fi
  stage complete
}

# Sourced (tests/mssql-ag-controller/run.sh): the functions only.
[[ "${BASH_SOURCE[0]}" != "$0" ]] && return 0
metrics_init
while true; do
  pass
  sleep "${INTERVAL:-20}"
done
