#!/bin/sh
# Unit tests of files/wait-for-database.sh (how long the Job and the backups wait for the database, and on what) and
# files/migration-step.sh (the bound on the migration Job's steps after the wait): sh tests/wait-for-database/run.sh
# (the Helm chart workflow runs them under BusyBox too, as the backend image would).
set -eu
here=$(cd "$(dirname "$0")" && pwd)
files="$here/../../files"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
failures=0

fail() { echo "FAIL: $1"; if [ -s "$work/out" ]; then sed 's/^/  | /' "$work/out"; fi; failures=$((failures + 1)); }

# cures <expected: yes|no> <what the server said>: waiting_cures's verdict.
cures() {
  got=no
  if ( . "$files/wait-for-database.sh"; waiting_cures "$2" ); then got=yes; fi
  if [ "$got" = "$1" ]; then echo "ok: cures $1: $(printf %s "$2" | head -c 70 | tr '\n' ' ')"; else : > "$work/out"; fail "waiting_cures \"$2\": $got, expected $1"; fi
}

# Still starting, or not reachable yet: waited for as long as WAIT_SECONDS allows.
cures yes "Msg 922, Level 14, State 1, Server grif-mssql, Line 1
Database 'GrifballWebApp' is being recovered. Waiting until recovery is finished."
cures yes "Msg 904, Level 16, State 1, Server grif-mssql, Line 1
Database 7 cannot be autostarted during server shutdown or startup."
cures yes "RECOVERING"
cures yes "mssql: login error: read tcp 10.0.0.2:40000->10.0.0.1:1433: read: connection reset by peer"
cures yes "Sqlcmd: Error: unable to open tcp connection with host 'grif-mssql:1433': dial tcp 10.0.0.1:1433: connect: connection refused"
cures yes "TLS Handshake failed: EOF"
cures yes "dial tcp 10.0.0.1:1433: i/o timeout"
cures yes 'psql: error: connection to server at "grif-postgres" (10.0.0.1), port 5432 failed: FATAL:  the database system is starting up'
cures yes 'psql: error: connection to server at "grif-postgres" (10.0.0.1), port 5432 failed: FATAL:  the database system is not yet accepting connections'
cures yes 'psql: error: connection to server at "grif-postgres" (10.0.0.1), port 5432 failed: Connection refused'
cures yes 'psql: error: connection to server at "grif-postgres" (10.0.0.1), port 5432 failed: server closed the connection unexpectedly'
# The server going away after its port answered: the backend image's psql (musl) words a host or network it can't
# reach differently from glibc, and go-sqlcmd says "network is unreachable", or "context deadline exceeded" when its
# login timeout runs out.
cures yes 'psql: error: connection to server at "grif-postgres" (10.0.0.1), port 5432 failed: Host is unreachable'
cures yes 'psql: error: connection to server at "grif-postgres" (10.0.0.1), port 5432 failed: Network unreachable'
cures yes 'psql: error: connection to server at "grif-postgres" (10.0.0.1), port 5432 failed: Host is down'
cures yes 'psql: error: connection to server at "grif-postgres" (10.0.0.1), port 5432 failed: No route to host'
cures yes "Sqlcmd: Error: unable to open tcp connection with host 'grif-mssql:1433': dial tcp 10.0.0.1:1433: connect: network is unreachable"
cures yes "Sqlcmd: Error: Microsoft ODBC Driver 18 for SQL Server : context deadline exceeded."
# A server with every connection slot taken frees them by itself.
cures yes 'psql: error: connection to server at "grif-postgres" (10.0.0.1), port 5432 failed: FATAL:  sorry, too many clients already'
cures yes 'psql: error: connection to server at "grif-postgres" (10.0.0.1), port 5432 failed: FATAL:  remaining connection slots are reserved for roles with the SUPERUSER attribute'
# SQL Server refuses logins while it upgrades its databases after an image update: a login failure waiting cures.
cures yes "Msg 18401, Level 14, State 1, Server grif-mssql, Line 1
Login failed for user 'sa'. Reason: Server is in script upgrade mode. Only administrator can connect at this time."
cures yes "mssql: login error: Login failed for user 'sa'. Reason: Server is in script upgrade mode. Only administrator can connect at this time."
# Errors waiting doesn't cure: given ERROR_SECONDS, then the wait gives up saying why.
cures no "Msg 18456, Level 14, State 1, Server grif-mssql, Line 1
Login failed for user 'sa'."
cures no "mssql: login error: Login failed for user 'sa'."
cures no "TLS Handshake failed: tls: failed to verify certificate: x509: certificate signed by unknown authority"
cures no "SUSPECT"
cures no "EMERGENCY"
cures no "OFFLINE"
cures no "RESTORING"
cures no 'psql: error: connection to server at "db.example.com" (10.0.0.1), port 5432 failed: FATAL:  password authentication failed for user "grif"'
cures no 'psql: error: connection to server at "db.example.com" (10.0.0.1), port 5432 failed: FATAL:  no pg_hba.conf entry for host "10.0.0.2", user "grif", database "postgres", SSL encryption'
cures no 'psql: error: connection to server at "db.example.com" (10.0.0.1), port 5432 failed: server certificate for "db" does not match host name "db.example.com"'
cures no 'psql: error: connection to server at "db.example.com" (10.0.0.1), port 5432 failed: FATAL:  database "postgres" does not exist'
# Anything not listed (an error never seen) is given ERROR_SECONDS too: waiting on it all day helps no one.
cures no "Msg 927, Level 14, State 2, Server grif-mssql, Line 1
Database 'GrifballWebApp' cannot be opened. It is in the middle of a restore."
cures no ""

# scenario <name> <expected status> <expected output pattern> <WAIT_SECONDS> <ERROR_SECONDS|-> <commands>: runs the
# commands after wait_begin, on a clock that only sleep moves (from 1000000, 25 times as fast: sleep 2 is 50 s), in a subshell; the commands loop
# until still_waiting gives up (or stop with "exit 0" themselves).
scenario() {
  name=$1 want=$2 pattern=$3
  rc=0
  (
    clock=1000000
    date() { echo "$clock"; }
    sleep() { clock=$((clock + $1 * 25)); }
    . "$files/wait-for-database.sh"
    WAIT_SECONDS=$4
    if [ "$5" != - ]; then ERROR_SECONDS=$5; fi
    wait_begin
    eval "$6"
  ) > "$work/out" 2>&1 || rc=$?
  if [ "$rc" != "$want" ]; then fail "$name: status $rc, expected $want"; return; fi
  if ! grep -q -- "$pattern" "$work/out"; then fail "$name: output lacks \"$pattern\""; return; fi
  echo "ok: $name"
}

scenario "still starting: waits all of WAIT_SECONDS, then gives up saying why" 1 \
  "Giving up after 16m: Database G not ready: RECOVERING" 1000 300 \
  'while :; do not_ready "Database G not ready: RECOVERING" RECOVERING; done'
scenario "still starting: says why every 5 minutes" 1 \
  "Still waiting after 5m: Database G not ready: RECOVERING" 1000 300 \
  'while :; do not_ready "Database G not ready: RECOVERING" RECOVERING; done'
# Someone watching the deploy sees at once what it is waiting for, then every 5 minutes.
scenario "still starting: says why on the first failed try" 1 \
  "Still waiting after 0m: Database G not ready: RECOVERING" 1000 300 \
  'while :; do not_ready "Database G not ready: RECOVERING" RECOVERING; done'
scenario "still starting: says why once in the first 5 minutes, not on every try" 0 "lines: 1$" 1000 300 \
  'while [ "$(date)" -lt 1000250 ]; do not_ready RECOVERING RECOVERING; done > "$work/lines"; echo "lines: $(wc -l < "$work/lines" | tr -d " ")"'
scenario "a wrong password: says so once at first, not twice" 0 "lines: 1$" 86400 300 \
  'while [ "$(date)" -lt 1000250 ]; do not_ready "Login failed" "Login failed"; done > "$work/lines"; echo "lines: $(wc -l < "$work/lines" | tr -d " ")"'
scenario "a wrong password: gives up after ERROR_SECONDS, not WAIT_SECONDS" 1 \
  "Giving up after 5m of an error waiting doesn't cure: Login failed for user 'sa'." 86400 300 \
  'while :; do not_ready "Login failed for user '"'sa'"'." "Login failed for user '"'sa'"'."; done; '
scenario "a wrong password: says at once that it won't wait long" 1 \
  "Not something waiting cures: giving it 5m. Login failed" 86400 300 \
  'while :; do not_ready "Login failed for user x." "Login failed for user x."; done'
# The clock for errors waiting doesn't cure starts again whenever the server is only starting in between.
scenario "an error that comes and goes while the server starts: waits on" 0 "ready at 1000600" 86400 300 \
  'while [ "$(date)" -lt 1000600 ]; do if [ $(( ($(date) - 1000000) / 200 % 2 )) = 0 ]; then not_ready "Login failed" "Login failed"; else not_ready RECOVERING RECOVERING; fi; done; echo "ready at $(date)"'
scenario "no ERROR_SECONDS (the backups): WAIT_SECONDS for either" 1 \
  "Giving up after 5m of an error waiting doesn't cure" 300 - \
  'while :; do not_ready "Login failed" "Login failed"; done'
scenario "no ERROR_SECONDS (the backups): WAIT_SECONDS for still starting too" 1 \
  "Giving up after 5m: RECOVERING" 300 - \
  'while :; do not_ready RECOVERING RECOVERING; done'
scenario "wait_hook runs every try and adds its note" 1 \
  "Still waiting after 5m: RECOVERING (hooked)" 400 - \
  'wait_hook() { wait_note=" (hooked)"; }; while :; do not_ready RECOVERING RECOVERING; done'

# wait_for_port, with nc (under timeout) stubbed: what nc says decides.
port() {
  name=$1 want=$2 pattern=$3 nc_says=$4 own=$5
  rc=0
  (
    clock=1000000
    date() { echo "$clock"; }
    sleep() { clock=$((clock + $1 * 25)); }
    timeout() { shift; "$@"; }
    nc() { if [ -n "$nc_says" ]; then echo "$nc_says" >&2; fi; return 1; }
    . "$files/wait-for-database.sh"
    WAIT_SECONDS=86400 ERROR_SECONDS=300 DB_HOST=db.example.com DB_PORT=1433
    wait_begin
    wait_for_port $own
  ) > "$work/out" 2>&1 || rc=$?
  if [ "$rc" != "$want" ]; then fail "$name: status $rc, expected $want"; return; fi
  if ! grep -q -- "$pattern" "$work/out"; then fail "$name: output lacks \"$pattern\""; return; fi
  echo "ok: $name"
}
# A database pod not scheduled yet: its Service refuses (no endpoints) or drops, for as long as it takes.
port "refused: waits all day" 1 "Giving up after 1440m: db.example.com:1433 unreachable" "nc: can't connect to remote host (10.0.0.1): Connection refused" ""
port "nothing back (dropped): waits all day" 1 "Giving up after 1440m: db.example.com:1433 unreachable" "" ""
# A name that doesn't resolve: a mistyped database.host is given ERROR_SECONDS...
port "an external name that doesn't resolve: ERROR_SECONDS" 1 "Giving up after 5m of an error waiting doesn't cure: db.example.com doesn't resolve" "nc: bad address 'db.example.com'" ""
# ...but the chart's own server's name is the chart's, so its not resolving yet is only its Service not there yet.
port "the chart's own server's name not resolving yet: waits all day" 1 "Giving up after 1440m: db.example.com doesn't resolve" "nc: bad address 'db.example.com'" own

# SKIP_IF_DOWN (the backup CronJobs of an onDemand database): a server that never started is no failure...
SKIP_IF_DOWN=true
port "SKIP_IF_DOWN, never started: skips, successfully" 0 "Skipped: not started after 1440m: db.example.com:1433 unreachable" "nc: can't connect to remote host (10.0.0.1): Connection refused" own
port "SKIP_IF_DOWN, its Service not there: skips, successfully" 0 "Skipped: not started after 1440m: db.example.com doesn't resolve" "nc: bad address 'db.example.com'" own
# ...unless Sablier never answered: nothing asked the server to start, and that needs fixing.
sablier="not answering"
port "SKIP_IF_DOWN, Sablier not answering: fails" 1 "Giving up after 1440m: db.example.com:1433 unreachable" "nc: can't connect to remote host (10.0.0.1): Connection refused" own
unset sablier
# One that answered and isn't well fails too.
scenario "SKIP_IF_DOWN, a wrong password: still fails" 1 "Giving up after 5m of an error waiting doesn't cure" 1000 300 \
  'while :; do not_ready "Login failed" "Login failed"; done'
scenario "SKIP_IF_DOWN, answering but never recovered: still fails" 1 "Giving up after 16m: RECOVERING" 1000 300 \
  'while :; do not_ready RECOVERING RECOVERING; done'
unset SKIP_IF_DOWN

# migration-step.sh: <name> <expected status> <expected output pattern> <deadline from now (- for no file)> <script>,
# in real time.
step() {
  name=$1 want=$2 pattern=$3
  rm -f "$work/deadline"
  if [ "$4" != - ]; then echo $(( $(date +%s) + $4 )) > "$work/deadline"; fi
  rc=0
  WORK_DEADLINE_FILE="$work/deadline" /bin/sh -c "$(cat "$files/migration-step.sh")" check-pending 2 "$5" > "$work/out" 2>&1 || rc=$?
  if [ "$rc" != "$want" ]; then fail "$name: status $rc, expected $want"; return; fi
  if ! grep -q -- "$pattern" "$work/out"; then fail "$name: output lacks \"$pattern\""; return; fi
  echo "ok: $name"
}
step "a step within its time: its output and status" 0 "migrated" 30 'echo migrated'
step "a step that fails: its own status, at once, no word about time" 3 "boom" 30 'echo boom; exit 3'
if grep -q "ran past" "$work/out"; then fail "a failing step blamed on time"; fi
start=$(date +%s)
step "a step that hangs: stopped at the deadline, saying so" 124 "Stopped check-pending: the migration's steps ran past migrations.workSeconds" 2 'sleep 30'
if [ $(( $(date +%s) - start )) -ge 10 ]; then fail "a hung step ran $(( $(date +%s) - start ))s past a 2s deadline"; fi
step "out of time before it starts: doesn't start" 1 "Out of time before check-pending" -5 'echo started'
if grep -q started "$work/out"; then fail "a step started after the deadline"; fi
# No deadline file (the wait didn't write one): migrations.workSeconds from now ($1, 2 s here).
step "no deadline file: workSeconds from now" 124 "ran past migrations.workSeconds (2s)" - 'sleep 30'
# A TERM to the step's PID 1 (the pod deleted) reaches the step's script, as it did when the script was PID 1.
rc=0
(
  echo $(( $(date +%s) + 30 )) > "$work/deadline"
  WORK_DEADLINE_FILE="$work/deadline" /bin/sh -c "$(cat "$files/migration-step.sh")" convert 30 \
    'trap "echo got TERM; exit 7" TERM; while :; do sleep 1; done' > "$work/out" 2>&1 & pid=$!
  /bin/sleep 1; kill -TERM "$pid"; wait "$pid"
) || rc=$?
# The step's own status with BusyBox's timeout (the image's), which execs it; GNU timeout, a parent, may end with 143 instead.
if [ "$rc" != 0 ] && grep -q "got TERM" "$work/out"; then echo "ok: a TERM reaches the step"; else fail "a TERM to the wrapper: status $rc, the step's trap didn't run"; fi

if [ "$failures" -gt 0 ]; then echo "$failures failed"; exit 1; fi
echo "All passed."
