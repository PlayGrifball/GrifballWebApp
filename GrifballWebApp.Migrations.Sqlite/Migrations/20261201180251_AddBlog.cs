using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddBlog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "Blog");

            migrationBuilder.CreateTable(
                name: "BlogImages",
                schema: "Blog",
                columns: table => new
                {
                    BlogImageID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ContentType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false, collation: "NOCASE"),
                    Content = table.Column<byte[]>(type: "BLOB", nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlogImages", x => x.BlogImageID);
                });

            migrationBuilder.CreateTable(
                name: "BlogPosts",
                schema: "Blog",
                columns: table => new
                {
                    BlogPostID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false, collation: "NOCASE"),
                    Content = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    PublishedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                    PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')"),
                    CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlogPosts", x => x.BlogPostID);
                });

            migrationBuilder.CreateTable(
                name: "BlogPostsHistory",
                schema: "Blog",
                columns: table => new
                {
                    BlogPostID = table.Column<int>(type: "INTEGER", nullable: true),
                    Content = table.Column<string>(type: "TEXT", nullable: true, collation: "NOCASE"),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 150, nullable: true, collation: "NOCASE")
                },
                constraints: table =>
                {
                });

            migrationBuilder.CreateIndex(
                name: "IX_BlogPosts_PublishedAt",
                schema: "Blog",
                table: "BlogPosts",
                column: "PublishedAt");

            migrationBuilder.CreateIndex(
                name: "IX_BlogPostsHistory_BlogPostID_PeriodEnd",
                schema: "Blog",
                table: "BlogPostsHistory",
                columns: new[] { "BlogPostID", "PeriodEnd" });

            migrationBuilder.Sql("""
                CREATE TRIGGER "BlogPosts_History_Update" AFTER UPDATE ON "BlogPosts" FOR EACH ROW BEGIN
                    INSERT INTO "BlogPostsHistory" ("BlogPostID", "Content", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublishedAt", "Title", "PeriodEnd") VALUES (OLD."BlogPostID", OLD."Content", OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublishedAt", OLD."Title", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "BlogPosts" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "BlogPosts_History_Delete" AFTER DELETE ON "BlogPosts" FOR EACH ROW BEGIN
                    INSERT INTO "BlogPostsHistory" ("BlogPostID", "Content", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublishedAt", "Title", "PeriodEnd") VALUES (OLD."BlogPostID", OLD."Content", OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublishedAt", OLD."Title", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "BlogPosts_History_Update";
                DROP TRIGGER IF EXISTS "BlogPosts_History_Delete";
                """);

            migrationBuilder.DropTable(
                name: "BlogImages",
                schema: "Blog");

            migrationBuilder.DropTable(
                name: "BlogPosts",
                schema: "Blog");

            migrationBuilder.DropTable(
                name: "BlogPostsHistory",
                schema: "Blog");
        }
    }
}
