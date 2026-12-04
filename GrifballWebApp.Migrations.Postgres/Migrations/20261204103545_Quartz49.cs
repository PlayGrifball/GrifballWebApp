using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261204103545_Quartz49 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Quartz.NET's job store from v4.6.2 (AddQuartz) to v4.9.2: what database/tables/tables_postgres.sql of v4.9.2
        // has that v4.6.2's didn't. Quartz checks its tables' columns at startup, and publishes no migration script
        // between the two (database/migrations stops at 4.2), so this is the difference between the two table
        // scripts. Every new column is nullable: the rows already there stay valid.
        migrationBuilder.Sql("""
            ALTER TABLE qrtz_triggers ADD COLUMN fixed_delay BOOL NULL;
            ALTER TABLE qrtz_fired_triggers
              ADD COLUMN occurrence_time BIGINT NULL,
              ADD COLUMN retry_attempt INTEGER NULL;
            ALTER TABLE qrtz_execution_history
              ADD COLUMN due_time BIGINT NULL,
              ADD COLUMN start_delay BIGINT NULL,
              ADD COLUMN origin INTEGER NULL,
              ADD COLUMN exception_type TEXT NULL;

            CREATE TABLE qrtz_trigger_status
              (
                sched_name TEXT NOT NULL,
                trigger_group TEXT NOT NULL,
                trigger_name TEXT NOT NULL,
                first_fired_time BIGINT NOT NULL,
                last_fired_time BIGINT NOT NULL,
                last_result INTEGER NOT NULL,
                last_run_time BIGINT NOT NULL,
                last_instance_name TEXT NOT NULL,
                last_entry_id TEXT NULL,
                last_summary TEXT NULL,
                last_success_time BIGINT NULL,
                last_failure_time BIGINT NULL,
                last_failure_message TEXT NULL,
                consecutive_failures INTEGER NOT NULL DEFAULT 0,
                run_count BIGINT NOT NULL DEFAULT 0,
                failure_count BIGINT NOT NULL DEFAULT 0,
                PRIMARY KEY (sched_name, trigger_group, trigger_name)
            );

            CREATE INDEX idx_qrtz_mh_trig_time ON qrtz_misfire_history (sched_name, trigger_group, trigger_name, misfire_time);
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
