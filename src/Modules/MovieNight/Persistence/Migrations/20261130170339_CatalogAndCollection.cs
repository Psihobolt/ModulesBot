using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Modules.MovieNight.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CatalogAndCollection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "movienight_collection_entries",
                columns: table => new
                {
                    Seq = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<long>(type: "INTEGER", nullable: false),
                    TitleId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AddedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movienight_collection_entries", x => x.Seq);
                });

            migrationBuilder.CreateTable(
                name: "movienight_posters",
                columns: table => new
                {
                    Size = table.Column<string>(type: "TEXT", nullable: false),
                    File = table.Column<string>(type: "TEXT", nullable: false),
                    ContentType = table.Column<string>(type: "TEXT", nullable: false),
                    Data = table.Column<byte[]>(type: "BLOB", nullable: false),
                    FetchedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movienight_posters", x => new { x.Size, x.File });
                });

            migrationBuilder.CreateTable(
                name: "movienight_search_cache",
                columns: table => new
                {
                    Source = table.Column<string>(type: "TEXT", nullable: false),
                    Query = table.Column<string>(type: "TEXT", nullable: false),
                    ResultJson = table.Column<string>(type: "TEXT", nullable: false),
                    CachedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movienight_search_cache", x => new { x.Source, x.Query });
                });

            migrationBuilder.CreateTable(
                name: "movienight_title_genres",
                columns: table => new
                {
                    TitleId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movienight_title_genres", x => new { x.TitleId, x.Position });
                });

            migrationBuilder.CreateTable(
                name: "movienight_titles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    OriginalName = table.Column<string>(type: "TEXT", nullable: true),
                    Year = table.Column<int>(type: "INTEGER", nullable: true),
                    RuntimeMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                    EpisodeRuntimeMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                    SeasonCount = table.Column<int>(type: "INTEGER", nullable: true),
                    Overview = table.Column<string>(type: "TEXT", nullable: true),
                    PosterFile = table.Column<string>(type: "TEXT", nullable: true),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    ImdbId = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movienight_titles", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_movienight_collection_entries_UserId",
                table: "movienight_collection_entries",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_movienight_collection_entries_UserId_TitleId",
                table: "movienight_collection_entries",
                columns: new[] { "UserId", "TitleId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_movienight_titles_ImdbId",
                table: "movienight_titles",
                column: "ImdbId",
                unique: true,
                filter: "\"ImdbId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_movienight_titles_Kind_TmdbId",
                table: "movienight_titles",
                columns: new[] { "Kind", "TmdbId" },
                unique: true,
                filter: "\"TmdbId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "movienight_collection_entries");

            migrationBuilder.DropTable(
                name: "movienight_posters");

            migrationBuilder.DropTable(
                name: "movienight_search_cache");

            migrationBuilder.DropTable(
                name: "movienight_title_genres");

            migrationBuilder.DropTable(
                name: "movienight_titles");
        }
    }
}
