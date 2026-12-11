#!/bin/bash
# Experiment: does SQL Server on Linux keep memory resident after its engine gives it back, depending on the host's
# transparent huge page settings? The engine counts the process's resident memory as used, so memory that stays
# resident shrinks the engine's target. One SQL Server in Docker, memory churned for MINUTES.
#   sudo access to /sys and /proc needed (a GitHub-hosted runner).  Usage: mssql-thp.sh <always-511|always-0|madvise>
set -euo pipefail
mode=$1
minutes=${MINUTES:-120}
image=$(yq '.mssql.image.repository + ":" + .mssql.image.tag' charts/grifballwebapp/values.yaml)
pw="Sa1-$(openssl rand -hex 12)"
thp=/sys/kernel/mm/transparent_hugepage
case "$mode" in
  always-511) enabled=always ptes=511 ;;
  always-0) enabled=always ptes=0 ;;
  madvise) enabled=madvise ptes=511 ;;
  *) echo "unknown mode $mode"; exit 1 ;;
esac
echo "$enabled" | sudo tee $thp/enabled >/dev/null
echo "$ptes" | sudo tee $thp/khugepaged/max_ptes_none >/dev/null
# The background merger far more often than the default, so hours of its work fit in the run.
echo 100 | sudo tee $thp/khugepaged/scan_sleep_millisecs >/dev/null
echo "mode $mode: enabled=$(cat $thp/enabled) max_ptes_none=$(cat $thp/khugepaged/max_ptes_none)"

docker run -d --name sql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD="$pw" -e MSSQL_PID=Developer \
  -e MSSQL_MEMORY_LIMIT_MB=2000 --memory 4g "$image" >/dev/null
sql() { docker exec sql /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$pw" -b -h -1 -W -s ',' -l 15 -t 300 -Q "SET NOCOUNT ON; $1"; }
for i in $(seq 1 90); do sql "SELECT 1" >/dev/null 2>&1 && break; [[ $i = 90 ]] && { docker logs sql | tail -30; exit 1; }; sleep 2; done
sql "CREATE DATABASE T" >/dev/null
sql "USE T; CREATE TABLE dbo.Big (id int IDENTITY PRIMARY KEY, k int, pad char(600));
     INSERT dbo.Big (k, pad) SELECT TOP (700000) ABS(CHECKSUM(NEWID())) % 100000, REPLICATE('x', 600) FROM sys.all_objects a CROSS JOIN sys.all_objects b;" >/dev/null
sql "EXEC sp_configure 'show advanced options', 1; RECONFIGURE" >/dev/null

# The sqlservr process with the most resident memory (there is a small parent too).
pid=$(for p in $(pgrep -x sqlservr); do echo "$(sudo awk '/^VmRSS/{print $2}' /proc/$p/status) $p"; done | sort -rn | head -1 | cut -d' ' -f2)
out="thp-$mode.csv"
echo "minute,phase,rss_mb,anon_hugepages_mb,committed_mb,target_mb" | tee "$out"
start=$SECONDS
sample() {
  local rss huge eng
  rss=$(sudo awk '/^Rss:/{print int($2/1024)}' /proc/$pid/smaps_rollup)
  huge=$(sudo awk '/^AnonHugePages:/{print int($2/1024)}' /proc/$pid/smaps_rollup)
  eng=$(sql "SELECT committed_kb/1024, committed_target_kb/1024 FROM sys.dm_os_sys_info") || eng="fail,fail"
  echo "$(((SECONDS - start) / 60)),$1,$rss,$huge,$eng" | tee -a "$out"
}
sample start
while ((SECONDS - start < minutes * 60)); do
  # Fill: a table read into the buffer pool and two large sorts.
  sql "USE T; SELECT COUNT_BIG(DISTINCT pad) FROM dbo.Big" >/dev/null 2>&1 || true
  for n in 1 2; do
    sql "USE T; DECLARE @x int; SELECT @x = id FROM (SELECT id, ROW_NUMBER() OVER (ORDER BY pad, k DESC) r FROM dbo.Big) s WHERE r = 1 OPTION (MAXDOP 4)" >/dev/null 2>&1 &
  done
  wait
  # Many short logins, as probes and monitoring make.
  for n in $(seq 1 20); do sql "SELECT 1" >/dev/null 2>&1 || true; done
  sample filled
  # Make the engine give memory back, then let it have it again.
  sql "EXEC sp_configure 'max server memory (MB)', 300; RECONFIGURE" >/dev/null 2>&1 || true
  sql "DBCC DROPCLEANBUFFERS; DBCC FREESYSTEMCACHE('ALL')" >/dev/null 2>&1 || true
  sleep 30
  sample shrunk
  sql "EXEC sp_configure 'max server memory (MB)', 2147483647; RECONFIGURE" >/dev/null 2>&1 || true
  sleep 15
done
sample end
{
  echo "### $mode"
  echo '```'
  (head -1 "$out"; awk -F, '$2=="start"||$2=="end"' "$out"; awk -F, '$2=="shrunk"' "$out" | awk 'NR%10==1')
  echo '```'
} >> "${GITHUB_STEP_SUMMARY:-/dev/stdout}"
