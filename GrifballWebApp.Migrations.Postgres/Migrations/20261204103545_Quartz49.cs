using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261204103545_Quartz49 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Quartz.NET's job store from v4.6.2 (AddQuartz, its database/tables script) to v4.9.2: Quartz's own
        // database/migrations scripts for postgres since 4.6, as they are, in order (4.7, then 4.9's). Quartz checks its
        // tables' columns at startup. Each adds a nullable column, a table or an index (and only if it isn't there), so
        // the rows already there stay valid.
        migrationBuilder.Sql("""
            -- database/migrations/4.7/add_trigger_fixed_delay_postgres.sql
            --
            -- Quartz.NET schema migration -- add the trigger fixed-delay column
            --
            -- Introduced in Quartz.NET 4.7.0 (#4140)
            --
            -- PostgreSQL only. Run the file matching your database; the other dialects live
            -- alongside this one in the same folder.
            --
            -- STATUS
            --   4.7  REQUIRED. A 4.7 node reads and writes this column on every trigger it stores,
            --        and its firing rounds read it, so it refuses to start against a database
            --        without it.
            --
            --        Safe to run while 4.6 nodes are still up: the column is nullable with no default,
            --        so every existing row is already valid, and a 4.6 node never names it. What a
            --        4.6 node cannot do is measure from completion -- it fires such a trigger at a
            --        fixed rate, beside a running firing of it -- so migrate, roll every node, and only
            --        then make a trigger measure from completion.
            --
            --   4.1  Run ../4.2/add_continuations_postgres.sql first on a database created by
            --        4.0 or 4.1, and every later required migration.
            --
            --   3.x  Not applicable. Upgrading from 3.x means running
            --        ../4.0/schema_30_to_40_upgrade_postgres.sql and every later migration first;
            --        this file is what 4.7 adds on top of them.
            --
            -- FIXED_DELAY says a simple trigger measures its interval from the previous run's
            -- completion rather than from its scheduled time. NULL is a fixed rate, which is what
            -- every row a node older than 4.7 writes reads as. A 4.6 node that updates a row
            -- leaves the column as it found it, because it never names it.
            --
            -- No index is added. Acquisition reads it as a residual beside NEXT_FIRE_TIME, and
            -- nothing searches on it.
            --
            -- Replace 'QRTZ_' with your configured table prefix if different.
            -- Every statement checks first, so this script is safe to run more than once.
            --
            -- !! FIRST RUN IN TEST ENVIRONMENT AGAINST A COPY OF YOUR PRODUCTION DATABASE !!
            --

            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'qrtz_triggers' AND column_name = 'fixed_delay') THEN
                ALTER TABLE qrtz_triggers ADD COLUMN fixed_delay bool null;
              END IF;
            END $$;

            -- database/migrations/4.9/add_execution_due_delay_origin_postgres.sql
            --
            -- Quartz.NET schema migration -- add the execution due time, start delay, origin and exception type columns
            --
            -- Introduced in Quartz.NET 4.9.0 (#4333)
            --
            -- PostgreSQL only. Run the file matching your database; the other dialects live
            -- alongside this one in the same folder.
            --
            -- STATUS
            --   4.9  OPTIONAL, and only for a database that has QRTZ_EXECUTION_HISTORY -- one that
            --        ran ../4.2/add_execution_history_postgres.sql or was created by 4.2 or later.
            --        A store configured with UsePersistentStore(s => s.UseExecutionHistory()) writes
            --        these columns with every history row, so it refuses to start without them. No
            --        other scheduler reads the table.
            --
            --        Do NOT run it against a database without QRTZ_EXECUTION_HISTORY: the first
            --        statement alters that table, and fails when the table is not there.
            --
            --        Safe under a mixed cluster: a 4.8 node's history rows name their own columns and
            --        leave these NULL, and a 4.8 node never reads them.
            --
            --   3.x  Not applicable.
            --
            -- On QRTZ_EXECUTION_HISTORY, when a run was due, how late it started and why it ran:
            --   DUE_TIME        when the run was due: the occurrence it serves, so a backfill is due
            --                   when its slot was, and a retry when its occurrence was
            --   START_DELAY     how late the run's job started, in ticks: from when the attempt was due
            --                   until the job was called, the same number
            --                   quartz.job.execution.start_delay records
            --   ORIGIN          why it ran, the integer of FiringOrigin: 0 schedule, 1 manual, 2 backfill
            --   EXCEPTION_TYPE  the full name of the type of what the job threw, cut to 200 characters
            -- All four are nullable with no default. A row a 4.8 node wrote leaves them NULL, and the
            -- History page shows a dash for a due time and a delay it does not have, no badge for an
            -- origin it does not have, and the message alone for a failure whose type it does not have.
            --
            -- Replace 'QRTZ_' with your configured table prefix if different.
            -- Every statement checks first, so this script is safe to run more than once.
            --
            -- !! FIRST RUN IN TEST ENVIRONMENT AGAINST A COPY OF YOUR PRODUCTION DATABASE !!
            --

            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'qrtz_execution_history' AND column_name = 'due_time') THEN
                ALTER TABLE qrtz_execution_history ADD COLUMN due_time bigint null;
              END IF;
            END $$;

            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'qrtz_execution_history' AND column_name = 'start_delay') THEN
                ALTER TABLE qrtz_execution_history ADD COLUMN start_delay bigint null;
              END IF;
            END $$;

            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'qrtz_execution_history' AND column_name = 'origin') THEN
                ALTER TABLE qrtz_execution_history ADD COLUMN origin integer null;
              END IF;
            END $$;

            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'qrtz_execution_history' AND column_name = 'exception_type') THEN
                ALTER TABLE qrtz_execution_history ADD COLUMN exception_type text null;
              END IF;
            END $$;

            -- database/migrations/4.9/add_fired_trigger_occurrence_postgres.sql
            --
            -- Quartz.NET schema migration -- add the fired trigger occurrence columns
            --
            -- Introduced in Quartz.NET 4.9.0 (#4272)
            --
            -- PostgreSQL only. Run the file matching your database; the other dialects live
            -- alongside this one in the same folder.
            --
            -- STATUS
            --   4.9  REQUIRED. A 4.9 node writes these columns when a firing starts, and reads them
            --        when it recovers one, so it refuses to start against a database without them.
            --
            --        Safe to run while 4.8 nodes are still up: the columns are nullable with no default,
            --        so every existing row is already valid, and a 4.8 node never names them. A firing
            --        a 4.8 node runs recovers at the time its attempt was due with attempt 0, as it
            --        always has.
            --
            --   3.x  Not applicable. Upgrading from 3.x means running
            --        ../4.0/schema_30_to_40_upgrade_postgres.sql and every later migration first;
            --        this file is what 4.9 adds on top of them.
            --
            -- OCCURRENCE_TIME is the occurrence the firing serves, in ticks like SCHED_TIME: a
            -- misfire's original fire time, else the previous fire time the fire set or left alone.
            -- RETRY_ATTEMPT is which attempt at that occurrence the firing is. A firing writes
            -- both when it starts; a reservation leaves both NULL. SCHED_TIME keeps meaning when
            -- the attempt was due.
            --
            -- A recovery starts its trigger at OCCURRENCE_TIME, or SCHED_TIME when it is NULL, and
            -- restores RETRY_ATTEMPT, or 0 when it is NULL, because a 4.8 node writes neither.
            --
            -- No index is added. The columns are read with the rest of the row, which recovery
            -- already reads, and never searched on.
            --
            -- BOTH COLUMNS MUST BE ADDED TOGETHER.
            --
            -- Replace 'QRTZ_' with your configured table prefix if different.
            -- Every statement checks first, so this script is safe to run more than once.
            --
            -- !! FIRST RUN IN TEST ENVIRONMENT AGAINST A COPY OF YOUR PRODUCTION DATABASE !!
            --

            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'qrtz_fired_triggers' AND column_name = 'occurrence_time') THEN
                ALTER TABLE qrtz_fired_triggers ADD COLUMN occurrence_time bigint null;
              END IF;
            END $$;

            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'qrtz_fired_triggers' AND column_name = 'retry_attempt') THEN
                ALTER TABLE qrtz_fired_triggers ADD COLUMN retry_attempt integer null;
              END IF;
            END $$;

            -- database/migrations/4.9/add_trigger_status_postgres.sql
            --
            -- Quartz.NET schema migration -- add QRTZ_TRIGGER_STATUS
            --
            -- Introduced in Quartz.NET 4.9.0 (#4243)
            --
            -- PostgreSQL only. Run the file matching your database; the other dialects live
            -- alongside this one in the same folder.
            --
            -- STATUS
            --   4.9  OPTIONAL. Only UsePersistentStore(s => s.UseExecutionHistory()) reads or writes
            --        it, and a store configured so refuses to start without it. No other scheduler
            --        touches it.
            --
            --        Safe under a mixed cluster: a 4.8 node never touches it, so it counts only 4.9
            --        nodes' firings until every node is 4.9.
            --
            --   4.4  A database without QRTZ_JOB_STATUS also needs
            --        ../4.4/add_execution_outcome_postgres.sql to keep its history in the database.
            --
            --   3.x  Not applicable.
            --
            -- QRTZ_TRIGGER_STATUS keeps one row per trigger, with QRTZ_JOB_STATUS's columns: its first
            -- and last firing, the last run's result, summary, run time and node, when it last
            -- succeeded and last failed, and three counters. The store writes it with each history
            -- row, in the same transaction, after the job's row, from every firing of the trigger's
            -- own key but one after which the trigger is finalized: a one-off, the last firing of a
            -- series, a manual run, a backfill and a recovery leave no row.
            --
            -- It has no foreign key: a 4.8 node deleting a trigger must not trip on a row it has
            -- never heard of. The history's sweep deletes the row of a trigger that is gone once its
            -- last run is older than the longest retention. The primary key is its only index.
            --
            -- Replace 'QRTZ_' with your configured table prefix if different.
            -- Every statement checks first, so this script is safe to run more than once.
            --
            -- !! FIRST RUN IN TEST ENVIRONMENT AGAINST A COPY OF YOUR PRODUCTION DATABASE !!
            --

            CREATE TABLE IF NOT EXISTS qrtz_trigger_status (
              sched_name text not null,
              trigger_group text not null,
              trigger_name text not null,
              first_fired_time bigint not null,
              last_fired_time bigint not null,
              last_result integer not null,
              last_run_time bigint not null,
              last_instance_name text not null,
              last_entry_id text null,
              last_summary text null,
              last_success_time bigint null,
              last_failure_time bigint null,
              last_failure_message text null,
              consecutive_failures integer not null default 0,
              run_count bigint not null default 0,
              failure_count bigint not null default 0,
              primary key (sched_name,trigger_group,trigger_name)
            );

            -- database/migrations/4.9/add_misfire_history_trigger_index_postgres.sql
            --
            -- Quartz.NET schema migration -- add the misfire history trigger index
            --
            -- Introduced in Quartz.NET 4.9.0 (#4479)
            --
            -- PostgreSQL only. Run the file matching your database; the other dialects live
            -- alongside this one in the same folder.
            --
            -- STATUS
            --   4.9  OPTIONAL, and RECOMMENDED with UsePersistentStore(s => s.UseExecutionHistory()).
            --        Such a store runs without it, and it turns a read of one trigger's misfires from
            --        a walk of the scheduler's into a seek. The History page reads a trigger's misfires
            --        with its backfills, and without the index that read is slower than 4.8's.
            --
            --        Safe on a database without QRTZ_MISFIRE_HISTORY: the statement checks for the
            --        table, and for the index, before it creates anything, and changes nothing there.
            --
            --        Safe under a mixed cluster: an index changes a statement's plan, never its result.
            --
            --   3.x  Not applicable.
            --
            -- IDX_QRTZ_MH_TRIG_TIME is (SCHED_NAME, TRIGGER_GROUP, TRIGGER_NAME, MISFIRE_TIME), the twin of
            -- IDX_QRTZ_EH_TRIG_TIME: MisfireHistoryQuery.Trigger, read newest first, with or without the
            -- trigger's backfills. Without it a page of one trigger's misfires reads the scheduler's
            -- misfires by time until the page is full, and its count reads every one of them.
            --
            -- The misfire history is bounded by its retention, and the index costs one more write per
            -- recorded misfire. On a large table, SQL Server builds it offline, so writes to the table
            -- wait until it is built, unless you add WITH (ONLINE = ON) on an edition that has it;
            -- MySQL builds it in place and lets writes through.
            --
            -- Replace 'QRTZ_' with your configured table prefix if different.
            -- Every statement checks first, so this script is safe to run more than once.
            --
            -- !! FIRST RUN IN TEST ENVIRONMENT AGAINST A COPY OF YOUR PRODUCTION DATABASE !!
            --

            -- === The index a read of one trigger's misfires seeks on ===

            DO $$
            BEGIN
              IF to_regclass('qrtz_misfire_history') IS NOT NULL THEN
                CREATE INDEX IF NOT EXISTS idx_qrtz_mh_trig_time ON qrtz_misfire_history (sched_name, trigger_group, trigger_name, misfire_time);
              END IF;
            END $$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP INDEX IF EXISTS idx_qrtz_mh_trig_time;
            DROP TABLE IF EXISTS qrtz_trigger_status;
            ALTER TABLE qrtz_execution_history
              DROP COLUMN due_time,
              DROP COLUMN start_delay,
              DROP COLUMN origin,
              DROP COLUMN exception_type;
            ALTER TABLE qrtz_fired_triggers
              DROP COLUMN occurrence_time,
              DROP COLUMN retry_attempt;
            ALTER TABLE qrtz_triggers DROP COLUMN fixed_delay;
            """);
    }
}
