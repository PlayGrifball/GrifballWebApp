using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20270102194132_Quartz411 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Quartz.NET's job store from v4.9.2 (Quartz49) to v4.11.0: Quartz's own database/migrations scripts for postgres since
        // 4.9, as they are (4.10's; 4.11 has none). Quartz checks its
        // tables' columns at startup. Each adds a nullable column (and only if it isn't there), so the rows already there stay
        // valid.
        migrationBuilder.Sql("""
            -- database/migrations/4.10/add_execution_items_postgres.sql
            --
            -- Quartz.NET schema migration -- add the execution item columns
            --
            -- Introduced in Quartz.NET 4.10.0 (#4520)
            --
            -- PostgreSQL only. Run the file matching your database; the other dialects live
            -- alongside this one in the same folder.
            --
            -- STATUS
            --   4.10 OPTIONAL, and only for a database that has QRTZ_EXECUTION_HISTORY -- one that
            --        ran ../4.2/add_execution_history_postgres.sql or was created by 4.2 or later.
            --        A store configured with UsePersistentStore(s => s.UseExecutionHistory()) writes
            --        these columns with every history row, so it refuses to start without them. No
            --        other scheduler reads the table. Run it beside
            --        add_execution_requested_by_postgres.sql, in either order.
            --
            --        Do NOT run it against a database without QRTZ_EXECUTION_HISTORY: the statements
            --        alter that table, and fail when the table is not there.
            --
            --        Safe under a mixed cluster: a 4.9 node's history rows name their own columns and
            --        leave these NULL, and a 4.9 node never reads them. A 4.9 node or dashboard reading
            --        a 4.10 row still sees its result, and a summary that names the failed items.
            --
            --   3.x  Not applicable.
            --
            -- On QRTZ_EXECUTION_HISTORY, what a run achieved for each thing it worked through, from
            -- JobRunReport.Items:
            --   ITEMS              the items as a JSON array, failed ones first, of at most 16 KB of
            --                      ASCII; read by the single-entry read only. A large object, as
            --                      METRICS is.
            --   ITEM_COUNT         how many items the run reported, every one, listed or not.
            --   FAILED_ITEM_COUNT  how many of them failed. The History page's "with failed items"
            --                      filter reads FAILED_ITEM_COUNT > 0.
            -- Nullable with no default. A run that reported no items, and a row a 4.9 node wrote, leave
            -- them NULL, and the History page shows no item count.
            --
            -- Replace 'QRTZ_' with your configured table prefix if different.
            -- Every statement checks first, so this script is safe to run more than once.
            --
            -- !! FIRST RUN IN TEST ENVIRONMENT AGAINST A COPY OF YOUR PRODUCTION DATABASE !!
            --

            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'qrtz_execution_history' AND column_name = 'items') THEN
                ALTER TABLE qrtz_execution_history ADD COLUMN items text null;
              END IF;
            END $$;

            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'qrtz_execution_history' AND column_name = 'item_count') THEN
                ALTER TABLE qrtz_execution_history ADD COLUMN item_count integer null;
              END IF;
            END $$;

            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'qrtz_execution_history' AND column_name = 'failed_item_count') THEN
                ALTER TABLE qrtz_execution_history ADD COLUMN failed_item_count integer null;
              END IF;
            END $$;

            -- database/migrations/4.10/add_execution_requested_by_postgres.sql
            --
            -- Quartz.NET schema migration -- add the execution requested-by column
            --
            -- Introduced in Quartz.NET 4.10.0 (#4504)
            --
            -- PostgreSQL only. Run the file matching your database; the other dialects live
            -- alongside this one in the same folder.
            --
            -- STATUS
            --   4.10 OPTIONAL, and only for a database that has QRTZ_EXECUTION_HISTORY -- one that
            --        ran ../4.2/add_execution_history_postgres.sql or was created by 4.2 or later.
            --        A store configured with UsePersistentStore(s => s.UseExecutionHistory()) writes
            --        this column with every history row, so it refuses to start without it. No
            --        other scheduler reads the table.
            --
            --        Do NOT run it against a database without QRTZ_EXECUTION_HISTORY: the statement
            --        alters that table, and fails when the table is not there.
            --
            --        Safe under a mixed cluster: a 4.9 node's history rows name their own columns and
            --        leave this NULL, and a 4.9 node never reads it. The requester itself rides on the
            --        manual trigger's job data, so a run a 4.10 node asked for and a 4.9 node fired
            --        runs, recorded without a requester.
            --
            --   3.x  Not applicable.
            --
            -- On QRTZ_EXECUTION_HISTORY, who asked for a manual or backfill run:
            --   REQUESTED_BY  TriggerJobOptions.RequestedBy or BackfillOptions.RequestedBy, or the
            --                 caller the HTTP API, MCP or the dashboard recorded: a user name or an
            --                 application's own audit entry id, cut to 200 characters. The width and
            --                 type of PAUSED_BY, which records the same fact for a pause.
            -- Nullable with no default. A scheduled run names nobody, a row a 4.9 node wrote leaves it
            -- NULL, and the History page shows a dash for a requester it does not have.
            --
            -- Replace 'QRTZ_' with your configured table prefix if different.
            -- Every statement checks first, so this script is safe to run more than once.
            --
            -- !! FIRST RUN IN TEST ENVIRONMENT AGAINST A COPY OF YOUR PRODUCTION DATABASE !!
            --

            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'qrtz_execution_history' AND column_name = 'requested_by') THEN
                ALTER TABLE qrtz_execution_history ADD COLUMN requested_by varchar(200) null;
              END IF;
            END $$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE qrtz_execution_history
              DROP COLUMN items,
              DROP COLUMN item_count,
              DROP COLUMN failed_item_count,
              DROP COLUMN requested_by;
            """);
    }
}
