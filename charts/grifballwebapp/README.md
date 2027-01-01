# grifballwebapp Helm chart

Deploys GrifballWebApp: the frontend (the Angular app's Node server, which renders the public pages), the backend (ASP.NET Core) and,
optionally, its database: SQL Server (the default) or PostgreSQL. A migration Job backs up the database when it has migrations to apply, then
applies them with the EF Core bundle of the backend image being deployed; the backend waits for it.

Published to `oci://ghcr.io/playgrifball/charts/grifballwebapp` by the
[Helm chart workflow](../../.github/workflows/helm-chart.yml) whenever the chart changes on master, as
`<major>.<minor>.<run number>` (major and minor from `Chart.yaml`), and signed keyless with cosign:

```sh
cosign verify ghcr.io/playgrifball/charts/grifballwebapp:<version> \
  --certificate-identity-regexp '^https://github\.com/PlayGrifball/GrifballWebApp/\.github/workflows/helm-chart\.yml@refs/heads/master$' \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com
```

## Quick start

The smallest working install - the chart's SQL Server, a Kubernetes Ingress, defaults for the rest -
is [ci/minimal-values.yaml](ci/minimal-values.yaml), which the end-to-end test installs as is:

```yaml
mssql:
  acceptEula: true                # required to run the chart's SQL Server

backend:
  config:
    BaseUrl: https://grifball.example.com
    Discord:
      # Quote IDs. DraftChannel is required; the queue and events services stop without the others.
      DraftChannel: "123456789012345678"
      QueueChannel: "123456789012345679"
      EventsChannel: "123456789012345680"
  # Setting: key in the grif-secrets Secret.
  secretConfig:
    Discord:ClientId: DiscordClientId
    Discord:ClientSecret: DiscordClientSecret
    Discord:Token: DiscordToken

ingress:
  enabled: true
  className: nginx
  hosts: [grifball.example.com]
  tls:
    - secretName: grifball-tls
      hosts: [grifball.example.com]
```

with the Secret it reads:

```sh
kubectl create namespace grif
kubectl -n grif create secret generic grif-secrets \
  --from-literal=SA_PASSWORD='<a strong password>' \
  --from-literal=DiscordClientId=... \
  --from-literal=DiscordClientSecret=... \
  --from-literal=DiscordToken=...
helm install grif oci://ghcr.io/playgrifball/charts/grifballwebapp --version <version> -n grif -f values.yaml
```

That runs the frontend, the backend, SQL Server with data and backup volumes from the default storage
class, a network policy per pod, and the migration Job, which creates the database on the first install
and later backs it up before applying new migrations. Google Sheets imports need
`backend.googleCredentials` and `GoogleSheets:Sheets`. Halo Infinite stat pulls need one of the two
modes below.

The data protection keys (sign-in cookies, reset and download tokens) are kept in the database, so every
backup has them, and anyone holding a backup could forge a sign-in. `backend.dataProtection.certificate`
names a `kubernetes.io/tls` secret whose certificate encrypts them; the keys made before it are deleted at
startup, which signs everyone out once. Keep that certificate: a new one can't read the keys the old one
encrypted. values.yaml has the openssl line that makes one.

## Halo Infinite

`backend.halo.mode` picks how the backend reaches Halo Infinite ([docs/development-setup.md](../../docs/development-setup.md#halo-infinite), "Halo Infinite"):

- **`Gateway`** (the default): through the Halo gateway (PlayGrifball/grunt's `halo-gateway` chart), which
  holds the one signed-in Halo account. The backend gets `HaloGateway:BaseUrl` from
  `backend.halo.gateway.url` (default `http://halo-gateway.halo-gateway.svc:8080/`) and its API key from an
  existing Secret, `backend.halo.gateway.apiKey` (`secretName`, `key`). Its NetworkPolicy lets it out to
  that URL's port, in the namespaces `networkPolicy.backend.haloGatewayTo` names (default `halo-gateway`).
  `backend.halo.gateway.adminUrl` sets the gateway admin page the Infinite Client page links to.
- **`Direct`**: the backend signs in to Halo itself, as before the gateway: `ClientConfiguration:ClientId`,
  `ClientSecret` and `RedirectUrl` in `secretConfig`, its tokens on the state volume (`backend.persistence`),
  set up from the Infinite Client page. No gateway setting or rule is rendered; Halo is reached over
  `networkPolicy.backend.httpsTo`. One backend pod only: not with `worker.enabled` (see Scaling out).

```yaml
backend:
  halo:
    mode: Gateway
    gateway:
      apiKey: { secretName: halo-gateway-key, key: ApiKey }
```

Each of these becomes its app setting only when `backend.config` or `backend.secretConfig` doesn't already
set it (`HaloInfinite:Mode`, `HaloGateway:BaseUrl`, `HaloGateway:ApiKey`, `HaloGateway:AdminUrl`), so there
is never a second variable for one setting. The `ClientConfiguration:*` secrets can stay in `secretConfig` in
Gateway mode, unused, ready for Direct.

### Bundled Halo gateway

To run grif with its own gateway instead of a shared one, turn on the `halo-gateway` subchart (Grunt's chart from
`oci://ghcr.io/playgrifball/charts`, pinned in `Chart.yaml` and `Chart.lock`; off by default). Its values live
under `halo-gateway:`, as in [its values.yaml](https://github.com/PlayGrifball/grunt/blob/master/charts/halo-gateway/values.yaml).
The key isn't aliased to `haloGateway`: an alias renames the gateway's objects after it, and Kubernetes names
can't have capitals. When it's on:

- the backend calls `http://<release>-halo-gateway:8080/` (the gateway chart's own name; the release name alone
  if it already contains `halo-gateway`), unless `backend.halo.gateway.url` or `config.HaloGateway.BaseUrl` is set;
- `backend.halo.mode` must be `Gateway`;
- the backend's and the worker's NetworkPolicies allow the gateway's pods in this namespace (not the
  `halo-gateway` namespace), and `grif-halo-gateway-ingress` lets the backend and the worker in. The gateway
  chart's own policy still sets its egress and the ingress controller's access;
- `HaloGateway:AdminUrl` defaults to `https://<halo-gateway.ingressRoute.host>/admin`.

One API key, one Secret: create it yourself (nothing is generated, so upgrades never change it). Name it in the
gateway's `apiKeys` entry. The backend reads the first entry that has a `secretName`, unless
`backend.halo.gateway.apiKey` names another Secret. Without either, the install fails. The gateway's Microsoft
app (`oauth`) and its admin key (`admin`) come from its own existing Secrets.

```sh
kubectl -n grif create secret generic halo-gateway-key --from-literal=ApiKey="$(openssl rand -hex 32)"
kubectl -n grif create secret generic halo-gateway-oauth \
  --from-literal=ClientId=... --from-literal=ClientSecret=...
kubectl -n grif create secret generic halo-gateway-admin --from-literal=AdminKey="$(openssl rand -hex 32)"
```

```yaml
halo-gateway:
  enabled: true
  oauth:
    # Register this redirect URI on the Microsoft app (Azure app registration).
    redirectUrl: https://halo-gateway.example.com/oauth/callback
    existingSecret: halo-gateway-oauth      # ClientId, ClientSecret
  admin:
    existingSecret: halo-gateway-admin      # AdminKey (X-Admin-Key on /admin/halo/*)
  apiKeys:
    - { name: grif, environment: prod, priority: 0, permitsPerMinute: 600, secretName: halo-gateway-key, secretKey: ApiKey }
  ingressRoute:                             # the public host for the OAuth callback and /admin (Traefik)
    enabled: true
    host: halo-gateway.example.com
  networkPolicy:
    ingressController:
      namespaceSelector: { matchLabels: { kubernetes.io/metadata.name: traefik } }
  # oidc: { enabled: true, authority: ..., clientId: ..., allowedGroups: [...] }   # browser sign-in to /admin
```

Then sign the Halo account in at `https://<host>/admin`. That page uses the gateway's OpenID Connect sign-in
(`halo-gateway.oidc`, which answers 404 while it's off), and it is also linked from grif's Infinite Client page.
Without OIDC, sign in with the admin key on `/admin/halo/signin`, which returns the Microsoft sign-in link.
Microsoft then redirects to `https://<host>/oauth/callback`. The gateway keeps the token on its own volume
(`halo-gateway.persistence`) and refreshes it. `ci/halo-gateway-values.yaml` is a full example, and the e2e
`scaleout` scenario runs it.

Every value is described in [values.yaml](values.yaml); [values.schema.json](values.schema.json) checks them, so
a misspelled or unknown key, or a value of the wrong type, fails the install instead of being ignored.

## Platforms

Kubernetes 1.34 to 1.37 - the versions upstream supports - are tested (`kubeVersion` in `Chart.yaml`
refuses older): every end-to-end scenario on 1.36, the broadest on 1.34 and 1.37 too, and every CI values
file against both ends' API schemas. The chart uses nothing newer than 1.23's APIs, but only tested
versions are claimed.

The app images are built for linux/amd64 and linux/arm64. SQL Server's image is amd64 only, so the
chart's SQL Server runs on amd64 nodes (`mssql.nodeSelector`); everything else, the chart's PostgreSQL
included, runs on either. The third-party images the chart uses by default (SQL Server, PostgreSQL,
busybox, sql_exporter) are pinned by digest.

## One release per namespace

The frontend's server proxies `/api` to `grifballwebapp-server:5295` (`API_URL` in `grifballwebapp.client/src/server.ts`),
so object names are fixed rather than prefixed with the release name: `grif-backend`, `grif-frontend`,
`grif-mssql`, `sqlserver`, `grif-postgres`, `postgres`, `grifballwebapp-server`. Install each environment
in its own namespace. Volume claim names (`backend.persistence.claimName`, `mssql.persistence.claimName`,
`mssql.backup.claimName`, `postgres.persistence.claimName`, `migrations.backup.volume.claimName`) can be
set, or `existingClaim` used, to adopt volumes that already exist.

## Secrets

The chart reads secrets from Secrets you create; it never needs them in values. `secret.name` (default
`grif-secrets`) is where they are looked up unless an entry names its own:

```yaml
mssql:
  acceptEula: true             # required with the chart's SQL Server
  saPassword: { key: SA_PASSWORD }
backend:
  secretConfig:
    "Discord:ClientId": DiscordClientId          # key in secret.name
    "Discord:ClientSecret": DiscordClientSecret
    "Discord:Token": DiscordToken
    "ClientConfiguration:ClientId": { secretName: halo, key: client-id }
```

**Sign in with Xbox** is offered when `Xbox:ClientId` is set (with `Xbox:ClientSecret`): register an app in the Azure
portal for "Personal Microsoft accounts only", with the Web redirect URI `https://<host>/signin-xbox`.

With PostgreSQL the database password is `POSTGRES_PASSWORD` instead of `SA_PASSWORD` (`postgres.password`,
and `database.password` by default).

`secret.create` with `secret.stringData` makes the chart create it, for trying the chart out.

## App settings

`backend.config` takes any appsettings.json setting, nested the same way; each one becomes an
environment variable (`Discord__DraftChannel`, `GoogleSheets__Sheets__0__Name`), which ASP.NET Core
reads ahead of appsettings.json. `backend.secretConfig` does the same from Secrets. values.yaml lists
every setting the app reads.

**Priority classes.** `backend.priorityClassName` and `frontend.priorityClassName` (empty by default) give those pods a
PriorityClass; the worker pods take the backend's unless `worker.priorityClassName` names another, and grif-discord the
workers'. Under node memory pressure the kubelet evicts pods using more than they request first and goes by priority only
among them, so the class protects a pod that also requests what it uses. The class must exist: a pod naming a missing one
is refused.

**Quote Discord channel IDs and other large numbers.** Helm reads unquoted numbers as floating point,
which rounds anything above 2^53; the chart fails rather than deploy a rounded ID.

## Database

`database.provider` picks the database: `sqlserver` (the default), `postgres`, or `sqlite` (one backend pod, the
database a file on its state volume: see [SQLite](#sqlite) below). The backend's
provider (`Database__Provider`), its connection string, the migration Job's bundle and tools, backups
and sql-exporter's queries all follow it. Each provider has a server the chart can run, and only the
selected provider's runs - so switching is the one value (a new release; the chart doesn't move data
between providers):

- **The chart's SQL Server** (`mssql.enabled: true`, the default): data on `mssql.persistence`, backups on
  `mssql.backup` (a claim from a storage class, an NFS export, or an existing claim). `mssql.priorityClassName`
  (empty by default) gives its pods a PriorityClass - the availability group's replicas and witness too, and its
  controller unless `mssql.availabilityGroup.controller.priorityClassName` names another - so a node short of
  memory evicts lower-priority pods before the database. The class must exist.
- **The chart's PostgreSQL** (`database.provider: postgres`; `postgres.enabled` is true by default):
  PostgreSQL 18 (Alpine, pinned by digest) as its own user on a read-only root, data on
  `postgres.persistence` (its `<major>/docker` folder, so a new major refuses the old data rather than
  starting empty beside it), the superuser's password from `postgres.password` (`POSTGRES_PASSWORD`),
  read when the data is first created. `postgres.settings` are passed as `postgres -c name=value`.
- **Your own** (`mssql.enabled: false` or `postgres.enabled: false`): set `database.host`, and `port`,
  `user` and `password` unless the provider's defaults do (1433, `sa`, `SA_PASSWORD`; 5432, `postgres`,
  `POSTGRES_PASSWORD`). SQL Server writes the migrations' backups itself, to `migrations.backup.directory`
  on its side; PostgreSQL's are written by the chart's pods (below), so they need no access to its disk.

```yaml
database:
  provider: postgres   # the chart's PostgreSQL, its password POSTGRES_PASSWORD in grif-secrets
```

The backend's connection string is built from `database` (password from its Secret; `options`
appended, by default SQL Server's `Encrypt=True;TrustServerCertificate=True` and PostgreSQL's
`SSL Mode=Require;GSS Encryption Mode=Disable`), or read whole from `database.connectionString`.

**TLS.** Connections to either database are encrypted, without checking the server's certificate.
Each server has a certificate, its own or yours (a `kubernetes.io/tls` Secret, from cert-manager say,
RSA or ECDSA):

- **SQL Server** makes a self-signed one itself on each start. `mssql.tls.secretName` gives it yours
  instead: copied in on each start and named in its `mssql.conf`.
- **The chart's PostgreSQL** gets one in an init container on each start: self-signed for its Service's
  names (`postgres.tls.image`, as PostgreSQL's image has no `openssl`), or yours from
  `postgres.tls.secretName`. Every PostgreSQL client requires TLS: the backend (`SSL Mode=Require`), the
  migration steps' and backups' psql, pg_dump and pg_restore (`PGSSLMODE=require`) and sql-exporter
  (`sslmode=require`) - of your own server too. `postgres.tls.enabled: false` turns it off on both sides,
  for a server without TLS.

To have the app check the certificate (with your own, whose CA it trusts), set `database.options`:
`Encrypt=True;TrustServerCertificate=False` for SQL Server, `SSL Mode=VerifyFull;Root Certificate=...`
for PostgreSQL.

**Least-privilege logins** (`database.logins.enabled`, off by default). By default everything connects
as `database.user` (`sa` or `postgres`), the administrator. With logins on, the migration Job - still
the administrator - creates and keeps in sync, on every run, passwords from your Secret included:

| Login | Used by | Can |
| --- | --- | --- |
| `grif_app` (`logins.app`) | the backend and its wait for the migrations | read and write the database's data - SQL Server: `db_datareader`, `db_datawriter`; PostgreSQL: `SELECT`, `INSERT`, `UPDATE`, `DELETE` on every table and use of its sequences, in every schema (the row history tables only read: a trigger refuses writes by anyone but their owner); not change its schema (no `CREATE`, owns nothing) or the server |
| `grif_monitor` (`logins.monitoring`) | sql-exporter (with `sqlExporter.enabled`, unless `sqlExporter.user` is set) | SQL Server: `VIEW SERVER STATE`, `VIEW ANY DEFINITION`, not open the database; PostgreSQL: `pg_monitor`, not read the app's tables |

The backend pod then holds no administrator password. Backup retention and the scheduled backup still
run as the administrator. The passwords go to SQL Server through a file in the Job's scratch volume, run
with variable substitution off, never on a command line; its password policy applies. PostgreSQL's psql
reads them from the environment itself (`\getenv`) and quotes them (`format('%L')`); the statement that
sets one reaches the server in plain text, so keep `log_statement` below `ddl` on an external server.
On PostgreSQL the grants are made again after every migration, so tables a new migration adds are
covered.

The Database Backup page's native SQL Server download (a `.bak`) needs more than that:
`database.logins.app.nativeBackups: true` adds `db_backupoperator` (this database only) and
`ADMINISTER BULK OPERATIONS` (server-wide: it reads the file back through SQL Server, since only its pod
has it). Off, the Job takes both away again; the page's SQLite file and SQL scripts need neither.

On Linux a bulk read without sysadmin also needs SQL Server 2022 CU24 / 2025 CU3 or later and a folder
named in `mssql.conf`'s `[bulkadmin] allowedpathslist`, outside `/var/opt/mssql` (never allowed, so not
the backup folder). The chart's SQL Server gets one: an emptyDir at `/var/opt/grif-download`
(`mssql.downloadSizeLimit`) named in its `mssql.conf`, and the backend writes `download_<database>.bak`
there (`DatabaseBackup__SqlServerDirectory`), overwritten each time. On an external SQL Server, set
`allowedpathslist` yourself and point `backend.extraEnv` `DatabaseBackup__SqlServerDirectory` at that folder.

The chart's SQL Server stops cleanly: a `preStop` hook runs `SHUTDOWN` through `sqlcmd` (the image's PID 1 ignores
SIGTERM, so otherwise it is killed uncleanly and recovers from its log on the next start), and
`mssql.terminationGracePeriodSeconds` (default 120) gives it time to checkpoint.

`mssql.memoryLimitMB` (default 0: off) caps the memory of each SQL Server process, the standalone server and every
availability group replica (not the witness), through `MSSQL_MEMORY_LIMIT_MB`. Per [Microsoft's
documentation](https://learn.microsoft.com/sql/linux/configure/performance-best-practices-sql-server-memory) that
variable takes precedence over `memory.memorylimitmb` in mssql.conf, and both are read at start, so changing it restarts
the pods. The render refuses a value under 2000 (SQL Server on Linux needs [2 GB to
start](https://learn.microsoft.com/sql/linux/install-upgrade/setup#system-requirements)) and one not below
`mssql.resources.limits.memory` (any Kubernetes quantity: bytes, decimals, exponents, k/M/G/T/P/E or Ki/Mi/Gi/Ti/Pi/Ei;
an unreadable limit fails the render too). Microsoft advises keeping the cap 10-20% under the container's limit for the
operating system and other processes; the chart doesn't enforce that. `max server memory` (`sp_configure`) only sizes the
buffer pool and is not set by the chart.

### SQL Server availability group

`mssql.availabilityGroup.enabled: true` runs the chart's SQL Server as two or more replicas (up to 9) in an
availability group. By itself it is a
[clusterless group](https://learn.microsoft.com/sql/database-engine/availability-groups/windows/read-scale-availability-groups)
(`CLUSTER_TYPE = NONE`): replication, and **you fail over by hand**. With `automaticFailover.enabled` the controller
is the group's cluster manager and fails over by itself ([Automatic failover](#automatic-failover)).

```yaml
mssql:
  acceptEula: true
  availabilityGroup:
    enabled: true
    replicas: 2
    automaticFailover:
      enabled: true
```

The replicas (and the witness) are kept on different nodes (`podAntiAffinity: required`; `preferred` or `none`
otherwise; `mssql.affinity`, when set, replaces it). With a node-local storage class (`mssql.persistence.storageClass`,
e.g. `local-path`) each replica's data stays on its node, and the group, not the volume, keeps a second copy.

SQL Server needs Enterprise or Developer edition for this (the chart's default is Developer, which is licensed
for non-production only). It needs the chart's own SQL Server (`mssql.enabled`) and gives each replica its own
data volume, so `mssql.persistence.existingClaim` can't be used. A database in the group stays in the FULL recovery
model, so it needs log backups (`migrations.backup.log.enabled`), and it can't be dropped, so not the preview reset
(`backend.config.Preview`).

**Backups.** With `mssql.backup.nfs` or `mssql.backup.existingClaim`, every replica mounts that one claim (it must be
mountable on several nodes at once: NFS, or ReadWriteMany). Only the primary writes, as the backup jobs reach it
through `sqlserver`, and after a failover the new primary writes to the same folder: one place for every full and
log backup, whichever replica took it, and log backups from any replica form one chain. Otherwise each replica has
its own backup volume, and the backups are spread over them. Retention (`migrations.backup.retention`) visits every
replica, as each keeps its own backup history (`msdb`). It ranks the group's full backups together (`keepLast`,
`keepDays`, `onePerDay` across the group), and each replica deletes only the files it recorded writing, so another
environment's on a shared export are never touched. A log backup goes once it ended before the oldest full backup the
group keeps. When every replica answers, the primary also deletes, by the same rules, orphans: backups named as the
chart names them (`<database>_YYYYMMDD_HHMMSS.bak`, `<database>_log_YYYYMMDD_HHMMSS.trn`) in this release's folder that
no replica recorded, left by a replica since scaled away or replaced; one that is kept keeps the log backups after it
too. With a replica not answering, log backups and
orphans are kept that run, and a replica that takes the connection but never answers costs 30 s. The Job then fails,
after the other replicas' cleanup, so that one that has stopped working is noticed.

**Scaling.** Changing `replicas` (2 to 9) adds or removes replicas: the controller adds a new pod to the group once its
SQL Server is up (it joins and is seeded), and takes the ones past the last pod out of the group, then deletes their
data claims (`mssql-data-grif-mssql-<n>`: they only held a copy, and one added later must start empty). Only once SQL
Server accepted the removal, so never the primary's. A claim that fails to delete is reported in the log and deleted
on a later pass (any data claim past `replicas` whose replica is out of the group), so a later scale-up starts empty.
Their backup claims (without a shared one) stay, as they may hold the only recent backups: copy what you need, then
delete them by hand. Scaling the StatefulSet itself (to 0 for maintenance, or on-demand) deletes nothing. Scaling down
removes the highest-numbered replicas: if the primary is among them, fail over first (with automatic failover the
controller does, after `afterSeconds`).

**Replacing a replica** whose volume is lost (a dead disk, or a node gone for good with node-local storage): delete
its claim and its pod (`kubectl delete pvc mssql-data-grif-mssql-1; kubectl delete pod grif-mssql-1`). The pod
starts on a new, empty volume, and the controller gives it the certificate and joins it, and the group seeds it.
If it was the primary, the group fails over first (automatic failover), or fail over by hand. With `rebuild.enabled`
one annotation does it, and also for a pod stuck on a node that is down ([Lost nodes and
rebuilds](#lost-nodes-and-rebuilds)).

**The volumes are fixed once the group exists.** They are the StatefulSet's `volumeClaimTemplates`, which Kubernetes
doesn't let a release change: a new `mssql.persistence` or `mssql.backup` size, class or annotation fails the sync
until it is reverted. To grow one, edit each PVC (`mssql-data-grif-mssql-0`, ...) by hand, where the storage class
allows expansion, then delete the StatefulSet with `--cascade=orphan` and let the release make it again. Switching
an existing group between per-replica backups and a shared claim (`mssql.backup.nfs` or `existingClaim`) changes the
templates too: delete the StatefulSet with `--cascade=orphan` the same way; the old `backup-grif-mssql-<n>` claims
stay, for you to copy from and delete.

**Turning it on for a running release.** The standalone SQL Server's data claim (`mssql.persistence.claimName`) stays,
unmounted, while `keepStandaloneVolumes` is true (the default), so nothing is pruned; so does its backup claim
(`mssql.backup.claimName`), unless the group shares it (`mssql.backup.nfs`: then every replica mounts it, and it stays
whatever `keepStandaloneVolumes` says). The replicas start empty: take a backup first (the scheduled one, or the
migration Job's), restore it on the new primary (`migrations.restore`, or by hand), then set
`keepStandaloneVolumes: false` to delete the old claims.

**How it works.** `mssql.yaml` becomes a StatefulSet (`grif-mssql-0`, `-1`, ...) with `MSSQL_ENABLE_HADR=1`,
each replica reachable by name through the headless `sqlserver-replicas` Service. A small controller
Deployment (`grif-mssql-ag`) reruns this every `controller.intervalSeconds`, so every step is safe to repeat:

1. Makes one certificate on `grif-mssql-0` and copies it to the others. It authenticates the replicas'
   mirroring endpoints (port 5022) to each other, with no Windows domain.
2. Creates the group on `grif-mssql-0` (the first primary) and joins the others to it; seeding is automatic.
3. Adds every new user database to the group (full recovery model and a first full backup, which the group
   needs). The app's migration Job creates its database on the primary, and it appears on the secondaries.
4. Copies SQL logins, with their SIDs, passwords and server roles, to the secondaries: logins live in `master`,
   outside the group, and a database user maps to its login by SID, so without them the app can't sign in
   after a failover. Each copy also gets the primary's password policy, expiration and enabled state, so a login
   disabled on the primary stays disabled after a failover. It only adds: a login dropped or renamed on the primary,
   or a server role taken away there, is left as it was on the secondaries, so revoke access on every replica (or
   drop it there and let the controller copy it again). A login with another SID on a secondary is reported in the
   controller's log and left alone.
5. Resumes a secondary's databases a failover left suspended.
6. Labels each pod `grif.playgrifball.com/mssql-role: primary` or `secondary`. The `sqlserver` Service (and
   `mssql.loadBalancer`) selects the primary, so the app follows a failover with no change; `sqlserver-ro`
   (`readOnlyService`) selects the secondaries, for reads. With two replicas claiming to be primary (a split
   brain) it labels none of them primary until you demote one.

The controller needs only to `get` and `patch` pods and `get` and `delete` claims in the release's namespace (and
`delete` pods, with automatic failover or rebuilds; and, only in a [maintenance window](#node-maintenance) that doesn't
reuse claims, a ClusterRole to `get` nodes), and it reaches the Kubernetes API on 443 and 6443
(`networkPolicy.mssql.apiServerTo`, ipBlocks for the control plane, if you restrict it). What it does, pass by pass,
is in its log and, with `controller.metrics.enabled`, in [its metrics](#the-controllers-metrics).

#### Lost nodes and rebuilds

The group follows [CloudNativePG](https://cloudnative-pg.io/)'s model here.

**A lost node is waited for.** A replica (or the witness) whose node goes down isn't replaced by itself: with
node-local storage its volume can't move, so its pod waits (Terminating, then Pending) for its node. When the node is
back, the pod starts on its own volume, rejoins the group and catches up from the primary; no reseed. If it was the
primary, the group fails over meanwhile (automatic failover) and it comes back as a secondary. Nothing is decided on a
timer: a node that is only rebooting or being upgraded would otherwise cost a full copy of every database.

**Rebuilding a member**, as `kubectl cnpg destroy` does: with `rebuild.enabled: true` (off by default), annotate its
pod, and the controller rebuilds it from nothing within `controller.intervalSeconds`:

```sh
kubectl annotate pod grif-mssql-1 grif.playgrifball.com/mssql-rebuild=true
```

It takes it out of the group (`REMOVE REPLICA`), deletes its data claim (`mssql-data-grif-mssql-1`), then
force-deletes its pod (its node may be gone). The StatefulSet makes the pod again with a new, empty volume on a node it
can schedule on, and the controller gives it the certificate, adds it back and the group seeds it. The witness
(`grif-mssql-w-0`) is rebuilt the same way and comes back as the configuration-only replica. Each step is safe to
repeat: one that fails (SQL Server refusing the removal, a claim that won't delete) stops the rebuild before the next,
and the following pass starts again; while it is out of the group, the controller doesn't add the pod back until it is
a new one. It rebuilds one member at a time, and it refuses, saying why in its log:

- the primary: fail over first (`automaticFailover` does when the primary's pod is deleted; or by hand);
- any member while the group has no primary that answers, or the primary is shutting down;
- any member until every other one is in the group and connected, with every database synchronized (synchronizing,
  with asynchronous commit): a member just rebuilt, still being added or seeded, holds back the next, so the primary is
  never left as the only copy. With two members lost at once, rebuild them one at a time; the second waits for the
  first to be seeded, and if it can't be (the other one was the only copy), replace it by hand (above).

A replica's own backup claim (`backup-grif-mssql-1`, without a shared `mssql.backup.nfs` or `existingClaim`) stays,
as it may hold the only recent backups, unless `rebuild.deleteBackupClaim: true`. On node-local storage the pod can't
move while it keeps that claim either, so set it when the node is gone for good (a maintenance window that doesn't
reuse claims requires it: below). The old volumes are left to their storage class's provisioner (a node-local one
removes them when the node is back).

**Nowhere to go.** With `podAntiAffinity: required` and only as many schedulable nodes as members (the replicas, plus
the witness), a rebuilt member has nowhere to go while its old node is out: its pod stays Pending until a node is free
(the old one back, or a new one). The group runs one copy short meanwhile.

#### Node maintenance

`nodeMaintenanceWindow` is CloudNativePG's setting of the same name. Outside a window (`inProgress: false`, the
default), or with `reusePVC: true` (the default), a member on a drained node waits for the node, as for a lost one, and
comes back on its own volume: right for a reboot or an upgrade.

For a node that will be out a long time, or for good, set `inProgress: true` and `reusePVC: false` before you drain
it. A member on a cordoned node is then rebuilt as above, on another node with a new volume, seeded from the primary,
and its old data claim is deleted, once it is both not answering and stopped: its pod gone, terminating, or not
scheduled (recreated and Pending on its node-local volume). A member whose pod still runs on a cordoned node is left
until the drain stops it, so a slow or failed probe alone never rebuilds one. With a backup claim per replica (no
`mssql.backup.nfs` or `existingClaim`) it needs `rebuild.deleteBackupClaim: true`, and the chart refuses to render
without it: that claim's volume would keep the rebuilt replica on its cordoned node, empty. The primary: with
automatic failover its eviction makes it hand over first, as any primary shutting down does, and it is then rebuilt
like a secondary; without automatic failover, fail over by hand before the drain. Rebuilds go one member at a time, as
above. Reading nodes needs a ClusterRole (`get` on nodes, nothing else), rendered only for this. Set `inProgress` back
to false afterwards. The same [Nowhere to go](#lost-nodes-and-rebuilds) caveat applies.

#### Automatic failover

`automaticFailover.enabled: true` makes the group `CLUSTER_TYPE = EXTERNAL` (`FAILOVER_MODE = EXTERNAL`) and the
controller its cluster manager, in place of Pacemaker. It needs `availabilityMode: SYNCHRONOUS_COMMIT`.

- **A witness.** A role change in an `EXTERNAL` group has to be agreed by a majority of its replicas, so with two a
  survivor alone can't take over. `grif-mssql-w-0` is a third, [configuration-only
  replica](https://learn.microsoft.com/sql/linux/business-continuity/availability-groups/configure-custom-logic):
  SQL Server Express (`witness.edition`, free), no user databases, a small volume of its own (`witness.size`) for
  `master`, where the group's configuration lives, and environment variables of its own (`witness.extraEnv`;
  `mssql.extraEnv` is the replicas' only; neither may repeat a variable the chart sets, or the render fails). The
  majority also fences: a primary cut off from the other two can't commit, so nothing is written on the losing side.
- **A lost primary.** With no replica claiming the primary role for `afterSeconds` (30), the controller promotes
  one (`ALTER AVAILABILITY GROUP ... FAILOVER`, never the forced kind): the last primary if it is back, else a
  secondary it last saw synchronized (labeled `grif.playgrifball.com/mssql-synchronized: "true"`; a pass whose
  question to the primary fails, with no answer, a connection error or an error, leaves the labels as the last
  answer left them for up to 5 minutes after it, then labels them not synchronized). With every
  replica up their logs are compared first, and only a replica whose log is as long as any other's in every database
  may be promoted (a label can be out of date, and SQL Server accepts a standby that was behind but didn't know it);
  among them the last primary, then one last seen synchronized. Before any of that, the primary SQL Server last
  knew: when every replica that answers names the same one and it is up, only it is promoted, as only the primary
  writes (a restarted primary reports no log position while it resolves). It
  moves the `primary` label, so the `sqlserver` Service follows. With none of those it waits for you, and its log
  prints the command: promoting a replica that may be behind would lose commits.
- **As Microsoft's Pacemaker agent does** ([mssql-server-ha](https://github.com/microsoft/mssql-server-ha), the
  supported cluster manager for an `EXTERNAL` group):
  - after a promotion every other member, the witness too, takes its copy of the group offline
    (`ALTER AVAILABILITY GROUP ... OFFLINE`) and is then set back to `SECONDARY`, which rebuilds its sessions toward
    the new primary. Left alone, a witness keeps retrying a session to the old primary every 30 seconds. When the
    controller starts it resets the witness, which holds no data, as it can't know whether a promotion went by;
  - on every pass a member that is `RESOLVING` while there is a primary (a restarted old primary) is set to
    `SECONDARY`;
  - only a replica whose copy of the group's configuration is the newest
    (`sys.availability_groups.sequence_number`, the highest any voter reports, not 0) is promoted, and only once a
    majority of the voters (the synchronous replicas and the witness) have reported theirs: a replica a failover went
    past doesn't know it was left behind, and SQL Server can accept its `FAILOVER` all the same;
  - `REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT` is kept at the agent's value: 0 with two replicas, else half of them.

  The agent's write lease (`WRITE_LEASE_VALIDITY`, renewed by the cluster manager) and its taking a primary offline
  when a configuration change has waited a minute for a majority are not done: with them the database would stop
  taking writes whenever the controller stops.
- **A sick primary.** SQL Server out of memory keeps running: it drops out and comes back, or stops answering for
  good, and nothing else restarts it. The controller deletes the pod labeled `primary` when it has dropped out three
  times within an hour (a pass in which its queries failed counts, once every half minute), the last of them under
  five minutes ago, and a secondary that isn't shutting down was last seen synchronized (if none is yet, as soon as
  one is, within those five minutes: time for it to reconnect, not long after the primary has recovered), or when it
  has stopped answering, every other replica answering, for `afterSeconds` plus 270 seconds. One that answers is left
  to promotion. At most once an hour. No rebuild runs in the pass that restarts it. For one that dropped out, the
  deletion uses the pod's own grace period (`mssql.terminationGracePeriodSeconds`), so its `preStop` can wait for
  the hand-over below and still shut SQL Server down cleanly (a shorter grace would cut the `preStop` off before its
  `SHUTDOWN`). For a silent one it gives 30 seconds: with no primary there is no hand-over, its `preStop` can't log
  in, and a server that ignores SIGTERM is killed then rather than after the full grace period. A replica whose
  promotion got no answer is restarted the same way, with 30 seconds.
- **A primary shutting down** (a drain, an update) hands over first: the controller promotes a synchronized
  secondary as soon as it sees the pod terminating, and the primary's `preStop` waits (up to half of
  `mssql.terminationGracePeriodSeconds`) until it is no longer primary before `SHUTDOWN`, also while it can't be asked
  (a server frozen when its pod is deleted may answer again in time to hand over). A replica is only Ready as
  the primary or as a synchronized secondary, so a rollout waits for each to catch up before it stops the next.
- **An old primary coming back** (its node was cut off, not down) still claims the role, with an older group
  sequence number. The controller restarts its pod; it comes back as a secondary and catches up.
- **A witness stuck on the old primary.** After an unplanned failover the witness can keep its session pointed at
  the old primary: it times out every 40 seconds and never connects to the new one, and its memory grows until SQL
  Server runs out (error 701) and stops taking logins. The controller recovers it when its pod is Running and, for two
  minutes, either of these holds:
  - the primary sees the witness disconnected with a connection error other than `-1` (`-1` means idle, not failed);
  - the witness doesn't answer the controller and the primary doesn't see it connected either.

  A witness the primary sees connected is never touched: the controller alone losing it (its own network) is not a
  witness problem. To recover it, the controller first runs `ALTER AVAILABILITY GROUP ... SET (ROLE = SECONDARY)` on
  the witness as its cluster manager. Microsoft documents that statement for distributed groups and documents no way
  to re-point a configuration-only replica, so this is only a try. If it's refused, or the witness is still stuck at
  the next attempt, the controller deletes the witness's pod with a 10-second grace period, and the StatefulSet makes it
  again.

  With no primary, a promotion may need the witness's vote. So when the controller couldn't promote and the witness
  doesn't answer on a Running pod, the same rate-limited restart applies. The witness holds no user data, and one that
  doesn't answer gives no vote anyway, so a restart can't make things worse.

  The controller makes at most one attempt every ten minutes and logs each decision. Its queries to the witness time
  out (30 seconds; the probe, 10), and the recovery runs after the handover, promotion and labels, so a hung witness
  never holds them up. It never touches the data replicas. The primary's view of the witness is the
  `mssql_ag_replica_last_connect_error` series.
- **The controller itself** tolerates an unreachable node for 10 seconds, not five minutes, so it moves fast when
  its own node is lost. None of its steps waits on a server for ever: a server frozen in the middle of a query holds
  it until it thaws (sqlcmd's own query timeout doesn't end that wait), so each query is stopped after a fixed time,
  60 seconds by default (the failover, 5 minutes), and Kubernetes API calls after 30 seconds. A query stopped there
  counts as a failed one of that server's (towards the sick-primary restart), and its answer as unknown: nothing is
  made, copied, restarted or promoted on it. After a failover that got no answer, no other replica is promoted until
  that replica's role has been read or its SQL Server has restarted; if it still has no role 5 minutes later, its pod
  is restarted once, which ends the statement. Adding a database, whose full backup reads all of it, runs beside the
  loop with a limit of its own, 6 hours, and running out of it doesn't count against the primary. The certificate is
  made only when every replica answers and none has it.

Measured on a three-node cluster with a client writing once a second through `sqlserver`: deleting the primary's
pod cost one failed write (about 2 s); a primary that stopped answering (its process frozen) about 50 s, most of it
`afterSeconds`; the frozen primary, woken, was restarted and rejoined with nothing lost. A real node loss behaves
like the frozen process. Losing the secondary stalled writes about 10 s (the session timeout), then they went on
with the witness's vote; with the secondary and the witness both frozen, the primary committed nothing until they
came back. Both replicas killed at once came back unlabeled and the controller promoted one, with no row lost.

SQL Server only takes these role changes from a session that says it is the cluster manager
(`sp_set_session_context 'external_cluster', 'yes'`), as Pacemaker's agent does; Microsoft's documentation describes
the custom-logic setup but not that call.

The cluster type is fixed when the group is made: turning `automaticFailover` on for an existing clusterless group
doesn't change it (the controller says so in its log). Make the group again: a backup of the databases, the
StatefulSet's volumes deleted, and a restore on the new primary.

**Promoting by hand with automatic failover** (when the controller waits for you): SQL Server refuses the plain
commands below on this group. Run, on the replica with the latest data:

```sh
kubectl exec grif-mssql-1 -- sh -c '/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$SA_PASSWORD" -Q "EXEC sp_set_session_context @key = N'"'"'external_cluster'"'"', @value = N'"'"'yes'"'"'; ALTER AVAILABILITY GROUP [grif] FAILOVER"'
```

It needs the witness or the other replica up (a majority). The controller then moves the labels.

**Failing over by hand** (without `automaticFailover`), from `grif-mssql-0` to `grif-mssql-1` (the commands wait
for each other; replace `ag` with `mssql.availabilityGroup.name`, `grif` by default):

```sh
SQL='/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$SA_PASSWORD" -Q'
# 1. Demote the primary. (It prints error 41104; the role changes regardless.)
kubectl exec grif-mssql-0 -- sh -c "$SQL 'ALTER AVAILABILITY GROUP [grif] SET (ROLE = SECONDARY)'"
# 2. Promote the other. Nothing is lost with synchronous commit, and the group was synchronized.
kubectl exec grif-mssql-1 -- sh -c "$SQL 'ALTER AVAILABILITY GROUP [grif] FORCE_FAILOVER_ALLOW_DATA_LOSS'"
```

The controller notices within `intervalSeconds`, moves the label, and resumes the old primary's databases.
If the primary is gone, run the second command on a surviving replica; with asynchronous commit
(`availabilityMode: ASYNCHRONOUS_COMMIT`) that can lose the last transactions, and the old primary must be
demoted (command 1) before it rejoins.

**Not covered.** A real node power-off: tested with a frozen SQL Server process instead, which behaves the same to the
others. Automatic failover is tested with two and three replicas and the witness.

### SQLite

`database.provider: sqlite` runs with no database server: the database is a file,
`database.sqlite.file` (`grif.db`), on the backend's state volume (`backend.persistence`, mounted at
`/data`). The backend applies its migrations as it starts, creating the file the first time, so
there is no migration Job and no wait for one. One process opens the file, so the chart refuses
(fails the render) unless:

- `backend.replicas` is 1 and `worker.enabled` is false;
- `backend.persistence.enabled` is true (give it room: `backend.persistence.size`);
- `migrations.enabled` is false, which also leaves out the Job's backups and logins;
- `sqlExporter.enabled` is false.

The state volume is ReadWriteOnce, and the backend's strategy is already `Recreate` while it's mounted,
so an upgrade stops the old pod before the new one opens the file. Keep the volume on a local or block
storage class: a SQLite file on network storage (NFS, an RWX volume) can be corrupted. `database.host`,
`port`, `user`, `password`, `options` and `logins` don't apply. Backups are yours to set up (see
[docs/sqlite.md](../../docs/sqlite.md)). `ci/sqlite-values.yaml` is a working example.

```yaml
database:
  provider: sqlite
migrations:
  enabled: false
backend:
  persistence:
    size: 2Gi
```

## Migrations

One Job changes the schema; nothing else does (`migrations`, on by default; the app's own
`ApplyMigrations` and `CreateDatabase` stay off). The same pattern as GitLab's chart: one migrator,
and app pods that wait for it. On every install and upgrade the Job:

1. waits for the database to accept connections and be online, saying what it's waiting for at once and then every 5
   minutes (`kubectl logs job/<name> -c wait-for-database`). While the server is only unreachable or still starting -
   its pod not scheduled yet (waiting for room on a node, say), its Service with no endpoints, recovering after a
   restart, SQL Server in script upgrade mode after an image update - it waits as long as
   `migrations.activeDeadlineSeconds` (24 hours by default) leaves the steps after it `migrations.workSeconds` (30
   minutes) and 5 minutes to spare, rather than failing a Job that isn't retried. An error waiting can't cure (a wrong
   password, a certificate refused, a SUSPECT database, an external `database.host` that doesn't resolve, an error it
   doesn't recognize) fails it once it has lasted `migrations.databaseWaitSeconds` (5 minutes) in a row. Either way it
   gives up by itself, saying why, before the pod's deadline;
2. compares the image's `/app/migrations.txt` with the database's `__EFMigrationsHistory`;
3. on a first deploy (no database yet, or one with no tables), restores the newest backup from a
   folder if `migrations.restore` is on, or copies another database into it, from either server, if
   `migrations.convert` is (below);
4. if the database exists and lacks some, backs it up (`migrations.backup`) - SQL Server writes the
   file, so the folder is on its side; PostgreSQL's is written by `pg_dump` in the step;
5. runs your own steps (`migrations.extraInitContainers`);
6. applies the pending migrations with the image's bundle (`/app/efbundle`), creating the database if
   it's missing.

PostgreSQL uses the image's `/app/postgres/efbundle` and `/app/postgres/migrations.txt`.

The steps after the wait (2 to 6, but your own `extraInitContainers`) have `migrations.workSeconds` together, from
when the database answers: a step still running then (a restore or migration that hangs on a lock, say) is stopped,
saying so, and the Job fails, its pod and log kept. A step that fails fails the Job at once; it isn't retried. A pod
stopped by a disruption (a node drained, the pod preempted or evicted) doesn't count as a failure: the Job starts a
new pod, up to `migrations.disruptionRetries` (3) times, which waits and checks again, so a step cut short is done
again from the start (each migration is applied in a transaction, PostgreSQL's restore is all or nothing, and SQL
Server's cut short leaves the database RESTORING, which the new pod reports and fails on). Each replacement that still
finds migrations pending writes another backup first. `migrations.activeDeadlineSeconds` is each pod's deadline,
counted from when it starts on its node (not while it waits to be scheduled), so a replaced pod has its whole wait
and all of `workSeconds` again; the Job has no deadline of its own, so a pod that can't be scheduled waits, Pending,
until someone looks. A `workSeconds` left unset (`helm upgrade --reuse-values` from a chart without it) is refused at
render time: set it, or use `--reset-then-reuse-values`.

With nothing pending, steps 4 to 6 do nothing. Backend pods have two init containers that only wait:
they start the app as soon as the database has every migration in their image, and say what they're
waiting for until then (`kubectl logs <pod> -c wait-for-migrations`). They never change the schema, so
a deploy that skips the Job leaves the backend waiting rather than migrating without a backup.

**Argo CD.** The Job is a normal resource, not a hook, in sync wave -1: after the chart's Secret and the
network policies (-3) and the database server and backup volume (-2), before the app (0). The backend
changes only once the Job has succeeded; if it fails, the sync stops and the running backend is left as
it was. The same holds on a first sync, where the Job creates the database once the server is up. With
`mssql.availabilityGroup`, the group's controller (and the witness) are in the replicas' wave (-2), not after it:
the replicas turn ready only once the controller has formed the group, and Argo CD waits for a wave to be healthy
before applying the next. A replica that can't turn ready (its node down, or a secondary still seeding) also holds
every later sync at that wave until it does.

While the Job waits for the database, the sync operation stays running at wave -1 (the Job is Progressing), for up
to `migrations.activeDeadlineSeconds` per pod (and longer while a pod waits to be scheduled). Argo CD starts no other
sync while one runs, automated ones included: a newer revision is synced only once the Job has finished, or once the
sync is terminated by hand (`argocd app terminate-op`, or Terminate in the UI), unless the controller's own
`controller.sync.timeout.seconds` (off by default) ends it first. Terminating the sync leaves the Job running, and the
next sync of a changed spec makes a new Job beside it.
With pruning on, that sync removes the waiting one. With pruning off, delete the waiting Job yourself after
terminating the sync (`kubectl delete job <name>`): otherwise both run once the database comes up, the old one with
the old image and settings, and may restore, back up or migrate at the same time. A step that fails once the
database answers still fails the Job at once, and the sync with it.

**Helm.** Waves don't apply: the Job and the new backend start together, and the backend waits.

**Re-running.** A Job can't be changed once created, so its name carries a hash of its spec and the
release revision: every `helm upgrade` makes a new Job and removes the previous one. Argo CD renders
the same revision every time, so the same spec keeps the same Job; delete it and Argo recreates it
(after restoring a backup, say). A failed Job isn't retried (`migrations.backoffLimit`;
only disruptions are, `migrations.disruptionRetries`): fix the cause, delete it, sync again.

Every step runs in the backend image being deployed, which carries the bundles, their migration lists,
sqlcmd (Microsoft's go-sqlcmd) and PostgreSQL's client tools (`psql`, `pg_dump`, `pg_restore`), so there
is no other image to pull. The password reaches sqlcmd as `SQLCMDPASSWORD` and libpq as `PGPASSWORD`,
never on a command line. The chart needs a backend image built with sqlcmd (from this chart's first
version on), and for PostgreSQL one with its bundle and client.

Each step's script can be replaced (`migrations.scripts`); `extraEnv`, annotations,
labels, security contexts, scheduling and resources are values. `migrations.enabled: false` leaves
migrating to the app (`ApplyMigrations`, `CreateDatabase`), without backups.

**PostgreSQL's backups** are written by the chart's pods, not the server: `pg_dump -Fc` to
`<database>_<date>_<time>.dump`, read back with `pg_restore --list` before it takes its name. They go to
`migrations.backup.volume` (a claim from a storage class, an NFS export as `<namespace>-pg-nfs-pv`, or an
existing claim), mounted at `/backup` by the Job's backup step and the CronJobs below, in
`/backup/<namespace>` unless `migrations.backup.directory` says otherwise. The pods write as the backend
image's user (1654) with that fsGroup, which makes a provisioned volume writable; an NFS export has to
let that user write. An external PostgreSQL needs nothing more: the backups never touch its disk.

**Scheduled backups.** The Job backs up only when a migration is pending, so a database whose schema
rarely changes is rarely backed up. `migrations.backup.scheduled.enabled` adds a nightly CronJob
(`schedule`, default `0 3 * * *`) that writes a backup to the same folder under the same
`<database>_<date>_<time>` names, then verifies it - SQL Server's copy-only and checksummed
(`RESTORE VERIFYONLY`), PostgreSQL's with `pg_restore --list`; retention below covers these too. A
database that doesn't exist yet is skipped. With SQL Server, like retention, it mounts nothing. Either CronJob
can be paused with `suspend: true` (`migrations.backup.scheduled.suspend`, `migrations.backup.retention.suspend`):
it stays, runnable by hand with `kubectl create job --from=cronjob/grif-backup` (or `grif-backup-retention`).
Every CronJob's schedule (these, and the log backups below) is in `migrations.backup.timeZone`, an IANA name such as `Etc/UTC`
set as the CronJob's `spec.timeZone`. Empty, the default, sets none: schedules then follow the kube-controller-manager's
local time zone, which isn't necessarily UTC. The schema refuses a value not shaped like a zone name (an offset
such as `UTC+1`: use `Etc/GMT-1`), but not a misspelt one, which the API server rejects at apply, failing the sync.

**Log backups and the recovery model** (SQL Server). With the chart's own SQL Server, the Job sets the
database's recovery model on every deploy; an external server's is left to its owner. SIMPLE by default, where SQL Server truncates the log itself and a restore goes back to a full
backup. `migrations.backup.log.enabled` makes it FULL and adds a CronJob, `grif-backup-log` (`schedule`,
default every 15 minutes from :05, off the hour the nightly backup takes), that writes `<database>_log_<date>_<time>.trn` to the same folder, checksummed
and verified, so a restore can stop at any point between them: the newest full backup (the nightly
copy-only one included), then every `.trn` after it in order. With no full backup to start the log chain
from (a new database, or one just switched from SIMPLE), it writes one first. Against an external server
the database must be FULL already; the CronJob fails saying so otherwise. FULL without log backups
would grow the log until its disk fills. Not with `onDemand`'s database, which it would keep awake.
Retention deletes a `.trn` once it ended before the oldest full backup kept began; it's required, as are
`migrations.enabled` and `migrations.backup.enabled` (the render fails without them).

**Old backups.** Each migration leaves a backup, and nothing deletes them unless
`migrations.backup.retention.enabled`: a nightly CronJob that deletes old ones, keeping the newest
`keepLast` and any younger than `keepDays`; anything else in the folder is never touched. `onePerDay: true`
also deletes any that isn't the newest of its day, at any age (the newest `keepLast` still stay): for a test database
that migrates many times a day, where a later backup that day replaces an earlier pre-migration one. A day is the date
of the file's write time for SQL Server, and the date in the name for PostgreSQL. SQL Server deletes its own: only backups it recorded writing (its msdb history) named `<database>_*.bak` in the
backup folder, with `xp_delete_file`, which only deletes SQL Server backups. It mounts no volume, so it
works the same against an external SQL Server. PostgreSQL's mounts the backup volume and considers only
`pg_dump` archives named `<database>_YYYYMMDD_HHMMSS.dump`, ranked and aged by the date and time in
their name; it doesn't connect to the database.

**Restore** (`migrations.restore.enabled`, off by default). On a release's first deploy - its database
doesn't exist yet, or exists with no tables (made beforehand, as a managed server's often is) - the Job
restores the newest backup from a folder, then migrates it: a preview or a test environment starting
from another's data. Later deploys find the database and keep it. Only the chart's own names count
(`<database>_YYYYMMDD_HHMMSS.bak` or `.dump`, newest by name); hand-named files in the folder are
ignored, and finding none fails the Job. The restored database isn't backed up again. An empty database
made beforehand is restored over (SQL Server, `REPLACE`) or into, in one transaction (PostgreSQL), so
a failure leaves it empty for the next run.

- SQL Server reads the file itself, so the folder (`directory`, default `/var/opt/mssql/restore`) is on
  its side: mount one with `mssql.extraVolumes` and `extraVolumeMounts`, or point at its own backup
  folder. Each of the backup's files goes to this server's default data or log folder; a restore that
  fails part way is dropped, so the next run tries again. With logins on, the restored database's
  `grif_app` user is mapped to this server's login.
- PostgreSQL's folder is on `migrations.restore.volume` (any pod volume source: an NFS export, another
  claim), which the restore step mounts read-only at `/restore` (`directory`, default `/restore`). The
  dump is restored with `pg_restore --no-owner --no-privileges` into a new database under a temporary
  name, renamed once complete; the login sync grants the app's rights afterwards. The row history comes
  with it, and its triggers after the data, so restoring adds none; they then run as this administrator,
  who owns everything restored.

```yaml
migrations:
  restore:
    enabled: true
    directory: /restore/grif-test
    volume:
      nfs: { server: nas.example, path: /pg-backups, readOnly: true }
```

**Preview reset** (previews only: `backend.config.Preview.Enabled: true`, the app's preview mode, which
is off by default and never on in a real environment; no other value turns it on). A preview keeps its
database across a PR's pushes, so when the PR regenerates or renames a migration of its own, the
database still has the old ID applied and the new one fails, making what is already there. With the
preview mode on, the Job has a `preview-reset` step after `check-pending` that compares three lists:

- the database's applied migrations (`__EFMigrationsHistory`) and the image's (`/app/migrations.txt`);
- master's migrations when the image was built, now and every one master has ever had, which CI writes
  into the image at `/app/master-migrations` (`.github/scripts/master-migrations.sh`, from the
  `origin/master` of the full clone it builds from: the tree for "now", every migration file a commit
  on master's first-parent line added for "ever", so a migration a PR regenerated before it merged was
  never master's).
- the contents the database's migrations were applied from (a preview-only table,
  `__PreviewMigrationContents`, which the `migrate` step fills after each migrate) and the image's
  (`/app/migration-hashes.txt`, a SHA-256 of each migration's `.cs` and `.Designer.cs`). A migration
  of the PR's own applied from other content - edited in place under the same ID - counts as one the
  image lacks: migrate would never apply it again, and the database would keep its old schema. A
  master migration's content never resets the database by itself, and an image or database without
  the contents (from before this check) is compared by ID alone.

| The database has, of migrations the image lacks | The Job |
| --- | --- |
| none | migrates as usual |
| only ones master never had, and the image has all of master's | drops the database; restore (or convert) then fills it as on a first deploy, and it's migrated |
| any master has or had | fails, naming them: the PR is behind master, merge master into it |
| only the PR's own, but the image lacks some of master's | fails: a reset would restore a backup with master's newer migrations, merge master into the PR |
| some, and the image has no master lists (built without CI) | fails, saying to reset by hand |

After a reset with restore or convert on, a `preview-recheck` step fails the Job if what was restored
has migrations the image lacks (master moved on since the image was built). The database is never
touched in the failing cases; the failed Job's log says why (`kubectl logs job/<name> -c preview-reset`).

**Convert** (`migrations.convert.enabled`, off by default; not with restore). On a release's first
deploy, the Job copies another GrifballWebApp database into the new one instead: how an environment
moves between SQL Server and PostgreSQL (either way round, or the same kind). The image's converter
(`/app/convert`) creates the database (or takes an empty one made beforehand) with the image's
migrations and copies every table's rows in one transaction, row history included with each version's
times, then reads every table back and compares it with the source before it commits; if anything
fails, the database is dropped again (or, if it was there already, its migrations are undone, leaving
it with no tables), and the Job fails. The source is only read and must have exactly the image's
migrations (deploy the image to it first). On PostgreSQL it's read in one snapshot, on SQL Server too
if it allows snapshot isolation; otherwise keep it from being written to while the Job runs. Its
connection string (ADO.NET, as the app takes it) comes from a Secret; the Job reaches it through
`networkPolicy.migrations.extraEgress`, and the source has to admit the Job's pods
(`app: grif-migrate`) in return.

```yaml
database:
  provider: postgres
migrations:
  convert:
    enabled: true
    source:
      provider: SqlServer
      connectionString: { secretName: grif-old-database, key: connection-string }
networkPolicy:
  migrations:
    extraEgress:
      - to: [{ namespaceSelector: { matchLabels: { kubernetes.io/metadata.name: grif-test } },
               podSelector: { matchLabels: { app: grif-mssql } } }]
        ports: [{ protocol: TCP, port: 1433 }]
```

To move an environment: deploy a release on the new server with convert on (in another namespace),
check it, point the hosts at it, then remove the old one. The converted database isn't backed up by
the Job; the source is still there.

The Job, the CronJobs and the backend run as the backend image's non-root user (1654), checked by
Kubernetes (`runAsNonRoot`); SQL Server runs as its own (10001), PostgreSQL as its own (70). Only the
database servers' permission-fixing init containers and the frontend's server (on port 80) run as root.

## Scaling out

By default the backend is one pod doing everything (`App:Role` unset, i.e. `all`), and that stays the
recommended setup until one pod isn't enough. Several pods need Halo Infinite in Gateway mode
(`backend.halo.mode: Gateway`, the default): the Halo gateway holds the Halo tokens. In Direct mode the
app's own tokens are files in one pod's working directory, so the chart refuses `worker.enabled` with
`backend.halo.mode: Direct`, and the backend refuses to start as `App:Role` `api`, `worker` or `discord` in Direct
mode. To run several:

```yaml
backend:
  replicas: 3              # the API pods (App:Role api), rolling
  halo:
    mode: Gateway          # required (the default)
  persistence:
    enabled: false         # Gateway mode keeps nothing on the state volume
worker:
  enabled: true            # grif-worker (App:Role worker) and grif-discord (App:Role discord), 1 pod
  replicas: 2              # the workers: any number (Quartz is clustered)
redis:
  enabled: true            # the SignalR backplane; or external.connectionString
ingressRoute:
  enabled: true            # required with backend.replicas above 1: the sticky hubs route (below)
  host: grifball.example
networkPolicy:
  frontend:
    from:                  # required with the IngressRoute's direct routes: the ingress controller only
      - namespaceSelector: { matchLabels: { kubernetes.io/metadata.name: traefik } }
```

- **grif-worker** runs the jobs (Quartz, clustered on the database: each firing runs on one worker, a job
  never runs twice at once, and the Halo pulls and the database backups stay one at a time across the
  workers; a dead worker's runs are cleared, not run again: a recurring job runs at its next firing, an
  on-demand one is started again) and the background services that claim their work in the
  database (the outbox, the historical import). `worker.replicas` of them, `Recreate` unless
  `worker.strategy` says otherwise (see the upgrade note below). A second worker keeps the jobs running
  through a worker's restart; one carries Grif's load. It answers only its health endpoints and, to the
  backend, the Database Backup page's file its backup job made (fetched from that worker, by its pod address).
- **grif-discord** runs what must run once: the Discord gateway (commands, buttons, messages; two bots
  logged in would each handle every event) and the XUID lookups (in one process, so no two pods look up
  the same gamertag; their Halo calls take the same shared turns as the pulls). Always one pod, Recreate.
  It answers only its health endpoints, gets no Service, and its NetworkPolicy has the backend's egress
  (the Halo gateway included) and no ingress. `networkPolicy.discord.extraIngress` / `extraEgress` add
  to it; each left unset is the workers' (`networkPolicy.worker.*`), so rules added for the gateway
  when it ran on grif-worker carry over. Its resources are the workers' unless
  `worker.discord.resources` sets them. `worker.discord.enabled: false` (with `worker.enabled`) leaves it out, for
  an environment that must never act as the bot (a copy of another environment's data): nothing then logs in to
  Discord's gateway, and the XUID lookups pause. That alone doesn't stop the API and the workers from calling
  Discord's REST API (the outbox, the jobs): `Discord:Token` **must** be a placeholder, a token's shape with a made-up
  bot ID (they need one to start; with it every call fails), and set `Discord:DisableGlobally: true`. A real token
  there still posts as the bot.
- **grif-backend** then serves the API and the SignalR hub: no Discord gateway (it sends Discord
  messages over REST) and no background services. More than one replica without the worker is refused,
  and so is more than one without `ingressRoute.enabled` and `ingressRoute.hubs.enabled`: SignalR
  negotiates again, and its connection, or every poll, must reach the pod that negotiated it, which only
  the sticky hubs route guarantees.
- **redis** joins the pods' SignalR hubs, so a change made on one pod, or a draft pick made in Discord
  (on grif-discord), reaches every browser connected to another. `worker.enabled` requires it; it
  doesn't replace the sticky hubs route above, it only carries a message between pods once each browser
  is already stuck to one. The chart's own is a small Valkey that stores nothing;
  `redis.external.connectionString` names a Secret holding a StackExchange.Redis connection string
  instead (allow it with `networkPolicy.redis`), and `redis.channelPrefix` lets environments share one
  server.
- **The state volume** (`backend.persistence`) holds only Direct mode's tokens, so in Gateway mode it can
  be disabled; with `worker.enabled` it's mounted in grif-discord if left on (the workers get an emptyDir). Without the volume the
  backend rolls instead of being recreated (`backend.strategy` empty).

The migrations Job is the same either way; every pod waits for it.

**Upgrading a scaled-out release from a chart before grif-discord:** the old grif-worker still runs the
Discord gateway. Its Deployment is `Recreate` by default, so the old worker stops before the new ones start;
if you set `worker.strategy` to `RollingUpdate`, scale `grif-worker` to 0 first (`kubectl scale
deployment/grif-worker --replicas=0`), or the old worker stays logged in beside grif-discord until the new
workers are Ready (every command and button handled twice) and can take a job its image doesn't know.
Once every environment runs this chart, `worker.strategy: { type: RollingUpdate }` keeps the jobs running
through a deploy. Check that any `networkPolicy.worker` rules meant for the Discord gateway still apply to
grif-discord (they do unless `networkPolicy.discord` sets its own).

## Chat model (Ollama)

The site's chat (`/chat`) and the Discord bot's answer with an [Ollama](https://ollama.com) model. The backend, the
workers and grif-discord get its server (`Ollama:Url`) and model (`Ollama:Model`, `ollama.model`, default
`llama3.1:latest`) from one of the two below. `ollama.think` (`Ollama:Think`) says whether the model thinks before it
answers (`true`, `false`, `low`, `medium`, `high`; empty, the default: the model's own, which for a thinking model is
yes). A model listed in `Chat:Models` may set its own `Think`. An Ollama model is given short instructions, which a
small one follows (`Ollama:ShortInstructions`, default `true`; a listed model's own `ShortInstructions`).


- **The chart's own** (`ollama.enabled`): a Deployment (`grif-ollama`, Recreate) and its Service, the image pinned by
  digest (Renovate updates it), running as user 1000 with a read-only root filesystem. Its models are on a
  PersistentVolumeClaim (`ollama.persistence`, 20Gi; or `existingClaim`). An init container, `pull-model`, pulls
  `ollama.model` onto it unless it is there already (`ollama show`), so a restart downloads nothing and a model
  change pulls only the new one. The pull has `ollama.pull.timeoutSeconds` (30 minutes by default) for the local
  server's start and the download together; past it the init container fails, and Kubernetes retries it, instead of
  the pod sitting in Init. Raise it for a bigger model. A model on a volume already: `ollama.pull.enabled` `false`
  with `persistence.existingClaim` (required then), the model under `models/` on it (an Ollama home's layout). The
  init container, `check-model`, then only checks it is there, failing the pod if it isn't, and the server's
  NetworkPolicy allows only DNS out. `ollama.env` sets the server's `OLLAMA_*` settings: by default one model loaded,
  one reply at a time, kept in memory for an hour. `ollama.resources` defaults to 6Gi requested and 10Gi at most, with 2 CPUs requested and 4 at most,
  for llama3.1 8B on the CPU; the init container gets the same. `nodeSelector`, `tolerations` and `affinity` place it.
- **On a GPU** (`ollama.gpu.enabled`): the server, not the pull, also requests `ollama.gpu.resources`, the GPU
  resource the cluster's device plugin offers (`squat.ai/dri: 1`, `amd.com/gpu: 1`, `nvidia.com/gpu: 1`; required), with
  `ollama.gpu.supplementalGroups` (the device's group, so user 1000 can open it) and `ollama.gpu.env`. The image's
  Vulkan backend uses the GPU by itself once the container can open its render device; AMD's ROCm needs
  `ollama.image.tag` `rocm` and `/dev/kfd` as well.
- **An existing server** (`ollama.external.url`, e.g. `http://ollama.ai-tools.svc:11434/`). Allow it with
  `networkPolicy.ollama` (`to`, and `port` when its pods' port isn't the URL's).

Not both. With neither, the pods get no `Ollama:Url`, and both chats answer that the chat is unavailable.

**Claude** (`backend.secretConfig` `Anthropic:ApiKey`, from a Secret): with a key, the chats also offer Claude Haiku to
anyone signed in (a site user, or a Discord account linked to a real site account, gamertag or not, not a historical
import's placeholder), before the Ollama model (so Haiku is a signed-in caller's default); Sonnet and Opus stay for
sysadmins to pick instead. Signed out (on the site, or in Discord with no such account), only Ollama. A user picks a
model on the chat page, and their choice holds in their Discord DMs too; a Discord channel always uses the first model
anyone open to their own sign-in state may use (Haiku for a linked real account, Ollama otherwise; never Sonnet or Opus
there, and no choice read). Each paid reply, in a channel and a DM included, is charged to the signed-in asker's own account: each
user's spend on Claude is counted a month and stopped at `Chat:MonthlyLimit` (`backend.config`, 10 US dollars by
default); replies started at the same moment in different pods (backend replicas, the Discord bot) can each spend what
is left, so the limit can be overshot by at most one reply a pod (ten model calls of at most 16,000 output tokens each). `Chat:Models` (`backend.config`) replaces the list: each model's `Id`, `Name`, `Provider` (`Ollama` or
`Anthropic`), `Model`, `Roles` (none: anyone) and `SignedIn` (also narrows it to anyone signed in, whatever their roles) and `Price` (US dollars per million tokens: `Input`, `Output`, `CacheWrite`,
`CacheRead`; none: free), `MaxOutputTokens` and `EveryTool` (every tool the caller's roles allow, staff's only in private, rather than the chat's short list; the Claude defaults have it), in order. The backend's HTTPS egress (`networkPolicy.backend.httpsTo`) already reaches
Anthropic's API.
For a cap across every environment together, give the key a workspace of its own in Anthropic's console with a monthly
spend limit: once Anthropic refuses for it, the chats say the paid models have used this month's budget (not that they
couldn't answer) until it resets.

## Metrics

`sqlExporter.enabled` runs [sql_exporter](https://github.com/burningalchemist/sql_exporter) against the database (the
chart's or an external one), with the provider's collector: for SQL Server connections, deadlocks,
errors, page life expectancy, batch requests, IO stalls, memory (`mssql_standard`, sql_exporter's own
example, checked against upstream in CI, with one change: database names kept whole, or the
database id when `DB_NAME` returns NULL, so alike names can't give duplicate series and fail the scrape), writes and write stalls per
server, database and file type (`mssql_io_writes`) and reads, read stalls and bytes read per server,
database and file type (`mssql_io_reads`; the server label keeps an availability-group failover from
joining two replicas' counters into one series; stall divided by reads is the read latency, which unlike the total stall doesn't
grow with how much is read) and availability group health (`mssql_availability_group`, below); for PostgreSQL connections by state, database sizes, commits and
rollbacks, cache hits and reads, deadlocks, conflicts, temporary bytes, locks by mode and the oldest
open transaction (`pg_standard`). The login
defaults to the monitoring login (`database.logins`), else `database`'s; one only needs `VIEW SERVER
STATE` and `VIEW ANY DEFINITION` on SQL Server, `pg_monitor` on PostgreSQL (`sqlExporter.user`,
`password`). PostgreSQL is read over pgx from its `postgres` database, `sslmode=prefer` unless
`dsnOptions` says otherwise. `sqlExporter.serviceMonitor` adds a
Prometheus Operator ServiceMonitor; `extraCollectorFiles` and `collectors` add queries of your own (a file or `collector_name` the same as a
built-in collector's fails the render).

**Memory.** `mssql_memory` reports the engine's memory target and committed memory, and how many out-of-memory
failures it logged in the last 10 minutes (`mssql_out_of_memory_recent`). It also reports what each
SQL Server memory clerk and cache holds, and the process and system numbers it sizes its target from, to show where a
shrinking target went.

**Availability groups.** `mssql_availability_group` reads `sys.dm_hadr_availability_replica_states`,
`sys.availability_replicas`, `sys.availability_groups` and `sys.dm_hadr_database_replica_states`. Every series is
labeled `server` (the instance scraped), `ag`, `replica` and `availability_mode` (`SYNCHRONOUS_COMMIT`,
`ASYNCHRONOUS_COMMIT` or `CONFIGURATION_ONLY`), and the database series `db` too:

| Metric | Value |
| --- | --- |
| `mssql_ag_replica_role` | 0 resolving, 1 primary, 2 secondary, the witness included (no sample while a remote replica's role is unknown) |
| `mssql_ag_replica_connected` | 1 connected, 0 disconnected |
| `mssql_ag_replica_synchronization_health` | 0 not healthy, 1 partially healthy, 2 healthy |
| `mssql_ag_replica_last_connect_error` | the replica connection's last error number (`last_connect_error_number`): `-1` is an idle connection, not a failure (over 60 seconds with nothing to send, which the witness, a configuration-only replica, can be: it then reads disconnected, with `-1`); any other number is a real failure (certificate, login, network); no sample while there is none (NULL) |
| `mssql_ag_database_synchronization_state` | 0 not synchronizing, 1 synchronizing, 2 synchronized, 3 reverting, 4 initializing |
| `mssql_ag_database_log_send_queue_bytes` | log not yet sent to the secondary (tens of KB even when idle and synchronized) |
| `mssql_ag_database_redo_queue_bytes` | log the secondary received and hasn't redone |
| `mssql_ag_database_secondary_lag_seconds` | how far the secondary is behind (`secondary_lag_seconds`) |
| `mssql_ag_database_commit_lag_seconds` | the primary's last commit time minus the secondary's: what a failover now would lose |

A server without HADR (`SERVERPROPERTY('IsHadrEnabled')` 0, any standalone one) returns no rows, so it is on by
default. A configuration-only replica (the [witness](#automatic-failover)) has role and connection series only: it
holds no databases, so no database series and no synchronization health. With `mssql.availabilityGroup` the exporter
connects to the `sqlserver` Service, which selects the primary: the primary sees every replica, so one scrape covers
the group, and the exporter follows a failover with the Service. A secondary sees only itself, so a scrape with no
replica in role 1 means the exporter didn't reach a primary (none, or the Service hasn't followed yet). After a
failover the series come from the new primary, with its `server` label; a replica's new `availability_mode` starts new
series too. Needs SQL Server 2016 or later: an older server fails every scrape of it, so leave it out of
`sqlExporter.collectors` there. CI runs the
queries against a standalone server and a group with a witness (`tests/mssql-ag-collector/run.sh`).

<a id="the-controllers-metrics"></a>**The availability group controller.** sql_exporter shows the group; what the
[controller](#sql-server-availability-group) does about it (whether it is stuck, how often its queries time out, why it
promoted or restarted something) is `mssql.availabilityGroup.controller.metrics.enabled` (off by default, as
`sqlExporter`). The controller then writes its metrics at the start and end of each pass, and a sidecar (BusyBox httpd,
`mssql.initImage`) serves them, with the queries running at that moment, at `/cgi-bin/metrics` on `metrics.port`
(9400), behind the `grif-mssql-ag-metrics` Service; `metrics.serviceMonitor` adds a ServiceMonitor, and
`networkPolicy.mssql.controllerMetricsFrom` says who may scrape it. Writing them never fails or holds up a pass (a write
that fails is counted in `metrics_write_failures` and the next has everything), and the sidecar only reads. It shares
the controller's pod, though, and a pod is ready only while every container in it runs (a native sidecar too): if the
sidecar stops, the controller goes on but its pod is unready and the `grif-mssql-ag` Deployment unavailable until
Kubernetes restarts it (crash-looping, most of the time), unhealthy to anything that judges it by its ready pods. So
httpd runs under a shell that starts it again in place when it ends, and `metrics.resources` allows 64Mi (a scrape
peaks at about 5 MB, 20 at once at about 27 MB): an OOM kill stops the whole container. A pod unready with its
`metrics` container restarting (`kube_pod_container_status_restarts_total{container="metrics"}`) is this, not the
controller. Counters start again with the controller (Prometheus' `rate` and `increase` handle that). The event
counters whose labels are known at the start are written at 0 from then, as a series that first appears at 1 has no
sample before its first event, and `increase` and `rate` would never count that event:

- `queries_total`'s `no_answer` and `out_of_memory` for every step that queries SQL Server (`add_database` aside: its
  limit is hours), on each data replica; automatic failover's steps (`promote`, `lsns`, `read_synchronization`, ...)
  only with it on, and the rebuild's (`rebuild`, `group_not_ready`) only with rebuilds or maintenance on. With
  automatic failover, the witness's too, for the steps that ask it (`probe`, `endpoint`, `witness`,
  `witness_recovery`).
- `split_brains_total{action="labeled_conflict"}`.
- With automatic failover: every reason of `promotions_blocked_total`; each replica's promotions (every trigger and
  result), drops and pod deletes (`sick_primary_drops`, `sick_primary_silent`, `pending_promotion`, `old_primary`);
  the other split brains; the settled promotions; with a witness, its recoveries and `witness_stuck` pod deletes.
- With rebuilds or maintenance on: each member's `rebuilds_total` (`requested` with rebuilds, `maintenance` with
  maintenance) and its `rebuild` pod deletes.

Only the label values the settings can produce. Every name starts with `mssql_ag_controller_`:

| Metric | What it says |
| --- | --- |
| `start_time_seconds` | when the controller started |
| `pass_started_timestamp_seconds`, `pass_in_progress`, `pass_finished_timestamp_seconds` | a pass in progress that started long ago is stuck; no finish for long, the loop isn't going round |
| `query_running_since_timestamp_seconds{op, replica}` | the queries running at the scrape, since when (the oldest of each): what a stuck pass waits on |
| `pass_duration_seconds` (histogram), `pass_last_duration_seconds` | how long passes take |
| `passes_total{stage}` | passes by where they ended: `complete` (every step, rebuilds too), or the step it stopped at (`no_server_up`, `certificate`, `group`, `roles`, `split_brain`, `failover`, `no_primary`, `handover`, ..., `rebuilds`: a rebuild due left undone) |
| `queries_total{op, replica, result}`, `query_duration_seconds{op, replica}` | every query: its step (`probe`, `roles`, `certificate`, ... or the function asking: `promote`, `lsns`, `witness_recovery`, `add_database`, ...), replica, and `ok`, `sql_error`, `connection_error`, `out_of_memory` (error 701), `no_answer` (stopped at its time limit; it may still have run) or `killed` (exit 137 before it: an OOM kill in the controller) |
| `api_requests_total{method, resource, result}` | Kubernetes API calls: `ok`, `not_found` (a 404: the object isn't there, often as expected, such as the claims of replicas past `replicas`, probed every pass, or a pod already gone; `pod_deletes_total` and `group_changes_total` count such a delete as done, `ok`), `http_error` (any other error status), `failed` (no answer) |
| `primary_drops_total{pod}`, `primary_strikes` | drops of the primary counted towards a restart, and how many count now (it restarts at the `sick_strikes` setting) |
| `pod_deletes_total{pod, reason, result}` | pods it deleted: `sick_primary_drops`, `sick_primary_silent`, `old_primary` (a split brain), `pending_promotion`, `witness_stuck`, `rebuild` |
| `promotions_total{replica, trigger, result}` | failovers (`trigger` `failover` with no primary, `handover` when it stops): `promoted`, `refused` (SQL Server's error), `no_answer` (it may still happen), or SQL Server not reached, as in `queries_total`: `connection_error`, `out_of_memory`, `killed` |
| `promotions_blocked_total{reason}` | passes that wanted a promotion and made none: `no_safe_replica` (it waits for a person: the log has the command), `refused` (SQL Server refused every candidate), `failed` (one at least couldn't be asked: a connection error, out of memory, a kill), `pending_promotion`, `handover_no_synchronized` (the stopping primary has no synchronized secondary), `handover_unread` (the stopping primary couldn't say which are: the next pass asks again) |
| `pending_promotion`, `pending_promotion_since_timestamp_seconds{replica}`, `pending_promotions_settled_total{outcome}` | a promotion with no answer that may still happen (nothing else is promoted meanwhile), and how it ended |
| `no_primary_since_timestamp_seconds`, `primaries` | since when it has seen no primary (automatic failover); primaries in the last pass (more than one: split brain) |
| `split_brains_total{action}` | `labeled_conflict` (you demote one), `restarted_old`, `waiting` |
| `replica_up{replica}`, `replica_role{replica, role}`, `replica_synchronized{replica}` | the last pass's view: who answered, the role each gave, the synchronized label it set (or kept: when the primary's query failed, for up to 5 minutes after its last answer) |
| `synchronization_read_timestamp_seconds` | when the primary last said which replicas are synchronized; `time() - ` it is the labels' age |
| `witness_recoveries_total{action, result}`, `witness_stuck_since_timestamp_seconds` | the witness's recovery: `repoint` (`ok`, `refused`, or not reached as in `queries_total`) and `restart` (`ok`, `failed`) |
| `group_changes_total{action, result}`, `database_adds_running` | what it changed: certificates, the group, joins, replicas, the witness, resumes, seeding grants, databases added, claims deleted |
| `rebuilds_total{member, reason, result}` | members rebuilt (`requested`, `maintenance`) |
| `setting{setting}`, `info{ag, availability_mode, cluster_type}` | its settings (interval, time limits, switches as 1 or 0; automatic failover's own, the failover delay, the promotion's limit, the sick-primary and witness thresholds, the synchronized labels' grace, only while it is on) and the group, for alerts and dashboards |

Gauges of the last pass (`replica_*`, `primaries`) are those of the last pass that ended, and absent when it stopped
before reading them. `tests/mssql-ag-controller/run.sh` checks the file after scripted passes and steps (a stuck one,
timeouts, Kubernetes API calls, a failover, a pending promotion, a sick primary, the witness's recovery, group changes,
rebuilds), and the failure drill checks the promotion, the drops and the restart in a real group.

## Network policies

On by default (`networkPolicy.enabled`): each of the chart's pods gets a NetworkPolicy allowing only
what it needs.

| Pod | In | Out |
| --- | --- | --- |
| frontend | port 80 from anyone, or `frontend.from` (required with the IngressRoute's direct routes, `ingressRoute.hubs` and `ingressRoute.api`) | DNS, the backend, the OpenTelemetry endpoint's port (`frontend.telemetry`, `frontend.telemetryTo`) |
| backend | the frontend; with the IngressRoute's direct routes, `frontend.from` too (the ingress controller), on the backend's port | DNS, the database, HTTPS to the internet (`backend.httpsTo`: Discord, Halo in Direct mode, Google), the OpenTelemetry endpoint's port (and `frontend.telemetry.endpoint`'s with `frontend.telemetry.browser`: the browser's telemetry, passed on), the Halo gateway's port in Gateway mode (`backend.haloGatewayTo`, or the bundled gateway's pods), Redis, Ollama (the chart's, or `ollama.external.url` per `networkPolicy.ollama`), the Telemetry page's Loki, Prometheus and Tempo (`backend.telemetry.query`, `backend.telemetryQuery`) |
| worker (`worker.enabled`) | - (`worker.extraIngress`) | the backend's |
| Redis (`redis.enabled`) | backend, worker | - |
| Ollama (`ollama.enabled`) | backend, worker, grif-discord | DNS, HTTPS to pull its model (`networkPolicy.ollama.pullTo`: the internet) |
| Halo gateway (`halo-gateway.enabled`) | backend, worker (`grif-halo-gateway-ingress`); the ingress controller per its chart | per its chart: DNS, HTTPS to Microsoft, Xbox Live and Halo |
| SQL Server | backend, worker, migration Job, backup CronJobs, sql-exporter; the LoadBalancer if enabled (`mssql.loadBalancerFrom`) | DNS |
| PostgreSQL | backend, worker, migration Job, scheduled backup, sql-exporter; the LoadBalancer if enabled (`postgres.loadBalancerFrom`) | DNS |
| migration Job | - | DNS, the database; Sablier with `onDemand` and the chart's database (`onDemand.networkPolicy.sablierNamespace`) |
| backup CronJobs | - | DNS, the database (PostgreSQL's retention: DNS only, it only deletes files); Sablier as the migration Job |
| sql-exporter | its metrics port from anyone (`sqlExporter.from`) | DNS, the database |

An external database is allowed anywhere on `database.port` unless `networkPolicy.database.to` says
where. PostgreSQL's backup volume, an NFS export included, is mounted by the kubelet, so it
needs no rule. Every policy takes `extraIngress` / `extraEgress` rules; `networkPolicy.extraPolicies` adds
whole policies of your own, and `extraObjects` any other objects.

## On demand

Off by default. With `onDemand.enabled`, the release's Deployments stop (0 replicas) while nobody visits and start
again on the next visit, through [Sablier](https://sablierapp.dev) and its
[Traefik plugin](https://github.com/sablierapp/sablier-traefik-plugin). Meant for test and staging sites: while the
release is stopped, nothing in its group runs. A separate worker and Discord bot (`worker.enabled`) keep running by
default (`onDemand.exclude`).

```yaml
ingressRoute:
  enabled: true                     # required: the Middlewares go on its routes
  host: grifball-test.example
onDemand:
  enabled: true
  group: ""                         # Sablier's group; empty: the release's namespace
  sablierUrl: ""                    # empty: http://sablier.sablier.svc:10000
  sessionDuration: 30m              # how long after the last visit it keeps running
  strategy: dynamic                 # the site: a starting page that refreshes itself; or blocking
  apiStrategy: blocking             # the hubs and the API: hold each request until it's up; or dynamic
  dynamic: { displayName: Grifball, showDetails: null, theme: "", refreshFrequency: "" }
  blocking: { timeout: 2m }         # how long a blocking request waits; required while either strategy blocks
  exclude: [worker, discord]        # components kept running, out of the group (below)
  keepAliveInterval: ""             # renew the session while a hub connection stays open; empty: off
  ignoreUserAgent: []               # Go regexps: uptime checks and crawlers get a 200 and start nothing
  networkPolicy:
    sablierNamespace: sablier       # the Jobs' egress to Sablier (below); empty: its port anywhere
```

**What the chart does:**

- **Two Middlewares**, the plugin with the same group and session: `grif-on-demand` on the site's route
  (`strategy`, by default `dynamic`: Sablier's starting page, which reloads itself until the site is up) and
  `grif-on-demand-api` on the hub and API routes (`ingressRoute.hubs`, `ingressRoute.api`: `/hub`, `/api/`,
  `/signin-discord`, `/signin-xbox`), with `apiStrategy`, by default `blocking`: an API call or a hub's connection waits until the
  release is up and then goes through, so it never gets the starting page's HTML (past `blocking.timeout`, it gets
  Sablier's `504` as `application/problem+json`). With neither of those routes there is no `grif-on-demand-api`.
  Each goes after `ingressRoute.middlewares` (so those filter first) and before the backend's path rewrite. Each
  request starts the group if it's stopped and renews its session. The frontend's server-side calls to the backend
  go to the backend's Service, not through Traefik, so they don't count: only visitors keep the release running.
- **The Deployments join the group**, except the components `exclude` keeps running: grif-frontend, grif-backend,
  grif-worker, grif-discord, and the chart's SQL Server or PostgreSQL, Redis, Ollama and sql-exporter when enabled.
  Labels on the Deployment:
  `sablier.enable: "true"` and `sablier.group: <group>`, and the same as `sablierapp.dev/enable` and
  `sablierapp.dev/group` (the key form newer Sablier releases prefer on Kubernetes; older ones read only
  `sablier.*`). Sablier starts a Deployment at 1 replica; one with more (`frontend.replicas`, `backend.replicas`,
  `worker.replicas`) also gets `sablier.active.replicas`, so it starts at all of them.
- **No `replicas` on the Deployments in the group.** Sablier scales them; a count in the manifest would be set back
  by every Helm upgrade and every Argo CD sync (self-heal included), starting a stopped release. This is how the backup
  scratch server already works (`backupScratch.mode: onDemand`), and it stays out of the group: the backend starts
  and stops it.
- **The Jobs that wait for the chart's database start the group first.** With the chart's SQL Server or PostgreSQL
  (stopped with everything else), the migration Job, the scheduled backup and SQL Server's backup retention call
  Sablier's poke strategy (`/api/strategies/poke`: start the group, answer at once) and then wait for the database
  as they always do (the backups `migrations.databaseWaitSeconds`, the migration Job up to its deadline), poking
  again every minute while they wait. The migration Job then keeps a sidecar (`keep-awake`) poking every minute
  until it is done, so the group isn't stopped in the middle of a restore, backup or migration. So a deploy, or a
  nightly backup, while nobody visits starts the release for `sessionDuration` after it. A `sessionDuration` of
  under two minutes is too short for that. Their NetworkPolicies allow `sablierUrl`'s port in
  `onDemand.networkPolicy.sablierNamespace`. With an external database, or the chart's kept running (`exclude`),
  they don't call Sablier.
- **A backup is skipped when the database can't start.** If it still takes no connection after
  `migrations.databaseWaitSeconds` (no room on its node, say), the scheduled backup and SQL Server's retention log
  `Skipped` and succeed: that night has no new backup, and the next run tries again. A database that crashes at every
  start looks the same, so watch its pod for that. One that answers but fails (a wrong password, a failed backup) still
  fails them, as does Sablier not answering, and the migration Job never skips.
- **`exclude` keeps components running**, by their `app.kubernetes.io/component`: `frontend`, `backend`, `worker`,
  `discord`, `mssql`, `postgres`, `redis`, `ollama`, `sql-exporter`. They get no Sablier labels and keep their
  `replicas`. What an excluded app needs from the chart stays up with it: `backend` and `discord` keep the database,
  Redis and Ollama; `worker` the database and Redis; a database kept running keeps its `sql-exporter`. The default,
  `[worker, discord]`, keeps a separate worker and Discord bot (`worker.enabled`) running, so the bot answers and
  the jobs fire while nobody visits, and with them the database, Redis and Ollama; the site and the API still stop.
  With `worker.enabled` false the backend runs all of that and there is no grif-worker or grif-discord, so the
  default changes nothing. `exclude: []` puts every Deployment in the group.

Sablier itself needs nothing from the release's NetworkPolicies: it scales through the Kubernetes API and checks
readiness there, and the plugin runs in Traefik.

**While the release is stopped**, nothing in its group runs. With the backend running everything (`worker.enabled`
false, or `worker` and `discord` not excluded): the Discord bot is offline (commands, buttons and messages go
unanswered), the jobs don't fire (on the next start each job's misfire policy decides: most daily and hourly jobs
run once at once, the frequent ones wait for their next firing), the background services wait, and sql-exporter's metrics stop (silence or
adjust alerts on them). The CronJobs still run, and start the release as above. The bundled Halo gateway
(`halo-gateway.enabled`) is its own chart and keeps running.

**Sessions.** The session ends `sessionDuration` after the last request. A page left open makes no requests while it
only holds its SignalR connection, so the release can stop under it; with `apiStrategy: blocking` its reconnect
starts the release again and waits for it (with `dynamic` it would get the starting page and fail until the page is
reloaded). `keepAliveInterval` renews the session while such a connection stays open, at the price that any open
tab keeps the release running.

**What the cluster needs:**

- **Sablier** with its Kubernetes provider, at `sablierUrl` (its Helm chart names the Service `sablier-<release>`:
  `http://sablier-sablier.sablier:10000` for a release named sablier in namespace sablier). Its RBAC (from its chart
  or manifests) scales Deployments in every namespace.
- **The plugin in Traefik** (static configuration): `experimental.plugins.sablier` with `moduleName:
  github.com/sablierapp/sablier-traefik-plugin` and a `version`, and Traefik allowed to reach Sablier.
- **`allowEmptyServices: true` on Traefik's Kubernetes CRD provider** (`providers.kubernetesCRD.allowEmptyServices`).
  Otherwise Traefik drops a route whose Service has no ready pods, so a stopped release answers 404 or 503 and the
  Middleware never runs to start it.
- **For the blocking strategy:** the plugin's documentation says Kubernetes doesn't support it, but it works with
  the Kubernetes provider: Sablier holds the request until the group is ready, then the plugin passes it on.
  Sablier's `--provider.kubernetes.readiness=endpoints` (1.21 and later) makes "ready" wait until the Services
  route to the pods; without it, a request that arrives before Traefik sees the new pods gets a redirect to the same URL (`302` for a
  `GET`, `307` otherwise, which keeps the method and body) and tries again. A hub's WebSocket upgrade is held like
  any other request and then goes through (the plugin hands the connection on); a browser's WebSocket doesn't follow
  that redirect, so in that one case SignalR tries again or falls back to another transport. Traefik's entry point
  `respondingTimeouts.readTimeout` (`60s` by default in Traefik v3) can end an HTTP/1.1 request held longer than
  that; keep it above `blocking.timeout`.

**`blocking.timeout`** is `2m`: a cold start runs the whole group, so a held request waits for the database to start,
the backend's init container to see its migrations applied, and the backend to pass its startup probe (which allows
5 minutes, for pending migrations) and readiness. That takes well under 2 minutes without migrations, and a
deploy's migration Job applies them before a visit's cold start needs them. Raise it if your cold starts are slower.

**Argo CD and replicas.** Nothing to ignore: the chart renders no `replicas` for these Deployments, so neither Argo
CD's diff nor self-heal touches Sablier's count. On the first sync after turning `onDemand` on, a client-side apply
drops the old count and Kubernetes sets 1, so everything keeps running until Sablier stops it: after the first
visit's session ends, or when Sablier restarts (it stops opted-in workloads that have no session as it starts). If
something else of yours sets `replicas` (a post-renderer, a Kustomize patch), make Argo CD ignore it:

```yaml
spec:
  ignoreDifferences:
    - group: apps
      kind: Deployment
      jsonPointers: [/spec/replicas]
  syncPolicy:
    syncOptions: [RespectIgnoreDifferences=true]
```

The chart has no HorizontalPodAutoscalers or PodDisruptionBudgets, so nothing else holds a minimum above 0.

## Argo CD and Image Updater

```yaml
apiVersion: argoproj.io/v1alpha1
kind: Application
spec:
  source:
    repoURL: ghcr.io/playgrifball/charts
    chart: grifballwebapp
    targetRevision: 0.1.0
    helm:
      valueFiles: [...]
```

Image Updater can write digests back with its Helm target: `backend.image.tag` and `frontend.image.tag`
accept `tag`, `tag@sha256:...` or `sha256:...`, and `*.image.digest` takes a digest on its own.

### Test, staging and prod: the deploy tags

Each environment deploys the chart and its images together. Test deploys after every master build
(`docker-publish.yml`, once `:test` moves), staging and prod on Promote to staging / Promote to prod. Each deploy
makes a deploy commit (`.github/scripts/env-deploy.sh`): this chart at the commit the images were built from, plus
`promoted-images.yaml` naming both images by digest. It is tagged `env/<environment>/current`, which moves to each new
deploy, and for staging and prod also `env/<environment>/<UTC date>` (`.2`, `.3` for more that day), which never moves.
`env/test/current` only moves forward: a master build that finishes after a newer one leaves it alone. Deploying
images already deployed (a re-run) reuses that deploy. An Application follows the moving tag, with
`promoted-images.yaml` last so the promoted images win:

```yaml
spec:
  sources:
    - repoURL: https://github.com/PlayGrifball/GrifballWebApp.git
      path: charts/grifballwebapp
      targetRevision: env/prod/current
      helm:
        valueFiles: [..., promoted-images.yaml]
```

The `env/staging/<date>` and `env/prod/<date>` tags are the history: what the environment ran, and from when. The
`:test`, `:staging` and `:prod` image tags still move as before, for anyone who pulls them; the deploy names the images
by digest. Previews run the newest test chart (`env/test/current`) with their pull request's images, so the chart needs no other updates.

## Developing

```sh
helm dependency build charts/grifballwebapp     # the halo-gateway subchart (Chart.lock); every render needs it
helm lint charts/grifballwebapp --strict -f charts/grifballwebapp/ci/full-values.yaml
helm plugin install https://github.com/helm-unittest/helm-unittest   # once; add --verify=false on Helm 4
helm unittest charts/grifballwebapp
```

No version bump needed: master publishes every change as a new patch version. Bump the major or minor
in `Chart.yaml` for changes that need it.

`e2e/run.sh bundled|external|postgres|minimal|scaleout` runs the chart on a real cluster (the workflow uses k3s in
Docker, with app images built from the checkout): the header of the script lists what it checks.

**Backup scratch server** (`backupScratch.enabled`, off by default). The Database Backup page's native backup
of the kind of server the app doesn't run on (a `pg_dump` archive while it runs SQL Server, a `.bak` on
PostgreSQL) is made on a scratch server of that kind: the backend copies the database into a temporary
database there with the converter, backs it up, streams it and drops it. The scratch server keeps nothing
(an `emptyDir`, `backupScratch.sizeLimit`), takes connections from the backend only and makes none, and has its
own administrator password (`backupScratch.password`, default key `BACKUP_SCRATCH_PASSWORD` in `secret.name`),
so the backend still holds none for the app's database. Its kind is the other one than the app's
(`backupScratch.provider` to choose); SQL Server needs `mssql.acceptEula`.
`backupScratch.mode` is `onDemand` by default: the scratch server is stopped (0 replicas) until a backup needs
it, and the backend starts it, waits for it, and stops it again when the backup is done. A starting worker
also queues a stop, in the backups' execution group, which runs once no backup is using the server: so one left
running by a worker that died or was rolled mid-backup is stopped too. The backend then runs as the `grif-backend` ServiceAccount, whose Role can only read the
`grif-backup-scratch` Deployment and patch its scale (not its spec), and reaches the Kubernetes API on 443 and
6443 (`networkPolicy.backend.apiServerTo` to narrow it). The Deployment has no `replicas` field, so Argo CD and
Helm leave the count to the backend. SQL Server takes up to a minute to start, which a `.bak` made on it waits
for. `alwaysOn` keeps it running, with no Kubernetes access for the backend.
