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
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "Roles_History_Update";
                DROP TRIGGER IF EXISTS "Roles_History_Delete";
                """);

            migrationBuilder.EnsureSchema(
                name: "Blog");

            migrationBuilder.CreateTable(
                name: "BlogCommentsHistory",
                schema: "Blog",
                columns: table => new
                {
                    BlogCommentID = table.Column<int>(type: "INTEGER", nullable: true),
                    BlogPostID = table.Column<int>(type: "INTEGER", nullable: true),
                    Body = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true, collation: "NOCASE"),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                });

            migrationBuilder.CreateTable(
                name: "BlogImages",
                schema: "Blog",
                columns: table => new
                {
                    BlogImageID = table.Column<Guid>(type: "TEXT", nullable: false),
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
                    AnnouncedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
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
                    AnnouncedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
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

            migrationBuilder.CreateTable(
                name: "BlogComments",
                schema: "Blog",
                columns: table => new
                {
                    BlogCommentID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    BlogPostID = table.Column<int>(type: "INTEGER", nullable: false),
                    Body = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false, collation: "NOCASE"),
                    PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                    PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')"),
                    CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlogComments", x => x.BlogCommentID);
                    table.ForeignKey(
                        name: "FK_BlogComments_BlogPosts_BlogPostID",
                        column: x => x.BlogPostID,
                        principalSchema: "Blog",
                        principalTable: "BlogPosts",
                        principalColumn: "BlogPostID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "Auth",
                table: "Roles",
                columns: new[] { "Id", "ConcurrencyStamp", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "Name", "NormalizedName" },
                values: new object[] { 4, "5d1c9d3e-6f0b-4a58-8a93-0d2f6f4e7b21", new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, "Writer", "WRITER" });

            migrationBuilder.CreateIndex(
                name: "IX_BlogComments_BlogPostID_CreatedAt",
                schema: "Blog",
                table: "BlogComments",
                columns: new[] { "BlogPostID", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BlogCommentsHistory_BlogCommentID_PeriodEnd",
                schema: "Blog",
                table: "BlogCommentsHistory",
                columns: new[] { "BlogCommentID", "PeriodEnd" });

            migrationBuilder.CreateIndex(
                name: "IX_BlogCommentsHistory_BlogPostID_PeriodEnd",
                schema: "Blog",
                table: "BlogCommentsHistory",
                columns: new[] { "BlogPostID", "PeriodEnd" });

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
                CREATE TRIGGER "BlogComments_History_Update" AFTER UPDATE ON "BlogComments" FOR EACH ROW BEGIN
                    INSERT INTO "BlogCommentsHistory" ("BlogCommentID", "BlogPostID", "Body", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PeriodEnd") VALUES (OLD."BlogCommentID", OLD."BlogPostID", OLD."Body", OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "BlogComments" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "BlogComments_History_Delete" AFTER DELETE ON "BlogComments" FOR EACH ROW BEGIN
                    INSERT INTO "BlogCommentsHistory" ("BlogCommentID", "BlogPostID", "Body", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PeriodEnd") VALUES (OLD."BlogCommentID", OLD."BlogPostID", OLD."Body", OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER "BlogPosts_History_Update" AFTER UPDATE ON "BlogPosts" FOR EACH ROW BEGIN
                    INSERT INTO "BlogPostsHistory" ("AnnouncedAt", "BlogPostID", "Content", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublishedAt", "Title", "PeriodEnd") VALUES (OLD."AnnouncedAt", OLD."BlogPostID", OLD."Content", OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublishedAt", OLD."Title", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "BlogPosts" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "BlogPosts_History_Delete" AFTER DELETE ON "BlogPosts" FOR EACH ROW BEGIN
                    INSERT INTO "BlogPostsHistory" ("AnnouncedAt", "BlogPostID", "Content", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublishedAt", "Title", "PeriodEnd") VALUES (OLD."AnnouncedAt", OLD."BlogPostID", OLD."Content", OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublishedAt", OLD."Title", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER "Roles_History_Update" AFTER UPDATE ON "Roles" FOR EACH ROW BEGIN
                    INSERT INTO "RolesHistory" ("ConcurrencyStamp", "CreatedAt", "CreatedByID", "Id", "ModifiedAt", "ModifiedByID", "Name", "NormalizedName", "PeriodStart", "PeriodEnd") VALUES (OLD."ConcurrencyStamp", OLD."CreatedAt", OLD."CreatedByID", OLD."Id", OLD."ModifiedAt", OLD."ModifiedByID", OLD."Name", OLD."NormalizedName", OLD."PeriodStart", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "Roles" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "Roles_History_Delete" AFTER DELETE ON "Roles" FOR EACH ROW BEGIN
                    INSERT INTO "RolesHistory" ("ConcurrencyStamp", "CreatedAt", "CreatedByID", "Id", "ModifiedAt", "ModifiedByID", "Name", "NormalizedName", "PeriodStart", "PeriodEnd") VALUES (OLD."ConcurrencyStamp", OLD."CreatedAt", OLD."CreatedByID", OLD."Id", OLD."ModifiedAt", OLD."ModifiedByID", OLD."Name", OLD."NormalizedName", OLD."PeriodStart", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "BlogComments_History_Update";
                DROP TRIGGER IF EXISTS "BlogComments_History_Delete";
                """);

            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "BlogPosts_History_Update";
                DROP TRIGGER IF EXISTS "BlogPosts_History_Delete";
                """);

            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "Roles_History_Update";
                DROP TRIGGER IF EXISTS "Roles_History_Delete";
                """);

            migrationBuilder.DropTable(
                name: "BlogComments",
                schema: "Blog");

            migrationBuilder.DropTable(
                name: "BlogCommentsHistory",
                schema: "Blog");

            migrationBuilder.DropTable(
                name: "BlogImages",
                schema: "Blog");

            migrationBuilder.DropTable(
                name: "BlogPostsHistory",
                schema: "Blog");

            migrationBuilder.DropTable(
                name: "BlogPosts",
                schema: "Blog");

            migrationBuilder.DeleteData(
                schema: "Auth",
                table: "Roles",
                keyColumn: "Id",
                keyValue: 4);

            migrationBuilder.Sql("""
                CREATE TRIGGER "Roles_History_Update" AFTER UPDATE ON "Roles" FOR EACH ROW BEGIN
                    INSERT INTO "RolesHistory" ("ConcurrencyStamp", "CreatedAt", "CreatedByID", "Id", "ModifiedAt", "ModifiedByID", "Name", "NormalizedName", "PeriodStart", "PeriodEnd") VALUES (OLD."ConcurrencyStamp", OLD."CreatedAt", OLD."CreatedByID", OLD."Id", OLD."ModifiedAt", OLD."ModifiedByID", OLD."Name", OLD."NormalizedName", OLD."PeriodStart", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "Roles" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "Roles_History_Delete" AFTER DELETE ON "Roles" FOR EACH ROW BEGIN
                    INSERT INTO "RolesHistory" ("ConcurrencyStamp", "CreatedAt", "CreatedByID", "Id", "ModifiedAt", "ModifiedByID", "Name", "NormalizedName", "PeriodStart", "PeriodEnd") VALUES (OLD."ConcurrencyStamp", OLD."CreatedAt", OLD."CreatedByID", OLD."Id", OLD."ModifiedAt", OLD."ModifiedByID", OLD."Name", OLD."NormalizedName", OLD."PeriodStart", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);
        }
    }
}
