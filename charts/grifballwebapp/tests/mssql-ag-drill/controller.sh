#!/bin/bash
# The controller (files/mssql-ag-controller.sh) as the drill runs it: the Kubernetes API's pods replaced by pods.sh's
# stand-in, under /state (each pod an incarnation with its uid and labels; a DELETE makes it terminating, and run.sh
# restarts its container and makes the next). Its metrics go to METRICS_DIR, which run.sh reads.
set -u
. /drill/mssql-ag-controller.sh
. /drill/pods.sh
api() {
  local method=$1 pod=$2 body="" a grace; shift 2
  for a in "$@"; do [[ "$a" = --body-data=* ]] && body=${a#--body-data=}; done
  # Only pods exist: a claim or a node is a 404, as the API answers it.
  if [[ "$pod" = */* ]]; then
    echo '{"kind": "Status", "status": "Failure", "reason": "NotFound", "code": 404}'
    return 8
  fi
  case "$method" in
    GET) pod_locked "$pod" pod_json "$pod" ;;
    PATCH)
      [[ "$body" =~ \"grif\.playgrifball\.com/([a-z-]+)\":\"([a-z]*)\" ]] || return 0
      pod_locked "$pod" pod_label "$pod" "${BASH_REMATCH[1]}" "${BASH_REMATCH[2]}"
      pod_locked "$pod" pod_json "$pod" ;;
    DELETE)
      # The DeleteOptions' grace period, else (empty) the pod's own, as the API does.
      grace=""; [[ "$body" =~ \"gracePeriodSeconds\":([0-9]+) ]] && grace=${BASH_REMATCH[1]}
      pod_locked "$pod" pod_delete "$pod" "$grace" ;;
    *) return 1 ;;
  esac
}
# A pass held at a stage, for run.sh to break a server at a known point in it: run.sh writes the stage's name to
# /state/hold; the pass that reaches it leaves /state/held and waits for /state/release, 120 s at most (a run.sh that
# died meanwhile never leaves the controller stuck).
eval "controller_$(declare -f stage)"
stage() {
  controller_stage "$@"
  [[ -f /state/hold && "$(</state/hold)" = "$1" ]] || return 0
  rm -f /state/hold; touch /state/held
  local end=$((SECONDS + 120))
  until [[ -e /state/release ]]; do
    ((SECONDS < end)) || { echo "(drill) the pass held at $1 was never released: going on after 120 s"; break; }
    sleep 0.2
  done
  rm -f /state/release /state/held
}
metrics_init
while true; do
  pass
  sleep "${INTERVAL:-5}"
done
