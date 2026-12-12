#!/bin/sh
# Unit tests of files/mssql-ag-metrics.cgi, which the availability group controller's metrics sidecar (busybox httpd)
# runs for /cgi-bin/metrics: sh tests/mssql-ag-metrics-cgi/run.sh (the Helm chart workflow runs them under BusyBox
# too, as the sidecar does). The controller's side (what it writes) is tests/mssql-ag-controller/run.sh's.
set -eu
here=$(cd "$(dirname "$0")" && pwd)
cgi="$here/../../files/mssql-ag-metrics.cgi"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
failures=0
m=mssql_ag_controller_query_running_since_timestamp_seconds

check() {
  if [ "$3" = "$2" ]; then echo "ok: $1"; else echo "FAIL: $1: got '$3', expected '$2'"; failures=$((failures + 1)); fi
}
# The response's headers, then its body.
serve() { METRICS_DIR=$work sh "$cgi" | tr -d '\r' > "$work/response"; sed '/^$/,$d' "$work/response" > "$work/headers"; sed '1,/^$/d' "$work/response" > "$work/body"; }

serve
check "with nothing written yet: served as text (Prometheus 3 refuses an unknown content type)" \
  "Content-Type: text/plain; version=0.0.4; charset=utf-8" "$(cat "$work/headers")"
check "and only the running queries' HELP and TYPE" 2 "$(grep -c '^#' "$work/body")"

printf '# TYPE mssql_ag_controller_pass_in_progress gauge\nmssql_ag_controller_pass_in_progress 1\n' > "$work/metrics.prom"
mkdir "$work/running"
printf 'roles grif-mssql-1 100\n' > "$work/running/11"
printf 'roles grif-mssql-1 90\n' > "$work/running/12"
printf 'probe grif-mssql-0 95\n' > "$work/running/13"
serve
check "the controller's file first, as written" "mssql_ag_controller_pass_in_progress 1" "$(sed -n 2p "$work/body")"
check "each step and replica running: one series, the oldest" \
  "$m{op=\"probe\",replica=\"grif-mssql-0\"} 95|$m{op=\"roles\",replica=\"grif-mssql-1\"} 90" \
  "$(grep "^$m{" "$work/body" | sort | tr '\n' '|' | sed 's/|$//')"

printf 'roles grif-mssql-1\n' > "$work/running/14"
printf 'x"} 1\n' > "$work/running/15"
printf 'roles grif-mssql-1 soon\n' > "$work/running/16"
printf '' > "$work/running/17"
serve
check "a half-written, odd or empty file is skipped" 2 "$(grep -c "^$m{" "$work/body")"

rm -f "$work"/running/*
serve
check "nothing running: no series" 0 "$(grep -c "^$m{" "$work/body" || true)"

[ "$failures" -eq 0 ] || { echo "$failures failed"; exit 1; }
echo "all passed"
