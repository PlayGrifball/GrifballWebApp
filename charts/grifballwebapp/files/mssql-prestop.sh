# The SQL Server preStop with automatic failover (templates/mssql.yaml runs it as sh -c, with its wait as $1): a
# primary first waits, up to $1 seconds (half the grace period), for the controller to move the role to a synchronized
# secondary, so a drain, an update or a sick primary's restart fails over without losing anything; then SHUTDOWN.
# It waits while the server answers PRIMARY, and while it can't be asked at all: a server frozen or hung when its pod
# is deleted (a primary that keeps dropping out) is no answer, and it may answer again in time to hand over. A server
# that never answers is waited for $1 seconds, then its SHUTDOWN can't connect either, and the kubelet stops it at the
# end of the grace period. Any other answer (secondary, resolving, no group yet) goes straight to SHUTDOWN.
# SQLCMD: sqlcmd (the tests and the drill set it).
sqlcmd=${SQLCMD:-/opt/mssql-tools18/bin/sqlcmd}
export SQLCMDPASSWORD="$SA_PASSWORD"
end=$(($(date +%s) + $1))
while [ "$(date +%s)" -lt "$end" ]; do
  if role=$("$sqlcmd" -C -S localhost -U sa -l 5 -h -1 -W -b -Q "SET NOCOUNT ON; SELECT role_desc FROM sys.dm_hadr_availability_replica_states WHERE is_local = 1" 2>/dev/null); then
    [ "$role" = PRIMARY ] || break
  fi
  sleep 2
done
"$sqlcmd" -C -S localhost -U sa -l 5 -b -Q "SHUTDOWN"
