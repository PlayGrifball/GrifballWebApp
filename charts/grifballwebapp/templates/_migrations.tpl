{{/*
Migrations (values.yaml, migrations): one Job changes the schema (templates/migrations-job.yaml); the
backend pod only waits until it's done. Every step runs in the backend image being deployed, which
carries the migrations bundle (/app/efbundle), its list (/app/migrations.txt) and sqlcmd (go-sqlcmd).
Steps share /work (the migrations-work volume). sqlcmd takes the password from SQLCMDPASSWORD, never
the command line, and values as -v scripting variables, written $$(NAME) so Kubernetes passes them on
as they are. PostgreSQL's own scripts (database.provider postgres) are in _postgres.tpl.
*/}}

{{/* The migration IDs the database has, into /work/applied.txt; NO_DATABASE if it doesn't exist. */}}
{{- define "grif.appliedMigrationsQuery" -}}
sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -h -1 -W -v DB_NAME="$DB_NAME" -Q "SET NOCOUNT ON;
    IF DB_ID(N'\$$(DB_NAME)') IS NULL SELECT 'NO_DATABASE'
    ELSE IF OBJECT_ID(N'[\$$(DB_NAME)].dbo.__EFMigrationsHistory') IS NOT NULL
      EXEC(N'SELECT MigrationId FROM [\$$(DB_NAME)].dbo.__EFMigrationsHistory');" \
  > /work/applied.txt
{{- end }}

{{/* The same for either provider, after grif.migrationQueryFunctions; it fails as the query does. */}}
{{- define "grif.readAppliedMigrations" -}}
{{- if include "grif.postgres" . -}}
applied_migrations > /work/applied.txt
{{- else -}}
{{- include "grif.appliedMigrationsQuery" . -}}
{{- end -}}
{{- end }}

{{/*
grif.readAppliedMigrations, or the step fails saying why; read again for up to half a minute while the database is
still starting (SQL Server's Msg 904 or 922, PostgreSQL's "starting up"): a Job whose wait passed just before
SQL Server started the database failed on its first read (grif-test, 2026-11-19).
*/}}
{{- define "grif.readAppliedMigrationsOnceStarted" -}}
tries=0
until {{ include "grif.readAppliedMigrations" . }}
do
  tries=$((tries + 1))
  if [ "$tries" -lt 15 ] && grep -qE 'Msg (904|922),|the database system is (starting up|shutting down)' /work/applied.txt; then
    echo "Database $DB_NAME is still starting: reading its migrations again."
    sleep 2
    continue
  fi
  echo "Reading $DB_NAME's migrations failed:"; cat /work/applied.txt; exit 1
done
{{- end }}

{{/* What grif.readAppliedMigrations needs defined first, where a line starts: PostgreSQL's function. */}}
{{- define "grif.migrationQueryFunctions" -}}
{{- if include "grif.postgres" . -}}
{{- include "grif.pgAppliedMigrationsFunction" . -}}
{{- end -}}
{{- end }}

{{/*
table_count: how many tables the existing database DB_NAME has (an empty one, made beforehand as a
managed server's often is, has none).
*/}}
{{- define "grif.tableCountFunction" -}}
{{- if include "grif.postgres" . -}}
table_count() {
  psql -X -A -t -q -v ON_ERROR_STOP=1 -d "$DB_NAME" -c "SELECT count(*) FROM information_schema.tables WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema')"
}
{{- else -}}
table_count() {
  sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -h -1 -W -v DB_NAME="$DB_NAME" -Q "SET NOCOUNT ON;
    EXEC(N'SELECT COUNT(*) FROM [\$$(DB_NAME)].sys.tables WHERE is_ms_shipped = 0');"
}
{{- end -}}
{{- end }}

{{/*
Where a step that fills a new database (restore, convert) starts: it does so on a first deploy - the
database doesn't exist, or exists with no tables (/work/db-empty, check-pending) - and otherwise
leaves it alone. $1 is what it would do.
*/}}
{{- define "grif.onlyNewDatabase" -}}
if [ -e /work/db-exists ] && [ ! -e /work/db-empty ]; then echo "Database $DB_NAME exists: nothing to {{ . }}."; exit 0; fi
{{- end }}

{{/* The image's migration list, the provider's bundle's. */}}
{{- define "grif.migrationList" -}}
{{- include "grif.byProvider" (dict "root" . "sql" "/app/migrations.txt" "pg" "/app/postgres/migrations.txt") -}}
{{- end }}

{{/* The image's migrations' contents, "<ID> <sha256>" lines (Dockerfile), the provider's. */}}
{{- define "grif.migrationHashList" -}}
{{- include "grif.byProvider" (dict "root" . "sql" "/app/migration-hashes.txt" "pg" "/app/postgres/migration-hashes.txt") -}}
{{- end }}

{{/*
Previews only: the contents the database's migrations were applied from, "<ID> <sha256>" lines, into
/work/applied-hashes.txt (empty before the first record), from __PreviewMigrationContents, which
grif.previewRecordScript writes after each migrate.
*/}}
{{- define "grif.readAppliedHashes" -}}
applied_hashes() {
{{- if include "grif.postgres" . }}
  psql -X -A -t -q -v ON_ERROR_STOP=1 -d "$DB_NAME" -F ' ' <<'SQL'
SELECT to_regclass('public."__PreviewMigrationContents"') IS NOT NULL AS recorded \gset
\if :recorded
SELECT "MigrationId", "Sha256" FROM public."__PreviewMigrationContents";
\endif
SQL
{{- else }}
  sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -h -1 -W -v DB_NAME="$DB_NAME" -Q "SET NOCOUNT ON;
    IF OBJECT_ID(N'[\$$(DB_NAME)].dbo.__PreviewMigrationContents') IS NOT NULL
      EXEC(N'SELECT MigrationId + '' '' + Sha256 FROM [\$$(DB_NAME)].dbo.__PreviewMigrationContents');"
{{- end }}
}
applied_hashes > /work/applied-hashes.txt
{{- end }}

{{/*
Previews only, after migrate: the image's migrations' contents into __PreviewMigrationContents, all
rows replaced. IDs are YYYYMMDDHHMMSS_Name and hashes hex (the Dockerfile checks the first), so they go
into the SQL as they are.
*/}}
{{- define "grif.previewRecordScript" -}}
if [ ! -s {{ include "grif.migrationHashList" . }} ]; then
  echo "This image has no list of its migrations' contents (built before it was added): nothing recorded."
else
{{- if include "grif.postgres" . }}
{
  echo 'CREATE TABLE IF NOT EXISTS public."__PreviewMigrationContents" ("MigrationId" varchar(150) PRIMARY KEY, "Sha256" char(64) NOT NULL);'
  echo 'DELETE FROM public."__PreviewMigrationContents";'
  while read -r id sha; do if [ -n "$id" ]; then echo "INSERT INTO public.\"__PreviewMigrationContents\" VALUES ('$id', '$sha');"; fi; done < {{ include "grif.migrationHashList" . }}
} > /work/preview-record.sql
psql -X -q -v ON_ERROR_STOP=1 -d "$DB_NAME" -1 -f /work/preview-record.sql
{{- else }}
{
  echo "SET NOCOUNT ON; IF OBJECT_ID(N'dbo.__PreviewMigrationContents') IS NULL CREATE TABLE dbo.__PreviewMigrationContents (MigrationId nvarchar(150) NOT NULL PRIMARY KEY, Sha256 char(64) NOT NULL);"
  echo "BEGIN TRAN; DELETE FROM dbo.__PreviewMigrationContents;"
  while read -r id sha; do if [ -n "$id" ]; then echo "INSERT INTO dbo.__PreviewMigrationContents VALUES (N'$id', '$sha');"; fi; done < {{ include "grif.migrationHashList" . }}
  echo "COMMIT;"
} > /work/preview-record.sql
sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -x -d "$DB_NAME" -i /work/preview-record.sql
{{- end }}
echo "Recorded this image's migrations' contents for the next deploy's preview reset."
fi
{{- end }}

{{/*
"true" for a preview (backend.config.Preview.Enabled true, the app's preview mode, never set in a real
environment): only then does the Job reset a database whose migrations no longer match the PR's
(preview-reset). Off by default.
*/}}
{{- define "grif.previewReset" -}}
{{- if and .Values.migrations.enabled (eq (lower (toString (dig "Preview" "Enabled" false (.Values.backend.config | default dict)))) "true") }}true{{ end -}}
{{- end }}

{{/*
master's migration IDs when the image was built, from CI (.github/scripts/master-migrations.sh): its
current ones and every one it has ever had, the provider's.
*/}}
{{- define "grif.masterMigrationList" -}}
{{- include "grif.byProvider" (dict "root" . "sql" "/app/master-migrations/sqlserver.txt" "pg" "/app/master-migrations/postgres.txt") -}}
{{- end }}
{{- define "grif.masterEverMigrationList" -}}
{{- include "grif.byProvider" (dict "root" . "sql" "/app/master-migrations/sqlserver-ever.txt" "pg" "/app/master-migrations/postgres-ever.txt") -}}
{{- end }}

{{/* files/preview-reset.sh's functions, its comments left out. */}}
{{- define "grif.previewResetFunctions" -}}
{{- regexReplaceAll "(?m)^#.*\n" (.Files.Get "files/preview-reset.sh") "" | trim -}}
{{- end }}

{{/* Drops the database DB_NAME, its connections closed first: the preview reset's. */}}
{{- define "grif.dropDatabaseScript" -}}
{{- if include "grif.postgres" . -}}
psql -X -q -v ON_ERROR_STOP=1 -d postgres -v db="$DB_NAME" <<'SQL'
SELECT format('DROP DATABASE IF EXISTS %I WITH (FORCE)', :'db') \gexec
SQL
{{- else -}}
sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -v DB_NAME="$DB_NAME" -Q "SET NOCOUNT ON;
  IF DB_ID(N'\$$(DB_NAME)') IS NOT NULL
  BEGIN
    ALTER DATABASE [\$$(DB_NAME)] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE [\$$(DB_NAME)];
  END"
{{- end -}}
{{- end }}

{{/*
The image's migrations the database lacks (/work/applied.txt), one per line. awk, not grep -vxF -f: BusyBox
grep (Alpine, the backend image) matches every line against an empty pattern file, so a database with
no migrations would look up to date.
*/}}
{{- define "grif.pendingMigrations" -}}
awk 'FILENAME == ARGV[1] { if ($0 != "") applied[$0]; next } !($0 in applied)' /work/applied.txt {{ include "grif.migrationList" . }}
{{- end }}

{{/*
Every step but migrate and convert, and the backup and retention CronJobs: migrations.stepResources, or
these. They mostly wait on the database (sqlcmd, psql); the CPU limit leaves pg_dump's compression room.
*/}}
{{- define "grif.migrationSmallResources" -}}
{{- with .Values.migrations.stepResources }}
{{- toYaml . }}
{{- else -}}
requests:
  cpu: 10m
  memory: 32Mi
limits:
  cpu: 250m
  memory: 128Mi
{{- end }}
{{- end }}

{{/*
The command of a Job step after the wait, with its script in args as before: files/migration-step.sh, its comments
left out, which stops the step once migrations.workSeconds have passed since the database answered. dict: root,
name (the step's).
*/}}
{{- define "grif.migrationStepCommand" -}}
command:
  - /bin/sh
  - -c
  - |
    {{- regexReplaceAll "(?m)^#.*\n" (.root.Files.Get "files/migration-step.sh") "" | trim | nindent 4 }}
  - {{ .name }}
  - {{ .root.Values.migrations.workSeconds | quote }}
{{- end }}

{{/* A step's container: the backend image, its pull policy, the migrations' security context. */}}
{{- define "grif.migrationStepImage" -}}
image: {{ include "grif.backendImage" . }}
imagePullPolicy: {{ .Values.backend.image.pullPolicy }}
{{- with .Values.migrations.securityContext }}
securityContext:
  {{- toYaml . | nindent 2 }}
{{- end }}
{{- end }}

{{/*
The backend pod's init container: wait until the database has every migration in the image, without
changing anything. The app starts as soon as the Job is done, rather than crashing and backing off.
*/}}
{{- define "grif.backendMigrationWait" -}}
{{- $m := .Values.migrations -}}
- name: wait-for-migrations
  {{- include "grif.migrationStepImage" . | nindent 2 }}
  command: ["/bin/sh", "-c"]
  args:
    - |
      set -u
      {{- with include "grif.migrationQueryFunctions" . }}
      {{- . | nindent 6 }}
      {{- end }}
      last=""
      while :; do
        {{- if include "grif.postgres" . }}
        if {{ include "grif.readAppliedMigrations" . }} 2>/work/error.txt; then
        {{- else }}
        if ( {{- include "grif.appliedMigrationsQuery" . | nindent 10 }}
           ) 2>/work/error.txt; then
        {{- end }}
          if grep -qxF NO_DATABASE /work/applied.txt; then
            state="Waiting for the migration Job to create database $DB_NAME."
          else
            {{ include "grif.pendingMigrations" . }} > /work/pending.txt
            if [ ! -s /work/pending.txt ]; then echo "Database $DB_NAME is up to date."; exit 0; fi
            state="Waiting for the migration Job to apply: $(tr '\n' ' ' < /work/pending.txt)"
          fi
        else
          state="Waiting for the database: $(cat /work/error.txt /work/applied.txt 2>/dev/null | head -c 300 | tr '\n' ' ')"
        fi
        [ "$state" = "$last" ] || echo "$state"
        last=$state
        sleep 5
      done
  env:
    {{- include "grif.appDbEnv" . | nindent 4 }}
    {{- with $m.extraEnv }}
    {{- toYaml . | nindent 4 }}
    {{- end }}
  volumeMounts:
    - name: migrations-work
      mountPath: /work
  resources:
    {{- include "grif.migrationSmallResources" . | nindent 4 }}
{{- end }}

{{/* The Job's init containers: wait, check, restore, back up, your own steps. Its container migrates. */}}
{{- define "grif.migrationJobSteps" -}}
{{- $m := .Values.migrations -}}
{{- $pg := include "grif.postgres" . -}}
- name: wait-for-database
  {{- include "grif.migrationStepImage" . | nindent 2 }}
  command: ["/bin/sh", "-c"]
  args:
    - |
      set -eu
      {{- include "grif.waitForDatabaseScript" . | nindent 6 }}
      {{- include "grif.waitForDatabaseOnlineScript" . | nindent 6 }}
      # The steps after this have migrations.workSeconds from now (grif.migrationStepCommand).
      echo "$(( $(date +%s) + {{ int $m.workSeconds }} ))" > /work/work-deadline
  env:
    {{- include "grif.dbEnv" . | nindent 4 }}
    # A database slow to start (its pod waiting for room on a node, say) is waited for as long as the pod's deadline
    # leaves the steps after it their time (grif.migrationWaitSeconds), rather than failing a Job that is never
    # retried; an error waiting can't cure (a wrong password, say) fails after databaseWaitSeconds.
    - name: WAIT_SECONDS
      value: {{ include "grif.migrationWaitSeconds" . | quote }}
    - name: ERROR_SECONDS
      value: {{ $m.databaseWaitSeconds | quote }}
    {{- with $m.extraEnv }}
    {{- toYaml . | nindent 4 }}
    {{- end }}
  volumeMounts:
    - name: migrations-work
      mountPath: /work
  resources:
    {{- include "grif.migrationSmallResources" . | nindent 4 }}
{{- if include "grif.onDemandWakesDatabase" . }}
{{- $url := include "grif.sablierPokeUrl" . }}
# A sidecar (an init container that keeps running, stopped once the migration is done): renews the group's Sablier
# session every minute, well inside any sessionDuration, so the database isn't stopped while the steps below restore,
# back up or migrate. Logs only when Sablier starts or stops answering.
- name: keep-awake
  {{- include "grif.migrationStepImage" . | nindent 2 }}
  restartPolicy: Always
  command: ["/bin/sh", "-c"]
  args:
    - |
      trap 'exit 0' TERM
      answering=""
      while :; do
        if timeout 12 wget -q -T 10 -O /dev/null {{ $url | squote }}; then
          [ "$answering" = yes ] || echo "Sablier answered: keeping group {{ include "grif.onDemandGroup" . }} running until the migration is done."
          answering=yes
        else
          [ "$answering" = no ] || echo "Sablier didn't answer ({{ include "grif.sablierUrl" . }}): trying again every minute."
          answering=no
        fi
        sleep 60 & wait $!
      done
  {{- with $m.extraEnv }}
  env:
    {{- toYaml . | nindent 4 }}
  {{- end }}
  # Its own, small and fixed: a sidecar's requests are added to every later step's, so stepResources raised for
  # pg_dump (say) aren't reserved twice for a loop that only runs wget.
  resources:
    requests:
      cpu: 5m
      memory: 16Mi
    limits:
      cpu: 50m
      memory: 32Mi
{{- end }}
# Which of the image's migrations the database lacks (/work/pending.txt: all of them if it doesn't
# exist); /work/db-exists if it does, and /work/db-empty too if it has no tables (made beforehand,
# as a managed server's often is), which restore and convert fill as a new one.
- name: check-pending
  {{- include "grif.migrationStepImage" . | nindent 2 }}
  {{- include "grif.migrationStepCommand" (dict "root" . "name" "check-pending") | nindent 2 }}
  args:
    - |
      set -eu
      {{- if $m.scripts.checkPending }}
      {{- $m.scripts.checkPending | nindent 6 }}
      {{- else }}
      {{- with include "grif.migrationQueryFunctions" . }}
      {{- . | nindent 6 }}
      {{- end }}
      {{- include "grif.readAppliedMigrationsOnceStarted" . | nindent 6 }}
      if grep -qxF NO_DATABASE /work/applied.txt; then
        echo "Database $DB_NAME doesn't exist: the migration creates it."
        : > /work/applied.txt
      else
        touch /work/db-exists
        {{- include "grif.tableCountFunction" . | nindent 8 }}
        tables=$(table_count) || { echo "Counting $DB_NAME's tables failed: $tables"; exit 1; }
        if [ "$(printf %s "$tables" | tr -d '[:space:]')" = 0 ]; then
          touch /work/db-empty
          echo "Database $DB_NAME exists with no tables: a new database all the same."
        fi
      fi
      {{ include "grif.pendingMigrations" . }} > /work/pending.txt
      if [ -s /work/pending.txt ]; then
        echo "Pending migrations:"; cat /work/pending.txt
      else
        echo "Up to date."
      fi
      {{- end }}
  env:
    {{- include "grif.dbEnv" . | nindent 4 }}
    {{- with $m.extraEnv }}
    {{- toYaml . | nindent 4 }}
    {{- end }}
  volumeMounts:
    - name: migrations-work
      mountPath: /work
  resources:
    {{- include "grif.migrationSmallResources" . | nindent 4 }}
{{- if include "grif.previewReset" . }}
# Previews only (backend.config.Preview.Enabled). The database has migrations the image lacks, and
# none of them is or was master's (CI's lists, /app/master-migrations): the PR's own, regenerated or
# renamed since. It's dropped, and the steps below start it again as a first deploy's (restore or
# convert, then migrate). Any of them master's, or the image behind master: the Job fails, saying so,
# and the database is left alone (files/preview-reset.sh).
- name: preview-reset
  {{- include "grif.migrationStepImage" . | nindent 2 }}
  {{- include "grif.migrationStepCommand" (dict "root" . "name" "preview-reset") | nindent 2 }}
  args:
    - |
      set -eu
      {{- include "grif.previewResetFunctions" . | nindent 6 }}
      if [ ! -e /work/db-exists ] || [ -e /work/db-empty ]; then echo "A new database: nothing to reset."; exit 0; fi
      {{- include "grif.readAppliedHashes" . | nindent 6 }} || { echo "Reading $DB_NAME's recorded migration contents failed:"; cat /work/applied-hashes.txt; exit 1; }
      rc=0
      preview_reset_decide /work/applied.txt {{ include "grif.migrationList" . }} {{ include "grif.masterEverMigrationList" . }} {{ include "grif.masterMigrationList" . }} /work {{ include "grif.migrationHashList" . }} /work/applied-hashes.txt || rc=$?
      [ "$rc" = 10 ] || exit "$rc"
      echo "Dropping $DB_NAME."
      {{- include "grif.dropDatabaseScript" . | nindent 6 }}
      rm -f /work/db-exists /work/db-empty
      : > /work/applied.txt
      {{ include "grif.pendingMigrations" . }} > /work/pending.txt
      touch /work/preview-reset
      echo "Dropped $DB_NAME: it starts again as a new preview's."
  env:
    {{- include "grif.dbEnv" . | nindent 4 }}
    {{- with $m.extraEnv }}
    {{- toYaml . | nindent 4 }}
    {{- end }}
  volumeMounts:
    - name: migrations-work
      mountPath: /work
  resources:
    {{- include "grif.migrationSmallResources" . | nindent 4 }}
{{- end }}
{{- if $m.restore.enabled }}
# Only a database that doesn't exist yet, or has no tables (a first deploy): the newest backup in the
# restore folder, then which migrations it lacks, so migrate applies only those. The backup step
# doesn't back up what was just restored (db-exists is absent, or db-empty there); /work/restored
# names the file.
- name: restore
  {{- include "grif.migrationStepImage" . | nindent 2 }}
  {{- include "grif.migrationStepCommand" (dict "root" . "name" "restore") | nindent 2 }}
  args:
    - |
      set -eu
      {{- if $m.scripts.restore }}
      {{- $m.scripts.restore | nindent 6 }}
      {{- else }}
      {{- if $pg }}
      {{- include "grif.pgRestoreScript" . | nindent 6 }}
      {{- else }}
      {{- include "grif.mssqlRestoreScript" . | nindent 6 }}
      {{- end }}
      {{- with include "grif.migrationQueryFunctions" . }}
      {{- . | nindent 6 }}
      {{- end }}
      {{- include "grif.readAppliedMigrationsOnceStarted" . | nindent 6 }}
      {{ include "grif.pendingMigrations" . }} > /work/pending.txt
      echo "$file" > /work/restored
      if [ -s /work/pending.txt ]; then
        echo "Restored $file. Pending migrations:"; cat /work/pending.txt
      else
        echo "Restored $file. Up to date."
      fi
      {{- end }}
  env:
    {{- include "grif.dbEnv" . | nindent 4 }}
    - name: RESTORE_DIR
      value: {{ $m.restore.directory | default (include "grif.byProvider" (dict "root" . "sql" "/var/opt/mssql/restore" "pg" "/restore")) | quote }}
    {{- with $m.extraEnv }}
    {{- toYaml . | nindent 4 }}
    {{- end }}
  volumeMounts:
    - name: migrations-work
      mountPath: /work
    {{- if $pg }}
    - name: restore
      mountPath: /restore
      readOnly: true
    {{- end }}
  resources:
    {{- include "grif.migrationSmallResources" . | nindent 4 }}
{{- end }}
{{- if $m.convert.enabled }}
{{- if $m.restore.enabled }}{{ fail "migrations.convert and migrations.restore can't both be on: a first deploy either restores a backup or converts another database" }}{{ end }}
{{- if not $m.convert.source.provider }}{{ fail "migrations.convert.source.provider is required: SqlServer or Postgres" }}{{ end }}
{{- if not (and $m.convert.source.connectionString.secretName $m.convert.source.connectionString.key) }}{{ fail "migrations.convert.source.connectionString.secretName and key are required" }}{{ end }}
# Only a database that doesn't exist yet, or has no tables (a first deploy): the image's converter
# creates it (or takes the empty one) with the image's migrations and copies the source database into
# it (migrations.convert), then which migrations it lacks (none), so migrate has nothing to do. The
# backup step doesn't back up what was just copied (db-exists is absent, or db-empty there);
# /work/converted names the source's server.
- name: convert
  {{- include "grif.migrationStepImage" . | nindent 2 }}
  {{- include "grif.migrationStepCommand" (dict "root" . "name" "convert") | nindent 2 }}
  args:
    - |
      set -eu
      {{- include "grif.onlyNewDatabase" "convert" | nindent 6 }}
      # In the background, with SIGTERM passed on: sh doesn't forward it (the pod stopped, or workSeconds run out), and the converter cleans
      # up its target when stopped. The wait returns at the signal, so it's repeated until the converter has finished.
      dotnet /app/convert/GrifballWebApp.Convert.dll & convert=$!
      trap 'kill -TERM "$convert" 2>/dev/null || true' TERM
      status=0
      wait "$convert" || status=$?
      while kill -0 "$convert" 2>/dev/null; do status=0; wait "$convert" || status=$?; done
      trap - TERM
      [ "$status" = 0 ] || exit "$status"
      {{- with include "grif.migrationQueryFunctions" . }}
      {{- . | nindent 6 }}
      {{- end }}
      {{- include "grif.readAppliedMigrationsOnceStarted" . | nindent 6 }}
      {{ include "grif.pendingMigrations" . }} > /work/pending.txt
      echo "$Source__Provider" > /work/converted
      if [ -s /work/pending.txt ]; then
        echo "Converted. Pending migrations:"; cat /work/pending.txt
      else
        echo "Converted. Up to date."
      fi
  env:
    {{- include "grif.migrationEnv" . | nindent 4 }}
    {{- include "grif.dbEnv" . | nindent 4 }}
    - name: Target__Provider
      value: {{ include "grif.byProvider" (dict "root" . "sql" "SqlServer" "pg" "Postgres") }}
    - name: Source__Provider
      value: {{ $m.convert.source.provider | quote }}
    - name: Source__ConnectionString
      valueFrom:
        secretKeyRef:
          name: {{ $m.convert.source.connectionString.secretName }}
          key: {{ $m.convert.source.connectionString.key }}
    {{- with $m.extraEnv }}
    {{- toYaml . | nindent 4 }}
    {{- end }}
  volumeMounts:
    - name: migrations-work
      mountPath: /work
    - name: tmp
      mountPath: /tmp
  {{- with $m.convert.resources }}
  resources:
    {{- toYaml . | nindent 4 }}
  {{- end }}
{{- end }}
{{- if and (include "grif.previewReset" .) (or $m.restore.enabled $m.convert.enabled) }}
# After a preview reset, what was restored (or converted) again: it must have no migration the image
# lacks, or master has moved on since the image was built and the Job fails, saying to merge master.
- name: preview-recheck
  {{- include "grif.migrationStepImage" . | nindent 2 }}
  {{- include "grif.migrationStepCommand" (dict "root" . "name" "preview-recheck") | nindent 2 }}
  args:
    - |
      set -eu
      if [ ! -e /work/preview-reset ]; then echo "No preview reset: nothing to check."; exit 0; fi
      {{- include "grif.previewResetFunctions" . | nindent 6 }}
      {{- with include "grif.migrationQueryFunctions" . }}
      {{- . | nindent 6 }}
      {{- end }}
      {{- include "grif.readAppliedMigrationsOnceStarted" . | nindent 6 }}
      grep -vxF NO_DATABASE /work/applied.txt > /work/applied-now.txt || true
      preview_reset_recheck /work/applied-now.txt {{ include "grif.migrationList" . }} /work
  env:
    {{- include "grif.dbEnv" . | nindent 4 }}
    {{- with $m.extraEnv }}
    {{- toYaml . | nindent 4 }}
    {{- end }}
  volumeMounts:
    - name: migrations-work
      mountPath: /work
  resources:
    {{- include "grif.migrationSmallResources" . | nindent 4 }}
{{- end }}
{{- if $m.backup.enabled }}
{{- if $pg }}
# Only an existing database with pending migrations. pg_dump writes the file, to the backup volume.
{{- else }}
# Only an existing database with pending migrations. SQL Server writes the file, so the folder is on
# its side.
{{- end }}
- name: backup
  {{- include "grif.migrationStepImage" . | nindent 2 }}
  {{- include "grif.migrationStepCommand" (dict "root" . "name" "backup") | nindent 2 }}
  args:
    - |
      set -eu
      {{- if $m.scripts.backup }}
      {{- $m.scripts.backup | nindent 6 }}
      {{- else }}
      if [ ! -e /work/db-exists ] || [ -e /work/db-empty ]; then echo "No database to back up."; exit 0; fi
      if [ ! -s /work/pending.txt ]; then echo "Nothing to migrate: no backup needed."; exit 0; fi
      {{- if $pg }}
      {{- include "grif.pgBackupFunction" . | nindent 6 }}
      backup_database
      {{- else }}
      file="$BACKUP_DIR/${DB_NAME}_$(date +%Y%m%d_%H%M%S).bak"
      echo "Backing up $DB_NAME to $file"
      sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b \
        -v BACKUP_DIR="$BACKUP_DIR" BACKUP_FILE="$file" DB_NAME="$DB_NAME" \
        -Q "EXEC master.sys.xp_create_subdir N'\$$(BACKUP_DIR)';
          {{ include "grif.mssqlCompression" . }}
          DECLARE @backup nvarchar(max) = N'BACKUP DATABASE [\$$(DB_NAME)] TO DISK = N''\$$(BACKUP_FILE)'' WITH FORMAT, INIT, ' + @compression + N', NAME = ''Pre-migration backup''';
          EXEC (@backup);"
      {{- end }}
      {{- end }}
  env:
    {{- include "grif.dbEnv" . | nindent 4 }}
    - name: BACKUP_DIR
      value: {{ include "grif.backupDir" . | quote }}
    {{- with $m.extraEnv }}
    {{- toYaml . | nindent 4 }}
    {{- end }}
  volumeMounts:
    - name: migrations-work
      mountPath: /work
    {{- if $pg }}
    - name: backup
      mountPath: /backup
    {{- end }}
  resources:
    {{- include "grif.migrationSmallResources" . | nindent 4 }}
{{- end }}
{{- with $m.extraInitContainers }}
{{ tpl (toYaml .) $ }}
{{- end }}
{{- end }}

{{- define "grif.migrateContainer" -}}
{{- $m := .Values.migrations -}}
{{- if and .Values.database.logins.archiveReader.enabled (not .Values.database.logins.enabled) }}
{{- fail "database.logins.archiveReader needs database.logins.enabled: the migration Job creates the logins" }}
{{- end }}
- name: migrate
  {{- include "grif.migrationStepImage" . | nindent 2 }}
  {{- include "grif.migrationStepCommand" (dict "root" . "name" "migrate") | nindent 2 }}
  args:
    - |
      set -eu
      {{- if $m.scripts.migrate }}
      {{- $m.scripts.migrate | nindent 6 }}
      {{- else }}
      if [ -s /work/pending.txt ]; then {{ include "grif.byProvider" (dict "root" . "sql" "/app/efbundle" "pg" "/app/postgres/efbundle") }}; else echo "Nothing to migrate."; fi
      {{- end }}
      {{- if include "grif.managesRecoveryModel" . }}
      {{- include "grif.recoveryModelScript" . | nindent 6 }}
      {{- include "grif.maxdopScript" . | nindent 6 }}
      {{- end }}
      {{- if .Values.database.logins.enabled }}
      {{- if include "grif.postgres" . }}
      {{- include "grif.pgLoginSyncScript" . | nindent 6 }}
      {{- else }}
      {{- include "grif.loginSyncScript" . | nindent 6 }}
      {{- end }}
      {{- end }}
      {{- if include "grif.previewReset" . }}
      {{- include "grif.previewRecordScript" . | nindent 6 }}
      {{- end }}
  env:
    {{- include "grif.migrationEnv" . | nindent 4 }}
    {{- if or .Values.database.logins.enabled (include "grif.previewReset" .) (include "grif.managesRecoveryModel" .) }}
    {{- include "grif.dbEnv" . | nindent 4 }}
    {{- end }}
    {{- if .Values.database.logins.enabled }}
    - name: APP_USER
      value: {{ .Values.database.logins.app.user | quote }}
    {{- include "grif.appPasswordEnv" (dict "root" . "name" "APP_PASSWORD") | nindent 4 }}
    {{- if include "grif.monitoringLogin" . }}
    - name: MON_USER
      value: {{ .Values.database.logins.monitoring.user | quote }}
    - name: MON_PASSWORD
      valueFrom:
        secretKeyRef:
          name: {{ include "grif.secretName" (dict "secretName" .Values.database.logins.monitoring.password.secretName "root" .) }}
          key: {{ .Values.database.logins.monitoring.password.key }}
    {{- end }}
    {{- if .Values.database.logins.archiveReader.enabled }}
    - name: ARC_USER
      value: {{ .Values.database.logins.archiveReader.user | quote }}
    - name: ARC_PASSWORD
      valueFrom:
        secretKeyRef:
          name: {{ include "grif.secretName" (dict "secretName" .Values.database.logins.archiveReader.password.secretName "root" .) }}
          key: {{ .Values.database.logins.archiveReader.password.key }}
    {{- end }}
    {{- end }}
    {{- with $m.extraEnv }}
    {{- toYaml . | nindent 4 }}
    {{- end }}
  volumeMounts:
    - name: migrations-work
      mountPath: /work
    - name: tmp
      mountPath: /tmp
  {{- with $m.resources }}
  resources:
    {{- toYaml . | nindent 4 }}
  {{- end }}
{{- end }}

{{/*
The chart's own SQL Server's recovery model (grif.managesRecoveryModel), after the migrations (the database
exists by then): FULL with log backups (migrations.backup.log), else SIMPLE, so the log never grows unbacked.
*/}}
{{- define "grif.recoveryModelScript" -}}
{{- $model := ternary "FULL" "SIMPLE" (eq (include "grif.logBackups" .) "true") -}}
# Recovery model (migrations.backup.log).
sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -v DB_NAME="$DB_NAME" -Q "SET NOCOUNT ON;
  IF EXISTS (SELECT 1 FROM sys.databases WHERE name = N'\$$(DB_NAME)' AND recovery_model_desc <> N'{{ $model }}')
  BEGIN
    ALTER DATABASE [\$$(DB_NAME)] SET RECOVERY {{ $model }};
    PRINT N'Recovery model: {{ $model }}.';
  END"
{{- end }}

{{/*
database.logins: create the logins or reset their passwords, and grant exactly their rights, as the
administrator, after the migrations (the database exists by then). The SQL goes through a file in the
Job's scratch volume with its quotes escaped, run with -x (no variable substitution), so no password
is on a command line or expanded again. SQL Server's password policy applies.
*/}}
{{- define "grif.loginSyncScript" -}}
# Logins (database.logins).
lit() { printf %s "$1" | sed "s/'/''/g"; }
ident() { printf %s "$1" | sed 's/]/]]/g'; }
login() {
  printf '%s\n' "IF SUSER_ID(N'$(lit "$1")') IS NULL CREATE LOGIN [$(ident "$1")] WITH PASSWORD = N'$(lit "$2")';"
  printf '%s\n' "ELSE ALTER LOGIN [$(ident "$1")] WITH PASSWORD = N'$(lit "$2")';"
}
umask 077
trap 'rm -f /work/logins.sql' EXIT
{
  printf '%s\n' "SET NOCOUNT ON;"
  login "$APP_USER" "$APP_PASSWORD"
  printf '%s\n' "USE [$(ident "$DB_NAME")];"
  printf '%s\n' "IF USER_ID(N'$(lit "$APP_USER")') IS NULL CREATE USER [$(ident "$APP_USER")] FOR LOGIN [$(ident "$APP_USER")];"
  {{- if .Values.migrations.restore.enabled }}
  # A restored database's user may be another server's login of the same name (orphaned): this one's.
  printf '%s\n' "ELSE ALTER USER [$(ident "$APP_USER")] WITH LOGIN = [$(ident "$APP_USER")];"
  {{- end }}
  printf '%s\n' "ALTER ROLE db_datareader ADD MEMBER [$(ident "$APP_USER")];"
  printf '%s\n' "ALTER ROLE db_datawriter ADD MEMBER [$(ident "$APP_USER")];"
  printf '%s\n' "PRINT N'Login $(lit "$APP_USER"): reads and writes $(lit "$DB_NAME").';"
  # The Database Backup page's native .bak (database.logins.app.nativeBackups), or not: granted or taken away.
  {{- if .Values.database.logins.app.nativeBackups }}
  printf '%s\n' "ALTER ROLE db_backupoperator ADD MEMBER [$(ident "$APP_USER")];"
  printf '%s\n' "USE [master];"
  printf '%s\n' "GRANT ADMINISTER BULK OPERATIONS TO [$(ident "$APP_USER")];"
  printf '%s\n' "PRINT N'Login $(lit "$APP_USER"): makes and reads native backups.';"
  {{- else }}
  printf '%s\n' "IF IS_ROLEMEMBER(N'db_backupoperator', N'$(lit "$APP_USER")') = 1 ALTER ROLE db_backupoperator DROP MEMBER [$(ident "$APP_USER")];"
  printf '%s\n' "USE [master];"
  printf '%s\n' "REVOKE ADMINISTER BULK OPERATIONS FROM [$(ident "$APP_USER")];"
  {{- end }}
  if [ -n "${MON_USER:-}" ]; then
    printf '%s\n' "USE [master];"
    login "$MON_USER" "$MON_PASSWORD"
    printf '%s\n' "GRANT VIEW SERVER STATE TO [$(ident "$MON_USER")];"
    printf '%s\n' "GRANT VIEW ANY DEFINITION TO [$(ident "$MON_USER")];"
    printf '%s\n' "PRINT N'Login $(lit "$MON_USER"): views server state.';"
  fi
  # The historical archive's reader (database.logins.archiveReader): its snapshots' two tables, SELECT only.
  if [ -n "${ARC_USER:-}" ]; then
    printf '%s\n' "USE [master];"
    login "$ARC_USER" "$ARC_PASSWORD"
    printf '%s\n' "USE [$(ident "$DB_NAME")];"
    printf '%s\n' "IF USER_ID(N'$(lit "$ARC_USER")') IS NULL CREATE USER [$(ident "$ARC_USER")] FOR LOGIN [$(ident "$ARC_USER")];"
    {{- if .Values.migrations.restore.enabled }}
    printf '%s\n' "ELSE ALTER USER [$(ident "$ARC_USER")] WITH LOGIN = [$(ident "$ARC_USER")];"
    {{- end }}
    printf '%s\n' "GRANT SELECT ON [Event].[HistoricalSources] TO [$(ident "$ARC_USER")];"
    printf '%s\n' "GRANT SELECT ON [Event].[HistoricalSourceSnapshots] TO [$(ident "$ARC_USER")];"
    printf '%s\n' "PRINT N'Login $(lit "$ARC_USER"): reads the historical archive''s snapshots.';"
  fi
} > /work/logins.sql
sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -x -i /work/logins.sql
{{- end }}

{{/*
SQL Server's restore step (migrations.restore): on a first deploy, the newest of the chart's backups in
RESTORE_DIR, a folder on SQL Server's side (it reads the file), each of the backup's files moved into
this server's default data or log folder under its own name. A restore that fails part way leaves the
database RESTORING; it's dropped, so the next run restores again. A database that's there already
with no tables (made beforehand) is restored over: RESTORE ... REPLACE. The statement goes through a
file with its quotes escaped, run with -x, as the logins' do.
*/}}
{{- define "grif.mssqlRestoreScript" -}}
{{ include "grif.onlyNewDatabase" "restore" }}
# Functions, not sqlcmd inline in $(...) (grif.waitForDatabaseOnlineScript says why).
# The chart's own names only (<database>_YYYYMMDD_HHMMSS.bak), which sort by time; hand-named ones in
# the folder are ignored.
newest() {
  sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -h -1 -W -v RESTORE_DIR="$RESTORE_DIR" DB_NAME="$DB_NAME" -Q "SET NOCOUNT ON;
    SELECT TOP 1 full_filesystem_path FROM sys.dm_os_enumerate_filesystem(N'\$$(RESTORE_DIR)', N'\$$(DB_NAME)_*.bak')
    WHERE is_directory = 0
      AND LEN(file_or_directory_name) = LEN(N'\$$(DB_NAME)') + 20
      AND LEFT(file_or_directory_name, LEN(N'\$$(DB_NAME)') + 1) = N'\$$(DB_NAME)_'
      AND RIGHT(file_or_directory_name, 19) LIKE N'[0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][_][0-9][0-9][0-9][0-9][0-9][0-9].bak'
    ORDER BY file_or_directory_name DESC"
}
# Where this server puts a new database's files: data|log.
folders() {
  sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -h -1 -W -s '|' -Q "SET NOCOUNT ON;
    SELECT CONVERT(nvarchar(4000), SERVERPROPERTY('InstanceDefaultDataPath')), CONVERT(nvarchar(4000), SERVERPROPERTY('InstanceDefaultLogPath'))"
}
filelist() {
  sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -h -1 -W -s '|' -v FILE="$1" -Q "SET NOCOUNT ON; RESTORE FILELISTONLY FROM DISK = N'\$$(FILE)'"
}
drop_restoring() {
  sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -v DB_NAME="$DB_NAME" -Q "SET NOCOUNT ON;
    IF CONVERT(nvarchar(60), DATABASEPROPERTYEX(N'\$$(DB_NAME)', 'Status')) = N'RESTORING' DROP DATABASE [\$$(DB_NAME)];"
}
lit() { printf %s "$1" | sed "s/'/''/g"; }
ident() { printf %s "$1" | sed 's/]/]]/g'; }
file=$(newest)
[ -n "$file" ] || { echo "No ${DB_NAME}_<date>_<time>.bak in $RESTORE_DIR to restore."; exit 1; }
echo "Restoring $file"
paths=$(folders)
# One MOVE per file in the backup (LogicalName|PhysicalName|Type|...): the log (type L) to the log
# folder, the rest to the data folder.
moves=$(filelist "$file" | awk -F'|' -v q="'" -v paths="$paths" '
  BEGIN { split(paths, f, "|") }
  NF > 2 {
    n = split($2, p, /[\\\/]/); dir = ($3 == "L") ? f[2] : f[1]
    if (dir !~ /[\\\/]$/) dir = dir "/"
    name = $1; gsub(q, q q, name); path = dir p[n]; gsub(q, q q, path)
    printf "%sMOVE N%s%s%s TO N%s%s%s", (c++ ? ", " : ""), q, name, q, q, path, q
  }')
[ -n "$moves" ] || { echo "No files listed in $file"; exit 1; }
printf '%s\n' "RESTORE DATABASE [$(ident "$DB_NAME")] FROM DISK = N'$(lit "$file")' WITH $moves, REPLACE, RECOVERY, STATS = 25;" > /work/restore.sql
if ! sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -x -i /work/restore.sql; then
  drop_restoring || true
  echo "Restoring $file failed."; exit 1
fi
{{- end }}

{{/*
The availability group's backup retention, run on each replica after #known and #knownlog are filled (every
replica's full and log backups still in the folder, as recorded in its msdb): ranks the group's full backups as the
single-server retention ranks one server's, deletes the ones not kept that this replica recorded writing, then this
replica's log backups that ended before the oldest full backup the group keeps, when every replica answered (ALL).
When every replica answered, orphans are ranked with them: chart-named backups no replica recorded (written by a
replica since scaled away or replaced, its msdb lost with it). The primary deletes the ones not kept.
*/}}
{{- define "grif.mssqlGroupRetentionSql" -}}
DECLARE @path nvarchar(4000), @n int = 0;
EXEC master.sys.xp_create_subdir N'\$$(BACKUP_DIR)';
/* The folder goes into temp tables first: joined to msdb directly, SQL Server may read all of it again for every
   backup in its history. */
SELECT full_filesystem_path AS path, file_or_directory_name AS name, last_write_time INTO #bak
FROM sys.dm_os_enumerate_filesystem(N'\$$(BACKUP_DIR)', N'\$$(DB_NAME)_*.bak') WHERE is_directory = 0;
SELECT full_filesystem_path AS path, file_or_directory_name AS name, last_write_time INTO #trn
FROM sys.dm_os_enumerate_filesystem(N'\$$(BACKUP_DIR)', N'\$$(DB_NAME)_log_*.trn') WHERE is_directory = 0;
/* Orphans count on every replica, as one that is kept needs its log backups; only the primary deletes them. */
DECLARE @orphans bit = CASE WHEN N'\$$(ALL)' = N'1' AND EXISTS (SELECT 1 FROM sys.dm_hadr_availability_replica_states
  WHERE is_local = 1 AND role_desc = N'PRIMARY') THEN 1 ELSE 0 END;
SELECT f.path, CAST(f.last_write_time AS datetime) AS started
INTO #orphan
FROM #bak f
WHERE N'\$$(ALL)' = N'1'
  AND f.name = CONCAT(N'\$$(DB_NAME)_', RIGHT(f.name, 19))
  AND RIGHT(f.name, 19) LIKE N'[0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][_][0-9][0-9][0-9][0-9][0-9][0-9].bak'
  AND NOT EXISTS (SELECT 1 FROM #known k WHERE k.path = f.path);
INSERT #known SELECT path, started FROM #orphan;
SELECT path, started,
       CASE WHEN newest > \$$(KEEP_LAST)
                 AND (started < DATEADD(day, -\$$(KEEP_DAYS), SYSDATETIME())
                      OR (N'\$$(ONE_PER_DAY)' = N'true' AND day_rank > 1)) THEN 1 ELSE 0 END AS gone
INTO #plan
FROM (SELECT path, started,
             ROW_NUMBER() OVER (ORDER BY started DESC, path DESC) AS newest,
             ROW_NUMBER() OVER (PARTITION BY CAST(started AS date) ORDER BY started DESC, path DESC) AS day_rank
      FROM (SELECT DISTINCT path, started FROM #known) k) r;
DECLARE old CURSOR LOCAL FAST_FORWARD FOR
  SELECT p.path FROM #plan p
  WHERE p.gone = 1
    AND EXISTS (SELECT 1 FROM #bak f WHERE f.path = p.path)
    AND (EXISTS (SELECT 1 FROM msdb.dbo.backupmediafamily m WHERE m.physical_device_name = p.path)
         OR (@orphans = 1 AND EXISTS (SELECT 1 FROM #orphan o WHERE o.path = p.path)));
OPEN old; FETCH NEXT FROM old INTO @path;
WHILE @@FETCH_STATUS = 0
BEGIN
  EXEC master.sys.xp_delete_file 0, @path;
  PRINT N'Deleted ' + @path;
  SET @n += 1;
  FETCH NEXT FROM old INTO @path;
END;
CLOSE old; DEALLOCATE old;
PRINT CONCAT(N'Deleted ', @n, N' backup(s); the group keeps its newest ', \$$(KEEP_LAST), N' and any from the last ', \$$(KEEP_DAYS), N' days.');
/* Log backups (migrations.backup.log) that ended before the oldest full backup the group keeps: no restore needs them. */
DECLARE @base datetime = CASE WHEN N'\$$(ALL)' = N'1' THEN (SELECT MIN(started) FROM #plan WHERE gone = 0) END;
SET @n = 0;
DECLARE oldlog CURSOR LOCAL FAST_FORWARD FOR
  SELECT f.path
  FROM #trn f
  WHERE (EXISTS (SELECT 1 FROM msdb.dbo.backupmediafamily m
                 JOIN msdb.dbo.backupset s ON s.media_set_id = m.media_set_id AND s.type = 'L'
                 WHERE m.physical_device_name = f.path)
         AND NOT EXISTS (SELECT 1 FROM msdb.dbo.backupmediafamily m
                         JOIN msdb.dbo.backupset s ON s.media_set_id = m.media_set_id
                         WHERE m.physical_device_name = f.path AND s.backup_finish_date >= @base))
     /* An orphaned one (the primary, every replica answered): last written before @base. */
     OR (@orphans = 1 AND f.last_write_time < @base
         AND f.name = CONCAT(N'\$$(DB_NAME)_log_', RIGHT(f.name, 19))
         AND RIGHT(f.name, 19) LIKE N'[0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][_][0-9][0-9][0-9][0-9][0-9][0-9].trn'
         AND NOT EXISTS (SELECT 1 FROM #knownlog k WHERE k.path = f.path));
IF @base IS NOT NULL
BEGIN
  OPEN oldlog; FETCH NEXT FROM oldlog INTO @path;
  WHILE @@FETCH_STATUS = 0
  BEGIN
    EXEC master.sys.xp_delete_file 0, @path;
    SET @n += 1;
    FETCH NEXT FROM oldlog INTO @path;
  END;
  CLOSE oldlog;
END
ELSE PRINT N'Log backups kept: not every replica answered, or the group keeps no full backup.';
DEALLOCATE oldlog;
PRINT CONCAT(N'Deleted ', @n, N' log backup(s) older than every full backup the group keeps.');
{{- end }}

{{/*
The chart's own SQL Server's mssql.maxDegreeOfParallelism, after the migrations. SQL Server sees every core of its
node whatever its CPU limit, so a parallel plan on a one-CPU container is throttled and reserves memory per thread.
Here, not in a migration: SQL Server refuses it inside a transaction, which the database script export runs in.
*/}}
{{- define "grif.maxdopScript" -}}
{{- $maxdop := int .Values.mssql.maxDegreeOfParallelism -}}
# Threads a query may use (mssql.maxDegreeOfParallelism).
sqlcmd -S "$DB_HOST,$DB_PORT" -U "$DB_USER" -N -C -b -d "$DB_NAME" -Q "SET NOCOUNT ON;
  IF EXISTS (SELECT 1 FROM sys.database_scoped_configurations WHERE name = N'MAXDOP' AND CAST(value AS nvarchar(10)) <> N'{{ $maxdop }}')
  BEGIN
    ALTER DATABASE SCOPED CONFIGURATION SET MAXDOP = {{ $maxdop }};
    PRINT N'MAXDOP: {{ $maxdop }}.';
  END"
{{- end }}
