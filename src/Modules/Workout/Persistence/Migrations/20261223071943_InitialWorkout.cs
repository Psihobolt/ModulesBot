using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Modules.Workout.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialWorkout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "workout_diaries",
                columns: table => new
                {
                    OwnerId = table.Column<long>(type: "INTEGER", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workout_diaries", x => x.OwnerId);
                });

            migrationBuilder.CreateTable(
                name: "workout_exercises",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<long>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    NameKey = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workout_exercises", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "workout_operations",
                columns: table => new
                {
                    OwnerId = table.Column<long>(type: "INTEGER", nullable: false),
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Fingerprint = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workout_operations", x => new { x.OwnerId, x.Id });
                });

            migrationBuilder.CreateTable(
                name: "workout_sessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<long>(type: "INTEGER", nullable: false),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    TimeZone = table.Column<string>(type: "TEXT", nullable: false),
                    StartedUtcTicks = table.Column<long>(type: "INTEGER", nullable: false),
                    FinishedUtcTicks = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workout_sessions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "workout_exercise_steps",
                columns: table => new
                {
                    OwnerId = table.Column<long>(type: "INTEGER", nullable: false),
                    ExerciseId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Grams = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workout_exercise_steps", x => new { x.OwnerId, x.ExerciseId });
                    table.ForeignKey(
                        name: "FK_workout_exercise_steps_workout_exercises_ExerciseId",
                        column: x => x.ExerciseId,
                        principalTable: "workout_exercises",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workout_entries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SessionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ExerciseId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workout_entries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_workout_entries_workout_exercises_ExerciseId",
                        column: x => x.ExerciseId,
                        principalTable: "workout_exercises",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_workout_entries_workout_sessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "workout_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workout_sets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    EntryId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false),
                    WeightGrams = table.Column<int>(type: "INTEGER", nullable: false),
                    Reps = table.Column<int>(type: "INTEGER", nullable: false),
                    PerformedUtcTicks = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workout_sets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_workout_sets_workout_entries_EntryId",
                        column: x => x.EntryId,
                        principalTable: "workout_entries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "workout_exercises",
                columns: new[] { "Id", "Name", "NameKey", "OwnerId" },
                values: new object[,]
                {
                    { new Guid("38c1123c-c2fd-44c3-8247-3048cac01e01"), "Жим штанги лёжа", "ЖИМ ШТАНГИ ЛЁЖА", 0L },
                    { new Guid("38c1123c-c2fd-44c3-8247-3048cac01e02"), "Приседания со штангой", "ПРИСЕДАНИЯ СО ШТАНГОЙ", 0L },
                    { new Guid("38c1123c-c2fd-44c3-8247-3048cac01e03"), "Становая тяга", "СТАНОВАЯ ТЯГА", 0L }
                });

            migrationBuilder.CreateIndex(
                name: "IX_workout_entries_ExerciseId",
                table: "workout_entries",
                column: "ExerciseId");

            migrationBuilder.CreateIndex(
                name: "IX_workout_entries_SessionId_ExerciseId",
                table: "workout_entries",
                columns: new[] { "SessionId", "ExerciseId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_workout_entries_SessionId_Position",
                table: "workout_entries",
                columns: new[] { "SessionId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_workout_exercise_steps_ExerciseId",
                table: "workout_exercise_steps",
                column: "ExerciseId");

            migrationBuilder.CreateIndex(
                name: "IX_workout_exercises_OwnerId_NameKey",
                table: "workout_exercises",
                columns: new[] { "OwnerId", "NameKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_workout_sessions_OwnerId",
                table: "workout_sessions",
                column: "OwnerId",
                unique: true,
                filter: "\"FinishedUtcTicks\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_workout_sessions_OwnerId_Date_StartedUtcTicks",
                table: "workout_sessions",
                columns: new[] { "OwnerId", "Date", "StartedUtcTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_workout_sets_EntryId_Position",
                table: "workout_sets",
                columns: new[] { "EntryId", "Position" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "workout_diaries");

            migrationBuilder.DropTable(
                name: "workout_exercise_steps");

            migrationBuilder.DropTable(
                name: "workout_operations");

            migrationBuilder.DropTable(
                name: "workout_sets");

            migrationBuilder.DropTable(
                name: "workout_entries");

            migrationBuilder.DropTable(
                name: "workout_exercises");

            migrationBuilder.DropTable(
                name: "workout_sessions");
        }
    }
}
