#!/bin/bash
# Tests of the drill's parts that need no SQL Server: the stand-in API (pods.sh) and the checks (checks.sh).
#   bash charts/grifballwebapp/tests/mssql-ag-drill/unit.sh
set -u
here=$(cd "$(dirname "$0")" && pwd)
. "$here/checks.sh"
failures=0
check() {
  if [[ "$3" == "$2" ]]; then echo "ok: $1"; else echo "FAIL: $1: got '$3', expected '$2'"; failures=$((failures + 1)); fi
}

# --- pods.sh: a pod's incarnations ---
STATE=$(mktemp -d); export STATE
pods() { bash "$here/pods.sh" "$@"; }
p=grif-mssql-0
check "a pod's first incarnation" "$p-1" "$(pods uid $p)"
pods label $p mssql-role primary
check "a label on it" 1 "$(pods json $p | grep -c '"grif.playgrifball.com/mssql-role": "primary"')"
( . "$here/pods.sh"; TERMINATION_GRACE=120 pod_locked $p pod_delete $p "" >/dev/null )
check "a DELETE without a grace period: terminating, with the pod's own" "$p-1 120" "$(pods deleting $p)"
check "and its GET says so" 1 "$(pods json $p | grep -c '"deletionTimestamp": .*"deletionGracePeriodSeconds": 120')"
( . "$here/pods.sh"; pod_locked $p pod_delete $p 10 >/dev/null )
check "a DELETE of a terminating pod: nothing changes" "$p-1 120" "$(pods deleting $p)"
check "and it is logged as again" 1 "$(grep -c "^$p-1 again" "$STATE/deletions.log")"
pods replace $p $p-1 served
check "served: the next incarnation, no labels, not terminating" "$p-2||0" "$(pods uid $p)|$(pods deleting $p)|$(pods json $p | grep -c mssql-role)"
check "a deletion of an old incarnation never replaces the current one" "1|$p-2" "$(pods replace $p $p-1 served >/dev/null 2>&1; echo $?)|$(pods uid $p)"
rm -rf "$STATE"

# Review (#775): GETs while incarnations are replaced. No GET may see the generation go back (a file read as it is
# written) or a terminating incarnation that is then not terminating (its deletion removed before the next existed).
STATE=$(mktemp -d); export STATE
( . "$here/pods.sh"; for i in $(seq 1 300); do pod_locked $p pod_delete $p 30 >/dev/null; pod_locked $p pod_replace $p "$(pod_locked $p pod_uid $p)" served; done; touch "$STATE/done" ) &
back=0 untorn=0 reads=0 max=0
declare -A term=()
while [[ ! -e "$STATE/done" ]]; do
  j=$(pods json $p); reads=$((reads + 1))
  uid=$(grep -o '"uid": "[^"]*"' <<< "$j" | cut -d'"' -f4); g=${uid##*-}
  [[ "$g" =~ ^[0-9]+$ ]] || { back=$((back + 1)); continue; }
  ((g < max)) && back=$((back + 1)); ((g > max)) && max=$g
  if [[ "$j" == *deletionTimestamp* ]]; then term[$uid]=1; elif [[ -n "${term[$uid]:-}" ]]; then untorn=$((untorn + 1)); fi
done
wait
echo "($reads GETs during 300 replacements)"
check "no GET sees the generation go back" 0 "$back"
check "no GET sees a terminating incarnation not terminating" 0 "$untorn"
rm -rf "$STATE"

# --- step_deletions: it must be able to fail ---
log=$'--- 1\ngrif-mssql-0-1 asked (grace 10s)\ngrif-mssql-0-1 served\n--- 2\n--- 3\ngrif-mssql-1-2 asked (grace 120s)\ngrif-mssql-1-2 again (terminating: nothing to do)\ngrif-mssql-1-2 served\n--- 4\ngrif-mssql-0-2 asked (grace 120s)\ngrif-mssql-0-2 served'
check "the old primary's deletion in step 1: right" "" "$(step_deletions "$log" 1 grif-mssql-0)"
check "none in step 2: right" "" "$(step_deletions "$log" 2 "")"
check "step 1 expecting the other pod: wrong" "asked for one of grif-mssql-1, got grif-mssql-0-1" "$(step_deletions "$log" 1 grif-mssql-1)"
check "a DELETE of a terminating pod: wrong" "1 DELETEs of a pod already terminating" "$(step_deletions "$log" 3 grif-mssql-1)"
check "a deletion in step 4, which expects none: wrong" "asked for none, got 1 (grif-mssql-0-2)" "$(step_deletions "$log" 4 "")"
check "none where one was expected: wrong" "asked for one of grif-mssql-0, got 0" "$(step_deletions "$log" 2 grif-mssql-0)"
check "one not served: wrong" "grif-mssql-0-1 served 0 times" "$(step_deletions $'--- 1\ngrif-mssql-0-1 asked (grace 10s)' 1 grif-mssql-0)"
check "the grace period it was asked with: right" "" "$(step_deletions "$log" 1 grif-mssql-0 10)"
check "a grace period other than expected (the sick primary's 30 s, not the pod's 120): wrong" "asked with a grace period other than 120s: (grace 30s)" "$(step_deletions $'--- 3\ngrif-mssql-1-2 asked (grace 30s)\ngrif-mssql-1-2 served' 3 grif-mssql-1 120)"
check "no mark for the step (the log not read, or the controller gone): wrong" "no mark for step 4 in the deletions log" "$(step_deletions "" 4 "")"

# --- new_caches: SQL Server's own first reads allowed, nothing else ---
before=$'ACRUserStore-10-1-1\nTokenAndPermUserStore'
check "msdb, Drill and 32761, one each: SQL Server's" "" "$(new_caches "$before" "$before"$'\nACRUserStore-34-4-0\nACRUserStore-35-5-0\nACRUserStore-36-32761-0' 4 5 32761)"
check "one of master: not" "ACRUserStore-40-1-0" "$(new_caches "$before" "$before"$'\nACRUserStore-40-1-0' 4 5 32761)"
check "a second for Drill: not" "ACRUserStore-41-5-0" "$(new_caches "$before" "$before"$'\nACRUserStore-35-5-0\nACRUserStore-41-5-0' 4 5 32761)"
check "another kind, as a GRANT leaves: not" "SecCtxtACRUserStore-38-261" "$(new_caches "$before" "$before"$'\nSecCtxtACRUserStore-38-261' 4 5 32761)"
check "one for a user other than 0: not" "ACRUserStore-42-5-1" "$(new_caches "$before" "$before"$'\nACRUserStore-42-5-1' 4 5 32761)"

[[ $failures -eq 0 ]] || { echo "$failures failed"; exit 1; }
echo "all passed"
