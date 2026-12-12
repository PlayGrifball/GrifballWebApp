#!/bin/sh
# The SQL Server preStop with automatic failover (templates/mssql.yaml), as the chart renders it, run with a stub
# sqlcmd: a primary waits, up to half the pod's terminationGracePeriodSeconds, until it answers as anything but
# PRIMARY; a query that can't connect (a frozen or hung server) is no answer, so it keeps waiting; then SHUTDOWN.
# Needs helm and yq (mikefarah).
#   sh charts/grifballwebapp/tests/mssql-prestop/run.sh
set -eu
here=$(cd "$(dirname "$0")" && pwd)
chart="$here/../.."
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
failures=0
check() {
  if [ "$3" = "$2" ]; then echo "ok: $1"; else echo "FAIL: $1: got '$3', expected '$2'"; failures=$((failures + 1)); fi
}

# The preStop's command, from a render with a 30 s grace period (the least the schema allows: a 15 s wait), its
# sqlcmd replaced by the stub.
helm template t "$chart" --set mssql.acceptEula=true --set mssql.availabilityGroup.enabled=true \
  --set mssql.availabilityGroup.automaticFailover.enabled=true --set migrations.backup.log.enabled=true \
  --set mssql.terminationGracePeriodSeconds=30 --show-only templates/mssql.yaml > "$work/rendered.yaml"
yq 'select(.kind == "StatefulSet") | .spec.template.spec.containers[0].lifecycle.preStop.exec.command' "$work/rendered.yaml" \
  -o json > "$work/command.json"
# The stub: each role query answers the next line of $work/answers (the last one again when they run out): fail (no
# connection), or what the query prints; SHUTDOWN is recorded.
cat > "$work/sqlcmd" <<'STUB'
#!/bin/sh
w=$(dirname "$0")
case "$*" in *SHUTDOWN*) echo shutdown >> "$w/calls"; exit 0 ;; esac
n=$(($(wc -l < "$w/calls") + 1)); echo role >> "$w/calls"
a=$(sed -n "${n}p" "$w/answers"); [ -n "$a" ] || a=$(tail -1 "$w/answers")
[ "$a" = fail ] && exit 1
[ "$a" = none ] && exit 0
echo "$a"
STUB
chmod +x "$work/sqlcmd"
# run <answers...>: the preStop, with these answers; prints the calls it made, in order, joined, and how long it took.
run() {
  printf '%s\n' "$@" > "$work/answers"; : > "$work/calls"
  start=$(date +%s)
  n=$(yq 'length' "$work/command.json")
  script=$(yq -r '.[2]' "$work/command.json" | sed "s#/opt/mssql-tools18/bin/sqlcmd#$work/sqlcmd#g")
  if [ "$n" -gt 3 ]; then
    SA_PASSWORD=x sh -c "$script" "$(yq -r '.[3]' "$work/command.json")" "$(yq -r '.[4]' "$work/command.json")" >/dev/null 2>&1 || true
  else
    SA_PASSWORD=x sh -c "$script" >/dev/null 2>&1 || true
  fi
  echo "$(paste -sd, "$work/calls")|$(($(date +%s) - start))"
}

out=$(run SECONDARY)
check "a secondary: SHUTDOWN at once" "role,shutdown" "${out%|*}"
out=$(run none)
check "no role at all (no group yet): SHUTDOWN at once" "role,shutdown" "${out%|*}"
out=$(run PRIMARY PRIMARY SECONDARY)
check "the primary: waits while it is primary, then SHUTDOWN" "role,role,role,shutdown" "${out%|*}"
# Review (#775): a primary deleted while frozen (a drop): its role query can't connect. It must keep waiting for the
# hand-over, not go straight to SHUTDOWN (which can't connect either: the server was then killed at the grace period).
out=$(run fail fail PRIMARY SECONDARY)
check "a frozen primary: waits while it can't be asked, then while primary, then SHUTDOWN" "role,role,role,role,shutdown" "${out%|*}"
out=$(run fail)
calls=${out%|*}
check "never answering: waits out half the grace period (15 s), then SHUTDOWN" "shutdown|1" "${calls##*,}|$([ "${out#*|}" -ge 15 ] && [ "${out#*|}" -le 22 ] && echo 1)"

[ "$failures" -eq 0 ] || { echo "$failures failed"; exit 1; }
echo "all passed"
