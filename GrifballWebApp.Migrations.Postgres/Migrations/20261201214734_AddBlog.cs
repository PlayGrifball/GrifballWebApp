using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations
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
                name: "BlogCommentsHistory",
                schema: "Blog",
                columns: table => new
                {
                    BlogCommentID = table.Column<int>(type: "integer", nullable: true),
                    BlogPostID = table.Column<int>(type: "integer", nullable: true),
                    Body = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true, collation: "case_insensitive"),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedByID = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                });

            migrationBuilder.CreateTable(
                name: "BlogImages",
                schema: "Blog",
                columns: table => new
                {
                    BlogImageID = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "case_insensitive"),
                    Content = table.Column<byte[]>(type: "bytea", nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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
                    BlogPostID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "case_insensitive"),
                    Content = table.Column<string>(type: "text", nullable: false, collation: "case_insensitive"),
                    PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AnnouncedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()"),
                    CreatedByID = table.Column<int>(type: "integer", nullable: true),
                    ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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
                    AnnouncedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BlogPostID = table.Column<int>(type: "integer", nullable: true),
                    Content = table.Column<string>(type: "text", nullable: true, collation: "case_insensitive"),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedByID = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true, collation: "case_insensitive")
                },
                constraints: table =>
                {
                });

            migrationBuilder.CreateTable(
                name: "BlogComments",
                schema: "Blog",
                columns: table => new
                {
                    BlogCommentID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BlogPostID = table.Column<int>(type: "integer", nullable: false),
                    Body = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false, collation: "case_insensitive"),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()"),
                    CreatedByID = table.Column<int>(type: "integer", nullable: true),
                    ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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

            migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Blog\".\"BlogComments\"');");

            migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Blog\".\"BlogPosts\"');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Blog\".\"BlogPosts\"');");

            migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Blog\".\"BlogComments\"');");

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
        }
    }
}
