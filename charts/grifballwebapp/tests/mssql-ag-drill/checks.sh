#!/bin/bash
# The drill's checks that need no SQL Server, sourced by run.sh and tested by unit.sh.

# step_deletions <deletions.log> <step> <pod> <grace>: what is wrong with the deletions step <step> asked for (its
# section of the log, from "--- <step>" to the next mark), nothing when all is right. Right: the step's mark is in the
# log; exactly one deletion, of one of <pod>'s incarnations, with grace period <grace> seconds (none when <pod> is
# empty); served exactly once; and no DELETE of a pod already terminating ("again": the controller checks
# deletionTimestamp before each DELETE, so it never sends one).
step_deletions() {
  local log=$1 step=$2 pod=$3 grace=${4:-} section asked uid n bad=""
  grep -qxF -- "--- $step" <<< "$log" || { echo "no mark for step $step in the deletions log"; return; }
  section=$(awk -v s="--- $step" '$0 == s { on = 1; next } /^--- / { on = 0 } on' <<< "$log")
  asked=$(awk '$2 == "asked" { print $1 }' <<< "$section")
  n=$(awk 'NF' <<< "$asked" | wc -l)
  if [[ -z "$pod" ]]; then
    ((n == 0)) || bad="$bad; asked for none, got $n ($(paste -sd, <<< "$asked"))"
  elif ((n != 1)); then
    bad="$bad; asked for one of $pod, got $n${asked:+ ($(paste -sd, <<< "$asked"))}"
  elif [[ ! "$asked" =~ ^$pod-[0-9]+$ ]]; then
    bad="$bad; asked for one of $pod, got $asked"
  fi
  if [[ -n "$pod" && -n "$grace" ]]; then
    n=$(awk -v g="(grace ${grace}s)" '$2 == "asked" && $3 " " $4 != g' <<< "$section" | wc -l)
    ((n == 0)) || bad="$bad; asked with a grace period other than ${grace}s: $(awk '$2 == "asked" { print $3, $4 }' <<< "$section" | paste -sd,)"
  fi
  for uid in $asked; do
    n=$(awk -v u="$uid" '$1 == u && $2 == "served" { n++ } END { print n + 0 }' <<< "$log")
    ((n == 1)) || bad="$bad; $uid served $n times"
  done
  n=$(awk '$2 == "again"' <<< "$section" | wc -l)
  ((n == 0)) || bad="$bad; $n DELETEs of a pod already terminating"
  echo "${bad#; }"
}

# new_caches <names before> <names after> <database ids allowed...>: the new permission caches that are not
# SQL Server's own, nothing when none is. SQL Server's own: its usage data service (SQLServerCEIP, which free editions
# can't turn off) reads each database on its own schedule, and its first read of one leaves an access-check cache for
# it, ACRUserStore-<id>-<database id>-0. After a hand-over (step 3) the new primary gets one each for msdb, Drill and
# database 32761 within about 2.5 minutes, then none (sampled every 15 s for 5 minutes in 4 runs). So one such cache
# of an allowed database is SQL Server's; any other new cache, or a second for a database, or one of another database
# (master) is not.
new_caches() {
  local new name db seen=" " bad=""
  new=$(comm -13 <(sort <<< "$1") <(sort <<< "$2")); shift 2
  for name in $new; do
    db=""
    [[ "$name" =~ ^ACRUserStore-[0-9]+-([0-9]+)-0$ ]] && db=${BASH_REMATCH[1]}
    if [[ -n "$db" && " $* " = *" $db "* && "$seen" != *" $db "* ]]; then seen="$seen$db "; else bad="$bad $name"; fi
  done
  echo "${bad# }"
}
