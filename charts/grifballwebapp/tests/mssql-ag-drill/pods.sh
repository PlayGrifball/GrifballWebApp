#!/bin/bash
# The drill's stand-in for the Kubernetes API's pods, as Kubernetes keeps them: each pod an incarnation at a time, with
# its own uid and labels. A DELETE marks the current incarnation terminating (metadata.deletionTimestamp and
# deletionGracePeriodSeconds in its GET); a DELETE of a pod already terminating changes nothing and succeeds, as the
# API answers it. run.sh plays the kubelet and the StatefulSet: it restarts the container of a terminating incarnation
# (its grace period to stop), then makes the next incarnation (replace): a new uid, no labels. Labels belong to an
# incarnation, so whatever was patched onto a terminating pod goes with it, and a deletion of an old incarnation never
# touches the next. Incarnations are counted (a generation per pod), never timed.
# The state is under STATE (/state, a volume the controller's container mounts), so it outlives the controller: a
# restarted controller neither loses nor invents a deletion. deletions.log records each deletion when it is asked
# for and when it is served, for run.sh's check that every one is served exactly once.
# Used by the drill's controller.sh (sourced) and by run.sh (docker exec controller bash /drill/pods.sh <cmd> <pod> ...).
STATE=${STATE:-/state}

# pod_locked <pod> <command...>: the command, holding the pod's lock (the controller and run.sh both change it).
pod_locked() {
  local dir=$STATE/pods/$1; shift
  mkdir -p "$dir"
  ( flock 9; "$@" ) 9>"$dir/.lock"
}
pod_gen() { local g; g=$(cat "$STATE/pods/$1/gen" 2>/dev/null); echo "${g:-1}"; }
pod_uid() { echo "$1-$(pod_gen "$1")"; }
# The pod as the API returns it.
pod_json() {
  local dir=$STATE/pods/$1 f labels="" del="" uid grace
  for f in "$dir"/labels/*; do [[ -f "$f" ]] && labels="$labels\"grif.playgrifball.com/${f##*/}\": \"$(<"$f")\", "; done
  if [[ -f "$dir/deleting" ]]; then
    read -r uid grace < "$dir/deleting"
    del="\"deletionTimestamp\": \"2026-01-01T00:00:00Z\", \"deletionGracePeriodSeconds\": $grace, "
  fi
  printf '{"kind": "Pod", "metadata": {"name": "%s", "uid": "%s", %s"labels": {%s"app": "x"}}, "status": {"phase": "Running"}}\n' \
    "$1" "$(pod_uid "$1")" "$del" "$labels"
}
# DELETE with grace period $2: the current incarnation terminating; again while it is, nothing (still a success).
pod_delete() {
  local dir=$STATE/pods/$1 uid
  uid=$(pod_uid "$1")
  if [[ -f "$dir/deleting" ]]; then
    echo "$uid again (terminating: nothing to do)" >> "$STATE/deletions.log"
  else
    echo "$uid $2" > "$dir/deleting"
    echo "$uid asked (grace ${2}s)" >> "$STATE/deletions.log"
  fi
  pod_json "$1"
}
# PATCH of label $2 to $3, on the current incarnation.
pod_label() { mkdir -p "$STATE/pods/$1/labels"; echo "$3" > "$STATE/pods/$1/labels/$2"; }
# The terminating incarnation: "<uid> <grace period>", nothing when there is none.
pod_deleting() { cat "$STATE/pods/$1/deleting" 2>/dev/null || true; }
# The next incarnation, once incarnation $2's container has been restarted (served: $3, how): a new uid, no labels.
# Only from incarnation $2: a deletion of an older one never replaces the current.
pod_replace() {
  local dir=$STATE/pods/$1 uid
  uid=$(pod_uid "$1")
  if [[ "$uid" != "$2" ]]; then
    echo "$2 not replaced: $uid is current" >> "$STATE/deletions.log"
    return 1
  fi
  rm -rf "$dir/labels" "$dir/deleting"
  echo $(($(pod_gen "$1") + 1)) > "$dir/gen"
  echo "$2 ${3:-served}" >> "$STATE/deletions.log"
}

if [[ "${BASH_SOURCE[0]}" = "$0" ]]; then
  cmd=$1; shift
  case "$cmd" in
    json|uid|deleting) "pod_$cmd" "$@" ;;
    label|replace) pod_locked "$1" "pod_$cmd" "$@" ;;
    *) echo "pods.sh: unknown command $cmd" >&2; exit 2 ;;
  esac
fi
