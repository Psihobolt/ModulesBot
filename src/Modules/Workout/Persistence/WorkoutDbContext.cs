using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Modules.Workout.Domain;

namespace Modules.Workout.Persistence;

internal sealed class WorkoutDbContext(DbContextOptions<WorkoutDbContext> options) : DbContext(options)
{
    public DbSet<Diary> Diaries => Set<Diary>();
    public DbSet<WorkoutExercise> Exercises => Set<WorkoutExercise>();
    public DbSet<ExerciseStep> Steps => Set<ExerciseStep>();
    public DbSet<WorkoutSession> Sessions => Set<WorkoutSession>();
    public DbSet<WorkoutEntry> Entries => Set<WorkoutEntry>();
    public DbSet<WorkoutSet> Sets => Set<WorkoutSet>();
    public DbSet<WorkoutOperation> Operations => Set<WorkoutOperation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Diary>(entity =>
        {
            entity.ToTable("workout_diaries");
            entity.HasKey(diary => diary.OwnerId);
            entity.Property(diary => diary.OwnerId).ValueGeneratedNever();
        });

        modelBuilder.Entity<WorkoutExercise>(entity =>
        {
            entity.ToTable("workout_exercises");
            entity.HasKey(exercise => exercise.Id);
            entity.Property(exercise => exercise.Id).ValueGeneratedNever();
            entity.Property(exercise => exercise.Name).HasMaxLength(120);
            entity.HasIndex(exercise => new { exercise.OwnerId, exercise.NameKey }).IsUnique();
            entity.HasData(
                WorkoutExercise.Create(new Guid("38c1123c-c2fd-44c3-8247-3048cac01e01"), 0, "Жим штанги лёжа"),
                WorkoutExercise.Create(new Guid("38c1123c-c2fd-44c3-8247-3048cac01e02"), 0, "Приседания со штангой"),
                WorkoutExercise.Create(new Guid("38c1123c-c2fd-44c3-8247-3048cac01e03"), 0, "Становая тяга"));
        });

        modelBuilder.Entity<ExerciseStep>(entity =>
        {
            entity.ToTable("workout_exercise_steps");
            entity.HasKey(step => new { step.OwnerId, step.ExerciseId });
            entity.HasOne<WorkoutExercise>().WithMany().HasForeignKey(step => step.ExerciseId);
        });

        modelBuilder.Entity<WorkoutSession>(entity =>
        {
            entity.ToTable("workout_sessions");
            entity.HasKey(session => session.Id);
            entity.Property(session => session.Id).ValueGeneratedNever();
            entity.HasIndex(session => session.OwnerId)
                .IsUnique()
                .HasFilter("\"FinishedUtcTicks\" IS NULL");
            entity.HasIndex(session => new { session.OwnerId, session.Date, session.StartedUtcTicks });
        });

        modelBuilder.Entity<WorkoutEntry>(entity =>
        {
            entity.ToTable("workout_entries");
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.Id).ValueGeneratedNever();
            entity.HasOne(entry => entry.Session).WithMany(session => session.Entries).HasForeignKey(entry => entry.SessionId);
            entity.HasOne(entry => entry.Exercise).WithMany().HasForeignKey(entry => entry.ExerciseId);
            entity.HasIndex(entry => new { entry.SessionId, entry.ExerciseId }).IsUnique();
            entity.HasIndex(entry => new { entry.SessionId, entry.Position }).IsUnique();
        });

        modelBuilder.Entity<WorkoutSet>(entity =>
        {
            entity.ToTable("workout_sets");
            entity.HasKey(set => set.Id);
            entity.Property(set => set.Id).ValueGeneratedNever();
            entity.HasOne<WorkoutEntry>().WithMany(entry => entry.Sets).HasForeignKey(set => set.EntryId);
            entity.HasIndex(set => new { set.EntryId, set.Position }).IsUnique();
        });

        modelBuilder.Entity<WorkoutOperation>(entity =>
        {
            entity.ToTable("workout_operations");
            entity.HasKey(operation => new { operation.OwnerId, operation.Id });
            entity.Property(operation => operation.Fingerprint).HasMaxLength(64);
        });
    }
}

internal sealed class WorkoutDbContextFactory : IDesignTimeDbContextFactory<WorkoutDbContext>
{
    public WorkoutDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<WorkoutDbContext>()
            .UseSqlite("Data Source=design-time.db", sqlite => sqlite.MigrationsHistoryTable("__ef_migrations_workout"))
            .Options;
        return new WorkoutDbContext(options);
    }
}
