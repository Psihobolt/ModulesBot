using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Modules.MovieNight.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InviteTtlAndBans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "movienight_group_bans",
                columns: table => new
                {
                    GroupId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<long>(type: "INTEGER", nullable: false),
                    BannedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    BannedBy = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movienight_group_bans", x => new { x.GroupId, x.UserId });
                });

            migrationBuilder.CreateTable(
                name: "movienight_invites",
                columns: table => new
                {
                    Code = table.Column<string>(type: "TEXT", nullable: false),
                    GroupId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<long>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ExpiredNoticeAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movienight_invites", x => x.Code);
                });

            migrationBuilder.CreateIndex(
                name: "IX_movienight_invites_GroupId",
                table: "movienight_invites",
                column: "GroupId");

            // Перенос данных (011 AC-10): прежний бессрочный код становится уже истёкшим приглашением
            // (CreatedAt = ExpiresAt = дата создания группы, создатель неизвестен). Отозванные коды остаются в revoked.
            migrationBuilder.Sql(
                """
                INSERT INTO movienight_invites (Code, GroupId, CreatedBy, CreatedAt, ExpiresAt, ExpiredNoticeAt)
                SELECT InviteCode, Id, NULL, CreatedAt, CreatedAt, NULL FROM movienight_groups;
                """);

            migrationBuilder.DropIndex(
                name: "IX_movienight_groups_InviteCode",
                table: "movienight_groups");

            migrationBuilder.DropColumn(
                name: "InviteCode",
                table: "movienight_groups");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "InviteCode",
                table: "movienight_groups",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            // Обратная миграция приблизительна: самый поздний код группы, иначе Id группы (уникален).
            migrationBuilder.Sql(
                """
                UPDATE movienight_groups SET InviteCode = COALESCE(
                    (SELECT Code FROM movienight_invites i WHERE i.GroupId = movienight_groups.Id
                     ORDER BY i.CreatedAt DESC, i.Code LIMIT 1),
                    CAST(Id AS TEXT));
                """);

            migrationBuilder.DropTable(
                name: "movienight_group_bans");

            migrationBuilder.DropTable(
                name: "movienight_invites");

            migrationBuilder.CreateIndex(
                name: "IX_movienight_groups_InviteCode",
                table: "movienight_groups",
                column: "InviteCode",
                unique: true);
        }
    }
}
