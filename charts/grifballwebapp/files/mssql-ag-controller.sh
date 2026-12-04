#!/bin/bash
# Reconciles an availability group over the StatefulSet's SQL Servers. Clusterless (CLUSTER_TYPE = NONE) by default;
# with AUTO=1 it is CLUSTER_TYPE = EXTERNAL and this is its cluster manager: it promotes a synchronized secondary
# when the primary is gone, with a configuration-only replica (WITNESS) as the third vote.
# Opt-in, after each pass (rebuilds): rebuilding a member asked for with an annotation on its pod (REBUILD), or one
# down on a cordoned node during a node maintenance window that doesn't reuse claims (MAINTENANCE), as CloudNativePG
# does.
set -u
SQLCMD=/opt/mssql-tools18/bin/sqlcmd
PW_SQL=${SA_PASSWORD//\'/\'\'}
AUTO=${AUTO:-0}
if [[ "$AUTO" = 1 ]]; then CT=EXTERNAL; FM=EXTERNAL; else CT=NONE; FM=MANUAL; fi
SYNC_LABEL="${LABEL%role}synchronized"
q() {
  local out rc
  out=$("$SQLCMD" -C -S "$1" -U sa -P "$SA_PASSWORD" -y 0 -b -l 10 -Q "SET NOCOUNT ON; $2" 2>&1); rc=$?
  if [[ $rc -ne 0 ]]; then echo "$out" >&2; return $rc; fi
  # -y 0 keeps long values whole (and prints no header); -h -1 can't go with it.
  printf '%s\n' "$out" | sed 's/[[:space:]]*$//; s/^[[:space:]]*//' | sed '/^$/d'
}
# As the group's cluster manager: SQL Server refuses role changes on an EXTERNAL group from any other session.
qx() { q "$1" "EXEC sp_set_session_context @key = N'external_cluster', @value = N'yes'; $2"; }
host() { echo "$STS-$1.$SVC.$NAMESPACE.svc.cluster.local"; }
whost() { echo "$WITNESS.$WITNESS_SVC.$NAMESPACE.svc.cluster.local"; }
pods() { seq 0 $((REPLICAS - 1)); }

# api METHOD <pod> | <resource>/<name> | /nodes/<name> [wget options]: the namespace's pods by default; a path
# starting with / is cluster-scoped.
api() {
  local method=$1 path=$2; shift 2
  if [[ "$path" != /* ]]; then
    [[ "$path" = */* ]] || path="pods/$path"
    path="/namespaces/$NAMESPACE/$path"
  fi
  wget -q -O - --ca-certificate=/var/run/secrets/kubernetes.io/serviceaccount/ca.crt \
    --header="Authorization: Bearer $(cat /var/run/secrets/kubernetes.io/serviceaccount/token)" \
    --method="$method" --max-redirect=0 "$@" \
    "https://kubernetes.default.svc/api/v1$path"
}
setlabel() { api PATCH "$1" --header="Content-Type: application/merge-patch+json" --body-data="{\"metadata\":{\"labels\":{\"$2\":\"$3\"}}}" >/dev/null; }
label() { setlabel "$1" "$LABEL" "$2"; }
# A pod's label value, or nothing.
getlabel() { api GET "$1" 2>/dev/null | grep -o "\"$2\": *\"[a-z]*\"" | head -1 | sed 's/.*: *"//; s/"$//'; }
terminating() { api GET "$1" 2>/dev/null | grep -q '"deletionTimestamp"'; }

cert_hex() { q "$1" "SELECT CONVERT(varchar(max), CERTENCODED(CERT_ID('ag_cert')), 1)"; }
key_hex() { q "$1" "SELECT CONVERT(varchar(max), CERTPRIVATEKEY(CERT_ID('ag_cert'), '$PW_SQL'), 1)"; }

# The certificate (copied from host $1), its login and the mirroring endpoint on host $2, with endpoint role $3.
endpoint() {
  local src=$1 h=$2 role=$3 cert key
  if [[ "$(q "$h" "SELECT COUNT(*) FROM sys.certificates WHERE name = 'ag_cert'")" != 1 ]]; then
    cert=$(cert_hex "$src") && key=$(key_hex "$src") || return
    q "$h" "IF NOT EXISTS (SELECT 1 FROM sys.symmetric_keys WHERE name = '##MS_DatabaseMasterKey##') CREATE MASTER KEY ENCRYPTION BY PASSWORD = '$PW_SQL'; CREATE CERTIFICATE ag_cert FROM BINARY = $cert WITH PRIVATE KEY (BINARY = $key, DECRYPTION BY PASSWORD = '$PW_SQL')" || return
  fi
  q "$h" "IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = 'ag_login') CREATE LOGIN ag_login FROM CERTIFICATE ag_cert;
IF NOT EXISTS (SELECT 1 FROM sys.database_mirroring_endpoints) CREATE ENDPOINT Hadr_endpoint STATE = STARTED AS TCP (LISTENER_PORT = 5022) FOR DATABASE_MIRRORING (ROLE = $role, AUTHENTICATION = CERTIFICATE ag_cert, ENCRYPTION = REQUIRED ALGORITHM AES);
GRANT CONNECT ON ENDPOINT::Hadr_endpoint TO ag_login"
}

# The role label for a replica in role $1: primary, secondary, or unknown (no role, RESOLVING, a failed join),
# which neither Service selects. AUTO: nothing for RESOLVING, so a restarted primary keeps its label until it has a
# role again (pick_candidate looks for it).
role_label() {
  case "$1" in
    PRIMARY) echo primary ;;
    SECONDARY) echo secondary ;;
    *) [[ "$AUTO" = 1 && "$1" = RESOLVING ]] || echo unknown ;;
  esac
}

# Each AG database's log position on replica $1, as "db|lsn" lines (a restarted, RESOLVING replica has them too).
lsns() { q "$(host "$1")" "SELECT CONCAT(DB_NAME(database_id), '|', last_hardened_lsn) FROM sys.dm_hadr_database_replica_states WHERE is_local = 1"; }

# Whether log position $1 >= $2: decimal numbers of any length (an LSN is numeric(25,0)); empty is the lowest.
lsn_ge() {
  local a=${1:-} b=${2:-}
  [[ -z "$b" ]] && return 0
  [[ -z "$a" ]] && return 1
  [[ ${#a} -ne ${#b} ]] && { [[ ${#a} -gt ${#b} ]]; return; }
  [[ ! "$a" < "$b" ]]
}

# AUTO, no primary: which of the up replicas ($@) to promote, or nothing. The last primary has every commit (it is
# back, e.g. restarted); else a secondary last seen synchronized. With neither (every pod recreated at once, its
# labels gone) and every replica up, the one whose log is furthest in every database. Never one that might be
# behind: that loses commits, so it waits for a person instead.
pick_candidate() {
  local i x c db v ok dbs=()
  for i in "$@"; do [[ "$(getlabel "$STS-$i" "$LABEL")" = primary ]] && { echo "$i"; return; }; done
  for i in "$@"; do [[ "$(getlabel "$STS-$i" "$SYNC_LABEL")" = true ]] && { echo "$i"; return; }; done
  [[ $# -eq $REPLICAS ]] || return 0
  declare -A lsn
  for i in "$@"; do
    while IFS='|' read -r db v; do
      [[ -z "$db" ]] && continue
      lsn[$i|$db]=$v
      [[ " ${dbs[*]} " = *" $db "* ]] || dbs+=("$db")
    done <<< "$(lsns "$i")"
  done
  for c in "$@"; do
    ok=1
    for db in "${dbs[@]}"; do
      for x in "$@"; do lsn_ge "${lsn[$c|$db]:-}" "${lsn[$x|$db]:-}" || ok=""; done
    done
    [[ -n "$ok" ]] && { echo "$c"; return; }
  done
}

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
remove_replica() {
  echo "Removing replica $1 (past mssql.availabilityGroup.replicas)"
  qx "$ph" "ALTER AVAILABILITY GROUP [$AG] REMOVE REPLICA ON N'$1'" || { echo "removing $1 failed: its volumes stay"; return 1; }
  api DELETE "persistentvolumeclaims/mssql-data-$1" >/dev/null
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
  echo "no primary, and no replica known to be synchronized. Promote the one with the latest data by hand (README," \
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

# Member $1's node: its pod's ($2, flat JSON), else, for a pod that can't be scheduled, the node its data claim's
# volume was made on (a node-local volume pins the pod there).
member_node() {
  local node
  node=$(jstr nodeName <<< "$2")
  [[ -z "$node" ]] && node=$(api GET "persistentvolumeclaims/mssql-data-$1" 2>/dev/null | flat | jstr volume.kubernetes.io/selected-node)
  echo "$node"
}

# Why member $1 (its pod's flat JSON $2) is to be rebuilt, or nothing: the rebuild annotation on its pod (REBUILD), or
# (MAINTENANCE: a node maintenance window without reusing claims) it is down on a cordoned node.
rebuild_reason() {
  local node
  if [[ "${REBUILD:-}" = 1 ]] && grep -q "\"${REBUILD_ANNOTATION//./\\.}\": *\"true\"" <<< "$2"; then
    echo "asked for ($REBUILD_ANNOTATION on its pod)"
    return
  fi
  [[ "${MAINTENANCE:-}" = 1 ]] || return 0
  is_up "$1" && return 0
  node=$(member_node "$1" "$2")
  [[ -z "$node" ]] && return 0
  if api GET "/nodes/$node" 2>/dev/null | flat | grep -q '"unschedulable": *true'; then
    echo "down on the cordoned node $node (node maintenance window, reusePVC false)"
  fi
}

# Rebuilds member $1 (for reason $2) from nothing, as CloudNativePG's destroy does: out of the group, then its data
# claim (and with REBUILD_BACKUP a replica's own backup claim), then its pod, force-deleted (its node may be gone).
# The StatefulSet makes the pod again, with an empty volume on a node it can schedule on, and the next passes give it
# the certificate, add it back and seed it (the witness: as the configuration-only replica). Each step is safe to
# repeat: a failed one stops it, and the next pass starts again.
rebuild() {
  local name=$1 ph listed claim
  ph=$(host "$HEALTHY")
  echo "Rebuilding $name: $2"
  listed=$(q "$ph" "SELECT COUNT(*) FROM sys.availability_replicas ar JOIN sys.availability_groups g ON g.group_id = ar.group_id WHERE g.name = '$AG' AND ar.replica_server_name = N'$name'") \
    || { echo "rebuilding $name: listing the group failed; trying again next pass"; return 1; }
  if [[ "$listed" != 0 ]]; then
    qx "$ph" "ALTER AVAILABILITY GROUP [$AG] REMOVE REPLICA ON N'$name'" \
      || { echo "rebuilding $name: removing it from the group failed; its pod and volumes are left as they are"; return 1; }
  fi
  local claims=("mssql-data-$name")
  [[ "${REBUILD_BACKUP:-}" = 1 && "$name" != "${WITNESS:-}" ]] && claims+=("backup-$name")
  for claim in "${claims[@]}"; do
    # Gone already is fine; still there isn't: the pod would come back on the old volume.
    if ! api DELETE "persistentvolumeclaims/$claim" >/dev/null 2>&1 && api GET "persistentvolumeclaims/$claim" >/dev/null 2>&1; then
      echo "rebuilding $name: deleting the claim $claim failed; its pod is left"
      return 1
    fi
  done
  api DELETE "$name" --header="Content-Type: application/json" --body-data='{"kind":"DeleteOptions","apiVersion":"v1","gracePeriodSeconds":0}' >/dev/null 2>&1 \
    || echo "rebuilding $name: its pod was already gone"
  echo "$name is out of the group with its data claim deleted; the StatefulSet makes it again, and it is added back and seeded"
}

# The members asked for or due a rebuild: never the primary, and only while the group has a healthy one. One a pass.
rebuilds() {
  [[ "${REBUILD:-}" = 1 || "${MAINTENANCE:-}" = 1 ]] || return 0
  local name why
  for name in $(members); do
    why=$(rebuild_reason "$name" "$(api GET "$name" 2>/dev/null | flat)")
    [[ -z "$why" ]] && continue
    if [[ -z "$HEALTHY" ]]; then
      echo "not rebuilding $name ($why): the group has no healthy primary"
    elif [[ "$name" = "$STS-$HEALTHY" ]]; then
      echo "not rebuilding $name ($why): it is the primary; fail over first"
    else
      rebuild "$name" "$why"
      return
    fi
  done
}

# AUTO: promote replica $1 (FAILOVER, never the forced kind) and move the labels.
promote() {
  local c=$1 i
  echo "Promoting $STS-$c"
  qx "$(host "$c")" "ALTER AVAILABILITY GROUP [$AG] FAILOVER" || { echo "promoting $STS-$c failed"; return 1; }
  for i in $(pods); do
    [[ "$i" = "$c" ]] && continue
    [[ "$(getlabel "$STS-$i" "$LABEL")" = primary ]] && label "$STS-$i" unknown
  done
  label "$STS-$c" primary
  NO_PRIMARY_SINCE=""
}

reconcile() {
  local i h db up=()
  for i in $(pods); do
    h=$(host "$i")
    if q "$h" "SELECT 1" >/dev/null; then up+=("$i"); fi
  done
  [[ ${#up[@]} -eq 0 ]] && { echo "no SQL Server is up"; return; }
  local wup=""
  if [[ "$AUTO" = 1 ]] && q "$(whost)" "SELECT 1" >/dev/null; then wup=1; fi

  # Certificate: made once, then copied to every replica; it authenticates the mirroring endpoints.
  local src=""
  for i in "${up[@]}"; do
    [[ "$(q "$(host "$i")" "SELECT COUNT(*) FROM sys.certificates WHERE name = 'ag_cert'")" = 1 ]] && { src=$i; break; }
  done
  if [[ -z "$src" ]]; then
    [[ "${up[0]}" = 0 ]] || { echo "waiting for $STS-0 to make the certificate"; return; }
    q "$(host 0)" "IF NOT EXISTS (SELECT 1 FROM sys.symmetric_keys WHERE name = '##MS_DatabaseMasterKey##') CREATE MASTER KEY ENCRYPTION BY PASSWORD = '$PW_SQL'; CREATE CERTIFICATE ag_cert WITH SUBJECT = 'availability group', EXPIRY_DATE = '2099-01-01'" || return
    src=0
  fi
  for i in "${up[@]}"; do
    endpoint "$(host "$src")" "$(host "$i")" ALL || return
  done
  # The witness holds no databases (Express): its endpoint is a witness's.
  if [[ -n "$wup" ]]; then endpoint "$(host "$src")" "$(whost)" WITNESS || wup=""; fi

  # The group: created on the first replica, joined by the others.
  local replicas="" exists=""
  for i in $(pods); do
    replicas="$replicas${replicas:+, }$(replica_spec "$i")"
  done
  for i in "${up[@]}"; do
    [[ "$(q "$(host "$i")" "SELECT COUNT(*) FROM sys.availability_groups WHERE name = '$AG'")" = 1 ]] && exists=1
  done
  if [[ -z "$exists" ]]; then
    [[ "${up[0]}" = 0 ]] || return
    q "$(host 0)" "CREATE AVAILABILITY GROUP [$AG] WITH (CLUSTER_TYPE = $CT) FOR REPLICA ON $replicas" || return
  fi
  for i in "${up[@]}"; do
    h=$(host "$i")
    if [[ "$(q "$h" "SELECT COUNT(*) FROM sys.availability_groups WHERE name = '$AG'")" != 1 ]]; then
      q "$h" "ALTER AVAILABILITY GROUP [$AG] JOIN WITH (CLUSTER_TYPE = $CT)" || continue
    fi
    q "$h" "ALTER AVAILABILITY GROUP [$AG] GRANT CREATE ANY DATABASE" >/dev/null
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
  local primary="" role seq primaries=()
  declare -A roleOf seqOf
  for i in "${up[@]}"; do
    role=$(q "$(host "$i")" "SELECT role_desc FROM sys.dm_hadr_availability_replica_states WHERE is_local = 1")
    roleOf[$i]=$role
    if [[ "$role" = PRIMARY ]]; then primary=$i; primaries+=("$i"); fi
  done
  if [[ ${#primaries[@]} -gt 1 ]]; then
    # Two replicas claiming PRIMARY: a forced failover while the old primary was up (by hand), or (AUTO) an old
    # primary cut off while another was promoted. The newer configuration has the higher sequence number; the old
    # primary can't commit without a majority, and restarted it rejoins as a secondary.
    local best="" bestSeq=-1 tie=""
    for i in "${primaries[@]}"; do
      seq=$(q "$(host "$i")" "SELECT sequence_number FROM sys.availability_groups WHERE name = '$AG'")
      seqOf[$i]=${seq:-0}
      if [[ "${seqOf[$i]}" -gt "$bestSeq" ]]; then best=$i; bestSeq=${seqOf[$i]}; tie=""
      elif [[ "${seqOf[$i]}" -eq "$bestSeq" ]]; then tie=1; fi
    done
    if [[ "$AUTO" != 1 || -n "$tie" ]]; then
      echo "split brain: ${#primaries[@]} primaries; demote all but one with ALTER AVAILABILITY GROUP [$AG] SET (ROLE = SECONDARY)"
      for i in "${up[@]}"; do label "$STS-$i" conflict; done
      return
    fi
    for i in "${primaries[@]}"; do
      [[ "$i" = "$best" ]] && continue
      roleOf[$i]=RESOLVING
      terminating "$STS-$i" && continue
      echo "Restarting $STS-$i: an old primary (sequence ${seqOf[$i]}; $STS-$best has $bestSeq)"
      label "$STS-$i" unknown
      setlabel "$STS-$i" "$SYNC_LABEL" false
      # A short grace period: its preStop would otherwise wait for a handover that never comes (it still sees
      # itself as primary). What it has that the others don't was never committed, so a crash recovery loses nothing.
      api DELETE "$STS-$i" --header="Content-Type: application/json" --body-data='{"kind":"DeleteOptions","apiVersion":"v1","gracePeriodSeconds":10}' >/dev/null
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
      [[ " ${up[*]} " = *" $i "* ]] || setlabel "$STS-$i" "$SYNC_LABEL" false 2>/dev/null
    done
    if [[ -z "$primary" ]]; then
      local now; now=$(date +%s)
      NO_PRIMARY_SINCE=${NO_PRIMARY_SINCE:-$now}
      if [[ $((now - NO_PRIMARY_SINCE)) -lt "$AFTER" ]]; then
        echo "no primary for $((now - NO_PRIMARY_SINCE))s; failing over after ${AFTER}s"
        return
      fi
      local c
      c=$(pick_candidate "${up[@]}")
      [[ -z "$wup" ]] && echo "the witness is down: a promotion needs it unless every replica is up"
      if [[ -z "$c" ]]; then
        stuck_message
        return
      fi
      promote "$c"
      return
    fi
    NO_PRIMARY_SINCE=""
  fi
  [[ -z "$primary" ]] && { echo "no primary"; return; }
  local ph; ph=$(host "$primary")

  # Scaled up or down: the group's list follows the StatefulSet. A new replica is added once its SQL Server is up
  # (its endpoint exists), and joins on the next pass; a removed one leaves the group, then its data claim goes
  # (remove_replica). Nothing when the listing fails.
  local change arg listing
  if listing=$(q "$ph" "SELECT ar.replica_server_name FROM sys.availability_replicas ar JOIN sys.availability_groups g ON g.group_id = ar.group_id WHERE g.name = '$AG'"); then
    while read -r change arg; do
      case "$change" in
        add)
          [[ " ${up[*]} " = *" $arg "* ]] || continue
          echo "Adding replica $STS-$arg"
          qx "$ph" "ALTER AVAILABILITY GROUP [$AG] ADD REPLICA ON $(replica_spec "$arg")" || true ;;
        remove) remove_replica "$arg" || true ;;
        primary)
          echo "the primary $arg is past mssql.availabilityGroup.replicas: fail over to another replica first" ;;
      esac
    done <<< "$(replica_changes "$primary" $listing)"
  fi

  if [[ -n "$wup" ]]; then
    # The witness joins once there is a group; adding it needs the primary.
    if [[ "$(q "$ph" "SELECT COUNT(*) FROM sys.availability_replicas ar JOIN sys.availability_groups g ON g.group_id = ar.group_id WHERE g.name = '$AG' AND ar.replica_server_name = N'$WITNESS'")" != 1 ]]; then
      echo "Adding the witness $WITNESS"
      qx "$ph" "ALTER AVAILABILITY GROUP [$AG] ADD REPLICA ON N'$WITNESS' WITH (ENDPOINT_URL = N'TCP://$(whost):5022', AVAILABILITY_MODE = CONFIGURATION_ONLY)" || true
    fi
    if [[ "$(q "$(whost)" "SELECT COUNT(*) FROM sys.availability_groups WHERE name = '$AG'")" != 1 ]]; then
      q "$(whost)" "ALTER AVAILABILITY GROUP [$AG] JOIN WITH (CLUSTER_TYPE = $CT)" || true
    fi
  fi

  if [[ "$AUTO" = 1 ]]; then
    # Which secondaries have every commit (connected, every database SYNCHRONIZED), as the primary sees it.
    # Only those are promoted when the primary is lost.
    local name bad sync c=""
    declare -A notSync
    setlabel "$STS-$primary" "$SYNC_LABEL" true
    while IFS='|' read -r name bad; do
      [[ -n "$name" ]] && notSync[$name]=$bad
    done <<< "$(q "$ph" "SELECT CONCAT(ar.replica_server_name, '|', SUM(CASE WHEN ars.connected_state = 1 AND (drs.database_id IS NULL OR drs.synchronization_state = 2) THEN 0 ELSE 1 END)) FROM sys.availability_replicas ar JOIN sys.availability_groups g ON g.group_id = ar.group_id LEFT JOIN sys.dm_hadr_availability_replica_states ars ON ars.replica_id = ar.replica_id LEFT JOIN sys.dm_hadr_database_replica_states drs ON drs.replica_id = ar.replica_id WHERE g.name = '$AG' AND ar.availability_mode <> 4 GROUP BY ar.replica_server_name")"
    for i in "${up[@]}"; do
      [[ "$i" = "$primary" ]] && continue
      if [[ "${notSync[$STS-$i]:-1}" = 0 ]]; then sync=true; c=${c:-$i}; else sync=false; fi
      setlabel "$STS-$i" "$SYNC_LABEL" "$sync"
    done
    # A primary that is shutting down (a drain, an update) hands over first; its preStop waits for this.
    if terminating "$STS-$primary"; then
      if [[ -n "$c" ]]; then
        echo "$STS-$primary is stopping"
        promote "$c"
      else
        echo "$STS-$primary is stopping, and no secondary is synchronized to take over"
      fi
      return
    fi
  fi

  # A healthy primary (one not shutting down): rebuilds, after this pass, may go ahead.
  if [[ "${REBUILD:-}" = 1 || "${MAINTENANCE:-}" = 1 ]] && ! terminating "$STS-$primary"; then
    HEALTHY=$primary; UP=("${up[@]}"); WUP=$wup
  fi

  # A secondary's databases stop after a failover until they're resumed.
  for i in "${up[@]}"; do
    [[ "$i" = "$primary" ]] && continue
    for db in $(q "$(host "$i")" "SELECT DB_NAME(database_id) FROM sys.dm_hadr_database_replica_states WHERE is_local = 1 AND is_suspended = 1"); do
      echo "Resuming $db on $STS-$i"
      q "$(host "$i")" "ALTER DATABASE [$db] SET HADR RESUME" >/dev/null
    done
  done

  # New databases join the group.
  for db in $(q "$ph" "SELECT name FROM sys.databases WHERE database_id > 4 AND state = 0 AND is_read_only = 0 AND name NOT IN (SELECT database_name FROM sys.availability_databases_cluster)"); do
    echo "Adding $db"
    q "$ph" "ALTER DATABASE [$db] SET RECOVERY FULL; BACKUP DATABASE [$db] TO DISK = N'NUL'; ALTER AVAILABILITY GROUP [$AG] ADD DATABASE [$db]" || true
  done

  # SQL logins (and their server roles) live in master, outside the group: copy them, with their SIDs, so a
  # database user still maps to its login after a failover.
  # Fields split on CHAR(31) (unit separator), which no name holds, and rows read whole (names may have spaces).
  local rows roles sid hash policy expiration disabled role member us=$'\x1f'
  rows=$(q "$ph" "SELECT CONCAT(name, CHAR(31), CONVERT(varchar(max), sid, 1), CHAR(31), CONVERT(varchar(max), password_hash, 1), CHAR(31), CAST(is_policy_checked AS int), CHAR(31), CAST(is_expiration_checked AS int), CHAR(31), CAST(is_disabled AS int)) FROM sys.sql_logins WHERE name NOT LIKE '##%' AND name <> 'sa' AND password_hash IS NOT NULL")
  roles=$(q "$ph" "SELECT CONCAT(r.name, CHAR(31), m.name) FROM sys.server_role_members rm JOIN sys.server_principals r ON r.principal_id = rm.role_principal_id JOIN sys.server_principals m ON m.principal_id = rm.member_principal_id WHERE m.type = 'S' AND m.name NOT LIKE '##%' AND m.name <> 'sa'")
  for i in "${up[@]}"; do
    [[ "$i" = "$primary" ]] && continue
    h=$(host "$i")
    while IFS="$us" read -r name sid hash policy expiration disabled; do
      [[ -z "$name" ]] && continue
      q "$h" "$(login_copy_sql "$name" "$sid" "$hash" "$policy" "$expiration" "$disabled")" >/dev/null || echo "copying login $name to $STS-$i failed"
    done <<< "$rows"
    while IFS="$us" read -r role member; do
      [[ -z "$role" ]] && continue
      q "$h" "ALTER SERVER ROLE [${role//]/]]}] ADD MEMBER [${member//]/]]}]" >/dev/null || echo "adding $member to $role on $STS-$i failed"
    done <<< "$roles"
  done
}

# Sourced (tests/mssql-ag-controller/run.sh): the functions only.
[[ "${BASH_SOURCE[0]}" != "$0" ]] && return 0
while true; do
  HEALTHY=""; UP=(); WUP=""
  reconcile
  rebuilds
  sleep "${INTERVAL:-20}"
done
