using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261204103633_Quartz49 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Quartz.NET's job store from v4.6.2 (AddQuartz) to v4.9.2: what database/tables/tables_sqlite.sql of v4.9.2
        // has that v4.6.2's didn't. Quartz checks its tables' columns at startup, and publishes no migration script
        // between the two (database/migrations stops at 4.2), so this is the difference between the two table
        // scripts. Every new column is nullable: the rows already there stay valid. SQLite adds one column per
        // ALTER TABLE.
        migrationBuilder.Sql("""
            ALTER TABLE QRTZ_TRIGGERS ADD COLUMN FIXED_DELAY BIT NULL;
            ALTER TABLE QRTZ_FIRED_TRIGGERS ADD COLUMN OCCURRENCE_TIME BIGINT NULL;
            ALTER TABLE QRTZ_FIRED_TRIGGERS ADD COLUMN RETRY_ATTEMPT INTEGER NULL;
            ALTER TABLE QRTZ_EXECUTION_HISTORY ADD COLUMN DUE_TIME BIGINT NULL;
            ALTER TABLE QRTZ_EXECUTION_HISTORY ADD COLUMN START_DELAY BIGINT NULL;
            ALTER TABLE QRTZ_EXECUTION_HISTORY ADD COLUMN ORIGIN INTEGER NULL;
            ALTER TABLE QRTZ_EXECUTION_HISTORY ADD COLUMN EXCEPTION_TYPE NVARCHAR(200) NULL;

            CREATE TABLE QRTZ_TRIGGER_STATUS
              (
                SCHED_NAME NVARCHAR(120) NOT NULL,
                TRIGGER_GROUP NVARCHAR(150) NOT NULL,
                TRIGGER_NAME NVARCHAR(150) NOT NULL,
                FIRST_FIRED_TIME BIGINT NOT NULL,
                LAST_FIRED_TIME BIGINT NOT NULL,
                LAST_RESULT INTEGER NOT NULL,
                LAST_RUN_TIME BIGINT NOT NULL,
                LAST_INSTANCE_NAME NVARCHAR(200) NOT NULL,
                LAST_ENTRY_ID NVARCHAR(140) NULL,
                LAST_SUMMARY NVARCHAR(1000) NULL,
                LAST_SUCCESS_TIME BIGINT NULL,
                LAST_FAILURE_TIME BIGINT NULL,
                LAST_FAILURE_MESSAGE NVARCHAR(1000) NULL,
                CONSECUTIVE_FAILURES INTEGER NOT NULL DEFAULT 0,
                RUN_COUNT BIGINT NOT NULL DEFAULT 0,
                FAILURE_COUNT BIGINT NOT NULL DEFAULT 0,
                PRIMARY KEY (SCHED_NAME,TRIGGER_GROUP,TRIGGER_NAME)
            );

            CREATE INDEX IDX_QRTZ_MH_TRIG_TIME ON QRTZ_MISFIRE_HISTORY(SCHED_NAME,TRIGGER_GROUP,TRIGGER_NAME,MISFIRE_TIME);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP INDEX IF EXISTS IDX_QRTZ_MH_TRIG_TIME;
            DROP TABLE IF EXISTS QRTZ_TRIGGER_STATUS;
            ALTER TABLE QRTZ_EXECUTION_HISTORY DROP COLUMN EXCEPTION_TYPE;
            ALTER TABLE QRTZ_EXECUTION_HISTORY DROP COLUMN ORIGIN;
            ALTER TABLE QRTZ_EXECUTION_HISTORY DROP COLUMN START_DELAY;
            ALTER TABLE QRTZ_EXECUTION_HISTORY DROP COLUMN DUE_TIME;
            ALTER TABLE QRTZ_FIRED_TRIGGERS DROP COLUMN RETRY_ATTEMPT;
            ALTER TABLE QRTZ_FIRED_TRIGGERS DROP COLUMN OCCURRENCE_TIME;
            ALTER TABLE QRTZ_TRIGGERS DROP COLUMN FIXED_DELAY;
            """);
    }
}
