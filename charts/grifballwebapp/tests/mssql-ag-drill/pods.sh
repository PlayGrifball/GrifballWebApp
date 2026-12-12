#!/bin/bash
# The drill's stand-in for the Kubernetes API's pods, as Kubernetes keeps them: each pod an incarnation at a time, with
# its own uid and labels. A DELETE marks the current incarnation terminating (metadata.deletionTimestamp and
# deletionGracePeriodSeconds in its GET), with the DeleteOptions' grace period or, without one, the pod's own
# (TERMINATION_GRACE, the chart's mssql.terminationGracePeriodSeconds); a DELETE of a pod already terminating changes
# nothing and succeeds, as the API answers it. run.sh plays the kubelet and the StatefulSet: it stops the container of
# a terminating incarnation (preStop and stop within its grace period), makes the next incarnation (replace: a new
# uid, no labels), then starts it. Labels belong to an incarnation, so whatever was patched onto a terminating pod
# goes with it, and a deletion of an old incarnation never touches the next. Incarnations are counted (a generation
# per pod), never timed. Not modeled: a second DELETE with a shorter grace period (Kubernetes shortens it) and a
# grace period of 0 (Kubernetes removes the pod at once); the drill's controller sends neither.
# Every read and change holds the pod's lock, and every file is written whole (a temporary file moved over it), so no
# GET sees a pod half replaced.
# The state is under STATE (/state, a volume the controller's container mounts), so it outlives the controller: a
# restarted controller neither loses nor invents a deletion. deletions.log records each deletion when it is asked
# for ("<uid> asked"), asked again ("<uid> again") and served ("<uid> served"), and run.sh's step marks ("--- <step>"),
# for run.sh's checks of which deletions each step made.
# Used by the drill's controller.sh (sourced) and by run.sh (docker exec controller bash /drill/pods.sh <cmd> ...).
STATE=${STATE:-/state}

# pod_locked <pod> <command...>: the command, holding the pod's lock (the controller and run.sh both read and change it).
pod_locked() {
  local dir=$STATE/pods/$1; shift
  mkdir -p "$dir"
  ( flock 9; "$@" ) 9>"$dir/.lock"
}
# put <file> <content>: the file written whole.
put() { printf '%s\n' "$2" > "$1.tmp" && mv -f "$1.tmp" "$1"; }
pod_gen() { local g; g=$(cat "$STATE/pods/$1/gen" 2>/dev/null); echo "${g:-1}"; }
pod_uid() { echo "$1-$(pod_gen "$1")"; }
# The pod as the API returns it.
pod_json() {
  local dir=$STATE/pods/$1 f labels="" del="" uid grace
  for f in "$dir"/labels/*; do [[ -f "$f" && "$f" != *.tmp ]] && labels="$labels\"grif.playgrifball.com/${f##*/}\": \"$(<"$f")\", "; done
  if [[ -f "$dir/deleting" ]]; then
    read -r uid grace < "$dir/deleting"
    del="\"deletionTimestamp\": \"2026-01-01T00:00:00Z\", \"deletionGracePeriodSeconds\": $grace, "
  fi
  printf '{"kind": "Pod", "metadata": {"name": "%s", "uid": "%s", %s"labels": {%s"app": "x"}}, "status": {"phase": "Running"}}\n' \
    "$1" "$(pod_uid "$1")" "$del" "$labels"
}
# DELETE with grace period $2 (empty: the pod's own): the current incarnation terminating; again while it is, nothing.
pod_delete() {
  local dir=$STATE/pods/$1 uid grace=${2:-${TERMINATION_GRACE:-30}}
  uid=$(pod_uid "$1")
  if [[ -f "$dir/deleting" ]]; then
    echo "$uid again (terminating: nothing to do)" >> "$STATE/deletions.log"
  else
    put "$dir/deleting" "$uid $grace"
    echo "$uid asked (grace ${grace}s)" >> "$STATE/deletions.log"
  fi
  pod_json "$1"
}
# PATCH of label $2 to $3, on the current incarnation.
pod_label() { mkdir -p "$STATE/pods/$1/labels"; put "$STATE/pods/$1/labels/$2" "$3"; }
# The terminating incarnation: "<uid> <grace period>", nothing when there is none.
pod_deleting() { cat "$STATE/pods/$1/deleting" 2>/dev/null || true; }
# The next incarnation, once incarnation $2's container has stopped ($3, how: served, or replaced by the drill): a new
# uid, no labels. Only from incarnation $2: a deletion of an older one never replaces the current. The generation is
# written first, and all of it under the lock, so no one sees the old incarnation without its deletion.
pod_replace() {
  local dir=$STATE/pods/$1 uid
  uid=$(pod_uid "$1")
  if [[ "$uid" != "$2" ]]; then
    echo "$2 not replaced: $uid is current" >> "$STATE/deletions.log"
    return 1
  fi
  put "$dir/gen" $(($(pod_gen "$1") + 1))
  rm -rf "$dir/labels" "$dir/deleting"
  echo "$2 ${3:-served}" >> "$STATE/deletions.log"
}
# A step's mark in deletions.log.
pod_mark() { echo "--- $*" >> "$STATE/deletions.log"; }

if [[ "${BASH_SOURCE[0]}" = "$0" ]]; then
  cmd=$1; shift
  case "$cmd" in
    json|uid|deleting|label|replace) pod_locked "$1" "pod_$cmd" "$@" ;;
    mark) mkdir -p "$STATE"; pod_mark "$@" ;;
    *) echo "pods.sh: unknown command $cmd" >&2; exit 2 ;;
  esac
fi
