#!/bin/bash
# Unit tests of files/mssql-ag-controller.sh's decisions (which replica to promote, which role label a replica gets,
# what it tells a person when it can't promote), with SQL Server and the Kubernetes API stubbed:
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

[[ $failures -eq 0 ]] || { echo "$failures failed"; exit 1; }
echo "all passed"
