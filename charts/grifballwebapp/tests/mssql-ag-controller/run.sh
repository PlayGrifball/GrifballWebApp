#!/bin/bash
# Unit tests of files/mssql-ag-controller.sh's decisions (which replica to promote, which role label a replica gets,
# what it tells a person when it can't promote, which member to rebuild), with SQL Server and the Kubernetes API
# stubbed:
# bash tests/mssql-ag-controller/run.sh
set -u
here=$(cd "$(dirname "$0")" && pwd)
STS=grif-mssql SVC=sqlserver-replicas NAMESPACE=grif-x AG=grif MODE=SYNCHRONOUS_COMMIT
LABEL=grif.playgrifball.com/mssql-role SA_PASSWORD=x REPLICAS=2 AUTO=1
# shellcheck source=../../files/mssql-ag-controller.sh
. "$here/../../files/mssql-ag-controller.sh"
failures=0

# Stubs: pod labels ("<pod>|<key>" -> value) and each replica's log position per database ("<i>" -> "db|lsn" lines).
declare -A LABELS LSNS
getlabel() { echo "${LABELS[$1|$2]:-}"; }
lsns() { [[ "${LSNS[$1]:-}" = fail ]] && return 1; printf '%s' "${LSNS[$1]:-}"; }
named_view() { return 1; }
FAIL_LOG=
reset() { LABELS=(); LSNS=(); REPLICAS=2; AUTO=1; }

check() {
  local name=$1 want=$2 got=$3
  if [[ "$got" == "$want" ]]; then echo "ok: $name"; else echo "FAIL: $name: got '$got', expected '$want'"; failures=$((failures + 1)); fi
}

# --- api: the URL it calls (wget stubbed to print it) ---
check "a pod name: the namespace's pods" https://kubernetes.default.svc/api/v1/namespaces/grif-x/pods/grif-mssql-1 "$(wget() { echo "${*: -1}"; }; api GET grif-mssql-1 2>/dev/null)"
check "a resource/name: in the namespace" https://kubernetes.default.svc/api/v1/namespaces/grif-x/persistentvolumeclaims/x "$(wget() { echo "${*: -1}"; }; api GET persistentvolumeclaims/x 2>/dev/null)"
check "a path from /: cluster-scoped" https://kubernetes.default.svc/api/v1/nodes/node-a "$(wget() { echo "${*: -1}"; }; api GET /nodes/node-a 2>/dev/null)"
# GNU wget waits 900 s for a read and tries 20 times: an API that stops answering would hold a pass for hours.
check "an API call is bounded: one try, 30 s" 1 "$(a=$(wget() { echo "$*"; }; api GET x 2>/dev/null); [[ " $a " == *" --timeout=30 "* && " $a " == *" --tries=1 "* ]] && echo 1)"

# --- pick_candidate: which up replica to promote when none is primary ---
reset; LABELS[grif-mssql-1|$LABEL]=primary; LABELS[grif-mssql-0|$SYNC_LABEL]=true
check "the last primary, back, comes first" 1 "$(pick_candidate 0 1)"

reset; LABELS[grif-mssql-1|$SYNC_LABEL]=true; LABELS[grif-mssql-0|$SYNC_LABEL]=false
check "else a secondary last seen synchronized" 1 "$(pick_candidate 1)"

reset; LABELS[grif-mssql-0|$SYNC_LABEL]=false
check "never one that wasn't synchronized while another replica is down" "" "$(pick_candidate 0)"

reset; LSNS[0]=$'GrifballWebApp|45000000012300001\nHangfire|9000000001000001'; LSNS[1]=$'GrifballWebApp|45000000012800001\nHangfire|9000000001000001'
check "every replica up and no labels (all restarted): the one whose log goes furthest" 1 "$(pick_candidate 0 1)"

reset; LSNS[0]=$'A|100\nB|200'; LSNS[1]=$'A|200\nB|100'
check "no replica ahead in every database: none" "" "$(pick_candidate 0 1)"

reset; LSNS[0]='A|99999999999999999999'; LSNS[1]='A|100000000000000000000'
check "log positions beyond 64 bits compare as numbers" 1 "$(pick_candidate 0 1)"

reset; REPLICAS=3; LSNS[0]='A|100'; LSNS[1]='A|200'
check "no labels and a replica down: none (the down one may be ahead)" "" "$(pick_candidate 0 1)"

reset; LSNS[0]=''; LSNS[1]=''
check "every replica up, no databases yet: the first" 0 "$(pick_candidate 0 1)"

# --- role_label: the label for a replica's role ---
reset; AUTO=0
check "manual: PRIMARY" primary "$(role_label PRIMARY)"
check "manual: SECONDARY" secondary "$(role_label SECONDARY)"
check "manual: RESOLVING is not a secondary" unknown "$(role_label RESOLVING)"
check "manual: no role (a failed join) is not a secondary" unknown "$(role_label '')"
AUTO=1
check "automatic: RESOLVING keeps its label" "" "$(role_label RESOLVING)"
check "automatic: SECONDARY" secondary "$(role_label SECONDARY)"

# --- the command it gives a person when it can't promote ---
reset
msg=$(stuck_message)
check "the message's command speaks as the cluster manager" 1 "$([[ "$msg" == *"sp_set_session_context @key = N'external_cluster', @value = N'yes'"* && "$msg" == *"ALTER AVAILABILITY GROUP [grif] FAILOVER"* ]] && echo 1)"

# --- replica_changes: the group's data replicas against the StatefulSet's (REPLICAS), with the primary ---
reset; REPLICAS=2
check "in step: nothing" "" "$(replica_changes 0 grif-mssql-0 grif-mssql-1)"
REPLICAS=3
check "scaled up: add the new one" "add 2" "$(replica_changes 0 grif-mssql-0 grif-mssql-1)"
REPLICAS=4
check "scaled up by two: add both" "$(printf "add 2\nadd 3")" "$(replica_changes 0 grif-mssql-0 grif-mssql-1)"
REPLICAS=2
check "scaled down: remove the extra one" "remove grif-mssql-2" "$(replica_changes 0 grif-mssql-0 grif-mssql-1 grif-mssql-2)"
check "scaled down, the primary among the removed: keep it, say so" "primary grif-mssql-2" "$(replica_changes 2 grif-mssql-0 grif-mssql-1 grif-mssql-2)"
check "the witness is not a data replica" "" "$(replica_changes 0 grif-mssql-0 grif-mssql-1 grif-mssql-w-0)"
check "names it doesn't own are left alone" "" "$(replica_changes 0 grif-mssql-0 grif-mssql-1 other-sql)"
check "no listing (the query failed): nothing, not every pod added" "" "$(replica_changes 0)"

# --- login_copy_sql: a primary's SQL login onto a secondary ---
reset
sql=$(login_copy_sql grif_app 0x0102 0xABCD 1)
check "creates a missing login with its SID, the hash and no password policy" 1 "$([[ "$sql" == *"CREATE LOGIN [grif_app] WITH PASSWORD = 0xABCD HASHED, SID = 0x0102, CHECK_POLICY = OFF"* ]] && echo 1)"
check "an existing login gets expiration and policy off in one statement (policy can't go off while expiration is on), then the hashed password" 1 "$([[ "$sql" == *"ALTER LOGIN [grif_app] WITH CHECK_EXPIRATION = OFF, CHECK_POLICY = OFF; ALTER LOGIN [grif_app] WITH PASSWORD = 0xABCD HASHED"* ]] && echo 1)"
check "and only when its password differs, a missing hash counting as different" 1 "$([[ "$sql" == *"ELSE IF ISNULL((SELECT password_hash FROM sys.sql_logins WHERE name = N'grif_app'), 0x) <> 0xABCD"* ]] && echo 1)"
check "a login with another SID here fails loudly, untouched (the database user maps by SID)" 1 "$([[ "$sql" == *"ELSE IF SUSER_SID(N'grif_app') <> 0x0102 RAISERROR("* ]] && echo 1)"
check "the primary's password policy is put back afterwards" 1 "$([[ "$sql" == *"IF (SELECT is_policy_checked FROM sys.sql_logins WHERE name = N'grif_app') = 0 ALTER LOGIN [grif_app] WITH CHECK_POLICY = ON"* ]] && echo 1)"
check "only on the login with the primary's SID (another SID is left alone: RAISERROR doesn't stop the batch)" 1 "$([[ "$sql" == *"; IF SUSER_SID(N'grif_app') = 0x0102 BEGIN IF (SELECT is_expiration_checked"* ]] && echo 1)"
check "without expiration on the primary, none is put back" "" "$([[ "$sql" == *"CHECK_EXPIRATION = ON"* ]] && echo 1)"
sql=$(login_copy_sql grif_app 0x0102 0xABCD 1 1)
check "the primary's password expiration is put back too, after the policy (it needs it)" 1 "$([[ "$sql" == *"WITH CHECK_POLICY = ON; IF (SELECT is_expiration_checked FROM sys.sql_logins WHERE name = N'grif_app') = 0 ALTER LOGIN [grif_app] WITH CHECK_EXPIRATION = ON"* ]] && echo 1)"
sql=$(login_copy_sql grif_app 0x0102 0xABCD 0)
check "without a policy on the primary, none is put back" "" "$([[ "$sql" == *"WITH CHECK_POLICY = ON"* ]] && echo 1)"
check "the policy goes off to match a primary without it (both ways, not only on)" 1 "$([[ "$sql" == *"IF (SELECT is_policy_checked FROM sys.sql_logins WHERE name = N'grif_app') = 1 ALTER LOGIN [grif_app] WITH CHECK_POLICY = OFF"* ]] && echo 1)"
check "expiration goes off to match, before the policy (it needs it)" 1 "$([[ "$sql" == *"IF (SELECT is_expiration_checked FROM sys.sql_logins WHERE name = N'grif_app') = 1 ALTER LOGIN [grif_app] WITH CHECK_EXPIRATION = OFF; IF (SELECT is_policy_checked"* ]] && echo 1)"
check "an enabled login on the primary is enabled here" 1 "$([[ "$sql" == *"IF (SELECT is_disabled FROM sys.server_principals WHERE name = N'grif_app') = 1 ALTER LOGIN [grif_app] ENABLE"* ]] && echo 1)"
sql=$(login_copy_sql grif_app 0x0102 0xABCD 1 1 1)
check "a login disabled on the primary is disabled here, so a failover doesn't let it back in" 1 "$([[ "$sql" == *"IF (SELECT is_disabled FROM sys.server_principals WHERE name = N'grif_app') = 0 ALTER LOGIN [grif_app] DISABLE"* ]] && echo 1)"
sql=$(login_copy_sql "o'brien]x" 0x0102 0xABCD 0)
check "names are escaped: ' doubled in literals, ] doubled in brackets" 1 "$([[ "$sql" == *"N'o''brien]x'"* && "$sql" == *"[o'brien]]x]"* ]] && echo 1)"
sql=$(login_copy_sql "o'brien]x" 0x0102 0xABCD 1 1 1)
check "and in the settings block, guarded by the escaped name's SID" 1 "$([[ "$sql" == *"IF SUSER_SID(N'o''brien]x') = 0x0102 BEGIN"* && "$sql" == *"ALTER LOGIN [o'brien]]x] WITH CHECK_EXPIRATION = ON"* && "$sql" == *"ALTER LOGIN [o'brien]]x] DISABLE"* ]] && echo 1)"

# --- q: a failed query logs the step and SQL Server's error, never its output, hashes, SIDs or statements ---
# A stand-in sqlcmd ($FAKE_SQLCMD_MODE): "crash" prints its whole command line (the statement, the password) and a
# result row, then aborts as a crashing sqlcmd does; "error" prints a SQL Server error quoting hex values.
FAKE_SQLCMD=$(mktemp)
cat >"$FAKE_SQLCMD" <<'EOF'
#!/bin/bash
case "$FAKE_SQLCMD_MODE" in
  crash)
    echo "$*"
    printf 'grif_app\x1f0x0102030405060708090A0B0C0D0E0F10\x1f0x0200AABBCCDDEEFF00112233445566778899\x1f1\n'
    echo "double free or corruption (out)" >&2
    exit 134 ;;
  hang)
    # A frozen server (a paused container, a hung process) that took the login and never answers the query, as the
    # real sqlcmd 18 meets it: -t doesn't end the wait (the cancel waits for the server to acknowledge it, and when it
    # fires, sqlcmd prints "Timeout expired" on stdout and exits 0), nor does SIGTERM. Only SIGKILL.
    trap '' TERM
    exec sleep 30 ;;
  killed)
    # Killed by something other than the clock (the OOM killer), at once.
    kill -KILL $$ ;;
  timeout)
    echo "Sqlcmd: Error: Microsoft ODBC Driver 18 for SQL Server : Login timeout expired." >&2; exit 1 ;;
  oom)
    printf '%s\n' "Msg 701, Level 17, State 123, Server h, Line 1" "There is insufficient system memory in resource pool 'default' to run this query." >&2; exit 1 ;;
  error)
    printf '%s\n' "Msg 102, Level 15, State 1, Server h, Line 1" \
      "Incorrect syntax near '0x0200AABBCCDDEEFF00112233445566778899' and 0200AABBCCDDEEFF00112233445566778899." >&2
    exit 1 ;;
esac
EOF
chmod +x "$FAKE_SQLCMD"
real_sqlcmd=$SQLCMD; SQLCMD=$FAKE_SQLCMD; SA_PASSWORD=Sa-Pa55word PW_SQL=Sa-Pa55word
login_sql=$(login_copy_sql grif_app 0x0102030405060708090A0B0C0D0E0F10 0x0200AABBCCDDEEFF00112233445566778899 1)
log=$(FAKE_SQLCMD_MODE=crash STEP="copying login grif_app" q grif-mssql-1.svc "$login_sql" 2>&1 >/dev/null); rc=$?
check "a crashing login copy fails with sqlcmd's exit code" 134 "$rc"
check "and logs no password hash" "" "$([[ "$log" == *AABBCCDDEEFF* ]] && echo leaked)"
check "no SID" "" "$([[ "$log" == *0405060708090A0B* ]] && echo leaked)"
check "no CREATE or ALTER LOGIN statement" "" "$([[ "$log" == *"CREATE LOGIN"* || "$log" == *"ALTER LOGIN"* || "$log" == *HASHED* ]] && echo leaked)"
check "no result row" "" "$([[ "$log" == *grif_app$'\x1f'* ]] && echo leaked)"
check "no password" "" "$([[ "$log" == *Sa-Pa55word* ]] && echo leaked)"
check "but says which step failed, on which host (once), and how" 1 "$([[ "$log" == *"copying login grif_app on grif-mssql-1.svc failed (sqlcmd exit 134)"* && "${log#*grif-mssql-1}" != *grif-mssql-1* ]] && echo 1)"
log=$(FAKE_SQLCMD_MODE=error q h "SELECT 1" 2>&1 >/dev/null)
check "SQL Server's error is logged" 1 "$([[ "$log" == *"Msg 102, Level 15"* && "$log" == *"Incorrect syntax near"* ]] && echo 1)"
check "with hex values in it redacted" "" "$([[ "$log" == *AABBCCDDEEFF* ]] && echo leaked)"
check "without a step: where it was called from" 1 "$([[ "$log" == *"line "* ]] && echo 1)"
log=$(SA_PASSWORD="pw'x9"; PW_SQL=${SA_PASSWORD//\'/\'\'}; sqlcmd_errors <<< $'Msg 1, Level 16, State 1, Server h, Line 1\nnear \'pw\'\'x9\' or pw\'x9')
check "the sa password, plain or escaped for SQL, is redacted from errors" 1 "$([[ "$log" == *near* && "$log" != *x9* ]] && echo 1)"
log=$(sqlcmd_errors <<< "$(printf 'Msg 1, Level 16, State 1, Server h, Line 1\n%0500d\n' 0)")
check "an error line is truncated" 1 "$([[ -n "$log" && ${#log} -lt 400 ]] && echo 1)"
log=$(for n in $(seq 20); do printf 'Msg %s, Level 16, State 1, Server h, Line 1\nmessage %s.\n' "$n" "$n"; done | sqlcmd_errors)
check "and only the first few errors" 1 "$([[ "$log" == *"message 1."* && "$log" != *"message 20."* ]] && echo 1)"
log=$(printf 'Sqlcmd: Error: Microsoft ODBC Driver 18 for SQL Server : Login timeout expired.\n' | sqlcmd_errors)
check "sqlcmd's own errors (a connection that fails) are kept" 1 "$([[ "$log" == *"Login timeout expired"* ]] && echo 1)"
log=$(sqlcmd_errors <<< $'Msg 1478, Level 16, State 211, Server h, Line 1\nThe mirror database has insufficient transaction log data (LSN 37000000056800001).')
check "log positions (long decimal runs) are kept" 1 "$([[ "$log" == *37000000056800001* ]] && echo 1)"
log=$(sqlcmd_errors <<< 'Sqlcmd: Error: Microsoft ODBC Driver 18 for SQL Server : TCP Provider: Error code 0x2749.')
check "short hex codes (a socket error) are kept" 1 "$([[ "$log" == *"Error code 0x2749"* ]] && echo 1)"
log=$(sqlcmd_errors <<< $'Msg 15025, Level 16, State 1, Server h, Line 1\nhash 0x0200AABBCCDDEEFF00112233445566778899 sid 0x0102030405060708090A0B0C0D0E0F10 bare 0102030405060708090A0B0C0D0E0F10 dec 1234567890123456789.')
check "but a hash, a SID and a bare hex run with a letter are still blanked" 1 "$([[ "$log" != *AABBCCDD* && "$log" != *05060708090A* && "$log" == *"dec 1234567890123456789."* ]] && echo 1)"

check "the reconcile names its login and role copy steps without the host (q names it)" 1 "$([[ "$(declare -f reconcile_pass)" == *'STEP="copying login $name" q'* && "$(declare -f reconcile_pass)" == *'STEP="adding $member to $role" q'* ]] && echo 1)"
check "and the certificate copy" 1 "$([[ "$(declare -f endpoint)" == *'STEP="copying the certificate" q'* ]] && echo 1)"
SECONDS=0; log=$(FAKE_SQLCMD_MODE=hang QUERY_TIMEOUT=2 q h "SELECT 1" 2>&1 >/dev/null); rc=$?
check "QUERY_TIMEOUT: a frozen server's query (-t and SIGTERM ignored) ends by the clock, unknown (124), not waits" "124|1" "$rc|$((SECONDS < 8))"
check "and says so" 1 "$([[ "$log" == *"h: no answer within 2s"* ]] && echo 1)"
SECONDS=0; FAKE_SQLCMD_MODE=hang Q_LIMIT=2 q h "SELECT 1" >/dev/null 2>&1; rc=$?
check "a query without QUERY_TIMEOUT has a limit too (Q_LIMIT): none waits for ever" "124|1" "$rc|$((SECONDS < 8))"
check "sqlcmd's -t is not used: when it fires, sqlcmd prints 'Timeout expired' and exits 0, read as the answer" "" "$(declare -f q | grep -E -- '-t[ "]')"
check "every sqlcmd runs under the clock" "" "$(grep -F '"$SQLCMD"' "$here/../../files/mssql-ag-controller.sh" | grep -v 'timeout -s KILL')"
# Review: a sqlcmd killed by something else (the OOM killer in the controller's own container) also exits 137. That is
# no timeout: it says what happened, and the server isn't blamed.
SECONDS=0; log=$(FAKE_SQLCMD_MODE=killed QUERY_TIMEOUT=30 q h "SELECT 1" 2>&1 >/dev/null); rc=$?
check "a sqlcmd killed before its limit (exit 137): a failure with that code, not 'no answer'" "137|1|" \
  "$rc|$([[ "$log" == *"failed (sqlcmd exit 137)"* ]] && echo 1)|$([[ "$log" == *"no answer"* ]] && echo said-no-answer)"
SQLCMD=$real_sqlcmd; SA_PASSWORD=x PW_SQL=x

# --- rebuilds: a member rebuilt on request (REBUILD) or off a cordoned node (MAINTENANCE), never the primary ---
# Stubs: the API's objects by path (pretty-printed, as the API serves wget); a missing one answers 404 with a Status
# (its body only with --content-on-error, as wget), ERR["<method> <path>"] fails without an answer (the API down, a
# timeout); the group's listing (LISTED) and health (HEALTH: name|availability mode|connected|databases in a good
# state|databases); and every call made.
declare -A OBJ ERR
# The calls go to a file: most are made in command substitutions (subshells), which an array wouldn't see.
CALLS_LOG=$(mktemp)
trap 'rm -f "$CALLS_LOG" "$FAKE_SQLCMD"' EXIT
record() { printf '%s\n' "$*" >>"$CALLS_LOG"; }
# Every call, one a line; and joined with |.
call_lines() { cat "$CALLS_LOG"; }
all_calls() { local IFS='|' lines; mapfile -t lines <"$CALLS_LOG"; echo "${lines[*]}"; }
HEALTH=()
NOT_FOUND='{"kind": "Status", "apiVersion": "v1", "metadata": {}, "status": "Failure", "reason": "NotFound", "code": 404}'
api() {
  record "api $1 $2"
  [[ -n "${ERR[$1 $2]:-}" ]] && return 4
  case "$1" in
    GET|DELETE)
      if [[ -z "${OBJ[$2]:-}" ]]; then
        [[ " $* " = *" --content-on-error "* ]] && printf '%s\n' "$NOT_FOUND"
        return 8
      fi
      if [[ "$1" = GET ]]; then printf '%s\n' "${OBJ[$2]}"; else unset "OBJ[$2]"; fi ;;
    *) return 0 ;;
  esac
}
q() {
  record "q $2"
  case "$2" in
    *"availability_databases_cluster"*) printf '%s\n' "${HEALTH[@]}" ;;
    *"last_connect_error_number"*) echo "$WSTATE" ;;
    *) echo "$LISTED" ;;
  esac
}
qx() { record "qx $2"; [[ -n "${QX_RC:-}" ]] && return "$QX_RC"; [[ "${QX_FAILS:-}" != 1 ]]; }
pod_json() { # name node [annotation value] [deletionTimestamp]
  local del=""
  [[ -n "${4:-}" ]] && del="\"deletionTimestamp\": \"$4\","
  printf '{\n  "kind": "Pod",\n  "metadata": {\n    "name": "%s",%s\n    "annotations": {\n      "grif.playgrifball.com/mssql-rebuild": "%s"\n    },\n    "managedFields": [{"fieldsV1": {"f:spec": {"f:nodeName": {}}}}]\n  },\n  "spec": {\n    "nodeName": "%s"\n  }\n}' "$1" "$del" "${3:-false}" "$2"
}
pending_pod_json() { printf '{"kind": "Pod", "metadata": {"name": "%s"}, "spec": {}, "status": {"phase": "Pending"}}' "$1"; }
claim_json() { printf '{\n  "metadata": {\n    "annotations": {\n      "volume.kubernetes.io/selected-node": "%s"\n    }\n  }\n}' "$1"; }
node_json() { # name unschedulable
  printf '{\n  "kind": "Node",\n  "metadata": {"name": "%s"},\n  "spec": {\n    "unschedulable": %s\n  }\n}' "$1" "$2"
}
rb_reset() {
  OBJ=(); ERR=(); : >"$CALLS_LOG"; LISTED=1; QX_FAILS=""; QX_RC=""
  REPLICAS=2 AUTO=1 WITNESS=grif-mssql-w-0 REBUILD=1 MAINTENANCE="" REBUILD_BACKUP="" MODE=SYNCHRONOUS_COMMIT
  REBUILD_ANNOTATION=grif.playgrifball.com/mssql-rebuild
  HEALTHY=0 UP=(0 1) WUP=1
  HEALTH=("grif-mssql-0|1|1|2|2" "grif-mssql-1|1|1|2|2" "grif-mssql-w-0|4|1|0|0")
  OBJ[grif-mssql-0]=$(pod_json grif-mssql-0 node-a); OBJ[grif-mssql-1]=$(pod_json grif-mssql-1 node-b)
  OBJ[grif-mssql-w-0]=$(pod_json grif-mssql-w-0 node-c)
  OBJ[/nodes/node-a]=$(node_json node-a false); OBJ[/nodes/node-b]=$(node_json node-b false); OBJ[/nodes/node-c]=$(node_json node-c false)
  OBJ[persistentvolumeclaims/mssql-data-grif-mssql-1]=$(claim_json node-b); OBJ[persistentvolumeclaims/mssql-data-grif-mssql-w-0]=$(claim_json node-c)
  OBJ[persistentvolumeclaims/backup-grif-mssql-1]=x
}
# The calls that change something (deletes, SQL other than the listing).
changes() { local c out=(); while IFS= read -r c; do [[ "$c" = "api GET"* || "$c" = "q SELECT"* ]] || out+=("$c"); done <"$CALLS_LOG"; (IFS='|'; echo "${out[*]}"); }
# rebuilds in this shell (the calls are kept), its log in OUT.
run_rebuilds() { local log; log=$(mktemp); rebuilds >"$log"; OUT=$(<"$log"); rm -f "$log"; }
REBUILT1="qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-1'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-1|api DELETE grif-mssql-1"
REBUILTW="qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-w-0'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-w-0|api DELETE grif-mssql-w-0"
annotate() { OBJ[$1]=$(pod_json "$1" "$2" true); }

rb_reset; REBUILD=""; annotate grif-mssql-1 node-b; run_rebuilds
check "off by default: nothing read, nothing done" "" "$(all_calls)$OUT"

rb_reset; run_rebuilds
check "no annotation: nothing done" "" "$(changes)"

rb_reset; annotate grif-mssql-1 node-b; run_rebuilds
check "annotated: out of the group, its data claim, then its pod force-deleted (in that order)" "$REBUILT1" "$(changes)"
check "and says why, and that it is done" 1 "$([[ "$OUT" == *"Rebuilding grif-mssql-1: asked for (grif.playgrifball.com/mssql-rebuild on its pod)"* && "$OUT" == *"grif-mssql-1 is out of the group"* ]] && echo 1)"
check "the force-delete has no grace period" 1 "$([[ "$(declare -f rebuild)" == *'"gracePeriodSeconds":0'* ]] && echo 1)"
# Review (#775): a DELETE's gracePeriodSeconds replaces the pod's terminationGracePeriodSeconds (120), and the
# kubelet cuts off the preStop when it runs out (a real cluster: grace 30, the preStop killed at 31 s, before its
# SHUTDOWN). Which grace each restart gives is pinned with sick_primary's and pending_promotion's own tests below.
dbody() { declare -f "$1" | grep -o "api_call DELETE [^>]*" | grep -o "body-data='[^']*'"; }
check "an old primary's: 10 s on purpose (its preStop would wait for a hand-over that never comes)" 1 "$([[ "$(dbody reconcile_pass)" == *'"gracePeriodSeconds":10'* ]] && echo 1)"

rb_reset; annotate grif-mssql-1 node-b; REBUILD_BACKUP=1; run_rebuilds
check "with deleteBackupClaim, its own backup claim goes too" \
  "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-1'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-1|api DELETE persistentvolumeclaims/backup-grif-mssql-1|api DELETE grif-mssql-1" \
  "$(changes)"

rb_reset; annotate grif-mssql-1 node-b; LISTED=0; HEALTH=("grif-mssql-0|1|1|2|2" "grif-mssql-w-0|4|1|0|0"); run_rebuilds
check "already out of the group (a pass that stopped half way): the claim and pod only" \
  "api DELETE persistentvolumeclaims/mssql-data-grif-mssql-1|api DELETE grif-mssql-1" "$(changes)"

rb_reset; annotate grif-mssql-1 node-b; unset "OBJ[persistentvolumeclaims/mssql-data-grif-mssql-1]"; run_rebuilds
check "its claim already gone (404): goes on to the pod" "$REBUILT1" "$(changes)"

rb_reset; annotate grif-mssql-1 node-b; QX_FAILS=1; run_rebuilds
check "SQL Server refuses the removal: the claim and pod stay" "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-1'" "$(changes)"

rb_reset; annotate grif-mssql-1 node-b; ERR[DELETE persistentvolumeclaims/mssql-data-grif-mssql-1]=1; run_rebuilds
check "the claim can't be deleted (not a 404): the pod stays (it would come back on the old volume)" \
  "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-1'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-1" "$(changes)"
check "and says so" 1 "$([[ "$OUT" == *"deleting the claim mssql-data-grif-mssql-1 failed"* ]] && echo 1)"

rb_reset; annotate grif-mssql-1 node-b; ERR[DELETE grif-mssql-1]=1; run_rebuilds
check "the pod can't be force-deleted (not a 404): says so, not that it is done" 1 \
  "$([[ "$OUT" == *"force-deleting its pod failed"* && "$OUT" != *"already gone"* && "$OUT" != *"is out of the group"* ]] && echo 1)"

rb_reset; annotate grif-mssql-1 node-b; ERR[GET grif-mssql-1]=1; run_rebuilds
check "its pod can't be read: nothing done this pass" "" "$(changes)"

rb_reset; annotate grif-mssql-0 node-a; run_rebuilds
check "the primary annotated: refused, nothing done" "" "$(changes)"
check "and says why" 1 "$([[ "$OUT" == *"not rebuilding grif-mssql-0 (asked for"*"it is the primary; fail over first"* ]] && echo 1)"

rb_reset; HEALTHY=""; annotate grif-mssql-1 node-b; run_rebuilds
check "no healthy primary: refused, nothing done" "" "$(changes)"
check "and says why" 1 "$([[ "$OUT" == *"not rebuilding grif-mssql-1 (asked for"*"the group has no healthy primary"* ]] && echo 1)"

# --- rebuilds wait for the rest of the group: every other member listed and synchronized ---
rb_reset; REPLICAS=3; UP=(0 1 2); annotate grif-mssql-1 node-b
HEALTH=("grif-mssql-0|1|1|2|2" "grif-mssql-1|1|1|2|2" "grif-mssql-2|1|1|1|2" "grif-mssql-w-0|4|1|0|0"); run_rebuilds
check "another replica not synchronized (still seeding): refused" "" "$(changes)"
check "and says which" 1 "$([[ "$OUT" == *"not rebuilding grif-mssql-1 (asked for"*"grif-mssql-2 is not synchronized"* ]] && echo 1)"

rb_reset; REPLICAS=3; UP=(0 1 2); annotate grif-mssql-1 node-b
HEALTH=("grif-mssql-0|1|1|2|2" "grif-mssql-1|1|1|2|2" "grif-mssql-w-0|4|1|0|0"); run_rebuilds
check "another replica not in the group yet (a rebuild a pass ago): refused" "" "$(changes)"
check "and says which" 1 "$([[ "$OUT" == *"grif-mssql-2 is not in the group"* ]] && echo 1)"

rb_reset; REPLICAS=3; UP=(0 1 2); annotate grif-mssql-1 node-b
HEALTH=("grif-mssql-0|1|1|2|2" "grif-mssql-1|1|1|2|2" "grif-mssql-2|1|0|2|2" "grif-mssql-w-0|4|1|0|0"); run_rebuilds
check "another replica disconnected: refused" "" "$(changes)"

rb_reset; annotate grif-mssql-1 node-b; HEALTH=("grif-mssql-0|1|1|2|2" "grif-mssql-1|1|1|2|2" "grif-mssql-w-0|4|0|0|0"); run_rebuilds
check "the witness disconnected: refused" "" "$(changes)"

rb_reset; annotate grif-mssql-1 node-b; HEALTH=("grif-mssql-0|1|1|2|2" "grif-mssql-1|1|0|0|2" "grif-mssql-w-0|4|1|0|0"); run_rebuilds
check "the member being rebuilt may itself be down or behind" "$REBUILT1" "$(changes)"

rb_reset; annotate grif-mssql-1 node-b; HEALTH=(); run_rebuilds
check "the health query failed or listed nothing: refused" "" "$(changes)"

rb_reset; annotate grif-mssql-1 node-b; run_rebuilds
check "synchronous commit: only SYNCHRONIZED databases count" 1 "$([[ "$(all_calls)" == *"synchronization_state IN (2)"* ]] && echo 1)"
rb_reset; MODE=ASYNCHRONOUS_COMMIT; annotate grif-mssql-1 node-b; run_rebuilds
check "asynchronous commit: SYNCHRONIZING is as good as it gets" 1 "$([[ "$(all_calls)" == *"synchronization_state IN (1, 2)"* ]] && echo 1)"

rb_reset; annotate grif-mssql-w-0 node-c; run_rebuilds
check "the witness: out of the group, its claim and pod (no backup claim)" "$REBUILTW" "$(changes)"
rb_reset; annotate grif-mssql-w-0 node-c; REBUILD_BACKUP=1; run_rebuilds
check "the witness has no backup claim to delete" 0 "$(changes | grep -c backup-)"

rb_reset; annotate grif-mssql-1 node-b; annotate grif-mssql-w-0 node-c; run_rebuilds
check "one a pass" 0 "$(changes | grep -c 'w-0')"

# Review (#772): whether rebuilds did what was due, so a pass that left one undone isn't counted complete.
rbrc() { rebuilds >/dev/null; echo $?; }
rb_reset; check "rebuilds: nothing due: done (0)" 0 "$(rbrc)"
rb_reset; REBUILD=""; check "rebuilds off: done" 0 "$(rbrc)"
rb_reset; annotate grif-mssql-1 node-b; check "a member rebuilt: done" 0 "$(rbrc)"
rb_reset; annotate grif-mssql-1 node-b; QX_FAILS=1; check "its rebuild failed: not done (1)" 1 "$(rbrc)"
rb_reset; annotate grif-mssql-1 node-b; HEALTH=(); check "waiting for the group: not done" 1 "$(rbrc)"
rb_reset; HEALTHY=""; annotate grif-mssql-1 node-b; check "no healthy primary: not done" 1 "$(rbrc)"
rb_reset; annotate grif-mssql-0 node-a; check "the primary asked for: not done" 1 "$(rbrc)"
rb_reset; ERR[GET grif-mssql-1]=1; check "a pod that can't be read: not done" 1 "$(rbrc)"

# --- add_member: the reconcile's add of a replica the group lacks ---
rb_reset; ph=primary-host; up=(0 1); add_member 1 >/dev/null
check "up and not marked: added" "qx ALTER AVAILABILITY GROUP [grif] ADD REPLICA ON $(replica_spec 1)" "$(changes)"
rb_reset; ph=primary-host; up=(0); add_member 1 >/dev/null
check "not up: not added yet" "" "$(changes)"
rb_reset; ph=primary-host; up=(0 1); annotate grif-mssql-1 node-b; out=$(add_member 1; changes)
check "marked for a rebuild (removed, its claim not deleted yet): not added back on its old data" "" "$(changes)"
check "and says so" 1 "$([[ "$out" == *"not adding grif-mssql-1 back: it is marked for a rebuild"* ]] && echo 1)"
rb_reset; ph=primary-host; up=(0 1); REBUILD=""; annotate grif-mssql-1 node-b; add_member 1 >/dev/null
check "rebuilds off: the annotation means nothing" "qx ALTER AVAILABILITY GROUP [grif] ADD REPLICA ON $(replica_spec 1)" "$(changes)"

# --- MAINTENANCE (nodeMaintenanceWindow inProgress, reusePVC false) ---
maint() { rb_reset; REBUILD=""; MAINTENANCE=1; UP=(0); OBJ[/nodes/node-b]=$(node_json node-b true); }
maint; OBJ[grif-mssql-1]=$(pod_json grif-mssql-1 node-b false 2026-01-01T00:00:00Z); run_rebuilds
check "maintenance: down and Terminating on a cordoned node (drained): rebuilt" "$REBUILT1" "$(changes)"
check "and says why" 1 "$([[ "$OUT" == *"down on the cordoned node node-b"* ]] && echo 1)"

maint; OBJ[grif-mssql-1]=$(pending_pod_json grif-mssql-1); run_rebuilds
check "maintenance: drained and recreated, Pending on its volume's cordoned node: rebuilt" "$REBUILT1" "$(changes)"

maint; unset "OBJ[grif-mssql-1]"; run_rebuilds
check "maintenance: its pod gone, its volume on a cordoned node: rebuilt" \
  "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-1'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-1|api DELETE grif-mssql-1" "$(changes)"

maint; run_rebuilds
check "maintenance: not answering but its pod still running on the cordoned node (not drained yet): left" "" "$(changes)"

maint; ERR[GET grif-mssql-1]=1; run_rebuilds
check "maintenance: its pod can't be read (not a 404): left" "" "$(changes)"

maint; UP=(0 1); OBJ[grif-mssql-1]=$(pod_json grif-mssql-1 node-b false 2026-01-01T00:00:00Z); run_rebuilds
check "maintenance: still answering while it stops: left" "" "$(changes)"

maint; OBJ[/nodes/node-b]=$(node_json node-b false); OBJ[grif-mssql-1]=$(pending_pod_json grif-mssql-1); run_rebuilds
check "maintenance: down on a schedulable node (a restart, a lost node): left to come back" "" "$(changes)"

rb_reset; REBUILD=""; UP=(0); OBJ[/nodes/node-b]=$(node_json node-b true); OBJ[grif-mssql-1]=$(pending_pod_json grif-mssql-1); run_rebuilds
check "no maintenance window (or reusePVC true): a replica on a cordoned node waits for it" "" "$(all_calls)"

maint; UP=(1); HEALTHY=1; OBJ[grif-mssql-0]=$(pod_json grif-mssql-0 node-a); OBJ[/nodes/node-a]=$(node_json node-a false); run_rebuilds
check "maintenance: never the primary (up, on its cordoned node)" "" "$(changes)"

maint; WUP=""; OBJ[/nodes/node-c]=$(node_json node-c true); OBJ[grif-mssql-w-0]=$(pending_pod_json grif-mssql-w-0); run_rebuilds
check "maintenance: the witness down and Pending on a cordoned node is rebuilt" "$REBUILTW" "$(changes)"

rb_reset; AUTO=0; WITNESS=""; annotate grif-mssql-w-0 node-c; HEALTH=("grif-mssql-0|1|1|2|2" "grif-mssql-1|1|1|2|2"); run_rebuilds
check "without automatic failover there is no witness to rebuild" "" "$(changes)"

# --- witness_recovery: a witness stuck on an old primary's connection (after a failover) is re-pointed, else restarted ---
# The primary's view of the witness (WSTATE: connected|last_connect_error_number), whether it answers ($2), the clock
# (NOW). Only the witness is ever touched.
now_s() { echo "$NOW"; }
running_pod_json() { printf '{"kind": "Pod", "metadata": {"name": "%s"}, "spec": {"nodeName": "node-c"}, "status": {"phase": "%s"}}' "$1" "${2:-Running}"; }
w_reset() {
  rb_reset; WITNESS_SVC=sqlserver-witness; NOW=1000; WSTATE="0|10054"; WITNESS_BAD_SINCE=""; WITNESS_ACTED_AT=""; WITNESS_LAST_ACTION=""
  OBJ[grif-mssql-w-0]=$(running_pod_json grif-mssql-w-0)
}
# witness_recovery in this shell (its state is kept), its log in OUT.
run_wr() { local log; log=$(mktemp); witness_recovery primary-host "$1" >"$log"; OUT=$(<"$log"); rm -f "$log"; }
SETROLE="qx ALTER AVAILABILITY GROUP [grif] SET (ROLE = SECONDARY)"
DELW="api DELETE grif-mssql-w-0"

w_reset; WSTATE="0|-1"; run_wr 1
check "idle (disconnected, -1): left alone" "" "$(changes)$WITNESS_BAD_SINCE"
w_reset; WSTATE="1|NULL"; run_wr 1
check "connected: left alone" "" "$(changes)$WITNESS_BAD_SINCE"
w_reset; WSTATE="0|NULL"; run_wr 1
check "disconnected without an error yet: left alone" "" "$(changes)"

w_reset; run_wr 1
check "stuck (disconnected, error 10054), first seen: nothing yet" "" "$(changes)"
check "and says it waits" 1 "$([[ "$OUT" == *"grif-mssql-w-0"*"10054"* ]] && echo 1)"
NOW=1119; run_wr 1
check "still stuck, under two minutes: nothing yet" "" "$(changes)"
NOW=1120; run_wr 1
check "stuck for two minutes: told to take the secondary role again, on the witness only" "$SETROLE" "$(changes)"
check "on the witness's host, as its cluster manager" 1 "$([[ "$(declare -f witness_recovery)" == *'qx "$(whost)" "ALTER AVAILABILITY GROUP [$AG] SET (ROLE = SECONDARY)"'* ]] && echo 1)"
check "and says so" 1 "$([[ "$OUT" == *"Re-pointing the witness grif-mssql-w-0"* ]] && echo 1)"
: >"$CALLS_LOG"; NOW=1300; run_wr 1
check "still stuck after that, within ten minutes: nothing (rate limit)" "" "$(changes)"
check "and says when it tries again" 1 "$([[ "$OUT" == *"next recovery after"* ]] && echo 1)"
: >"$CALLS_LOG"; NOW=1720; run_wr 1
check "still stuck ten minutes on: its pod restarted (re-pointing didn't do it)" "$DELW" "$(changes)"
check "and says so" 1 "$([[ "$OUT" == *"Restarting the witness grif-mssql-w-0"* ]] && echo 1)"
: >"$CALLS_LOG"; NOW=1800; run_wr 1
check "and not again within ten minutes" "" "$(changes)"
WSTATE="1|NULL"; NOW=1900; run_wr 1
check "connected again: its state is cleared" "" "$WITNESS_BAD_SINCE$WITNESS_LAST_ACTION"

w_reset; QX_FAILS=1; run_wr 1; NOW=1120; run_wr 1
check "re-pointing refused: its pod restarted in the same pass" "$SETROLE|$DELW" "$(changes)"

w_reset; WSTATE="0|NULL"; run_wr ""; NOW=1120; run_wr ""
check "not answering (logins time out), the primary not seeing it connected either, on a Running pod: restarted, nothing asked of it" "$DELW" "$(changes)"

w_reset; OBJ[grif-mssql-w-0]=$(running_pod_json grif-mssql-w-0 Pending); run_wr ""; NOW=1120; run_wr ""
check "its pod not Running (starting, unscheduled): left to the StatefulSet" "" "$(changes)"

w_reset; unset "OBJ[grif-mssql-w-0]"; run_wr ""; NOW=1120; run_wr ""
check "its pod gone: left to the StatefulSet" "" "$(changes)"

w_reset; ERR[DELETE grif-mssql-w-0]=1; QX_FAILS=1; run_wr 1; NOW=1120; run_wr 1
check "a failed restart says so" 1 "$([[ "$OUT" == *"restarting the witness grif-mssql-w-0 failed"* ]] && echo 1)"

w_reset; NOW=1000; run_wr 1; NOW=1120; run_wr 1; NOW=1720; run_wr 1
check "never a data replica" 0 "$(changes | tr '|' '\n' | grep -c 'grif-mssql-[0-9]')"

w_reset; WITNESS=""; run_wr 1; NOW=1120; run_wr 1
check "no witness (manual failover): nothing" "" "$(all_calls)"


w_reset; WSTATE="1|NULL"; run_wr ""; NOW=1120; run_wr ""; NOW=1800; run_wr ""
check "not answering the controller, but connected as the primary sees it (the controller's own network): never restarted" "" "$(changes)"
w_reset; WSTATE="1|10054"; run_wr ""; NOW=1120; run_wr ""
check "connected with an old error: never restarted" "" "$(changes)"

check "the restart has a 10 s grace period (its preStop SHUTDOWN can't log in)" 1 "$([[ "$(declare -f witness_recovery)" == *'api_call DELETE "$WITNESS" --header="Content-Type: application/json" --body-data='"'"'{"kind":"DeleteOptions","apiVersion":"v1","gracePeriodSeconds":10}'"'"''* ]] && echo 1)"
check "its statements have a query timeout" 1 "$([[ "$(declare -f witness_recovery)" == *'QUERY_TIMEOUT=30 qx "$(whost)"'* && "$(declare -f witness_recovery)" == *'QUERY_TIMEOUT=30 q "$ph"'* ]] && echo 1)"

# The reconcile: the witness's answer to SELECT 1 apart from its endpoint's setup; recovery after the failover steps.
rec=$(declare -f reconcile_pass)
check "the reconcile probes the witness with a query timeout, and keeps the answer apart from the endpoint" 1 "$([[ "$rec" == *'QUERY_TIMEOUT=10 q "$(whost)" "SELECT 1"'* && "$rec" == *'wprobe=1'* && "$rec" == *'witness_recovery "$ph" "$wprobe"'* ]] && echo 1)"
check "and recovers the witness only after the handover, promotion and labels" 1 "$(r=${rec#*'terminating "$STS-$primary"'}; [[ "$r" == *'witness_recovery "$ph" "$wprobe"'* && "${rec%%'witness_recovery "$ph" "$wprobe"'*}" == *'read_synchronization "$ph" "$primary" "${up[@]}"'* ]] && echo 1)"
check "every query to the witness has a query timeout (a hung witness never stops the loop)" "" "$(declare -f reconcile_pass witness_recovery | grep -E '(q|qx|endpoint .*) "\$\(whost\)"' | grep -v QUERY_TIMEOUT)"

# No primary (promotion needs the witness's vote): a Running witness that doesn't answer is restarted, rate-limited.
w_reset; run_wr_noprimary() { local log; log=$(mktemp); witness_recovery "" "$1" >"$log"; OUT=$(<"$log"); rm -f "$log"; }
run_wr_noprimary ""; NOW=1120; run_wr_noprimary ""
check "no primary, the witness not answering on a Running pod: restarted (nothing asked of SQL Server)" "$DELW" "$(changes)"
check "and says why" 1 "$([[ "$OUT" == *"there is no primary"* ]] && echo 1)"
: >"$CALLS_LOG"; NOW=1300; run_wr_noprimary ""
check "and not again within ten minutes" "" "$(changes)"
w_reset; run_wr_noprimary 1; NOW=1120; run_wr_noprimary 1
check "no primary, the witness answering: left alone" "" "$(all_calls)"
check "the reconcile's no-primary path does it after its promotion attempt" 1 "$(r=${rec#*'promote_any "${up[@]}"'}; [[ "$r" == *'witness_recovery "" "$wprobe"'* ]] && echo 1)"

# --- remove_replica: out of the group, then its data claim (only its data: backups stay) ---
rb_reset; ph=primary-host; OBJ[persistentvolumeclaims/mssql-data-grif-mssql-2]=x; remove_replica grif-mssql-2 >/dev/null
check "removed from the group, then its data claim deleted" \
  "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-2'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-2" "$(changes)"
rb_reset; ph=primary-host; QX_FAILS=1; OBJ[persistentvolumeclaims/mssql-data-grif-mssql-2]=x; remove_replica grif-mssql-2 >/dev/null
check "SQL Server refused the removal: the claim stays" "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-2'" "$(changes)"
rb_reset; ph=primary-host; OBJ[persistentvolumeclaims/mssql-data-grif-mssql-2]=x; ERR[DELETE persistentvolumeclaims/mssql-data-grif-mssql-2]=1
out=$(remove_replica grif-mssql-2); rc=$?
check "its claim can't be deleted: says so and fails" "1|1" "$rc|$([[ "$out" == *"deleting its data claim mssql-data-grif-mssql-2 failed"* ]] && echo 1)"

# --- sweep_claims: a scaled-away replica's data claim a failed delete left, deleted on a later pass ---
rb_reset; OBJ[persistentvolumeclaims/mssql-data-grif-mssql-2]=x; out=$(sweep_claims grif-mssql-0 grif-mssql-1 grif-mssql-w-0; changes)
check "past the replicas and out of the group: deleted" "api DELETE persistentvolumeclaims/mssql-data-grif-mssql-2" "${out##*$'\n'}"
check "and says so" 1 "$([[ "$out" == *"Deleting mssql-data-grif-mssql-2"* ]] && echo 1)"
rb_reset; OBJ[persistentvolumeclaims/mssql-data-grif-mssql-2]=x; sweep_claims grif-mssql-0 grif-mssql-1 grif-mssql-2 >/dev/null
check "past the replicas but still in the group (removal pending): kept" "" "$(changes)"
rb_reset; sweep_claims grif-mssql-0 grif-mssql-1 >/dev/null
check "within the replicas: never looked at" 0 "$(call_lines | grep -c 'mssql-data-grif-mssql-[01]')"
check "past them, up to the most replicas (9)" "api GET persistentvolumeclaims/mssql-data-grif-mssql-8" "$(call_lines | tail -1)"
rb_reset; sweep_claims >/dev/null
check "no listing (the query failed): nothing" "" "$(all_calls)"

# --- jstr: a field of the API's JSON, compact or pretty ---
check "jstr reads compact JSON" node-b "$(jstr nodeName <<< '{"spec":{"nodeName":"node-b"}}')"
check "jstr skips managed fields' names" node-b "$(flat <<< "$(pod_json grif-mssql-1 node-b)" | jstr nodeName)"

# --- promote_any: the copy with every commit, by log position, not by a label that may be out of date ---
# The drill's finding (2026-12-09): a standby that was behind but labeled synchronized was promoted by SQL Server's
# own say-so, and a committed row was lost. With every replica up their logs are compared.
# promote itself: a FAILOVER that got no answer in time may have happened: unknown (2), and no label is moved.
rb_reset; QX_RC=124; out=$(promote 1); rc=$?
check "a promotion with no answer in time: unknown (2), no label moved (the next pass reads the roles)" "2|qx ALTER AVAILABILITY GROUP [grif] FAILOVER" "$rc|$(changes)"
check "and says so" 1 "$([[ "$out" == *"promoting grif-mssql-1 got no answer in time"* ]] && echo 1)"
rb_reset; QX_FAILS=1; promote 1 >/dev/null; rc=$?
check "a promotion SQL Server refused: failed (1)" 1 "$rc"
# Review (#772): a promotion that failed without SQL Server's answer is not a refusal.
for m in connection_error out_of_memory killed; do
  check "a promotion that failed with $m: 3, not refused" "3|1" "$(qx() { Q_RESULT=$m; return 1; }; out=$(promote 1); rc=$?; echo "$rc|$([[ "$out" == *"failed ($m)"* ]] && echo 1)")"
done
check "the FAILOVER has its own, longer limit (PROMOTION_TIMEOUT, 300 s): a slow role change is not cut off at the ordinary one" 1 "$([[ "$PROMOTION_TIMEOUT" = 300 && "$(declare -f promote)" == *'QUERY_TIMEOUT=$PROMOTION_TIMEOUT qx "$(host "$c")" "ALTER AVAILABILITY GROUP [$AG] FAILOVER"'* ]] && echo 1)"
# Review: an unanswered FAILOVER is remembered across passes (PENDING_PROMOTION), with its pod's identity then, so no
# other replica is promoted while it may still happen.
rb_reset; QX_RC=124; PENDING_PROMOTION=""; NOW=5000; now_s() { echo "$NOW"; }
OBJ[grif-mssql-1]='{"kind": "Pod", "metadata": {"name": "grif-mssql-1", "uid": "uid-a", "ownerReferences": [{"uid": "sts-uid"}]}, "status": {"phase": "Running", "containerStatuses": [{"restartCount": 2}, {"restartCount": 1}]}}'
promote 1 >/dev/null
check "a promotion with no answer is remembered: which replica, when, and its pod (uid, restarts)" "1|5000|uid-a|3" "${PENDING_PROMOTION:-}|${PENDING_AT:-}|${PENDING_POD:-}"
PENDING_PROMOTION=""; PENDING_AT=""; PENDING_POD=""
pa_reset() { reset; PROMOTED=""; TRIED=""; REFUSES=""; UNANSWERED=""; FAILS=""; PENDING_PROMOTION=""; LABELS[grif-mssql-0|$SYNC_LABEL]=true; }
promote() { TRIED="$TRIED$1"; [[ " $UNANSWERED " = *" $1 "* ]] && return 2; [[ " $FAILS " = *" $1 "* ]] && return 3; [[ " $REFUSES " != *" $1 "* ]] && PROMOTED=$1; }
pa_reset; LSNS[0]='A|100'; LSNS[1]='A|200'; promote_any 0 1 >/dev/null
check "every replica up: the one whose log is furthest, whatever the labels say" "1|1" "$TRIED|$PROMOTED"
pa_reset; LSNS[0]='A|200'; LSNS[1]='A|200'; LABELS[grif-mssql-1|$LABEL]=primary; promote_any 0 1 >/dev/null
check "equal logs: the last primary" "1|1" "$TRIED|$PROMOTED"
pa_reset; LSNS[0]='A|200'; LSNS[1]='A|200'; promote_any 0 1 >/dev/null
check "equal logs, no last primary: the one last seen synchronized" "0|0" "$TRIED|$PROMOTED"
pa_reset; LSNS[0]='A|100'; LSNS[1]='A|200'; REFUSES="1"; out=$(promote_any 0 1); rc=$?
check "the one furthest ahead refused: not the one behind it, and says so" "1|1|1" "$rc|$([[ "$out" == *refused* && "$out" == *FAILOVER* ]] && echo 1)|$([[ "$TRIED" != *0* ]] && echo 1)"
pa_reset; LSNS[0]='A|200'; LSNS[1]='A|200'; LABELS[grif-mssql-1|$SYNC_LABEL]=true; FAILS="0"; REFUSES="1"; out=$(promote_any 0 1); rc=$?
check "one candidate refused, another not reached (a connection error): says the promotion failed, not that SQL Server refused it" "1|1" "$rc|$([[ "$out" == *"the promotion failed"* && "$out" != *"SQL Server refused"* && "$out" == *FAILOVER* ]] && echo 1)"

pa_reset; LSNS[0]='A|200'; LSNS[1]='A|200'; REFUSES="0"; promote_any 0 1 >/dev/null
check "equal logs, the first refused: the other, whose log is as long" "01|1" "$TRIED|$PROMOTED"
pa_reset; LSNS[0]='A|200'; LSNS[1]='A|200'; UNANSWERED="0"; out=$(promote_any 0 1); rc=$?
check "the first promotion got no answer in time (it may have happened): no other is tried, two primaries could follow" "1|0" "$rc|$(promote_any 0 1 >/dev/null; echo "$TRIED")"
check "and says the next pass reads the roles" 1 "$([[ "$out" == *"next pass"* ]] && echo 1)"
pa_reset; LSNS[0]='A|200'; LSNS[1]='A|200'; PENDING_PROMOTION=1; out=$(promote_any 0 1; echo "rc=$?|$TRIED")
check "an earlier pass's promotion still unknown: no replica is promoted (the frozen one may still take it)" 1 "$([[ "$out" == *"rc=1|" ]] && echo 1)"
check "and says which one it waits for" 1 "$([[ "$out" == *"grif-mssql-1"* ]] && echo 1)"
PENDING_PROMOTION=""
# A log position that can't be read (a frozen server's query cut off) is not "no log": with it unknown, the logs can't be
# compared, and the labels decide as with a replica down.
pa_reset; LABELS[grif-mssql-0|$SYNC_LABEL]=false; LSNS[0]='A|100'; LSNS[1]=fail
check "a replica's log position unreadable: the others are not compared against nothing (one behind would win)" "" "$(candidates 0 1)"
pa_reset; LSNS[0]='A|100'; LSNS[1]=fail
check "and the one last seen synchronized is still promoted" 0 "$(candidates 0 1)"
# Review: with 3 or more replicas, one unreadable position must not drop the comparison among those that can be read.
pa_reset; REPLICAS=3; LSNS[0]='A|100'; LSNS[1]='A|200'; LSNS[2]=fail
check "three replicas, one unreadable: one known to be behind another (stale 'synchronized') is not promoted" "" "$(candidates 0 1 2)"
pa_reset; REPLICAS=3; LSNS[0]='A|100'; LSNS[1]='A|200'; LSNS[2]=fail; LABELS[grif-mssql-1|$SYNC_LABEL]=true
check "the readable one furthest ahead, last seen synchronized, is" 1 "$(candidates 0 1 2)"
pa_reset; REPLICAS=3; LSNS[0]='A|100'; LSNS[1]='A|200'; LSNS[2]=fail; LABELS[grif-mssql-2|$SYNC_LABEL]=true
check "the unreadable one (not known to be behind) still goes by its label, the one behind never" 2 "$(candidates 0 1 2)"
pa_reset; REPLICAS=3; LSNS[0]='A|100'; LSNS[1]='A|200'; LSNS[2]=fail; LABELS[grif-mssql-0|$LABEL]=primary
check "not even the last primary, once it is shown to be behind" "" "$(candidates 0 1 2)"
pa_reset; REPLICAS=3; LSNS[0]='A|200'; LSNS[1]='A|200'; promote_any 0 1 >/dev/null
check "a replica down (it may be ahead): the labels decide, as before" "0|0" "$TRIED|$PROMOTED"
pa_reset; REPLICAS=3; LSNS[0]='A|100'; LSNS[1]='A|200'; promote_any 0 1 >/dev/null
check "but never one shown to be behind another that answers (review: its label can be stale)" "|" "$TRIED|$PROMOTED"
terminating() { [[ " ${TERMINATING:-} " = *" ${1##*-} "* ]]; }
pa_reset; TERMINATING=1; LSNS[0]='A|100'; LSNS[1]='A|200'; promote_any 0 1 >/dev/null
check "a pod being deleted is never promoted, though its log is the longest: the other, last seen synchronized" "0" "$TRIED"
unset TERMINATING

# --- the last primary SQL Server names: it has every commit, whatever labels and log positions say ---
# The drill (2026-12-09): a restarted primary reports no log position while it resolves, so a standby that was behind
# looked furthest ahead. Both servers still name the last primary, and only it was writing.
VIEWS=()
named_view() { echo "${VIEWS[$1]:-}"; }
pa_reset; VIEWS=(grif-mssql-1 grif-mssql-1); LSNS[0]='A|200'; LSNS[1]='A|0'; LABELS[grif-mssql-0|$SYNC_LABEL]=true
check "every server names the same last primary, up: only it, though the other's log is longer" "1" "$(candidates 0 1)"
pa_reset; VIEWS=(grif-mssql-1 grif-mssql-1); LSNS[0]='A|200'; LSNS[1]='A|0'; REFUSES="1"; promote_any 0 1 >/dev/null
check "it refuses: the other is not tried (it may be behind)" "1|" "$TRIED|$PROMOTED"
pa_reset; VIEWS=(grif-mssql-0 grif-mssql-1); LSNS[0]='A|200'; LSNS[1]='A|100'; LABELS[grif-mssql-0|$SYNC_LABEL]=true
check "the servers name different ones: not trusted, the logs and labels decide as before" "0" "$(candidates 0 1 | head -1)"
pa_reset; VIEWS=(grif-mssql-1 grif-mssql-1); LSNS[0]='A|200'; LABELS[grif-mssql-0|$SYNC_LABEL]=true
check "named, but not up (only the other answers): the labels decide as before" "0" "$(candidates 0)"
pa_reset; VIEWS=("" ""); LSNS[0]='A|200'; LSNS[1]='A|100'
check "none named: the logs decide as before" "0" "$(candidates 0 1 | head -1)"
pa_reset; LABELS=(); VIEWS=(grif-mssql-0 grif-mssql-0); LSNS[0]='A|200'
check "a replica down: the one that answers is not promoted on its own say-so (its partner may have newer commits)" "" "$(candidates 0)"
check "the failover queries have timeouts (a replica that hangs after the up check never stops the loop)" 2 "$(grep -cE '^(named_view|lsns)\(\) \{ QUERY_TIMEOUT=30' "$here/../../files/mssql-ag-controller.sh")"
check "log positions: the hardened one wherever there is one, the log's end only without (one unit for every replica)" 1 "$(grep -q 'NULLIF(CAST(CAST(drs.last_hardened_lsn' "$here/../../files/mssql-ag-controller.sh" && echo 1)"
pa_reset; VIEWS=(grif-mssql-0 grif-mssql-0 ); LSNS[0]='A|0'; LSNS[1]='A|500'
check "named and up, though its position is unreadable: it is the one" "0" "$(candidates 0 1)"

# --- sick_primary: a primary that keeps failing, or stays silent, is restarted ---
sp_reset() {
  rb_reset; reset; SICK_POD="" SICK_TIMES=() SICK_ACTED_AT="" NOW=1000 NO_PRIMARY_SINCE=1000
  LABELS[grif-mssql-1|$LABEL]=primary; LABELS[grif-mssql-0|$SYNC_LABEL]=true
  OBJ[grif-mssql-1]=$(running_pod_json grif-mssql-1)
}
# One episode of "no primary" at time $1.
episode() { NOW=$1; NO_PRIMARY_SINCE=$1; sick_primary 1 0 >>"$SP_LOG"; }
SP_LOG=$(mktemp)
DELP="api DELETE grif-mssql-1"
sp_reset; episode 1000; episode 2300
check "twice in an hour: left alone" "" "$(changes)"
# The drill (tests/mssql-ag-drill) waits on these lines to drop the primary again: one a drop, with the count so far.
check "each drop is logged once, with the count so far" "grif-mssql-1, the primary, dropped out: 1 of 3 within 3600s|grif-mssql-1, the primary, dropped out: 2 of 3 within 3600s" "$(grep 'dropped out' "$SP_LOG" | paste -sd '|')"
episode 2900
check "a third time within the hour, a standby synchronized: restarted" "$DELP" "$(changes)"
sp_reset; episode 1000; episode 5000; episode 9000
check "three times, hours apart: left alone" "" "$(changes)"
sp_reset; LABELS[grif-mssql-0|$SYNC_LABEL]=false; episode 1000; episode 1100; episode 1200
check "flapping with no synchronized standby: not restarted (it is still serving)" "" "$(changes)"
sp_reset; LABELS[grif-mssql-0|$SYNC_LABEL]=false; NOW=1299; sick_primary "" 0 >/dev/null
check "silent under five minutes: left alone" "" "$(changes)"
NOW=1300; sick_primary "" 0 >/dev/null
check "silent five minutes: restarted, synchronized standby or not" "$DELP" "$(changes)"
# Review (#775): the grace period each restart gives. Dropping out (a synchronized standby): none in the DeleteOptions,
# so the pod's own (120 s) applies and its preStop can wait for the hand-over and shut down. Silent (no primary, no
# hand-over possible, the preStop's logins time out): 30 s, so a hung server is killed then, not after 120.
GRACE_LOG=$(mktemp)
eval "$(declare -f api_call | sed '1s/api_call/real_api_call/')"
grace_of() { local a; for a in "$@"; do [[ "$a" = --body-data=* ]] || continue; if [[ "$a" =~ \"gracePeriodSeconds\":([0-9]+) ]]; then echo "${BASH_REMATCH[1]}"; else echo pod; fi; done; }
api_call() { [[ "$1" = DELETE ]] && grace_of "$@" >> "$GRACE_LOG"; real_api_call "$@"; }
sp_reset; : >"$GRACE_LOG"; episode 1000; episode 2300; episode 2900
check "a primary that dropped out three times: the pod's own grace period" pod "$(cat "$GRACE_LOG")"
sp_reset; : >"$GRACE_LOG"; LABELS[grif-mssql-0|$SYNC_LABEL]=false; NOW=1300; sick_primary "" 0 >/dev/null
check "a silent one: 30 s" 30 "$(cat "$GRACE_LOG")"
eval "$(declare -f real_api_call | sed '1s/real_api_call/api_call/')"
: >"$CALLS_LOG"; OBJ[grif-mssql-1]=$(running_pod_json grif-mssql-1); NOW=2000; sick_primary "" 0 >/dev/null
check "not again within the hour" "" "$(changes)"
sp_reset; OBJ[grif-mssql-1]=$(running_pod_json grif-mssql-1 Pending); NOW=1400; sick_primary "" 0 >/dev/null
check "a pod that isn't Running is the StatefulSet's to bring back" "" "$(changes)"
sp_reset; unset "LABELS[grif-mssql-1|$LABEL]"; NOW=1400; sick_primary "" 0 >/dev/null
check "no pod labeled primary: nothing to restart" "" "$(changes)"
rm -f "$SP_LOG"
check "the reconcile's no-primary path restarts a sick primary, then promotes" 1 "$([[ "$rec" == *'sick_primary "$new" "${up[@]}"'*'promote_any "${up[@]}"'* ]] && echo 1)"

# --- review findings on the sick-primary restart ---
sp_reset; NOW=1400; sick_primary "" 0 1 >/dev/null
check "a primary that answers (back, waiting to be promoted) is not deleted: its label says it has every commit" "" "$(changes)"
sp_reset; REPLICAS=3; LABELS[grif-mssql-0|$SYNC_LABEL]=false; NOW=1400; sick_primary "" 0 >/dev/null
check "silent, another replica down too: not deleted (nothing could be proven current afterwards)" "" "$(changes)"
sp_reset; AFTER=600; NOW=1400; sick_primary "" 0 >/dev/null
check "a long afterSeconds: no restart before the failover delay has passed" "" "$(changes)"
NOW=1870; sick_primary "" 0 >/dev/null
check "and then after it" "$DELP" "$(changes)"
unset AFTER
sp_reset; ERR[DELETE grif-mssql-1]=1; NOW=1400; sick_primary "" 0 >/dev/null; unset "ERR[DELETE grif-mssql-1]"; : >"$CALLS_LOG"
NOW=1430; sick_primary "" 0 >/dev/null
check "a delete that failed is tried again, not counted for the hour" "$DELP" "$(changes)"
reset
check "automatic: a role that can't be read keeps the label" "" "$(role_label '')"
# Every replica down: the silent timer starts over, so one that returns late isn't deleted at once.
NO_PRIMARY_SINCE=$(q() { return 1; }; NO_PRIMARY_SINCE=1000; reconcile >/dev/null; echo "$NO_PRIMARY_SINCE")
check "no SQL Server answering: the silent timer is reset" "" "$NO_PRIMARY_SINCE"
rec=$(declare -f reconcile_pass)
check "the reconcile's up check and role query time out (a hung server never stops the loop)" 1 "$([[ "$rec" == *'QUERY_TIMEOUT=15 q "$h" "SELECT 1"'* && "$rec" == *'QUERY_TIMEOUT=30 q "$(host "$i")" "SELECT role_desc'* ]] && echo 1)"
check "a replica whose endpoint setup fails doesn't end the pass" "" "$(grep -F 'ALL || return' <<< "$rec")"

# --- a primary whose queries fail partway through a pass (the drill, 2026-12-09) ---
# A pause that begins after the up check stalls the pass in its own timeouts, so the primary is never seen missing:
# every failed query to its host counts, once an episode.
TF=$(mktemp); FAIL_LOG=$TF
failed_host() { : >"$TF"; (. "$here/../../files/mssql-ag-controller.sh"; SQLCMD=$FAKE_SQLCMD; SA_PASSWORD=x; FAIL_LOG=$TF FAKE_SQLCMD_MODE=$1 q h1.svc "SELECT 1" >/dev/null 2>&1); cat "$TF"; }
check "a connection that times out counts against its host" "h1.svc" "$(failed_host timeout)"
check "so does SQL Server out of memory (error 701)" "h1.svc" "$(failed_host oom)"
check "so does a query a frozen server never answers" "h1.svc" "$(Q_LIMIT=2 failed_host hang)"
check "a SQL error that is no sign of a sick server does not" "" "$(failed_host error)"
check "nor a sqlcmd killed by something other than the clock (the controller's own OOM kill)" "" "$(failed_host killed)"
trouble() { echo "${1:-$(host 1)}" >"$TF"; note_trouble >/dev/null; }
tr_reset() { sp_reset; : >"$TF"; }
tr_reset; NOW=1000; trouble; NOW=1010; trouble
check "failures within half a minute are one episode" 1 "${#SICK_TIMES[@]}"
NOW=1100; trouble; NOW=1200; trouble
check "separate episodes add up, and three with a synchronized standby restart the primary" "$DELP" "$(changes)"
tr_reset; NOW=1000; trouble "$(host 0)"; NOW=1100; trouble "$(host 0)"; NOW=1200; trouble "$(host 0)"
check "failures of another host are not the primary's" "|0" "$(changes)|${#SICK_TIMES[@]}"
: >"$TF"; NOW=1300; note_trouble >/dev/null
check "no failure, no episode" "" "$(changes)"
# The third drop can land mid-pass: that pass has just seen the recovered primary, with the standby still reconnecting.
# The strikes are looked at again on later passes, until a standby is synchronized.
quiet() { : >"$TF"; NOW=$1; note_trouble >/dev/null; }
three_drops() { tr_reset; LABELS[grif-mssql-0|$SYNC_LABEL]=false; NOW=1000; trouble; NOW=1100; trouble; NOW=1200; trouble; }
three_drops; quiet 1205
check "three drops, no synchronized standby: not restarted, on that pass or a quiet one" "" "$(changes)"
LABELS[grif-mssql-0|$SYNC_LABEL]=true; quiet 1210
check "the standby synchronized again: restarted on the next pass, though that one had no trouble" "$DELP" "$(changes)"
check "the restart clears the strikes" 0 "${#SICK_TIMES[@]}"
three_drops; LABELS[grif-mssql-0|$SYNC_LABEL]=true; quiet 4600
check "the first drop over an hour old by then: left alone" "|2" "$(changes)|${#SICK_TIMES[@]}"
three_drops; LABELS[grif-mssql-1|$LABEL]=secondary; LABELS[grif-mssql-0|$LABEL]=primary; quiet 1210
LABELS[grif-mssql-1|$LABEL]=primary; LABELS[grif-mssql-0|$LABEL]=secondary; LABELS[grif-mssql-0|$SYNC_LABEL]=true; quiet 1300
check "another primary in between: its strikes are forgotten" "|0" "$(changes)|${#SICK_TIMES[@]}"
tr_reset; NOW=1000; trouble; NOW=1100; trouble; NOW=1200; trouble; : >"$CALLS_LOG"
LABELS[grif-mssql-0|$SYNC_LABEL]=false; NOW=1300; trouble; NOW=1400; trouble; NOW=1500; trouble
LABELS[grif-mssql-0|$SYNC_LABEL]=true; quiet 1510; quiet 2000
check "restarted less than an hour ago: not again on a quiet pass" "" "$(changes)"
# Review: quiet passes act only while the last drop is recent (five minutes), not for the whole hour.
three_drops; LABELS[grif-mssql-0|$SYNC_LABEL]=true; quiet 1500
check "the standby synchronized five minutes after the last drop: left alone (the primary has been healthy since)" "|3" "$(changes)|${#SICK_TIMES[@]}"
three_drops; LABELS[grif-mssql-0|$SYNC_LABEL]=true; quiet 1499
check "and just under five minutes: restarted" "$DELP" "$(changes)"
# Review: the only synchronized standby shutting down still answers, labeled synchronized; it can't take over.
tr_reset; TERMINATING=0; NOW=1000; trouble; NOW=1100; trouble; NOW=1200; trouble
check "three drops, the synchronized standby terminating: not restarted" "" "$(changes)"
unset TERMINATING; quiet 1210
check "and once it has gone (not terminating, still synchronized): restarted" "$DELP" "$(changes)"
# Review: a primary just restarted still answers while it stops, so rebuilds in the same pass would see a healthy group
# and could take the only standby out.
tr_reset; HEALTHY=1; UP=(0 1); annotate grif-mssql-0 node-a; NOW=1000; trouble; NOW=1100; trouble; NOW=1200; trouble
: >"$CALLS_LOG"; run_rebuilds
check "restarted on a pass with trouble: no rebuild after it in that pass" "|" "$(changes)|$HEALTHY"
three_drops; HEALTHY=1; UP=(0 1); annotate grif-mssql-0 node-a; LABELS[grif-mssql-0|$SYNC_LABEL]=true; quiet 1210
: >"$CALLS_LOG"; run_rebuilds
check "restarted on a quiet pass: no rebuild after it in that pass" "|" "$(changes)|$HEALTHY"
rm -f "$TF"; unset FAIL_LOG
rec=$(declare -f reconcile_pass)
check "a replica whose group query fails is not told to join (it may be the primary, already in the group)" 1 "$([[ "$rec" == *'n=$(q "$h" "SELECT COUNT(*) FROM sys.availability_groups WHERE name = '"'"'$AG'"'"'") || continue'* ]] && echo 1)"
check "the reconcile makes its pass, then notes the primary's trouble" 1 "$(wrapper=$(declare -f reconcile); [[ "$wrapper" == *reconcile_pass*note_trouble* ]] && echo 1)"

# --- the reconcile's "is it there" questions: a query that fails is not an answer, so nothing is made or joined ---
# Stub SQL Servers: the group count each data replica answers (GROUP_ON["<i>"], "fail": its query fails), the
# witness's (WGROUP), the primary's listing of the witness (WLISTED), and roles (ROLE_OF). Statements are recorded
# with their host: the ordinal, or w for the witness.
declare -A GROUP_ON ROLE_OF CERT_ON SEQ_OF
short() { local s=${1%%.*}; if [[ "$s" = "$WITNESS" ]]; then echo w; else echo "${s##*-}"; fi; }
q() {
  local h v; h=$(short "$1"); record "q $h $2"
  case "$2" in
    "SELECT 1") [[ " ${DOWN:-} " = *" $h "* ]] && return 124; return 0 ;;
    *"GROUP BY ar.replica_server_name"*) [[ -n "${SYNC_FAIL:-}" ]] && return "$SYNC_FAIL"; printf '%s\n' "${SYNC_ROWS[@]}" ;;
    *"COUNT(*) FROM sys.certificates"*) v=${CERT_ON[$h]:-1}; [[ "$v" = fail ]] && return 1; echo "$v" ;;
    *"sequence_number"*) v=${SEQ_OF[$h]:-}; [[ "$v" = fail ]] && return 1; echo "$v" ;;
    *"cluster_type_desc"*) echo "$CT" ;;
    *"FROM sys.availability_groups WHERE name"*)
      if [[ "$h" = w ]]; then v=$WGROUP; else v=${GROUP_ON[$h]:-0}; fi
      [[ "$v" = fail ]] && return 1
      echo "$v" ;;
    *"ar.replica_server_name = N'$WITNESS'"*) [[ "$WLISTED" = fail ]] && return 1; echo "$WLISTED" ;;
    "SELECT ar.replica_server_name FROM"*) printf '%s\n' grif-mssql-0 grif-mssql-1 "$WITNESS" ;;
    *"SELECT role_desc"*) echo "${ROLE_OF[$h]:-}" ;;
    *"last_connect_error_number"*) echo "1|NULL" ;;
  esac
  return 0
}
gr_reset() { rb_reset; reset; CERT_ON=(); SEQ_OF=(); GROUP_ON=([0]=1 [1]=1); ROLE_OF=([0]=SECONDARY [1]=PRIMARY); WGROUP=1; WLISTED=1; DOWN=""; SYNC_ROWS=(); SYNC_FAIL=""; PENDING_PROMOTION=""; }
run_rp() { (reconcile_pass >/dev/null 2>&1); }
# These stubbed SQL Servers again, for the metrics' tests further down.
GR_Q=$(declare -f q)
WJOINS="ADD REPLICA ON N'grif-mssql-w-0'|q w ALTER AVAILABILITY GROUP \[grif\] JOIN"
gr_reset; AUTO=0; GROUP_ON=([0]=0 [1]=0); ROLE_OF=(); run_rp
check "a first deploy (every replica answers without the group): it is made on the first" 1 "$(call_lines | grep -c '^q 0 CREATE AVAILABILITY GROUP')"
gr_reset; AUTO=0; GROUP_ON=([0]=0 [1]=fail); ROLE_OF=(); run_rp
check "the first has no group but another's query failed (it may be the primary): not made" 0 "$(call_lines | grep -c 'CREATE AVAILABILITY GROUP')"
gr_reset; AUTO=0; GROUP_ON=([0]=0 [1]="?"); ROLE_OF=(); run_rp
check "nor when one answers nothing readable" 0 "$(call_lines | grep -c 'CREATE AVAILABILITY GROUP')"
gr_reset; run_rp
check "the witness listed and joined: left alone" 0 "$(call_lines | grep -cE "$WJOINS")"
gr_reset; WLISTED=0; WGROUP=0; run_rp
check "the witness neither listed nor joined: added, and told to join" 2 "$(call_lines | grep -cE "$WJOINS")"
gr_reset; WLISTED=fail; run_rp
check "the primary's listing of the witness failed: not added" 0 "$(call_lines | grep -c "ADD REPLICA ON N'grif-mssql-w-0'")"
gr_reset; WGROUP=fail; run_rp
check "the witness's own group query failed: not told to join" 0 "$(call_lines | grep -c 'q w ALTER AVAILABILITY GROUP \[grif\] JOIN')"

# --- "is it there" for the certificate, and the split brain's sequence numbers: a query that fails is no answer ---
gr_reset; AUTO=0; CERT_ON=([0]=0 [1]=fail); run_rp
check "the first replica has no certificate, another's query failed (it may have it): no new one made" 0 "$(call_lines | grep -c 'CREATE CERTIFICATE ag_cert WITH SUBJECT')"
gr_reset; AUTO=0; CERT_ON=([0]=0 [1]=0); run_rp
check "every replica answers without one (a first deploy): made on the first" 1 "$(call_lines | grep -c '^q 0 .*CREATE CERTIFICATE ag_cert WITH SUBJECT')"
gr_reset; AUTO=0; CERT_ON=([0]=1 [1]=fail); run_rp
check "a replica whose certificate query failed is not given a copy (it may have one)" 0 "$(call_lines | grep -c '^q 1 .*CREATE CERTIFICATE ag_cert FROM BINARY')"
gr_reset; AUTO=0; CERT_ON=([0]=1 [1]=0); run_rp
check "one that answers without it gets the copy" 1 "$(call_lines | grep -c '^q 1 .*CREATE CERTIFICATE ag_cert FROM BINARY')"
gr_reset; ROLE_OF=([0]=PRIMARY [1]=PRIMARY); SEQ_OF=([0]=7 [1]=5); run_rp
check "two primaries, the sequence numbers read: the older one restarted" 1 "$(call_lines | grep -c '^api DELETE grif-mssql-1$')"
gr_reset; ROLE_OF=([0]=PRIMARY [1]=PRIMARY); SEQ_OF=([0]=fail [1]=5); run_rp
check "two primaries, one's sequence number unreadable (it may be the newer): neither restarted" 0 "$(call_lines | grep -c '^api DELETE')"

# Review: in manual mode the sequence number is never needed: one that can't be read still labels both conflict.
gr_reset; AUTO=0; ROLE_OF=([0]=PRIMARY [1]=PRIMARY); SEQ_OF=([0]=fail [1]=5)
(label() { record "label $1 $2"; }; reconcile_pass >/dev/null 2>&1)
check "manual, two primaries, a sequence number unreadable: both labeled conflict, so clients stop writing to either" \
  "label grif-mssql-0 conflict|label grif-mssql-1 conflict" "$(call_lines | grep '^label' | paste -sd'|')"
gr_reset; AUTO=0; ROLE_OF=([0]=PRIMARY [1]=PRIMARY); SEQ_OF=([0]=7 [1]=5)
(label() { record "label $1 $2"; }; reconcile_pass >/dev/null 2>&1)
check "manual, two primaries, both read: conflict, as before" "label grif-mssql-0 conflict|label grif-mssql-1 conflict" "$(call_lines | grep '^label' | paste -sd'|')"

# Review: a replica that doesn't answer may hold the only certificate (the others rebuilt): none is made then.
gr_reset; AUTO=0; CERT_ON=([0]=0); DOWN=1; run_rp
check "the first replica answers without the certificate, another doesn't answer (it may hold it): none made" 0 "$(call_lines | grep -c 'CREATE CERTIFICATE ag_cert WITH SUBJECT')"
check "and says why" 1 "$(gr_reset; AUTO=0; CERT_ON=([0]=0); DOWN=1; reconcile_pass 2>&1 | grep -c 'not making it')"

# --- a promotion with no answer (PENDING_PROMOTION): no other replica is promoted until it is settled ---
gr_reset; REPLICAS=3; GROUP_ON=([0]=1 [1]=1 [2]=1); ROLE_OF=([0]=SECONDARY [1]=PRIMARY); DOWN=2; SYNC_ROWS=("grif-mssql-0|0")
TERMINATING=1; PENDING_PROMOTION=2
(promote() { record "promote $1"; }; pending_promotion() { :; }; reconcile_pass >/dev/null 2>&1)
check "the primary stopping while another replica's promotion is unknown: no handover (two could end up primary)" 0 "$(call_lines | grep -c '^promote')"
gr_reset; REPLICAS=3; GROUP_ON=([0]=1 [1]=1 [2]=1); ROLE_OF=([0]=SECONDARY [1]=PRIMARY); DOWN=2; SYNC_ROWS=("grif-mssql-0|0")
TERMINATING=1
(promote() { record "promote $1"; }; reconcile_pass >/dev/null 2>&1)
check "and with none pending, the handover goes ahead" 1 "$(call_lines | grep -c '^promote 0$')"
unset TERMINATING

check "the reconcile settles a pending promotion with the replica's role, once the roles are read" 1 \
  "$(r=$(declare -f reconcile_pass); r=${r#*'SELECT role_desc'}; [[ "$r" == *'pending_promotion "'* ]] && echo 1)"
# pending_promotion <the pending replica's role this pass, empty if it wasn't read>, in this shell (its state is kept).
ppod() { # uid restarts [phase] [deletionTimestamp]
  local del=""; [[ -n "${4:-}" ]] && del=", \"deletionTimestamp\": \"$4\""
  printf '{"kind": "Pod", "metadata": {"name": "grif-mssql-1", "uid": "%s"%s, "ownerReferences": [{"uid": "sts-uid"}]}, "status": {"phase": "%s", "containerStatuses": [{"restartCount": %s}]}}' "$1" "$del" "${3:-Running}" "$2"
}
pp_reset() { rb_reset; NOW=5100; PENDING_PROMOTION=1; PENDING_AT=5000; PENDING_POD="uid-a|3"; PENDING_RESTARTED=""; OBJ[grif-mssql-1]=$(ppod uid-a 3); }
run_pp() { local log; log=$(mktemp); pending_promotion "$1" >"$log"; OUT=$(<"$log"); rm -f "$log"; }
pp_reset; run_pp SECONDARY
check "its role read as SECONDARY: settled, the others may be promoted again" "" "$PENDING_PROMOTION"
pp_reset; run_pp PRIMARY
check "read as PRIMARY: settled (it is the primary)" "" "$PENDING_PROMOTION"
pp_reset; run_pp ""
check "its role not read, its pod the same: still pending, nothing done" "1|" "$PENDING_PROMOTION|$(changes)"
check "and says no other is promoted" 1 "$([[ "$OUT" == *"grif-mssql-1"*"no other replica is promoted"* ]] && echo 1)"
pp_reset; run_pp RESOLVING
check "RESOLVING is no answer either" 1 "$PENDING_PROMOTION"
pp_reset; OBJ[grif-mssql-1]=$(ppod uid-a 4); run_pp ""
check "its SQL Server restarted (the container's restart count): the statement died with it, settled" "" "$PENDING_PROMOTION"
pp_reset; OBJ[grif-mssql-1]=$(ppod uid-b 0); run_pp ""
check "its pod made again (another uid): settled" "" "$PENDING_PROMOTION"
pp_reset; unset "OBJ[grif-mssql-1]"; run_pp ""
check "its pod gone: settled" "" "$PENDING_PROMOTION"
pp_reset; ERR[GET grif-mssql-1]=1; NOW=9000; run_pp ""
check "its pod can't be read: still pending, nothing done" "1|" "$PENDING_PROMOTION|$(changes)"
# Never deadlocked: a replica that stays without an answer for PENDING_RESTART_AFTER (300 s) more is restarted once,
# which ends the statement, and its new pod settles it.
pp_reset; NOW=5299; run_pp ""
check "no answer for under five more minutes: left" "" "$(changes)"
NOW=5300; run_pp ""
check "five minutes: its pod restarted, so the statement can't still run" "api DELETE grif-mssql-1|1" "$(changes)|$PENDING_PROMOTION"
# Review (#775): 30 s, not the pod's own: a replica with no role has nothing to hand over, and while its pod stops
# no other replica can be promoted.
eval "$(declare -f api_call | sed '1s/api_call/real_api_call/')"
api_call() { [[ "$1" = DELETE ]] && grace_of "$@" >> "$GRACE_LOG"; real_api_call "$@"; }
pp_reset; : >"$GRACE_LOG"; NOW=5300; run_pp ""
check "the pending promotion's replica: 30 s" 30 "$(cat "$GRACE_LOG")"
eval "$(declare -f real_api_call | sed '1s/real_api_call/api_call/')"
check "and says so" 1 "$([[ "$OUT" == *"Restarting grif-mssql-1"* ]] && echo 1)"
: >"$CALLS_LOG"; OBJ[grif-mssql-1]=$(ppod uid-a 3); NOW=5400; run_pp ""
check "not restarted twice while the first restart is still going" "" "$(changes)"
OBJ[grif-mssql-1]=$(ppod uid-b 0); run_pp ""
check "its new pod settles it" "" "$PENDING_PROMOTION"
pp_reset; OBJ[grif-mssql-1]=$(ppod uid-a 3 Running 2026-01-01T00:00:00Z); NOW=5300; run_pp ""
check "a pod already being deleted is not deleted again" "" "$(changes)"
pp_reset; PENDING_POD=""; NOW=5300; run_pp ""; OBJ[grif-mssql-1]=$(ppod uid-b 0); run_pp ""
check "its pod unread when the promotion was made: restarted on time all the same, and the new pod settles it" "" "$PENDING_PROMOTION"
PENDING_PROMOTION=""

# --- adding a database: its full backup (BACKUP TO NUL) reads the whole database, so it runs beside the loop ---
q() {
  record "q $2 FAIL_LOG=${FAIL_LOG:-} T=${QUERY_TIMEOUT:-}"
  case "$2" in
    *"FROM sys.databases"*) echo db1 ;;
    *BACKUP*) sleep 2 ;;
  esac
  return 0
}
: >"$CALLS_LOG"; ADDING=(); SECONDS=0; FAIL_LOG=/tmp/not-used
add_databases primary-host >/dev/null; add_databases primary-host >/dev/null; elapsed=$SECONDS; wait
check "a database's add doesn't hold up the pass (a primary frozen meanwhile is still failed over)" 1 "$((elapsed < 2))"
check "and one still running isn't started again by the next pass" 1 "$(call_lines | grep -c BACKUP)"
add_databases primary-host >/dev/null; wait
check "once it has ended (killed at its limit, or failed), the next pass starts it again" 2 "$(call_lines | grep -c BACKUP)"
check "its limit is its own, 6 h, and running out of it doesn't count against the primary" 1 "$(call_lines | grep BACKUP | head -1 | grep -c 'FAIL_LOG= T=21600$')"
: >"$CALLS_LOG"; ADD_DATABASE_TIMEOUT=7200 add_databases primary-host >/dev/null; wait
check "ADD_DATABASE_TIMEOUT sets it" 1 "$(call_lines | grep BACKUP | grep -c 'T=7200$')"
unset FAIL_LOG
check "the reconcile adds databases through add_databases" 1 "$(declare -f reconcile_pass | grep -c 'add_databases "$ph"')"

# --- seeding: granted when a replica needs it, not on every pass (each grant starts a seeding operation) ---
seed() { : >"$CALLS_LOG"; MISSING=$1; grant_seeding h "$2"; call_lines | grep -c "GRANT CREATE ANY DATABASE"; }
q() { record "q $2"; [[ "$2" = *availability_databases_cluster* ]] && echo "$MISSING"; return 0; }
check "joined and has every database: no grant" 0 "$(seed 0 "")"
check "just joined: granted" 1 "$(seed 0 1)"
check "a database of the group it lacks: granted" 1 "$(seed 2 "")"
check "the question failed: no grant (it is asked again next pass)" 0 "$(seed "" "")"
check "the reconcile grants only through grant_seeding" "" "$(declare -f reconcile_pass | grep 'GRANT CREATE ANY DATABASE')"

# --- endpoint: the grant only when it is missing (SQL Server keeps a new permission cache for every GRANT, even one
# that changes nothing, so granting on every pass grows its memory without end) ---
ep_sql=$(q() { case "$2" in *sys.certificates*) echo 1 ;; *) printf '%s\n' "$2" ;; esac; }; endpoint source-host h ALL)
check "the connect permission is granted only when ag_login lacks it" 1 "$([[ "$ep_sql" == *"IF NOT EXISTS (SELECT 1 FROM sys.server_permissions"*"ag_login"*") GRANT CONNECT ON ENDPOINT::Hadr_endpoint TO ag_login"* ]] && echo 1)"

# --- metrics (METRICS_DIR): what it does, for Prometheus, after scripted scenarios ---
# mrun [-s <snapshot>] <scenario...>: the scenario in a fresh copy of the controller (real q, api and the rest; the
# scenario stubs what it needs) with metrics on, then its metrics as the sidecar serves them
# (files/mssql-ag-metrics.cgi, headers cut): at the end, or as they were when the scenario called snap <snapshot>.
CTL="$here/../../files/mssql-ag-controller.sh"
CGI="$here/../../files/mssql-ag-metrics.cgi"
serve() { METRICS_DIR=$1 sh "$CGI" | tr -d '\r' | sed '1,/^$/d'; }
snap() { serve "$M_DIR" > "$M_DIR/snap.$1"; }
mrun() {
  local d s=""; d=$(mktemp -d)
  [[ "$1" = -s ]] && { s=$2; shift 2; }
  (export METRICS_DIR=$d; . "$CTL"; SQLCMD=$FAKE_SQLCMD; SA_PASSWORD=x; PW_SQL=x; FAIL_LOG=""; metrics_init; "$@") >/dev/null 2>&1
  if [[ -n "$s" ]]; then cat "$d/snap.$s"; else serve "$d"; fi
  rm -rf "$d"
}
# The value of series $2 (exactly as written) in metrics $1; nothing when it isn't there.
mval() { awk -v s="$2" '$1 == s { print $2 }' <<< "$1"; }
# Whether metrics $1 are valid text exposition: every sample's metric has a TYPE before it, no series twice, every
# value a number, every label quoted.
valid() {
  awk '
    /^# TYPE / { typed[$3] = $4; next }
    /^#/ { next }
    {
      name = $1; sub(/\{.*/, "", name); base = name
      sub(/_(bucket|sum|count)$/, "", base)
      if (!(name in typed) && !((base in typed) && typed[base] == "histogram")) { print "untyped: " $0; bad = 1 }
      if (seen[$1]++) { print "twice: " $1; bad = 1 }
      if ($2 !~ /^-?[0-9]+(\.[0-9]+)?$/) { print "value: " $0; bad = 1 }
      if ($1 ~ /\{/ && $1 !~ /^[a-z_]+\{([a-z_]+="[^"]*",)*[a-z_]+="[^"]*"\}$/) { print "labels: " $0; bad = 1 }
      if (NF != 2) { print "fields: " $0; bad = 1 }
    }
    END { exit bad }' <<< "$1"
}
P=mssql_ag_controller_

out=$(mrun true)
check "metrics: at start, valid exposition" "" "$(valid "$out")"
check "the start time and the settings, for alerts and dashboards" 1 "$([[ -n "$(mval "$out" ${P}start_time_seconds)" && "$(mval "$out" "${P}setting{setting=\"sick_strikes\"}")" = 3 && "$(mval "$out" "${P}setting{setting=\"automatic_failover\"}")" = 1 && "$(mval "$out" "${P}setting{setting=\"query_timeout_seconds\"}")" = 60 ]] && echo 1)"
check "the group it manages" 1 "$(mval "$out" "${P}info{ag=\"grif\",availability_mode=\"SYNCHRONOUS_COMMIT\",cluster_type=\"EXTERNAL\"}")"
check "every metric has its HELP and TYPE, samples or not" "$((${#M_META[@]} + 1))" "$(grep -c "^# TYPE ${P}" <<< "$out")"
check "no pass has ended yet: no finish time (an alert takes the start time instead)" "" "$(mval "$out" ${P}pass_finished_timestamp_seconds)"
# Review (#772): the promotion's limit is the one promote uses; automatic failover's settings only while it is on.
check "the promotion's limit, as promote uses it" "$PROMOTION_TIMEOUT" "$(mval "$out" "${P}setting{setting=\"promotion_timeout_seconds\"}")"
manual=$(AUTO=0; mrun true)
check "automatic failover off: its switch 0, the settings that apply without it" "0|60|20" "$(mval "$manual" "${P}setting{setting=\"automatic_failover\"}")|$(mval "$manual" "${P}setting{setting=\"query_timeout_seconds\"}")|$(mval "$manual" "${P}setting{setting=\"interval_seconds\"}")"
check "and none of its own (failover delay, promotion limit, sick primary, witness)" "" "$(grep -E "^${P}setting\{setting=\"(failover_after|promotion_timeout|pending_restart|sick_|witness_|sync_)" <<< "$manual")"

# The event counters known up front, at 0 from the start: a series that first appears at 1 has no earlier sample, so
# Prometheus' increase() and rate() never count that first event (an alert on 3 timeouts would need 4). Only the
# combinations that can happen with these settings.
init=$(AUTO=1 REPLICAS=2 WITNESS=grif-mssql-w-0 REBUILD="" MAINTENANCE=""; mrun true)
zeros() { local s v; for s in "$@"; do v=$(mval "$init" "$P$s"); printf '%s|' "${v:-missing}"; done; }
check "at start: every reason a promotion is blocked, at 0" "0|0|0|0|0|0|" "$(zeros 'promotions_blocked_total{reason="no_safe_replica"}' 'promotions_blocked_total{reason="refused"}' 'promotions_blocked_total{reason="failed"}' 'promotions_blocked_total{reason="pending_promotion"}' 'promotions_blocked_total{reason="handover_no_synchronized"}' 'promotions_blocked_total{reason="handover_unread"}')"
check "the probe of each replica and the witness, no_answer and out_of_memory (an alert on queries timing out), at 0" "0|0|0|0|0|0|" "$(zeros 'queries_total{op="probe",replica="grif-mssql-0",result="no_answer"}' 'queries_total{op="probe",replica="grif-mssql-1",result="out_of_memory"}' 'queries_total{op="probe",replica="grif-mssql-w-0",result="no_answer"}' 'queries_total{op="probe",replica="grif-mssql-w-0",result="out_of_memory"}' 'queries_total{op="probe",replica="grif-mssql-1",result="no_answer"}' 'queries_total{op="probe",replica="grif-mssql-0",result="out_of_memory"}')"
check "each replica's promotions by trigger and result, at 0" "0|0|0|0|" "$(zeros 'promotions_total{replica="grif-mssql-0",trigger="failover",result="promoted"}' 'promotions_total{replica="grif-mssql-1",trigger="handover",result="promoted"}' 'promotions_total{replica="grif-mssql-1",trigger="failover",result="no_answer"}' 'promotions_total{replica="grif-mssql-0",trigger="failover",result="refused"}')"
check "drops, restarts by reason, split brains, settled promotions, the witness's recoveries, at 0" "0|0|0|0|0|0|0|0|0|0|" "$(zeros 'primary_drops_total{pod="grif-mssql-1"}' 'pod_deletes_total{pod="grif-mssql-0",reason="sick_primary_drops",result="ok"}' 'pod_deletes_total{pod="grif-mssql-1",reason="old_primary",result="failed"}' 'pod_deletes_total{pod="grif-mssql-w-0",reason="witness_stuck",result="ok"}' 'split_brains_total{action="restarted_old"}' 'split_brains_total{action="labeled_conflict"}' 'pending_promotions_settled_total{outcome="pod_gone"}' 'witness_recoveries_total{action="repoint",result="no_answer"}' 'witness_recoveries_total{action="restart",result="failed"}' 'pod_deletes_total{pod="grif-mssql-1",reason="pending_promotion",result="ok"}')"
check "none that can't happen: the witness not as a data replica, no third replica, no rebuilds (off)" "" "$(grep "^${P}[a-z_]*_total{" <<< "$init" | grep -E "pod=\"grif-mssql-w-0\",reason=\"(sick|old|pending)|grif-mssql-2|rebuild")"
check "valid exposition with them" "" "$(valid "$init")"
init=$(AUTO=0 REPLICAS=2 WITNESS="" REBUILD="" MAINTENANCE=""; mrun true)
check "automatic failover off: no promotion, drop, witness or restart series; a split brain is still labeled" "|0" "$(grep -v '^#' <<< "$init" | grep -E "^${P}(promotions|promotions_blocked|pending_promotions_settled|primary_drops|pod_deletes|witness_recoveries)_total|restarted_old|waiting|grif-mssql-w-0")|$(mval "$init" "${P}split_brains_total{action=\"labeled_conflict\"}")"
init=$(AUTO=0 REPLICAS=2 WITNESS=grif-mssql-w-0 REBUILD=1 MAINTENANCE=""; mrun true)
check "rebuilds on request: each member's, the witness too, and its pod's delete" "0|0|0|0|" "$(zeros 'rebuilds_total{member="grif-mssql-0",reason="requested",result="ok"}' 'rebuilds_total{member="grif-mssql-w-0",reason="requested",result="failed"}' 'pod_deletes_total{pod="grif-mssql-1",reason="rebuild",result="ok"}' 'pod_deletes_total{pod="grif-mssql-w-0",reason="rebuild",result="failed"}')"
check "and not for maintenance, which is off" "" "$(grep 'reason="maintenance"' <<< "$init")"
# A controller restarted starts its counters at 0 again: increase() takes a drop as a reset, so the zeros count nothing
# and the next event counts. The zeros are there after passes too.
zpass() { reconcile() { stage complete; }; rebuilds() { :; }; pass; pass; }
init=$(AUTO=1 REPLICAS=2 WITNESS=grif-mssql-w-0 REBUILD="" MAINTENANCE=""; mrun zpass)
check "after passes: still there, at 0" "0|0|" "$(zeros 'promotions_blocked_total{reason="refused"}' 'queries_total{op="probe",replica="grif-mssql-1",result="no_answer"}')"
# Every step's no_answer and out_of_memory: at 0 from the start, for each replica it can query with these settings. A
# zero written at a step's first query would reach the file with that query's failure (both are added up at the pass's
# end), so a step failing in its first pass (the first pass's logins, a promotion in the first failover) would appear
# at 1 and not be counted.
init=$(AUTO=1 REPLICAS=2 WITNESS=grif-mssql-w-0 REBUILD="" MAINTENANCE=""; mrun true)
qz() { mval "$init" "${P}queries_total{op=\"$1\",replica=\"$2\",result=\"$3\"}"; }
check "every step on each replica: certificate, logins, membership, resume, scaling, each no_answer and out_of_memory" "0|0|0|0|0|0|0|0" "$(qz certificate grif-mssql-0 no_answer)|$(qz logins grif-mssql-1 out_of_memory)|$(qz membership grif-mssql-1 no_answer)|$(qz resume grif-mssql-0 no_answer)|$(qz add_member grif-mssql-1 no_answer)|$(qz remove_replica grif-mssql-0 out_of_memory)|$(qz cert_hex grif-mssql-1 no_answer)|$(qz grant_seeding grif-mssql-0 no_answer)"
check "automatic failover's: promote, lsns, named_view, the synchronization read, the witness's steps on the primary" "0|0|0|0|0|0" "$(qz promote grif-mssql-1 no_answer)|$(qz lsns grif-mssql-0 out_of_memory)|$(qz named_view grif-mssql-1 no_answer)|$(qz read_synchronization grif-mssql-0 no_answer)|$(qz witness grif-mssql-1 no_answer)|$(qz witness_recovery grif-mssql-0 no_answer)"
check "the witness's own: its probe, endpoint, the witness step and re-pointing; no data replica's step on it" "0|0|0|0|" "$(qz probe grif-mssql-w-0 no_answer)|$(qz endpoint grif-mssql-w-0 out_of_memory)|$(qz witness grif-mssql-w-0 no_answer)|$(qz witness_recovery grif-mssql-w-0 no_answer)|$(grep -E "^${P}queries_total\{op=\"(promote|logins|lsns|roles)\",replica=\"grif-mssql-w-0\"" <<< "$init")"
check "only no_answer and out_of_memory, none for rebuilds (off) or add_database (its limit is hours, no sign of a sick server)" "" "$(grep "^${P}queries_total{" <<< "$init" | grep -vE 'result="(no_answer|out_of_memory)"'; grep -E "^${P}queries_total\{op=\"(rebuild|group_not_ready|add_database)\"" <<< "$init")"
init=$(AUTO=0 REPLICAS=2 WITNESS="" REBUILD="" MAINTENANCE=""; mrun true)
check "automatic failover off: its steps' series not there, the others' are" "|0" "$(grep -E "^${P}queries_total\{op=\"(promote|lsns|named_view|read_synchronization|witness|witness_recovery)\"" <<< "$init")|$(qz logins grif-mssql-0 no_answer)"
init=$(AUTO=0 REPLICAS=2 WITNESS="" REBUILD="" MAINTENANCE=1; mrun true)
check "rebuilds (maintenance too): the rebuild's queries to the primary, and the group's readiness" "0|0" "$(qz rebuild grif-mssql-1 no_answer)|$(qz group_not_ready grif-mssql-0 out_of_memory)"
firstpass() {
  snap before
  metrics_pass_start
  FAKE_SQLCMD_MODE=ok OP=logins q grif-mssql-1.x "SELECT 1"; FAKE_SQLCMD_MODE=oom OP=logins q grif-mssql-1.x "SELECT 1"
  FAKE_SQLCMD_MODE=oom OP=promote q grif-mssql-0.x "SELECT 1"
  metrics_pass_end
}
before=$(AUTO=1 REPLICAS=2 WITNESS=grif-mssql-w-0; mrun -s before firstpass)
after=$(AUTO=1 REPLICAS=2 WITNESS=grif-mssql-w-0; mrun firstpass)
lo='queries_total{op="logins",replica="grif-mssql-1",result="out_of_memory"}'; pr='queries_total{op="promote",replica="grif-mssql-0",result="out_of_memory"}'
check "a step failing in its very first pass: 0 scraped before it, 1 after, so increase() counts it" "0>1|0>1" "$(mval "$before" "$P$lo")>$(mval "$after" "$P$lo")|$(mval "$before" "$P$pr")>$(mval "$after" "$P$pr")"
# The lists keep up with the code: every function that queries (q or qx) itself, and every stage of reconcile_pass
# that does, is a step metrics_zero writes zeros for.
fns=$(awk '/^ *#/ { next } /^[a-z_]+\(\) *\{/ { fn = $1; sub(/\(\).*/, "", fn) } /(^|[^-a-z_$])(q|qx) "/ && fn != "qx" && fn != "reconcile_pass" { print fn }' "$CTL" | sort -u)
stages=$(awk '/^reconcile_pass\(\)/, /^}/' "$CTL" | grep -v '^ *#' | grep -oE '(^|[;{] *| )stage [a-z_]+' | awk '{ print $NF }' | sort -u)
missing=""
for o in $fns $stages; do
  # Stages that make no query of their own (their functions' queries have the function's name as their step).
  case " no_server_up failover no_primary synchronization handover complete " in *" $o "*) continue ;; esac
  [[ " $M_Q_OPS $M_Q_OPS_AUTO $M_Q_OPS_REBUILD " = *" $o "* ]] || missing+=" $o"
done
check "every step that queries, a function or a stage, is in the lists" "" "$missing"
check "and the guard found them (functions that query, stages)" "1" "$([[ $(wc -w <<< "$fns") -ge 12 && $(wc -w <<< "$stages") -ge 10 ]] && echo 1)"

# Queries: each counted by step, replica and result, how long it took in a histogram.
queries() {
  Q_LIMIT=2 FAKE_SQLCMD_MODE=hang OP=probe q grif-mssql-1.sqlserver-replicas.grif-x.svc.cluster.local "SELECT 1"
  FAKE_SQLCMD_MODE=timeout OP=probe q grif-mssql-1.x "SELECT 1"
  FAKE_SQLCMD_MODE=oom OP=probe q grif-mssql-1.x "SELECT 1"
  FAKE_SQLCMD_MODE=error OP=probe q grif-mssql-1.x "SELECT 1"
  FAKE_SQLCMD_MODE=killed OP=probe QUERY_TIMEOUT=30 q grif-mssql-1.x "SELECT 1"
  FAKE_SQLCMD_MODE=ok OP=probe q grif-mssql-0.x "SELECT 1"; FAKE_SQLCMD_MODE=ok OP=probe q grif-mssql-0.x "SELECT 1"
  asker() { FAKE_SQLCMD_MODE=ok q grif-mssql-0.x "SELECT 1"; FAKE_SQLCMD_MODE=ok qx grif-mssql-0.x "SELECT 1"; }
  asker
  metrics_pass_start
}
out=$(mrun queries)
check "a query stopped at its limit: no_answer, on the host's replica" 1 "$(mval "$out" "${P}queries_total{op=\"probe\",replica=\"grif-mssql-1\",result=\"no_answer\"}")"
check "a connection that fails: connection_error" 1 "$(mval "$out" "${P}queries_total{op=\"probe\",replica=\"grif-mssql-1\",result=\"connection_error\"}")"
check "SQL Server out of memory: out_of_memory" 1 "$(mval "$out" "${P}queries_total{op=\"probe\",replica=\"grif-mssql-1\",result=\"out_of_memory\"}")"
check "any other SQL error: sql_error" 1 "$(mval "$out" "${P}queries_total{op=\"probe\",replica=\"grif-mssql-1\",result=\"sql_error\"}")"
check "exit 137 before the limit (an OOM kill here): killed, not no_answer" 1 "$(mval "$out" "${P}queries_total{op=\"probe\",replica=\"grif-mssql-1\",result=\"killed\"}")"
check "answered: ok, counted each time" 2 "$(mval "$out" "${P}queries_total{op=\"probe\",replica=\"grif-mssql-0\",result=\"ok\"}")"
check "without OP: the function that asked is the step, through qx too" 2 "$(mval "$out" "${P}queries_total{op=\"asker\",replica=\"grif-mssql-0\",result=\"ok\"}")"
check "durations: the query stopped at 2 s is over 1 s, under 5 s (the others under 1 s)" "4|5" "$(mval "$out" "${P}query_duration_seconds_bucket{op=\"probe\",replica=\"grif-mssql-1\",le=\"1.000\"}")|$(mval "$out" "${P}query_duration_seconds_bucket{op=\"probe\",replica=\"grif-mssql-1\",le=\"5.000\"}")"
check "and every query is in the count" "5|2" "$(mval "$out" "${P}query_duration_seconds_count{op=\"probe\",replica=\"grif-mssql-1\"}")|$(mval "$out" "${P}query_duration_seconds_bucket{op=\"probe\",replica=\"grif-mssql-0\",le=\"+Inf\"}")"
check "valid exposition with histograms" "" "$(valid "$out")"
check "queries done leave nothing running" "" "$(grep "^${P}query_running_since" <<< "$out")"

# A stuck pass: started, not finished, and what it waits on.
stuck() {
  metrics_pass_start
  (Q_LIMIT=3 FAKE_SQLCMD_MODE=hang OP=roles q grif-mssql-1.x "SELECT 1") &
  sleep 1
  # As the sidecar serves it while the query hangs.
  snap during
  wait
  metrics_pass_end
  snap after
}
out=$(mrun -s during stuck)
check "a pass running: in progress, since when, no finish yet" 1 "$([[ "$(mval "$out" ${P}pass_in_progress)" = 1 && -n "$(mval "$out" ${P}pass_started_timestamp_seconds)" && -z "$(mval "$out" ${P}pass_finished_timestamp_seconds)" ]] && echo 1)"
since=$(mval "$out" "${P}query_running_since_timestamp_seconds{op=\"roles\",replica=\"grif-mssql-1\"}")
check "the query it waits on: its step, replica and since when" 1 "$([[ "$since" =~ ^[0-9]+$ ]] && (( $(date +%s) - since < 10 )) && echo 1)"
check "valid exposition while a query runs" "" "$(valid "$out")"
after=$(mrun -s after stuck)
check "once it ended (at its limit): no longer running, counted as no answer, the pass finished" "|1|0" "$(grep "^${P}query_running_since" <<< "$after")|$(mval "$after" "${P}queries_total{op=\"roles\",replica=\"grif-mssql-1\",result=\"no_answer\"}")|$(mval "$after" "${P}pass_in_progress")"
# The CGI script's own cases (several queries, odd lines, its headers): tests/mssql-ag-metrics-cgi/run.sh.

# Passes: their stage, duration and count, kept between writes; this pass's gauges replace the last pass's.
passes() {
  rebuilds() { :; }
  reconcile() { stage roles; metric p primaries 1; metric p replica_up 1 replica=grif-mssql-0; }
  pass
  reconcile() { stage complete; metric p replica_up 0 replica=grif-mssql-0; }
  pass
  # The next pass started: the last pass's gauges stay until it ends.
  metrics_pass_start
}
out=$(mrun passes)
check "passes counted by the stage they ended in" "1|1" "$(mval "$out" "${P}passes_total{stage=\"roles\"}")|$(mval "$out" "${P}passes_total{stage=\"complete\"}")"
check "their durations" 2 "$(mval "$out" "${P}pass_duration_seconds_count")"
check "the last pass's gauges, not an earlier one's (primaries gone, replica_up 0)" "|0" "$(mval "$out" "${P}primaries")|$(mval "$out" "${P}replica_up{replica=\"grif-mssql-0\"}")"
check "a pass running again: in progress, the last finish and duration kept" 1 "$([[ "$(mval "$out" ${P}pass_in_progress)" = 1 && -n "$(mval "$out" ${P}pass_finished_timestamp_seconds)" && -n "$(mval "$out" ${P}pass_last_duration_seconds)" ]] && echo 1)"
check "valid exposition after passes" "" "$(valid "$out")"

# Decisions: a failover's promotions (promoted, refused, no answer), the pending one and how it settled, blocks.
failover() {
  pods() { echo 0 1; }; getlabel() { :; }; label() { :; }; setlabel() { :; }; now_s() { echo 5000; }
  api() { [[ "$1" = GET ]] && echo '{"metadata": {"uid": "u1"}, "status": {"phase": "Running"}}'; return 0; }
  qx() { return "$QX_RC"; }
  QX_RC=0 promote 1; QX_RC=1 promote 0; QX_RC=0 TRIGGER=handover promote 0
  QX_RC=124 promote 1
  promote_any 0 1
  metrics_pass_start; snap pending
  pending_promotion SECONDARY
  candidates() { :; }
  promote_any 0 1
  metrics_pass_start
}
out=$(mrun failover)
pending=$(mrun -s pending failover)
check "promoted, refused, and a handover, each counted" "1|1|1" "$(mval "$out" "${P}promotions_total{replica=\"grif-mssql-1\",trigger=\"failover\",result=\"promoted\"}")|$(mval "$out" "${P}promotions_total{replica=\"grif-mssql-0\",trigger=\"failover\",result=\"refused\"}")|$(mval "$out" "${P}promotions_total{replica=\"grif-mssql-0\",trigger=\"handover\",result=\"promoted\"}")"
check "one with no answer counted, then pending: since when, which replica" "1|1|5000" "$(mval "$pending" "${P}promotions_total{replica=\"grif-mssql-1\",trigger=\"failover\",result=\"no_answer\"}")|$(mval "$pending" "${P}pending_promotion")|$(mval "$pending" "${P}pending_promotion_since_timestamp_seconds{replica=\"grif-mssql-1\"}")"
check "while it is pending, no promotion: blocked, and why" 1 "$(mval "$pending" "${P}promotions_blocked_total{reason=\"pending_promotion\"}")"
check "settled by its role: how, and no longer pending" "1|0|" "$(mval "$out" "${P}pending_promotions_settled_total{outcome=\"secondary\"}")|$(mval "$out" "${P}pending_promotion")|$(grep "^${P}pending_promotion_since" <<< "$out")"
check "no replica safe to promote: blocked for a person" 1 "$(mval "$out" "${P}promotions_blocked_total{reason=\"no_safe_replica\"}")"

# A sick primary: its drops, the strikes counted now, the restart and why.
sick() {
  pods() { echo 0 1; }; terminating() { return 1; }
  getlabel() { case "$1|$2" in "grif-mssql-1|$LABEL") echo primary ;; "grif-mssql-0|$SYNC_LABEL") echo true ;; *) ;; esac; }
  api() { [[ "$1" = GET ]] && echo '{"status": {"phase": "Running"}}'; return 0; }
  NO_PRIMARY_SINCE=1000
  now_s() { echo 1000; }; sick_primary 1 0
  now_s() { echo 1100; }; sick_primary 1 0
  metrics_pass_start; snap two
  now_s() { echo 1200; }; sick_primary 1 0
  metrics_pass_start
}
out=$(mrun sick)
check "each drop counted" 3 "$(mval "$out" "${P}primary_drops_total{pod=\"grif-mssql-1\"}")"
check "the strikes counted now: two of three, then none after the restart" "2|0" "$(mval "$(mrun -s two sick)" "${P}primary_strikes")|$(mval "$out" "${P}primary_strikes")"
check "the restart: which pod, why, done" 1 "$(mval "$out" "${P}pod_deletes_total{pod=\"grif-mssql-1\",reason=\"sick_primary_drops\",result=\"ok\"}")"

# Review (#772): Kubernetes API calls (the real api, wget stubbed by its exit code): by method, resource and result.
# wget stubbed by its exit code, and the API's error body (WGET_BODY), which wget prints only with --content-on-error.
CONFLICT='{"kind": "Status", "apiVersion": "v1", "metadata": {}, "status": "Failure", "reason": "Conflict", "code": 409}'
wget_stub() { [[ -n "${WGET_BODY:-}" && " $* " = *" --content-on-error "* ]] && printf '%s\n' "$WGET_BODY"; return "$WGET_RC"; }
apis() {
  wget() { wget_stub "$@"; }
  WGET_RC=0 api GET grif-mssql-0; WGET_RC=0 api PATCH grif-mssql-0
  WGET_RC=8 WGET_BODY=$CONFLICT api DELETE persistentvolumeclaims/mssql-data-grif-mssql-2
  WGET_RC=4 api GET /nodes/node-a; WGET_RC=5 api GET grif-mssql-1
  WGET_RC=8 WGET_BODY=$CONFLICT api GET grif-mssql-1; echo "$?" > "$M_DIR/rc"; cp "$M_DIR/rc" "$M_DIR/snap.rc"
  WGET_RC=8 api PATCH grif-mssql-1
  WGET_RC=8 WGET_BODY=$NOT_FOUND api GET grif-mssql-1; WGET_RC=8 WGET_BODY=$NOT_FOUND api DELETE grif-mssql-1
  WGET_RC=8 WGET_BODY=$NOT_FOUND api GET persistentvolumeclaims/mssql-data-grif-mssql-5
  metrics_pass_start
}
out=$(mrun apis)
ar() { mval "$out" "${P}api_requests_total{method=\"$1\",resource=\"$2\",result=\"$3\"}"; }
check "api: wget's 0 is ok, by method and resource (a pod name: pods)" "1|1" "$(ar GET pods ok)|$(ar PATCH pods ok)"
check "an error status other than 404 (wget's 8): http_error, the resource from resource/name" "1|1|1" "$(ar DELETE persistentvolumeclaims http_error)|$(ar GET pods http_error)|$(ar PATCH pods http_error)"
check "a 404 (the API's Status): not_found, a GET or a DELETE, not http_error" "1|1|1|" "$(ar GET pods not_found)|$(ar DELETE pods not_found)|$(ar GET persistentvolumeclaims not_found)|$(ar DELETE pods http_error)"
check "any other exit (no answer): failed; a cluster-scoped path's resource from after its /" "1|1" "$(ar GET nodes failed)|$(ar GET pods failed)"
check "and it returns wget's exit code" 8 "$(mrun -s rc apis)"
check "valid exposition with API calls" "" "$(valid "$out")"
# What the callers get: the object; on an error status, the API's Status only when they asked (--content-on-error).
check "api: the object on stdout" '{"kind": "Pod"}' "$(. "$CTL"; wget() { printf '%s\n' '{"kind": "Pod"}'; }; api GET grif-mssql-0)"
check "a 404: nothing on stdout without --content-on-error (getlabel reads none)" "|8" "$(. "$CTL"; wget() { wget_stub "$@"; }; WGET_RC=8 WGET_BODY=$NOT_FOUND api GET grif-mssql-0; echo "|$?")"
check "with it, the Status: api_call tells a 404 (1) from another error (2)" "1|2" "$(. "$CTL"; wget() { wget_stub "$@"; }; WGET_RC=8 WGET_BODY=$NOT_FOUND api_call GET grif-mssql-0 >/dev/null; a=$?; WGET_RC=8 WGET_BODY=$CONFLICT api_call GET grif-mssql-0 >/dev/null; echo "$a|$?")"
# sweep_claims probes the claims of replicas past REPLICAS (up to 9) every pass; each absent one
# is a 404 that is expected, not an error.
sweep() { wget() { wget_stub "$@"; }; WGET_RC=8 WGET_BODY=$NOT_FOUND sweep_claims grif-mssql-0 grif-mssql-1 grif-mssql-w-0; metrics_pass_start; }
out=$(REPLICAS=2; mrun sweep)
check "sweep_claims: the absent claims' probes are not_found (7: replicas 2 to 8), no http_error" "7|" "$(ar GET persistentvolumeclaims not_found)|$(ar GET persistentvolumeclaims http_error)"
# A delete of a pod already gone: the API call not_found, the delete itself done (pod_deletes_total ok), as before.
gone() { wget() { wget_stub "$@"; }; WGET_RC=8 WGET_BODY=$NOT_FOUND api_call DELETE grif-mssql-1 >/dev/null; m_deleted grif-mssql-1 old_primary $?; metrics_pass_start; }
out=$(AUTO=1 REPLICAS=2; mrun gone)
check "a pod already gone: its API call not_found, its delete ok" "1|1|0" "$(ar DELETE pods not_found)|$(mval "$out" "${P}pod_deletes_total{pod=\"grif-mssql-1\",reason=\"old_primary\",result=\"ok\"}")|$(mval "$out" "${P}pod_deletes_total{pod=\"grif-mssql-1\",reason=\"old_primary\",result=\"failed\"}")"

# Review (#772): a promotion's result tells SQL Server's refusal from a failure to ask it (the real q, a stand-in
# sqlcmd); so does promotions_blocked_total's reason.
promotions() {
  pods() { echo 0 1; }; getlabel() { :; }; label() { :; }; setlabel() { :; }; now_s() { echo 5000; }
  api() { [[ "$1" = GET ]] && echo '{"metadata": {"uid": "u1"}, "status": {"phase": "Running"}}'; return 0; }
  local m
  for m in error timeout oom killed; do FAKE_SQLCMD_MODE=$m promote 0; done
  candidates() { echo 0; echo 1; }; config_newest() { return 0; }
  FAKE_SQLCMD_MODE=error promote_any 0 1
  FAKE_SQLCMD_MODE="timeout" promote_any 0 1
  metrics_pass_start
}
out=$(mrun promotions)
pt() { mval "$out" "${P}promotions_total{replica=\"grif-mssql-$1\",trigger=\"failover\",result=\"$2\"}"; }
check "promotions: SQL Server's error is refused, the rest as queries_total" "2|2|1|1" "$(pt 0 refused)|$(pt 0 connection_error)|$(pt 0 out_of_memory)|$(pt 0 killed)"
check "every candidate refused: blocked as refused; one not reached: as failed" "1|1" "$(mval "$out" "${P}promotions_blocked_total{reason=\"refused\"}")|$(mval "$out" "${P}promotions_blocked_total{reason=\"failed\"}")"

# Review (#772): the witness's recovery: since when it is stuck, each re-pointing's result (as a promotion's), its
# restarts (pod_deletes_total witness_stuck).
witness() {
  WITNESS=grif-mssql-w-0; WITNESS_SVC=x; now_s() { echo "$NOW"; }
  api() { [[ "$1" = GET ]] && echo '{"status": {"phase": "Running"}}'; [[ "$1" = DELETE ]] && return "${DEL_RC:-0}"; return 0; }
  eval "$(declare -f q | sed '1s/^q /real_q /')"
  q() { if [[ "$2" = *last_connect_error_number* ]]; then echo "$WSTATE"; else real_q "$@"; fi; }
  WSTATE="0|10054"
  NOW=1000 witness_recovery ph 1; metrics_pass_start; snap stuck
  NOW=1120 FAKE_SQLCMD_MODE=timeout witness_recovery ph 1
  WITNESS_ACTED_AT=""; WITNESS_LAST_ACTION=""; NOW=1200 FAKE_SQLCMD_MODE=error witness_recovery ph 1
  WITNESS_ACTED_AT=""; WITNESS_LAST_ACTION=""; NOW=1300 FAKE_SQLCMD_MODE=ok witness_recovery ph 1
  WITNESS_ACTED_AT=""; NOW=1400 DEL_RC=4 witness_recovery ph 1
  WSTATE="1|NULL"; NOW=1500 witness_recovery ph 1
  metrics_pass_start
}
out=$(mrun witness)
wr() { mval "$out" "${P}witness_recoveries_total{action=\"$1\",result=\"$2\"}"; }
check "the witness stuck: since when" 1000 "$(mval "$(mrun -s stuck witness)" "${P}witness_stuck_since_timestamp_seconds")"
check "re-pointing: refused (SQL Server's error), connection_error, ok, each counted" "1|1|1" "$(wr repoint refused)|$(wr repoint connection_error)|$(wr repoint ok)"
check "restarts: done twice, failed once (wget no answer)" "2|1" "$(wr restart ok)|$(wr restart failed)"
check "and as pod deletes, reason witness_stuck" "2|1" "$(mval "$out" "${P}pod_deletes_total{pod=\"grif-mssql-w-0\",reason=\"witness_stuck\",result=\"ok\"}")|$(mval "$out" "${P}pod_deletes_total{pod=\"grif-mssql-w-0\",reason=\"witness_stuck\",result=\"failed\"}")"
check "connected again: no longer stuck" "" "$(grep "^${P}witness_stuck_since" <<< "$out")"

# Review (#772): the stage a pass ends in counts rebuilds: complete only once they did what was due.
stages() {
  reconcile() { stage complete; }
  rebuilds() { return 1; }; pass
  rebuilds() { return 0; }; pass
  reconcile() { stage failover; }; pass
  metrics_pass_start
}
out=$(mrun stages)
check "a pass whose rebuilds left one undone: stage rebuilds, not complete; one that stopped before keeps its stage" "1|1|1" "$(mval "$out" "${P}passes_total{stage=\"rebuilds\"}")|$(mval "$out" "${P}passes_total{stage=\"complete\"}")|$(mval "$out" "${P}passes_total{stage=\"failover\"}")"

# The reconcile's view, from a pass (gr_reset's stubbed SQL Servers): who answered, the roles, the stage reached.
M_SAVE=$M_DIR; M_DIR=$(mktemp -d); mkdir "$M_DIR/running"; eval "$GR_Q"
gr_reset; WSTATE="1|NULL"; metrics_pass_start; reconcile_pass >/dev/null 2>&1; metrics_pass_end
out=$(cat "$M_DIR/metrics.prom")
check "a pass: each replica up, the witness too" "1|1|1" "$(mval "$out" "${P}replica_up{replica=\"grif-mssql-0\"}")|$(mval "$out" "${P}replica_up{replica=\"grif-mssql-1\"}")|$(mval "$out" "${P}replica_up{replica=\"grif-mssql-w-0\"}")"
check "the roles read, and one primary" "1|1|1" "$(mval "$out" "${P}replica_role{replica=\"grif-mssql-0\",role=\"secondary\"}")|$(mval "$out" "${P}replica_role{replica=\"grif-mssql-1\",role=\"primary\"}")|$(mval "$out" "${P}primaries")"
check "the synchronized labels it set" "0|1" "$(mval "$out" "${P}replica_synchronized{replica=\"grif-mssql-0\"}")|$(mval "$out" "${P}replica_synchronized{replica=\"grif-mssql-1\"}")"
check "the whole pass done: stage complete" 1 "$(mval "$out" "${P}passes_total{stage=\"complete\"}")"
gr_reset; DOWN="0 1"; metrics_pass_start; reconcile_pass >/dev/null 2>&1; metrics_pass_end
out=$(cat "$M_DIR/metrics.prom")
check "no SQL Server up: where it stopped, and each replica down" "1|0" "$(mval "$out" "${P}passes_total{stage=\"no_server_up\"}")|$(mval "$out" "${P}replica_up{replica=\"grif-mssql-0\"}")"
gr_reset; ROLE_OF=([0]=PRIMARY [1]=PRIMARY); SEQ_OF=([0]=7 [1]=5); metrics_pass_start; reconcile_pass >/dev/null 2>&1; metrics_pass_end
out=$(cat "$M_DIR/metrics.prom")
check "two primaries: counted, the older restarted (old_primary)" "2|1|1" "$(mval "$out" "${P}primaries")|$(mval "$out" "${P}split_brains_total{action=\"restarted_old\"}")|$(mval "$out" "${P}pod_deletes_total{pod=\"grif-mssql-1\",reason=\"old_primary\",result=\"ok\"}")"
check "valid exposition from a real pass" "" "$(valid "$out")"

# Review (#772): each from fresh counters: mpass <step...> runs the steps as a pass, its metrics in out.
m_fresh() { M_C=(); M_G=(); M_P=(); M_PS=(); M_HC=(); M_HS=(); M_HB=(); rm -f "$M_DIR/events"; }
mpass() { m_fresh; metrics_pass_start; "$@" >/dev/null 2>&1; metrics_pass_end; out=$(cat "$M_DIR/metrics.prom"); }
pd() { mval "$out" "${P}pod_deletes_total{pod=\"$1\",reason=\"$2\",result=\"$3\"}"; }
gc() { mval "$out" "${P}group_changes_total{action=\"$1\",result=\"$2\"}"; }
gr_reset; ROLE_OF=([0]=PRIMARY [1]=PRIMARY); SEQ_OF=([0]=7 [1]=5); unset "OBJ[grif-mssql-1]"; mpass reconcile_pass
check "the old primary's pod already gone (404): its delete done, as every other reason's" "1|" "$(pd grif-mssql-1 old_primary ok)|$(pd grif-mssql-1 old_primary failed)"
gr_reset; ROLE_OF=([0]=PRIMARY [1]=PRIMARY); SEQ_OF=([0]=7 [1]=5); ERR[DELETE grif-mssql-1]=1; mpass reconcile_pass
check "and one the API didn't answer: failed" "|1" "$(pd grif-mssql-1 old_primary ok)|$(pd grif-mssql-1 old_primary failed)"

gr_reset; AFTER=30; NOW=7000; NO_PRIMARY_SINCE=""; ROLE_OF=([0]=SECONDARY [1]=SECONDARY); mpass reconcile_pass
check "no primary (automatic failover): since when" 7000 "$(mval "$out" "${P}no_primary_since_timestamp_seconds")"
gr_reset; NOW=7020; mpass reconcile_pass
check "a primary again: gone" "" "$(grep "^${P}no_primary_since" <<< "$out")"
unset AFTER

# The stubbed SQL Servers, with a statement made to fail (FAIL_SQL), suspended databases (SUSPENDED), new ones
# (NEW_DBS, their backup taking BACKUP_SLEEP seconds) and the group's health for rebuilds (HEALTH).
eval "$(declare -f q | sed '1s/^q /gr_q /')"
q() {
  [[ -n "${FAIL_SQL:-}" && "$2" = *"$FAIL_SQL"* ]] && return 1
  case "$2" in
    *"is_suspended = 1"*) echo "${SUSPENDED:-}" ;;
    *"FROM sys.databases WHERE database_id > 4"*) echo "${NEW_DBS:-}" ;;
    *"BACKUP DATABASE"*) sleep "${BACKUP_SLEEP:-0}" ;;
    *"synchronization_state IN"*) printf '%s\n' "${HEALTH[@]}" ;;
    *) gr_q "$@" ;;
  esac
}
gr_reset; AUTO=0; CERT_ON=([0]=0 [1]=0); GROUP_ON=([0]=0 [1]=0); ROLE_OF=(); mpass reconcile_pass
check "group changes, a first deploy: the certificate made, copied, the group made, joined, seeding granted" "1|2|1|2|2" "$(gc create_certificate ok)|$(gc copy_certificate ok)|$(gc create_group ok)|$(gc join ok)|$(gc grant_seeding ok)"
gr_reset; AUTO=0; CERT_ON=([0]=0 [1]=0); GROUP_ON=([0]=0 [1]=0); ROLE_OF=(); FAIL_SQL="CREATE AVAILABILITY GROUP"; mpass reconcile_pass
check "one SQL Server refused: failed" "1|" "$(gc create_group failed)|$(gc create_group ok)"
FAIL_SQL=""
gr_reset; WLISTED=0; WGROUP=0; SUSPENDED=db1; mpass reconcile_pass
check "the witness added and joined, a database resumed" "1|1|1" "$(gc add_witness ok)|$(gc join_witness ok)|$(gc resume_database ok)"
SUSPENDED=""
gr_reset; ph=primary-host; REPLICAS=3; up=(0 1 2); OBJ[persistentvolumeclaims/mssql-data-grif-mssql-3]=x
mpass eval 'add_member 2; remove_replica grif-mssql-3'
check "a replica added, one removed with its data claim" "1|1|1" "$(gc add_replica ok)|$(gc remove_replica ok)|$(gc delete_claim ok)"
gr_reset; ph=primary-host; OBJ[persistentvolumeclaims/mssql-data-grif-mssql-3]=x; ERR[DELETE persistentvolumeclaims/mssql-data-grif-mssql-3]=1
mpass remove_replica grif-mssql-3
check "its claim not deleted (no answer): failed" 1 "$(gc delete_claim failed)"

# A database's add (its backup in the background): running while it does, then counted.
gr_reset; ADDING=(); NEW_DBS=db1; BACKUP_SLEEP=2; mpass add_databases primary-host
check "a database being added: running" 1 "$(mval "$out" "${P}database_adds_running")"
wait; metrics_pass_start; metrics_pass_end; out=$(cat "$M_DIR/metrics.prom")
check "once added: none running, the add counted" "0|1" "$(mval "$out" "${P}database_adds_running")|$(gc add_database ok)"
NEW_DBS=""; BACKUP_SLEEP=0

# Rebuilds: by member, reason and result, and the pod each force-deleted.
rb_reset; annotate grif-mssql-1 node-b; mpass rebuilds
check "a rebuild asked for: done, and its pod deleted (rebuild)" "1|1" "$(mval "$out" "${P}rebuilds_total{member=\"grif-mssql-1\",reason=\"requested\",result=\"ok\"}")|$(pd grif-mssql-1 rebuild ok)"
rb_reset; annotate grif-mssql-1 node-b; ERR[DELETE grif-mssql-1]=1; mpass rebuilds
check "its pod not deleted: failed, both" "1|1" "$(mval "$out" "${P}rebuilds_total{member=\"grif-mssql-1\",reason=\"requested\",result=\"failed\"}")|$(pd grif-mssql-1 rebuild failed)"
maint; OBJ[grif-mssql-1]=$(pending_pod_json grif-mssql-1); mpass rebuilds
check "a maintenance window's: reason maintenance" 1 "$(mval "$out" "${P}rebuilds_total{member=\"grif-mssql-1\",reason=\"maintenance\",result=\"ok\"}")"

# The other restarts: a pending promotion's replica, a silent primary.
pp_reset; NOW=5300; mpass pending_promotion ""
check "a pending promotion's replica restarted: pod_deletes_total pending_promotion" 1 "$(pd grif-mssql-1 pending_promotion ok)"
PENDING_PROMOTION=""
sp_reset; LABELS[grif-mssql-0|$SYNC_LABEL]=false; NOW=1300; mpass sick_primary "" 0
check "a silent primary restarted: sick_primary_silent" 1 "$(pd grif-mssql-1 sick_primary_silent ok)"
check "valid exposition" "" "$(valid "$out")"

# --- the synchronized labels: set from the primary's answer. A query that fails is no answer: the labels stay as the
# last answer left them for SYNC_GRACE (300 s) after it, then are unknown, so not synchronized ---
# The drill (2026-12-12): the primary froze mid-pass, as it was asked; its standby, synchronized, was labeled not
# synchronized, so no replica could be promoted and the group waited for a person. Passes here run in this shell, as
# the controller's do (it keeps when it last read them); setlabel and getlabel recorded, the labels in LABELS.
eval "$GR_Q"
SL_SAVE=$(declare -f setlabel getlabel)
setlabel() { record "setlabel $1 $2 $3"; LABELS[$1|$2]=$3; }
getlabel() { record "getlabel $1 $2"; echo "${LABELS[$1|$2]:-}"; }
sl_reset() { gr_reset; SYNC_READ_AT=""; SYNC_SEEN=(); NOW=1000; LABELS[grif-mssql-0|$SYNC_LABEL]=true; }
# A pass at NOW: its log in OUT, its metrics in out, the standby's label changes in SETS.
spass() {
  local log; log=$(mktemp)
  : >"$CALLS_LOG"; m_fresh; metrics_pass_start; reconcile_pass >"$log" 2>&1; metrics_pass_end
  OUT=$(<"$log"); rm -f "$log"; out=$(cat "$M_DIR/metrics.prom")
  SETS=$(call_lines | grep "^setlabel grif-mssql-0 $SYNC_LABEL" | paste -sd'|')
}
sync0() { mval "$out" "${P}replica_synchronized{replica=\"grif-mssql-0\"}"; }
sl_reset; SYNC_ROWS=("grif-mssql-0|0"); spass
check "the primary says its standby is synchronized: labeled so, the metric too" "setlabel grif-mssql-0 $SYNC_LABEL true|1" "$SETS|$(sync0)"
check "and when it was read, as a timestamp (its age keeps counting while passes stall)" 1000 "$(mval "$out" "${P}synchronization_read_timestamp_seconds")"
sl_reset; SYNC_ROWS=("grif-mssql-0|1"); spass
check "the primary says it isn't: labeled not synchronized" "setlabel grif-mssql-0 $SYNC_LABEL false|0" "$SETS|$(sync0)"
for rc in 124 1; do
  sl_reset; SYNC_ROWS=("grif-mssql-0|0"); spass
  NOW=1100; SYNC_FAIL=$rc; spass
  check "the next pass's query fails (exit $rc): the label stays true, and the metric says so" "|true|1" "$SETS|${LABELS[grif-mssql-0|$SYNC_LABEL]}|$(sync0)"
  check "and says so, with the labels' age" 1 "$([[ "$OUT" == *"which standbys are synchronized can't be read on grif-mssql-1; their labels stay as read 100s ago"* ]] && echo 1)"
  check "the metric from the label this controller set: no API read for it" "" "$(call_lines | grep "^getlabel grif-mssql-0 $SYNC_LABEL")"
  check "the read time is the last answer's" 1000 "$(mval "$out" "${P}synchronization_read_timestamp_seconds")"
done
sl_reset; SYNC_ROWS=("grif-mssql-0|0"); spass; NOW=1300; SYNC_FAIL=124; spass
check "still unread SYNC_GRACE (300 s) after the last answer: kept" "|1" "$SETS|$(sync0)"
NOW=1301; spass
check "unread for longer: unknown, so labeled not synchronized" "setlabel grif-mssql-0 $SYNC_LABEL false|0" "$SETS|$(sync0)"
check "and says why" 1 "$([[ "$OUT" == *"not read for 301s (more than 300s): labeled not synchronized"* ]] && echo 1)"
sl_reset; SYNC_GRACE=60; SYNC_ROWS=("grif-mssql-0|0"); spass; NOW=1061; SYNC_FAIL=124; spass
check "the grace is a setting (SYNC_GRACE)" "setlabel grif-mssql-0 $SYNC_LABEL false" "$SETS"
unset SYNC_GRACE
sl_reset; SYNC_FAIL=124; spass
check "never read by this controller (just started): their age unknown, labeled not synchronized" "setlabel grif-mssql-0 $SYNC_LABEL false|0" "$SETS|$(sync0)"
check "and says so" 1 "$([[ "$OUT" == *"not read since the controller started: labeled not synchronized"* ]] && echo 1)"
sl_reset; SYNC_ROWS=("grif-mssql-0|0"); spass; SYNC_SEEN=(); NOW=1010; SYNC_FAIL=124; spass
check "a label this controller didn't set: read once for the metric" "1|1" "$(call_lines | grep -c "^getlabel grif-mssql-0 $SYNC_LABEL")|$(sync0)"
sl_reset; SYNC_ROWS=("grif-mssql-0|0"); spass; NOW=1010; SYNC_FAIL=124; DOWN=0; spass
check "a standby that is down, the query failing: not synchronized, as ever" "setlabel grif-mssql-0 $SYNC_LABEL false|0" "$SETS|$(sync0)"
sl_reset; SYNC_ROWS=("grif-mssql-0|0"); spass; NOW=1010; SYNC_FAIL=124; TERMINATING=1
(promote() { record "promote $1"; }; spass; echo "$OUT" >"$CALLS_LOG.out"; printf '%s\n' "$out" >"$CALLS_LOG.prom")
check "the primary stopping, the query failing: no hand-over on an old label (the next pass asks again)" 0 "$(call_lines | grep -c '^promote')"
check "and says why" 1 "$([[ "$(<"$CALLS_LOG.out")" == *"not handing over this pass, as which secondaries are synchronized can't be read"* ]] && echo 1)"
check "counted apart: promotions_blocked_total{reason=handover_unread}" "1|" "$(mval "$(<"$CALLS_LOG.prom")" "${P}promotions_blocked_total{reason=\"handover_unread\"}")|$(mval "$(<"$CALLS_LOG.prom")" "${P}promotions_blocked_total{reason=\"handover_no_synchronized\"}")"
rm -f "$CALLS_LOG.out" "$CALLS_LOG.prom"; unset TERMINATING
out=$(mrun true)
check "the grace in the settings, with automatic failover's" 300 "$(mval "$out" "${P}setting{setting=\"sync_label_grace_seconds\"}")"
eval "$SL_SAVE"; SYNC_FAIL=""; DOWN=""
rm -rf "$M_DIR"; M_DIR=$M_SAVE

# Off (no METRICS_DIR, as before) and broken (a directory it can't write): nothing written, nothing fails.
check "off: no event recorded, no file" "0|" "$(cd "$(mktemp -d)" && (M_DIR=""; metric c x 1; metrics_init; metrics_pass_start; metrics_pass_end; echo "$?|$(ls)"))"
check "a directory it can't write: the pass goes on, the failed writes counted" "0|3" "$( (export METRICS_DIR=/proc/no-such-dir; . "$CTL"; metrics_init; metrics_pass_start; metrics_pass_end; echo "$?|$M_WRITE_FAILURES") 2>/dev/null)"
check "a label value is kept to characters needing no escaping" "x{pod=\"a_b_c\"}" "$(d=$(mktemp -d); M_PREFIX=""; M_DIR=$d metric c x 1 pod='a"b c'; cut -d' ' -f2 "$d/events"; rm -rf "$d")"

# --- as Microsoft's Pacemaker agent (mssql-server-ha) does: members reset after a promotion, a RESOLVING one set to
# SECONDARY while there is a primary, a promotion only for the newest configuration, and REQUIRED_SYNCHRONIZED_
# SECONDARIES_TO_COMMIT kept at its value. A witness left alone after a failover kept calling the old primary, every 30 s
# for days, and memory grew on it and on the replica it called until SQL Server ran out (error 701). ---
(
  failures=0
  reset; : >"$CALLS_LOG"; WITNESS=grif-mssql-w-0 WITNESS_SVC=sqlserver-witness RESET_WAIT=4 RESET_POLL=1
  sleep() { :; }
  declare -A ROLE=() REFUSE=()
  # A stand-in SQL Server per host: OFFLINE makes it RESOLVING, SET (ROLE = SECONDARY) a SECONDARY (or 41104 when asked).
  q() {
    record "q ${1%%.*} $2"
    case "$2" in
      *"ALTER AVAILABILITY GROUP [grif] OFFLINE"*) ROLE[$1]=RESOLVING ;;
      *"SET (ROLE = SECONDARY)"*)
        if [[ -n "${REFUSE[$1]:-}" ]]; then printf 'Msg %s, Level 16, State 1, Server h, Line 1\nrefused.\n' "${REFUSE[$1]}" >&2; return 1; fi
        ROLE[$1]=SECONDARY ;;
      *role_desc*) echo "${ROLE[$1]:-SECONDARY}" ;;
      *sequence_number*) echo "${SEQ[$1]:-}"; [[ -n "${SEQ[$1]:-}" ]] ;;
    esac
  }
  w=$(whost); h0=$(host 0); h1=$(host 1)
  only() { grep -E "$1" "$CALLS_LOG" | sed 's/^q //' | tr '\n' '|'; }

  ROLE=(["$h0"]=PRIMARY ["$h1"]=SECONDARY ["$w"]=SECONDARY); LAST_PRIMARY=""; RESET_TODO=()
  after_promotion 0 1 0 1 >/dev/null
  check "controller start: only the witness is reset (it holds no data), offline then secondary" \
    "grif-mssql-w-0 ALTER AVAILABILITY GROUP [grif] OFFLINE|grif-mssql-w-0 ALTER AVAILABILITY GROUP [grif] SET (ROLE = SECONDARY)|" "$(only 'OFFLINE|ROLE = SECONDARY')"
  check "and the reset statements carry no cluster-manager session context (the agent sends it with FAILOVER only)" "" "$(grep -E 'OFFLINE|ROLE = SECONDARY' "$CALLS_LOG" | grep external_cluster)"

  : >"$CALLS_LOG"; after_promotion 0 1 0 1 >/dev/null
  check "same primary next pass: nothing reset again" "" "$(only 'OFFLINE')"

  : >"$CALLS_LOG"; ROLE=(["$h1"]=PRIMARY ["$h0"]=SECONDARY ["$w"]=SECONDARY); after_promotion 1 1 0 1 >/dev/null
  check "a new primary: every other member that answers, the witness too, offline then secondary" \
    "grif-mssql-0 ALTER AVAILABILITY GROUP [grif] OFFLINE|grif-mssql-0 ALTER AVAILABILITY GROUP [grif] SET (ROLE = SECONDARY)|grif-mssql-w-0 ALTER AVAILABILITY GROUP [grif] OFFLINE|grif-mssql-w-0 ALTER AVAILABILITY GROUP [grif] SET (ROLE = SECONDARY)|" \
    "$(only 'OFFLINE|ROLE = SECONDARY')"
  check "never the primary itself" "" "$(only 'grif-mssql-1 ALTER')"

  : >"$CALLS_LOG"; ROLE=(["$h0"]=PRIMARY ["$h1"]=SECONDARY ["$w"]=SECONDARY); after_promotion 0 "" 0 1 >/dev/null
  check "the witness not answering: reset the others now, the witness once it answers" "grif-mssql-1 ALTER AVAILABILITY GROUP [grif] OFFLINE|" "$(only 'OFFLINE')"
  : >"$CALLS_LOG"; after_promotion 0 1 0 1 >/dev/null
  check "and it is: reset then" "grif-mssql-w-0 ALTER AVAILABILITY GROUP [grif] OFFLINE|" "$(only 'OFFLINE')"

  : >"$CALLS_LOG"; ROLE=(["$h0"]=PRIMARY ["$h1"]=RESOLVING ["$w"]=RESOLVING); LAST_PRIMARY=0; RESET_TODO=()
  after_promotion 0 1 0 1 >/dev/null
  check "a RESOLVING member while there is a primary (a restarted old primary): set to SECONDARY, not taken offline" \
    "grif-mssql-1 ALTER AVAILABILITY GROUP [grif] SET (ROLE = SECONDARY)|grif-mssql-w-0 ALTER AVAILABILITY GROUP [grif] SET (ROLE = SECONDARY)|" "$(only 'OFFLINE|ROLE = SECONDARY')"

  : >"$CALLS_LOG"; ROLE=(["$h0"]=PRIMARY ["$h1"]=RESOLVING); REFUSE=(["$h1"]=41104); LAST_PRIMARY=0; RESET_TODO=()
  member_rejoin "$h1" grif-mssql-1 >/dev/null 2>&1; rc=$?
  check "41104 on SET (ROLE = SECONDARY) is no failure (the agent ignores it)" 0 "$rc"
  REFUSE=(["$h1"]=41106); member_rejoin "$h1" grif-mssql-1 >/dev/null 2>&1; rc=$?
  check "another error is" 1 "$rc"

  : >"$CALLS_LOG"; ROLE=(["$h1"]=PRIMARY ["$h0"]=SECONDARY ["$w"]=SECONDARY); REFUSE=(["$w"]=41106); LAST_PRIMARY=0; RESET_TODO=()
  after_promotion 1 1 0 1 >/dev/null 2>&1; REFUSE=(); : >"$CALLS_LOG"; after_promotion 1 1 0 1 >/dev/null 2>&1
  check "a reset that failed is tried again next pass" "grif-mssql-w-0 ALTER AVAILABILITY GROUP [grif] SET (ROLE = SECONDARY)|" "$(only 'ROLE = SECONDARY')"

  AUTO=0; : >"$CALLS_LOG"; ROLE=(["$h1"]=PRIMARY); LAST_PRIMARY=0; RESET_TODO=(); after_promotion 1 1 0 1 >/dev/null
  check "manual failover (no cluster manager): nothing reset" "" "$(only 'OFFLINE|ROLE = SECONDARY')"
  AUTO=1

  # The newest configuration: sequence_number, as the agent's pre-promote reads it on every voter.
  declare -A SEQ=()
  SEQ=(["$h0"]=8 ["$h1"]=8 ["$w"]=8)
  check "every voter on the same configuration: promotable" 0 "$(config_newest 1 0 1 >/dev/null; echo $?)"
  SEQ=(["$h0"]=9 ["$h1"]=8 ["$w"]=9)
  check "a replica a failover went past (its configuration older): not promotable" 1 "$(config_newest 1 0 1 >/dev/null; echo $?)"
  check "and says so" 1 "$([[ "$(config_newest 1 0 1)" == *"grif-mssql-1's configuration version 8 is behind the newest (9)"* ]] && echo 1)"
  check "the one with the newest: promotable" 0 "$(config_newest 0 0 1 >/dev/null; echo $?)"
  SEQ=(["$h1"]=8)
  check "only itself reporting, of 3 voters: not enough (2 needed)" 1 "$(config_newest 1 1 >/dev/null; echo $?)"
  SEQ=(["$h1"]=8 ["$w"]=8)
  check "itself and the witness: enough" 0 "$(config_newest 1 1 >/dev/null; echo $?)"
  SEQ=(["$h1"]=0 ["$w"]=0 ["$h0"]=0)
  check "version 0: never promoted" 1 "$(config_newest 1 0 1 >/dev/null; echo $?)"
  exit $failures
); failures=$((failures + $?))
check "the synchronized secondaries required to commit, as the agent counts them: 2 replicas 0, else half of them (rounded down)" \
  "0 1 2 2 3" "$(for n in 2 3 4 5 6; do printf '%s ' "$(rsstc_for $n)"; done | sed 's/ $//')"
rec=$(declare -f reconcile_pass)
check "the reconcile resets and rejoins members after the handover, once the primary is known" 1 "$([[ "$rec" == *'after_promotion "$primary" "$wup"'* ]] && echo 1)"
check "and keeps REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT on the primary" 1 "$([[ "$rec" == *'keep_rsstc "$ph"'* ]] && echo 1)"
check "promote_any promotes only a candidate with the newest configuration" 1 "$([[ "$(declare -f promote_any)" == *'config_newest "$o"'* ]] && echo 1)"

[[ $failures -eq 0 ]] || { echo "$failures failed"; exit 1; }
echo "all passed"
