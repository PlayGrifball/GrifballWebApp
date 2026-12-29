# The database wait's functions (grif.waitForDatabaseScript: the migration Job's and the backup CronJobs'), which the
# chart inlines with these comments left out. Tests: tests/wait-for-database/run.sh.
#
# Two clocks. WAIT_SECONDS: how long it waits at most while the server is only unreachable or still starting (its pod
# not scheduled yet, say). ERROR_SECONDS (WAIT_SECONDS if unset): how long an error waiting can't cure may last in a
# row (a wrong password, a certificate refused, a damaged database, a mistyped external host, or an error not known
# here) before it gives up, saying why. Either way it ends by itself, before the pod's deadline, with a reason in its
# log. It says what it is waiting for on the first failed try, then every 5 minutes.
#
# SKIP_IF_DOWN=true (the backup CronJobs of an onDemand database, grif.skipIfDownEnv): a server that never took a
# connection in WAIT_SECONDS - stopped, with no room on its node to start, say - ends the script successfully, saying so.
# One that answers and isn't well still fails it, and so does Sablier not answering ($sablier, the template's poke): nothing
# asked the server to start then.
#
# wait_hook runs on every try (onDemand: the template's Sablier poke) and may set wait_note, added to that line.

# waiting_cures <what the server said>: true when waiting can cure it - the server not reachable yet, or still
# starting or recovering. Errors waiting can't cure are checked first: a connection error's text may hold both.
# SQL Server upgrading its databases after an image update refuses logins ("Login failed ... script upgrade mode"):
# that cures itself, so it is checked before them.
waiting_cures() {
  if printf '%s\n' "$1" | grep -qi 'script upgrade mode'; then
    return 0
  fi
  if printf '%s\n' "$1" | grep -qiE 'login failed|password authentication failed|pg_hba\.conf|certificate|x509|does not exist|SUSPECT|EMERGENCY|RECOVERY_PENDING'; then
    return 1
  fi
  printf '%s\n' "$1" | grep -qiE 'Msg (904|922|952|983),|^RECOVERING$|starting up|shutting down|in recovery mode|not yet accepting connections|connection refused|connection reset|server closed the connection|broken pipe|EOF|i/o timeout|timed out|timeout expired|no route to host|host is unreachable|host is down|network (is )?unreachable|context deadline exceeded|too many clients|remaining connection slots'
}

wait_hook() { :; }

# wait_begin: starts both clocks.
wait_begin() {
  wait_start=$(date +%s)
  wait_end=$(( wait_start + WAIT_SECONDS ))
  next_log=$wait_start
  lasting_since=""
  wait_note=""
}

# still_waiting <why> [lasting|down]: gives up saying why once its clock has run out (lasting: ERROR_SECONDS in a row,
# else WAIT_SECONDS in all; down, the server not reached at all: skips instead with SKIP_IF_DOWN); otherwise sleeps,
# saying why at first and then every 5 minutes.
still_waiting() {
  now=$(date +%s)
  if [ "${2:-}" = lasting ]; then
    if [ -z "$lasting_since" ]; then
      lasting_since=$now
      echo "Not something waiting cures: giving it $(( ${ERROR_SECONDS:-$WAIT_SECONDS} / 60 ))m. $1"
      next_log=$(( now + 300 ))
    fi
    if [ $(( now - lasting_since )) -ge "${ERROR_SECONDS:-$WAIT_SECONDS}" ]; then
      echo "Giving up after $(( (now - lasting_since) / 60 ))m of an error waiting doesn't cure: $1"
      exit 1
    fi
  else
    lasting_since=""
  fi
  if [ "$now" -ge "$wait_end" ]; then
    if [ "${2:-}" = down ] && [ "${SKIP_IF_DOWN:-}" = true ] && [ "${sablier:-answering}" = answering ]; then
      echo "Skipped: not started after $(( (now - wait_start) / 60 ))m: $1"
      exit 0
    fi
    echo "Giving up after $(( (now - wait_start) / 60 ))m: $1$wait_note"
    exit 1
  fi
  wait_hook
  if [ "$now" -ge "$next_log" ]; then
    echo "Still waiting after $(( (now - wait_start) / 60 ))m: $1$wait_note"
    next_log=$(( now + 300 ))
  fi
  sleep 2
}

# not_ready <why> <what the server said>: still_waiting, lasting unless waiting_cures what it said.
not_ready() {
  if waiting_cures "$2"; then still_waiting "$1"; else still_waiting "$1" lasting; fi
}

# wait_for_port [own]: until DB_HOST:DB_PORT accepts connections, each try cut off after 3 seconds, name lookup and
# all. Refused or dropped (its pod not started, a Service with no endpoints yet, network policies yet to admit this
# pod) is waited for; a name that doesn't resolve is lasting (a mistyped host), unless own: the chart's own server,
# whose name is the chart's, so it only means its Service isn't there yet.
wait_for_port() {
  until nc_error=$(timeout 3 nc -w 2 "$DB_HOST" "$DB_PORT" </dev/null 2>&1); do
    case "$nc_error" in
      *"bad address"*|*"Name does not resolve"*|*"Name or service not known"*)
        if [ "${1:-}" = own ]; then
          still_waiting "$DB_HOST doesn't resolve (its Service not there yet?)" down
        else
          still_waiting "$DB_HOST doesn't resolve: $nc_error" lasting
        fi ;;
      *) still_waiting "$DB_HOST:$DB_PORT unreachable (its pod not started yet?)" down ;;
    esac
  done
}
