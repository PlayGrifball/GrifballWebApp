#!/bin/bash
# The availability group and memory collectors (files/mssql_availability_group.collector.yml and mssql_memory.collector.yml)/mssql_availability_group.collector.yml) against real SQL Servers in Docker,
# read as a login with only the permissions the chart's monitoring login has (VIEW SERVER STATE, VIEW ANY DEFINITION):
#   1. a standalone server without HADR: both queries run and return no rows, and sql_exporter reports no AG series
#      and no errors;
#   2. a group as the chart makes it with automatic failover: CLUSTER_TYPE = EXTERNAL, two synchronous replicas and a
#      configuration-only witness (Express). From the primary: a row for each replica, the primary's role 1, the
#      secondary's 2, both connected; database rows for both data replicas, synchronized, and none for the witness,
#      which also has no synchronization health. From the secondary: only its own row. sql_exporter turns the rows
#      into the documented series: the witness's last connect error is no sample while SQL Server has none (NULL), and
#      once the witness is stopped, the error number SQL Server records.
# Needs Docker, yq (mikefarah) and curl. The SQL Server image is the one values.yaml pins (mssql.image), the exporter's
# sqlExporter.image.
#   bash charts/grifballwebapp/tests/mssql-ag-collector/run.sh
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
chart="$here/../.."
collector="$chart/files/mssql_availability_group.collector.yml"
image() { yq ".$1.image.repository + \":\" + .$1.image.tag" "$chart/values.yaml"; }
sql_image=$(image mssql)
exporter_image=$(image sqlExporter)
net=ag-collector-test
sa_pw="Sa1-$(openssl rand -hex 12)"
mon_pw="Mon1-$(openssl rand -hex 12)"
key_pw="Key1-$(openssl rand -hex 12)"
work=$(mktemp -d)
failures=0

cleanup() {
  docker rm -f standalone grif-mssql-0 grif-mssql-1 grif-mssql-w-0 exporter >/dev/null 2>&1 || true
  docker network rm "$net" >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

ok() { echo "ok: $1"; }
fail() { echo "FAIL: $1"; failures=$((failures + 1)); }

# sqlcmd in container $1 as $2 (sa or monitor): rows as name=value|... lines, no header.
sql() {
  local pw=$sa_pw
  [[ "$2" = monitor ]] && pw=$mon_pw
  docker exec "$1" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U "$2" -P "$pw" -b -h -1 -W -s '|' \
    -Q "SET NOCOUNT ON; $3"
}
query() { yq ".queries[] | select(.query_name == \"$1\") | .query" "$collector"; }
replicas_q=$(query mssql_ag_replicas)
databases_q=$(query mssql_ag_databases)
[[ -n "$replicas_q" && -n "$databases_q" ]] || { echo "FAIL: the collector's queries weren't found"; exit 1; }

start() {
  local name=$1 pid=$2 hadr=$3
  docker run -d --name "$name" --hostname "$name" --network "$net" \
    -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD="$sa_pw" -e MSSQL_PID="$pid" -e MSSQL_ENABLE_HADR="$hadr" \
    --memory 2g "$sql_image" >/dev/null
}
wait_up() {
  local i
  for i in $(seq 1 90); do
    if sql "$1" sa "SELECT 1" >/dev/null 2>&1; then return 0; fi
    # One that crashed won't answer: say so now, not three minutes later
    [[ "$(docker inspect -f '{{.State.Running}}' "$1" 2>/dev/null)" = true ]] || break
    sleep 2
  done
  echo "FAIL: $1 didn't start"; docker logs "$1" | tail -30; exit 1
}
# The chart's monitoring login (templates/_migrations.tpl): these two grants and nothing else.
monitor_login() {
  sql "$1" sa "CREATE LOGIN monitor WITH PASSWORD = N'$mon_pw'; GRANT VIEW SERVER STATE TO monitor; GRANT VIEW ANY DEFINITION TO monitor;"
}

# sql_exporter against $1 with the availability group and memory collectors; its /metrics in $work/metrics.txt, its log in $work/exporter.log.
scrape() {
  mkdir -p "$work/config"
  cp "$collector" "$chart/files/mssql_memory.collector.yml" "$work/config/"
  cat > "$work/config/sql_exporter.yml" <<EOF
global:
  scrape_timeout_offset: 500ms
  min_interval: 0s
  max_connections: 3
  max_idle_connections: 0
target:
  data_source_name: 'sqlserver://monitor:$mon_pw@$1:1433?encrypt=true&TrustServerCertificate=true'
  collectors: [mssql_availability_group, mssql_memory]
collector_files:
  - '*.collector.yml'
EOF
  chmod -R a+rX "$work/config"
  docker rm -f exporter >/dev/null 2>&1 || true
  docker run -d --name exporter --network "$net" -p 127.0.0.1:19399:9399 -v "$work/config:/config:ro" \
    "$exporter_image" -config.file=/config/sql_exporter.yml -web.listen-address=:9399 >/dev/null
  local i scraped=""
  for i in $(seq 1 30); do
    if curl -fsS http://127.0.0.1:19399/metrics > "$work/metrics.txt" 2>/dev/null; then scraped=1; break; fi
    sleep 1
  done
  docker logs exporter > "$work/exporter.log" 2>&1
  # Without a scrape the checks for absent series would pass on an empty file.
  [[ -n "$scraped" ]] || { echo "FAIL: sql_exporter on $1 never answered"; cat "$work/exporter.log"; exit 1; }
}
has() { grep -qE "$1" "$work/metrics.txt"; }

docker network create "$net" >/dev/null

echo "--- a standalone server, HADR off"
start standalone Developer 0
wait_up standalone
monitor_login standalone
[[ "$(sql standalone sa "SELECT CAST(SERVERPROPERTY('IsHadrEnabled') AS int)")" = 0 ]] && ok "HADR is off" || fail "HADR is on"
if out=$(sql standalone monitor "$replicas_q" 2>&1); then
  [[ -z "$out" ]] && ok "replicas: no rows" || fail "replicas returned rows: $out"
else fail "replicas failed: $out"; fi
if out=$(sql standalone monitor "$databases_q" 2>&1); then
  [[ -z "$out" ]] && ok "databases: no rows" || fail "databases returned rows: $out"
else fail "databases failed: $out"; fi
# The memory collector's queries, as the monitoring login (VIEW SERVER STATE): each returns rows on any server.
mem_collector="$chart/files/mssql_memory.collector.yml"
for qn in $(yq '.queries[].query_name' "$mem_collector"); do
  mq=$(yq ".queries[] | select(.query_name == \"$qn\") | .query" "$mem_collector")
  if out=$(sql standalone monitor "$mq" 2>&1) && [[ -n "$out" ]]; then ok "memory: $qn returns rows"; else fail "memory: $qn: ${out:-no rows}"; fi
done
scrape standalone
for s in mssql_memory_clerk_bytes mssql_memory_cache_bytes mssql_memory_system_total_bytes mssql_memory_process_resident_bytes mssql_memory_process_page_faults_total mssql_engine_memory_target_bytes; do
  has "^$s\{" && ok "sql_exporter: $s" || fail "sql_exporter: no $s"
done
if has '^mssql_ag_'; then fail "sql_exporter reports AG series on a standalone server"; else ok "sql_exporter: no AG series"; fi
if grep -qiE 'level=error' "$work/exporter.log"; then fail "sql_exporter logged errors: $(cat "$work/exporter.log")"; else ok "sql_exporter: no errors"; fi
docker rm -f standalone exporter >/dev/null

echo "--- an EXTERNAL group: two synchronous replicas and a configuration-only witness"
# One at a time, each once the one before answers: three SQL Servers starting at once on a CI runner sometimes crashed
# one in SQLPAL ("Failed to load LSA: 0xc0070102", a wait that timed out), and it never started. The standalone server
# above, alone, never did.
for h in grif-mssql-0 grif-mssql-1 grif-mssql-w-0; do
  [[ "$h" = grif-mssql-w-0 ]] && edition=Express || edition=Developer
  start "$h" "$edition" 1
  wait_up "$h"; monitor_login "$h"
done

# The endpoints' certificate, made on the first replica and copied to the others, as the controller does.
sql grif-mssql-0 sa "CREATE MASTER KEY ENCRYPTION BY PASSWORD = '$key_pw'; CREATE CERTIFICATE ag_cert WITH SUBJECT = 'ag', EXPIRY_DATE = '2099-01-01'"
cert=$(docker exec grif-mssql-0 /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$sa_pw" -b -y 0 \
  -Q "SET NOCOUNT ON; SELECT CONVERT(varchar(max), CERTENCODED(CERT_ID('ag_cert')), 1)" | tr -d '[:space:]')
key=$(docker exec grif-mssql-0 /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$sa_pw" -b -y 0 \
  -Q "SET NOCOUNT ON; SELECT CONVERT(varchar(max), CERTPRIVATEKEY(CERT_ID('ag_cert'), '$key_pw'), 1)" | tr -d '[:space:]')
for h in grif-mssql-1 grif-mssql-w-0; do
  sql "$h" sa "CREATE MASTER KEY ENCRYPTION BY PASSWORD = '$key_pw'; CREATE CERTIFICATE ag_cert FROM BINARY = $cert WITH PRIVATE KEY (BINARY = $key, DECRYPTION BY PASSWORD = '$key_pw')"
done
endpoint() {
  sql "$1" sa "CREATE LOGIN ag_login FROM CERTIFICATE ag_cert; CREATE ENDPOINT Hadr_endpoint STATE = STARTED AS TCP (LISTENER_PORT = 5022) FOR DATABASE_MIRRORING (ROLE = $2, AUTHENTICATION = CERTIFICATE ag_cert, ENCRYPTION = REQUIRED ALGORITHM AES); GRANT CONNECT ON ENDPOINT::Hadr_endpoint TO ag_login"
}
endpoint grif-mssql-0 ALL
endpoint grif-mssql-1 ALL
endpoint grif-mssql-w-0 WITNESS

spec() { echo "N'$1' WITH (ENDPOINT_URL = N'TCP://$1:5022', AVAILABILITY_MODE = SYNCHRONOUS_COMMIT, FAILOVER_MODE = EXTERNAL, SEEDING_MODE = AUTOMATIC)"; }
sql grif-mssql-0 sa "CREATE AVAILABILITY GROUP [grif] WITH (CLUSTER_TYPE = EXTERNAL) FOR REPLICA ON $(spec grif-mssql-0), $(spec grif-mssql-1)"
# As the group's cluster manager: an EXTERNAL group's role changes need this session context.
qx() { sql "$1" sa "EXEC sp_set_session_context @key = N'external_cluster', @value = N'yes'; $2"; }
role0=$(sql grif-mssql-0 sa "SELECT role_desc FROM sys.dm_hadr_availability_replica_states WHERE is_local = 1")
[[ "$role0" = PRIMARY ]] || qx grif-mssql-0 "ALTER AVAILABILITY GROUP [grif] FAILOVER"
sql grif-mssql-1 sa "ALTER AVAILABILITY GROUP [grif] JOIN WITH (CLUSTER_TYPE = EXTERNAL); ALTER AVAILABILITY GROUP [grif] GRANT CREATE ANY DATABASE"
qx grif-mssql-0 "ALTER AVAILABILITY GROUP [grif] ADD REPLICA ON N'grif-mssql-w-0' WITH (ENDPOINT_URL = N'TCP://grif-mssql-w-0:5022', AVAILABILITY_MODE = CONFIGURATION_ONLY)"
sql grif-mssql-w-0 sa "ALTER AVAILABILITY GROUP [grif] JOIN WITH (CLUSTER_TYPE = EXTERNAL)"
sql grif-mssql-0 sa "CREATE DATABASE AgTest; ALTER DATABASE AgTest SET RECOVERY FULL; BACKUP DATABASE AgTest TO DISK = N'NUL'; ALTER AVAILABILITY GROUP [grif] ADD DATABASE AgTest"

# Seeded and synchronized, as the primary sees it.
synced() {
  [[ "$(sql grif-mssql-0 sa "SELECT COUNT(*) FROM sys.dm_hadr_database_replica_states WHERE synchronization_state = 2")" = 2 ]]
}
for i in $(seq 1 60); do synced && break; sleep 2; done
synced && ok "AgTest synchronized on both replicas" || fail "AgTest didn't synchronize: $(sql grif-mssql-0 sa "SELECT replica_id, synchronization_state_desc FROM sys.dm_hadr_database_replica_states")"
# A commit, so the commit lag has two commit times to compare.
sql grif-mssql-0 sa "CREATE TABLE AgTest.dbo.T (Id int); INSERT AgTest.dbo.T VALUES (1)"
sleep 3

echo "--- from the primary (grif-mssql-0)"
rows=$(sql grif-mssql-0 monitor "$replicas_q")
echo "$rows"
# server|ag|replica|availability_mode|role|connected|synchronization_health|last_connect_error
grep -qE '^grif-mssql-0\|grif\|grif-mssql-0\|SYNCHRONOUS_COMMIT\|1\|1\|2\|[^|]*$' <<<"$rows" && ok "the primary: role 1, connected, healthy" || fail "the primary's row"
grep -qE '^grif-mssql-0\|grif\|grif-mssql-1\|SYNCHRONOUS_COMMIT\|2\|1\|2\|[^|]*$' <<<"$rows" && ok "the secondary: role 2, connected, healthy" || fail "the secondary's row"
if grep -q '|grif-mssql-w-0|' <<<"$rows"; then
  grep -qE '^grif-mssql-0\|grif\|grif-mssql-w-0\|CONFIGURATION_ONLY\|[^|]*\|[^|]*\|NULL\|[^|]*$' <<<"$rows" \
    && ok "the witness: CONFIGURATION_ONLY, no synchronization health" || fail "the witness's row"
else
  ok "the witness has no replica state row"
fi
[[ "$(grep -c . <<<"$rows")" -le 3 ]] && ok "no more than one row per replica" || fail "more rows than replicas"

rows=$(sql grif-mssql-0 monitor "$databases_q")
echo "$rows"
# server|ag|replica|availability_mode|db|synchronization_state|log_send_queue|redo_queue|secondary_lag|commit_lag
grep -qE '^grif-mssql-0\|grif\|grif-mssql-0\|SYNCHRONOUS_COMMIT\|AgTest\|2\|' <<<"$rows" && ok "the primary's database: synchronized" || fail "the primary's database row"
grep -qE '^grif-mssql-0\|grif\|grif-mssql-1\|SYNCHRONOUS_COMMIT\|AgTest\|2\|[0-9.]+\|[0-9.]+\|' <<<"$rows" && ok "the secondary's database: synchronized, with queues" || fail "the secondary's database row"
if grep -q 'grif-mssql-w-0' <<<"$rows"; then fail "the witness has database rows"; else ok "the witness has no database rows"; fi
[[ "$(grep -c . <<<"$rows")" = 2 ]] && ok "one database row per data replica" || fail "expected 2 database rows"

echo "--- from the secondary (grif-mssql-1)"
rows=$(sql grif-mssql-1 monitor "$replicas_q")
echo "$rows"
[[ "$(grep -c . <<<"$rows")" = 1 ]] && grep -qE '^grif-mssql-1\|grif\|grif-mssql-1\|SYNCHRONOUS_COMMIT\|2\|' <<<"$rows" \
  && ok "only its own row, role 2" || fail "the secondary's view"
rows=$(sql grif-mssql-1 monitor "$databases_q")
echo "$rows"
if grep -q 'grif-mssql-w-0' <<<"$rows"; then fail "the witness has database rows (secondary view)"; else ok "no witness database rows (secondary view)"; fi

echo "--- from the witness (grif-mssql-w-0)"
if out=$(sql grif-mssql-w-0 monitor "$databases_q" 2>&1); then
  [[ -z "$out" ]] && ok "the witness reports no databases" || fail "the witness reported databases: $out"
else fail "the database query failed on the witness: $out"; fi
sql grif-mssql-w-0 monitor "$replicas_q" >/dev/null 2>&1 && ok "the replica query runs on the witness" || fail "the replica query failed on the witness"

# The primary's last connection error for the witness, as SQL Server has it: a number, or NULL.
witness_error() {
  sql grif-mssql-0 sa "SELECT ISNULL(CAST(rs.last_connect_error_number AS varchar(12)), 'NULL') FROM sys.dm_hadr_availability_replica_states rs JOIN sys.availability_replicas ar ON ar.replica_id = rs.replica_id WHERE ar.replica_server_name = N'grif-mssql-w-0'"
}
witness_series='^mssql_ag_replica_last_connect_error\{ag="grif",availability_mode="CONFIGURATION_ONLY",replica="grif-mssql-w-0",server="grif-mssql-0"\}'
# The witness's last connect error series matches SQL Server's value $1: that number, or no sample for NULL.
check_witness_error() {
  if [[ "$1" = NULL ]]; then
    if has "$witness_series"; then fail "a last connect error sample for the witness, where SQL Server has NULL"; else ok "no last connect error sample for the witness while SQL Server has none (NULL)"; fi
  else
    has "$witness_series $1\$" && ok "the witness's last connect error series is $1, as SQL Server has it" || fail "the witness's last connect error series isn't $1"
  fi
}

echo "--- sql_exporter on the primary"
werr=$(witness_error)
echo "the witness's last_connect_error_number: $werr"
scrape grif-mssql-0
grep '^mssql_ag_' "$work/metrics.txt" || true
check_witness_error "$werr"
for m in replica_role replica_connected replica_synchronization_health database_synchronization_state \
  database_log_send_queue_bytes database_redo_queue_bytes database_secondary_lag_seconds database_commit_lag_seconds; do
  has "^mssql_ag_$m\{" && ok "mssql_ag_$m" || fail "no mssql_ag_$m series"
done
has '^mssql_ag_replica_role\{ag="grif",availability_mode="SYNCHRONOUS_COMMIT",replica="grif-mssql-0",server="grif-mssql-0"\} 1$' \
  && ok "the primary's role series is 1" || fail "the primary's role series"
has '^mssql_ag_replica_role\{ag="grif",availability_mode="SYNCHRONOUS_COMMIT",replica="grif-mssql-1",server="grif-mssql-0"\} 2$' \
  && ok "the secondary's role series is 2" || fail "the secondary's role series"
has '^mssql_ag_database_synchronization_state\{ag="grif",availability_mode="SYNCHRONOUS_COMMIT",db="AgTest",replica="grif-mssql-1",server="grif-mssql-0"\} 2$' \
  && ok "the secondary's database series is 2 (synchronized)" || fail "the secondary's database series"
if has 'mssql_ag_database_[a-z_]+\{[^}]*replica="grif-mssql-w-0"'; then fail "database series for the witness"; else ok "no database series for the witness"; fi
if has 'mssql_ag_replica_synchronization_health\{[^}]*replica="grif-mssql-w-0"'; then fail "synchronization health for the witness"; else ok "no synchronization health for the witness"; fi
if grep -qiE 'level=error' "$work/exporter.log"; then fail "sql_exporter logged errors: $(cat "$work/exporter.log")"; else ok "sql_exporter: no errors"; fi

echo "--- the witness stopped: the primary records a connection error"
docker stop grif-mssql-w-0 >/dev/null
werr=NULL
for i in $(seq 1 60); do werr=$(witness_error); [[ "$werr" != NULL ]] && break; sleep 2; done
echo "the witness's last_connect_error_number: $werr"
[[ "$werr" =~ ^-?[0-9]+$ ]] && ok "SQL Server has a connection error number for the stopped witness" || fail "no connection error number for the stopped witness"
scrape grif-mssql-0
grep '^mssql_ag_replica_last_connect_error' "$work/metrics.txt" || true
check_witness_error "$werr"
if grep -qiE 'level=error' "$work/exporter.log"; then fail "sql_exporter logged errors: $(cat "$work/exporter.log")"; else ok "sql_exporter: no errors"; fi

if [[ $failures -gt 0 ]]; then echo "$failures failed"; exit 1; fi
echo "all passed"
