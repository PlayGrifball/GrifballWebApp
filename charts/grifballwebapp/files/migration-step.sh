# The command of each of the migration Job's steps after the wait (grif.migrationStepCommand), comments left out:
# runs the step's script ($2, the container's args) with what is left of migrations.workSeconds ($1), which starts
# when wait-for-database is done (it writes the deadline to /work/work-deadline; from now if that's missing), and
# stops it there with TERM, saying so (status 124). So a hung restore, backup or migration ends after workSeconds, not
# at the pod's deadline, with its pod and log kept. $0: the step's name. Tests: tests/wait-for-database/run.sh.
# The script runs as a child, in the background: the container's PID 1 ignores a TERM it has no trap for, so this
# passes a TERM (the pod deleted) on to it, as when the script itself was PID 1.
deadline_file=${WORK_DEADLINE_FILE:-/work/work-deadline}
deadline=$(cat "$deadline_file" 2>/dev/null) || deadline=$(( $(date +%s) + $1 ))
left=$(( deadline - $(date +%s) ))
if [ "$left" -le 0 ]; then
  echo "Out of time before $0: the migration's steps have had migrations.workSeconds ($1s) since the database answered."
  exit 1
fi
timeout -s TERM "$left" /bin/sh -c "$2" & step=$!
trap 'kill -TERM "$step" 2>/dev/null || true' TERM
status=0
wait "$step" || status=$?
while kill -0 "$step" 2>/dev/null; do status=0; wait "$step" || status=$?; done
if [ "$status" != 0 ] && [ "$(date +%s)" -ge "$deadline" ]; then
  echo "Stopped $0: the migration's steps ran past migrations.workSeconds ($1s) since the database answered."
  exit 124
fi
exit "$status"
