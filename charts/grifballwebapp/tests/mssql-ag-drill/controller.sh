#!/bin/bash
# The controller (files/mssql-ag-controller.sh) as the drill runs it: the Kubernetes API replaced by files under /state
# (labels/<pod>/<label>; a pod's DELETE leaves delete/<pod> for run.sh, which restarts its container). Its metrics go
# to METRICS_DIR, which run.sh reads.
set -u
. /drill/mssql-ag-controller.sh
mkdir -p /state/labels /state/delete
api() {
  local method=$1 pod=$2 body="" a f json="" del=""; shift 2
  for a in "$@"; do [[ "$a" = --body-data=* ]] && body=${a#--body-data=}; done
  # Only pods exist: a claim or a node is a 404, as the API answers it.
  if [[ "$pod" = */* ]]; then
    echo '{"kind": "Status", "status": "Failure", "reason": "NotFound", "code": 404}'
    return 8
  fi
  case "$method" in
    GET)
      for f in /state/labels/"$pod"/*; do [[ -f "$f" ]] && json="$json\"grif.playgrifball.com/${f##*/}\": \"$(<"$f")\", "; done
      # A pod deleted and not yet back (run.sh restarts its container) is terminating, as the API shows it: the
      # controller never deletes it again meanwhile.
      [[ -e /state/delete/"$pod" ]] && del='"deletionTimestamp": "2026-01-01T00:00:00Z", '
      printf '{"kind": "Pod", "metadata": {%s"labels": {%s"app": "x"}}, "status": {"phase": "Running"}}\n' "$del" "$json" ;;
    PATCH)
      [[ "$body" =~ \"grif\.playgrifball\.com/([a-z-]+)\":\"([a-z]*)\" ]] || return 0
      mkdir -p /state/labels/"$pod"; echo "${BASH_REMATCH[2]}" > /state/labels/"$pod"/"${BASH_REMATCH[1]}" ;;
    DELETE) touch /state/delete/"$pod" ;;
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
