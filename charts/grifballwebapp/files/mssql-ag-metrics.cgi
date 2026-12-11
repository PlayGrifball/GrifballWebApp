#!/bin/sh
# The availability group controller's metrics (files/mssql-ag-controller.sh), as the metrics sidecar's busybox httpd
# serves them at /cgi-bin/metrics: the file the controller wrote at the start or end of its last pass, then the
# queries running now (a file each in running/: step, replica, since when), the oldest of each step and replica. So a
# pass that is stuck shows what it waits on, though the file is only written between passes.
d=${METRICS_DIR:-/metrics}
m=mssql_ag_controller_query_running_since_timestamp_seconds
printf 'Content-Type: text/plain; version=0.0.4; charset=utf-8\r\n\r\n'
cat "$d/metrics.prom" 2>/dev/null
echo "# HELP $m Queries running now, by step (op) and replica: since when (the oldest), in Unix seconds."
echo "# TYPE $m gauge"
for f in "$d"/running/*; do [ -f "$f" ] && cat "$f" 2>/dev/null; done | awk -v m="$m" '
  NF == 3 && $1 ~ /^[A-Za-z0-9_.:-]+$/ && $2 ~ /^[A-Za-z0-9_.:-]+$/ && $3 ~ /^[0-9]+$/ {
    k = "op=\"" $1 "\",replica=\"" $2 "\""
    if (!(k in t) || $3 + 0 < t[k] + 0) t[k] = $3
  }
  END { for (k in t) printf "%s{%s} %s\n", m, k, t[k] }'
