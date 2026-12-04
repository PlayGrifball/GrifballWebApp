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
lsns() { printf '%s' "${LSNS[$1]:-}"; }
reset() { LABELS=(); LSNS=(); REPLICAS=2; AUTO=1; }

check() {
  local name=$1 want=$2 got=$3
  if [[ "$got" == "$want" ]]; then echo "ok: $name"; else echo "FAIL: $name: got '$got', expected '$want'"; failures=$((failures + 1)); fi
}

# --- api: the URL it calls (wget stubbed to print it) ---
check "a pod name: the namespace's pods" https://kubernetes.default.svc/api/v1/namespaces/grif-x/pods/grif-mssql-1 "$(wget() { echo "${*: -1}"; }; api GET grif-mssql-1 2>/dev/null)"
check "a resource/name: in the namespace" https://kubernetes.default.svc/api/v1/namespaces/grif-x/persistentvolumeclaims/x "$(wget() { echo "${*: -1}"; }; api GET persistentvolumeclaims/x 2>/dev/null)"
check "a path from /: cluster-scoped" https://kubernetes.default.svc/api/v1/nodes/node-a "$(wget() { echo "${*: -1}"; }; api GET /nodes/node-a 2>/dev/null)"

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

# --- remove_replica: out of the group, then its data claim (only its data: backups stay) ---
CALLS=()
qx() { CALLS+=("qx $2"); [[ "${QX_FAILS:-}" != 1 ]]; }
api() { CALLS+=("api $1 $2"); }
reset; QX_FAILS=""; ph=primary-host; remove_replica grif-mssql-2 >/dev/null
check "removed from the group, then its data claim deleted" \
  "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-2'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-2" \
  "$(IFS='|'; echo "${CALLS[*]}")"
CALLS=(); QX_FAILS=1; remove_replica grif-mssql-2 >/dev/null
check "SQL Server refused the removal: the claim stays" "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-2'" "$(IFS='|'; echo "${CALLS[*]}")"
QX_FAILS=""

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

# --- rebuilds: a member rebuilt on request (REBUILD) or off a cordoned node (MAINTENANCE), never the primary ---
# Stubs: the API's objects by path (pretty-printed, as the API serves wget), the group's listing, and every call made.
declare -A OBJ
LISTED=1 PVC_DELETE_FAILS=""
api() {
  CALLS+=("api $1 $2")
  case "$1" in
    GET) [[ -n "${OBJ[$2]:-}" ]] && printf '%s\n' "${OBJ[$2]}" ;;
    DELETE) [[ "$2" = persistentvolumeclaims/* && -n "$PVC_DELETE_FAILS" ]] && return 8; [[ -n "${OBJ[$2]:-}" ]] ;;
    *) return 0 ;;
  esac
}
q() { CALLS+=("q $2"); echo "$LISTED"; }
qx() { CALLS+=("qx $2"); [[ "${QX_FAILS:-}" != 1 ]]; }
pod_json() { # name node [annotation value]
  printf '{\n  "kind": "Pod",\n  "metadata": {\n    "name": "%s",\n    "annotations": {\n      "grif.playgrifball.com/mssql-rebuild": "%s"\n    },\n    "managedFields": [{"fieldsV1": {"f:spec": {"f:nodeName": {}}}}]\n  },\n  "spec": {\n    "nodeName": "%s"\n  }\n}' "$1" "${3:-false}" "$2"
}
node_json() { # name unschedulable
  printf '{\n  "kind": "Node",\n  "metadata": {"name": "%s"},\n  "spec": {\n    "unschedulable": %s\n  }\n}' "$1" "$2"
}
rb_reset() {
  OBJ=(); CALLS=(); LISTED=1; QX_FAILS=""; PVC_DELETE_FAILS=""
  REPLICAS=2 AUTO=1 WITNESS=grif-mssql-w-0 REBUILD=1 MAINTENANCE="" REBUILD_BACKUP=""
  REBUILD_ANNOTATION=grif.playgrifball.com/mssql-rebuild
  HEALTHY=0 UP=(0 1) WUP=1
  OBJ[grif-mssql-0]=$(pod_json grif-mssql-0 node-a); OBJ[grif-mssql-1]=$(pod_json grif-mssql-1 node-b)
  OBJ[grif-mssql-w-0]=$(pod_json grif-mssql-w-0 node-c)
  OBJ[/nodes/node-a]=$(node_json node-a false); OBJ[/nodes/node-b]=$(node_json node-b false); OBJ[/nodes/node-c]=$(node_json node-c false)
  OBJ[persistentvolumeclaims/mssql-data-grif-mssql-1]=x; OBJ[persistentvolumeclaims/mssql-data-grif-mssql-w-0]=x
  OBJ[persistentvolumeclaims/backup-grif-mssql-1]=x
}
# The calls that change something (deletes, SQL other than the listing).
changes() { local c out=(); for c in "${CALLS[@]}"; do [[ "$c" = "api GET"* || "$c" = "q SELECT"* ]] || out+=("$c"); done; (IFS='|'; echo "${out[*]}"); }
FORCE='api DELETE grif-mssql-1'
# rebuilds in this shell (the calls are kept), its log in OUT.
run_rebuilds() { local log; log=$(mktemp); rebuilds >"$log"; OUT=$(<"$log"); rm -f "$log"; }

rb_reset; REBUILD=""; out=$(rebuilds)
check "off by default: nothing read, nothing done" "" "$( (IFS='|'; echo "${CALLS[*]}") )$out"

rb_reset; rebuilds >/dev/null
check "no annotation: nothing done" "" "$(changes)"

rb_reset; OBJ[grif-mssql-1]=$(pod_json grif-mssql-1 node-b true); run_rebuilds; out=$OUT
check "annotated: out of the group, its data claim, then its pod force-deleted (in that order)" \
  "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-1'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-1|$FORCE" \
  "$(changes)"
check "and says why" 1 "$([[ "$out" == *"Rebuilding grif-mssql-1: asked for (grif.playgrifball.com/mssql-rebuild on its pod)"* ]] && echo 1)"
check "the force-delete has no grace period" 1 "$([[ "$(declare -f rebuild)" == *'"gracePeriodSeconds":0'* ]] && echo 1)"

rb_reset; OBJ[grif-mssql-1]=$(pod_json grif-mssql-1 node-b true); REBUILD_BACKUP=1; rebuilds >/dev/null
check "with deleteBackupClaim, its own backup claim goes too" \
  "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-1'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-1|api DELETE persistentvolumeclaims/backup-grif-mssql-1|$FORCE" \
  "$(changes)"

rb_reset; OBJ[grif-mssql-1]=$(pod_json grif-mssql-1 node-b true); LISTED=0; rebuilds >/dev/null
check "already out of the group (a pass that stopped half way): the claim and pod only" \
  "api DELETE persistentvolumeclaims/mssql-data-grif-mssql-1|$FORCE" "$(changes)"

rb_reset; OBJ[grif-mssql-1]=$(pod_json grif-mssql-1 node-b true); QX_FAILS=1; run_rebuilds; out=$OUT
check "SQL Server refuses the removal: the claim and pod stay" "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-1'" "$(changes)"

rb_reset; OBJ[grif-mssql-1]=$(pod_json grif-mssql-1 node-b true); PVC_DELETE_FAILS=1; run_rebuilds; out=$OUT
check "the claim can't be deleted: the pod stays (it would come back on the old volume)" \
  "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-1'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-1" "$(changes)"

rb_reset; OBJ[grif-mssql-0]=$(pod_json grif-mssql-0 node-a true); run_rebuilds; out=$OUT
check "the primary annotated: refused, nothing done" "" "$(changes)"
check "and says why" 1 "$([[ "$out" == *"not rebuilding grif-mssql-0 (asked for"*"it is the primary; fail over first"* ]] && echo 1)"

rb_reset; HEALTHY=""; OBJ[grif-mssql-1]=$(pod_json grif-mssql-1 node-b true); run_rebuilds; out=$OUT
check "no healthy primary: refused, nothing done" "" "$(changes)"
check "and says why" 1 "$([[ "$out" == *"not rebuilding grif-mssql-1 (asked for"*"the group has no healthy primary"* ]] && echo 1)"

rb_reset; OBJ[grif-mssql-w-0]=$(pod_json grif-mssql-w-0 node-c true); rebuilds >/dev/null
check "the witness: out of the group, its claim and pod (no backup claim)" \
  "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-w-0'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-w-0|api DELETE grif-mssql-w-0" \
  "$(changes)"
rb_reset; OBJ[grif-mssql-w-0]=$(pod_json grif-mssql-w-0 node-c true); REBUILD_BACKUP=1; rebuilds >/dev/null
check "the witness has no backup claim to delete" 0 "$(changes | grep -c backup-)"

rb_reset; OBJ[grif-mssql-1]=$(pod_json grif-mssql-1 node-b true); OBJ[grif-mssql-w-0]=$(pod_json grif-mssql-w-0 node-c true); rebuilds >/dev/null
check "one a pass" 0 "$(changes | grep -c 'w-0')"

# --- MAINTENANCE (nodeMaintenanceWindow inProgress, reusePVC false) ---
rb_reset; REBUILD=""; MAINTENANCE=1; UP=(0); OBJ[/nodes/node-b]=$(node_json node-b true); rebuilds >/dev/null
check "maintenance: a replica down on a cordoned node is rebuilt" \
  "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-1'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-1|$FORCE" "$(changes)"

rb_reset; REBUILD=""; MAINTENANCE=1; OBJ[/nodes/node-b]=$(node_json node-b true); rebuilds >/dev/null
check "maintenance: still up on the cordoned node (not drained yet): left" "" "$(changes)"

rb_reset; REBUILD=""; MAINTENANCE=1; UP=(0); rebuilds >/dev/null
check "maintenance: down on a schedulable node (a restart, a lost node): left to come back" "" "$(changes)"

rb_reset; REBUILD=""; MAINTENANCE=""; UP=(0); OBJ[/nodes/node-b]=$(node_json node-b true); rebuilds >/dev/null
check "no maintenance window (or reusePVC true): a replica on a cordoned node waits for it" "" "$( (IFS='|'; echo "${CALLS[*]}") )"

rb_reset; REBUILD=""; MAINTENANCE=1; UP=(0)
OBJ[grif-mssql-1]='{"kind": "Pod", "metadata": {"name": "grif-mssql-1"}, "spec": {}}'
OBJ[persistentvolumeclaims/mssql-data-grif-mssql-1]=$'{\n  "metadata": {\n    "annotations": {\n      "volume.kubernetes.io/selected-node": "node-b"\n    }\n  }\n}'
OBJ[/nodes/node-b]=$(node_json node-b true); rebuilds >/dev/null
check "maintenance: drained and recreated, Pending on its volume's cordoned node: rebuilt" \
  "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-1'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-1|$FORCE" "$(changes)"

rb_reset; REBUILD=""; MAINTENANCE=1; UP=(1); HEALTHY=1; OBJ[/nodes/node-b]=$(node_json node-b true); rebuilds >/dev/null
check "maintenance: never the primary (up, on its cordoned node)" "" "$(changes)"

rb_reset; REBUILD=""; MAINTENANCE=1; WUP=""; OBJ[/nodes/node-c]=$(node_json node-c true); rebuilds >/dev/null
check "maintenance: the witness down on a cordoned node is rebuilt" \
  "qx ALTER AVAILABILITY GROUP [grif] REMOVE REPLICA ON N'grif-mssql-w-0'|api DELETE persistentvolumeclaims/mssql-data-grif-mssql-w-0|api DELETE grif-mssql-w-0" "$(changes)"

rb_reset; AUTO=0; WITNESS=""; OBJ[grif-mssql-w-0]=$(pod_json grif-mssql-w-0 node-c true); rebuilds >/dev/null
check "without automatic failover there is no witness to rebuild" "" "$(changes)"

# --- jstr: a field of the API's JSON, compact or pretty ---
check "jstr reads compact JSON" node-b "$(jstr nodeName <<< '{"spec":{"nodeName":"node-b"}}')"
check "jstr skips managed fields' names" node-b "$(flat <<< "$(pod_json grif-mssql-1 node-b)" | jstr nodeName)"

[[ $failures -eq 0 ]] || { echo "$failures failed"; exit 1; }
echo "all passed"
