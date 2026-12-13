#!/bin/bash
# Experiment (not for merging): what grows the resident memory of an availability group's configuration-only replica
# (the witness) that holds no data and gets no queries? The failure drill's group (tests/mssql-ag-drill/run.sh: two
# replicas, the witness and the real controller, in Docker) is set up, then, by mode:
#   idle                  nothing more (the controller's passes only)
#   idle-logins           and 10 extra sqlcmd logins a second to the witness (SELECT 1)
#   failover              one failover (the primary paused until the standby takes over), the controller left running
#   failover-nocontroller one failover, then the controller stopped
#   failover-repoint      one failover; after REPAIR_AFTER minutes, SET (ROLE = SECONDARY) on the witness
#   failover-restart      one failover; after REPAIR_AFTER minutes, the witness restarted
# and each server's resident memory, its engine's committed memory, and the witness's HADR reconnect attempts sampled
# every 5 minutes for MINUTES. Huge pages as THP says (always-511: always, khugepaged max_ptes_none 511; madvise).
# Needs Docker, yq and sudo (a GitHub-hosted runner).  Usage: mssql-witness.sh <mode>
set -euo pipefail
mode=$1
minutes=${MINUTES:-180}
repair_after=${REPAIR_AFTER:-40}
thp_mode=${THP:-always-511}
DRILL=$(cd charts/grifballwebapp/tests/mssql-ag-drill && pwd)
thp=/sys/kernel/mm/transparent_hugepage
case "$thp_mode" in
  always-511) echo always | sudo tee $thp/enabled >/dev/null; echo 511 | sudo tee $thp/khugepaged/max_ptes_none >/dev/null ;;
  madvise) echo madvise | sudo tee $thp/enabled >/dev/null ;;
esac
echo "THP: $(cat $thp/enabled), max_ptes_none $(cat $thp/khugepaged/max_ptes_none)"

# The drill's setup (run.sh up to the group made and healthy), its functions with it.
head -n 258 "$DRILL/run.sh" | sed "s|^here=.*|here=$DRILL|" > /tmp/drill-head.sh
. /tmp/drill-head.sh
set +e

out=$PWD/witness-$mode-$thp_mode
mkdir -p "$out"
pid_of() { docker top "$1" -eo pid,rss,comm 2>/dev/null | awk '$3 == "sqlservr" { print $2, $1 }' | sort -rn | head -1 | cut -d' ' -f2; }
rss_of() { local p; p=$(pid_of "$1"); [[ -n "$p" ]] && sudo awk '/^Rss:/{r=$2} /^AnonHugePages:/{h=$2} END {printf "%d,%d", r/1024, h/1024}' /proc/$p/smaps_rollup || echo "0,0"; }
committed_of() { sql "$1" "SELECT committed_kb/1024 FROM sys.dm_os_sys_info" 2>/dev/null || echo fail; }
reconnects() { docker logs "$1" 2>&1 | grep -c "Setting Reconnect Delay" || true; }
configs() { docker logs "$1" 2>&1 | grep -c "Generate configure message" || true; }
snap() { local p; p=$(pid_of "$1"); [[ -n "$p" ]] && sudo cat /proc/$p/smaps > "$out/$1.$2.smaps"; }
start=$SECONDS
csv=$out/samples.csv
echo "minute,event,w_rss,w_thp,w_committed,w_reconnects,w_configs,r0_rss,r0_committed,r1_rss,r1_committed,primary" > "$csv"
sample() {
  local w r0 r1
  w=$(rss_of grif-mssql-w-0); r0=$(rss_of grif-mssql-0); r1=$(rss_of grif-mssql-1)
  echo "$(((SECONDS - start) / 60)),$1,$w,$(committed_of grif-mssql-w-0),$(reconnects grif-mssql-w-0),$(configs grif-mssql-w-0),${r0%,*},$(committed_of grif-mssql-0),${r1%,*},$(committed_of grif-mssql-1),$(primary)" | tee -a "$csv"
}

sample setup
case "$mode" in
  failover*)
    p=$(primary); s=$(other "$p")
    echo "--- failover: $p paused until $s takes over"
    hold "$p"; docker pause "$p" >/dev/null
    wait_for 180 "the standby takes over" is_primary "$s"
    docker unpause "$p" >/dev/null; release "$p"
    wait_for 300 "the old primary rejoins, synchronized" healthy
    wait_for $((termination_grace + 30)) "deletions served" none_pending
    wait_for 300 "healthy after the deletions" healthy
    echo "old primary $p, new primary $(primary)"
    [[ "$mode" = failover-nocontroller ]] && { docker stop controller >/dev/null; echo "controller stopped"; }
    sample failover ;;
esac
loaders=()
if [[ "$mode" = idle-logins ]]; then
  for n in 1 2; do
    ( while :; do docker exec grif-mssql-w-0 /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$pw" -l 10 -Q "SELECT 1"; sleep 0.1; done ) >/dev/null 2>&1 &
    loaders+=($!)
  done
fi
snap grif-mssql-w-0 start
repaired=""
while ((SECONDS - start < minutes * 60)); do
  sleep 300
  if [[ -z "$repaired" && ( "$mode" = failover-repoint || "$mode" = failover-restart ) ]] && ((SECONDS - start >= repair_after * 60)); then
    repaired=1
    if [[ "$mode" = failover-repoint ]]; then
      sql grif-mssql-w-0 "EXEC sp_set_session_context @key = N'external_cluster', @value = N'yes'; ALTER AVAILABILITY GROUP [grif] SET (ROLE = SECONDARY)" && echo "repointed" || echo "repoint failed"
    else
      docker restart grif-mssql-w-0 >/dev/null && echo "witness restarted"
    fi
    sample repaired
    continue
  fi
  sample run
done
snap grif-mssql-w-0 end
for l in "${loaders[@]}"; do kill "$l" 2>/dev/null; done
docker logs grif-mssql-w-0 > "$out/witness.log" 2>&1
docker logs controller > "$out/controller.log" 2>&1 || true
for p in grif-mssql-0 grif-mssql-1; do docker logs "$p" > "$out/$p.log" 2>&1; done
{
  echo "### $mode ($thp_mode)"
  echo '```'
  awk -F, 'NR == 1 || $2 != "run" || NR % 6 == 0' "$csv"
  tail -1 "$csv"
  echo '```'
} >> "${GITHUB_STEP_SUMMARY:-/dev/stdout}"
