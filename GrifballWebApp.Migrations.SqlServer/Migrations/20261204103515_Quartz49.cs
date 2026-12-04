using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261204103515_Quartz49 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Quartz.NET's job store from v4.6.2 (AddQuartz) to v4.9.2: what database/tables/tables_sqlServer.sql of v4.9.2
        // has that v4.6.2's didn't. Quartz checks its tables' columns at startup, and publishes no migration script
        // between the two (database/migrations stops at 4.2), so this is the difference between the two table
        // scripts. Every new column is nullable: the rows already there stay valid.
        migrationBuilder.Sql("""
            ALTER TABLE [dbo].[QRTZ_TRIGGERS] ADD [FIXED_DELAY] bit NULL;
            ALTER TABLE [dbo].[QRTZ_FIRED_TRIGGERS] ADD [OCCURRENCE_TIME] bigint NULL, [RETRY_ATTEMPT] int NULL;
            ALTER TABLE [dbo].[QRTZ_EXECUTION_HISTORY] ADD
              [DUE_TIME] bigint NULL,
              [START_DELAY] bigint NULL,
              [ORIGIN] int NULL,
              [EXCEPTION_TYPE] nvarchar(200) NULL;
            GO

            CREATE TABLE [dbo].[QRTZ_TRIGGER_STATUS] (
              [SCHED_NAME] nvarchar(120) NOT NULL,
              [TRIGGER_GROUP] nvarchar(150) NOT NULL,
              [TRIGGER_NAME] nvarchar(150) NOT NULL,
              [FIRST_FIRED_TIME] bigint NOT NULL,
              [LAST_FIRED_TIME] bigint NOT NULL,
              [LAST_RESULT] int NOT NULL,
              [LAST_RUN_TIME] bigint NOT NULL,
              [LAST_INSTANCE_NAME] nvarchar(200) NOT NULL,
              [LAST_ENTRY_ID] nvarchar(140) NULL,
              [LAST_SUMMARY] nvarchar(1000) NULL,
              [LAST_SUCCESS_TIME] bigint NULL,
              [LAST_FAILURE_TIME] bigint NULL,
              [LAST_FAILURE_MESSAGE] nvarchar(1000) NULL,
              [CONSECUTIVE_FAILURES] int NOT NULL DEFAULT 0,
              [RUN_COUNT] bigint NOT NULL DEFAULT 0,
              [FAILURE_COUNT] bigint NOT NULL DEFAULT 0
            );
            GO

            ALTER TABLE [dbo].[QRTZ_TRIGGER_STATUS] WITH NOCHECK ADD
              CONSTRAINT [PK_QRTZ_TRIGGER_STATUS] PRIMARY KEY  CLUSTERED
              (
                [SCHED_NAME],
                [TRIGGER_GROUP],
                [TRIGGER_NAME]
              );
            GO

            CREATE INDEX [IDX_QRTZ_MH_TRIG_TIME] ON [dbo].[QRTZ_MISFIRE_HISTORY](SCHED_NAME, TRIGGER_GROUP, TRIGGER_NAME, MISFIRE_TIME);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP INDEX IF EXISTS [IDX_QRTZ_MH_TRIG_TIME] ON [dbo].[QRTZ_MISFIRE_HISTORY];
            DROP TABLE IF EXISTS [dbo].[QRTZ_TRIGGER_STATUS];
            ALTER TABLE [dbo].[QRTZ_EXECUTION_HISTORY] DROP COLUMN [DUE_TIME], [START_DELAY], [ORIGIN], [EXCEPTION_TYPE];
            ALTER TABLE [dbo].[QRTZ_FIRED_TRIGGERS] DROP COLUMN [OCCURRENCE_TIME], [RETRY_ATTEMPT];
            ALTER TABLE [dbo].[QRTZ_TRIGGERS] DROP COLUMN [FIXED_DELAY];
            """);
    }
}
