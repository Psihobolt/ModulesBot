namespace Modules.Workout.Domain;

internal sealed class Diary
{
    public long OwnerId { get; init; }
    public int Version { get; set; }
}

internal sealed class WorkoutExercise
{
    public Guid Id { get; init; }
    public long OwnerId { get; init; }
    public required string Name { get; init; }
    public required string NameKey { get; init; }

    public static WorkoutExercise Create(Guid id, long ownerId, string name) =>
        new() { Id = id, OwnerId = ownerId, Name = name, NameKey = WorkoutRules.NameKey(name) };
}

internal sealed class ExerciseStep
{
    public long OwnerId { get; init; }
    public Guid ExerciseId { get; init; }
    public int Grams { get; set; }
}

internal sealed class WorkoutSession
{
    public Guid Id { get; init; }
    public long OwnerId { get; init; }
    public DateOnly Date { get; init; }
    public required string TimeZone { get; init; }
    public long StartedUtcTicks { get; init; }
    public long? FinishedUtcTicks { get; set; }
    public List<WorkoutEntry> Entries { get; } = [];
}

internal sealed class WorkoutEntry
{
    public Guid Id { get; init; }
    public Guid SessionId { get; init; }
    public WorkoutSession Session { get; init; } = null!;
    public Guid ExerciseId { get; init; }
    public WorkoutExercise Exercise { get; init; } = null!;
    public int Position { get; init; }
    public List<WorkoutSet> Sets { get; } = [];
}

internal sealed class WorkoutSet
{
    public Guid Id { get; init; }
    public Guid EntryId { get; init; }
    public int Position { get; init; }
    public int WeightGrams { get; set; }
    public int Reps { get; set; }
    public long PerformedUtcTicks { get; init; }
}

internal sealed class WorkoutOperation
{
    public long OwnerId { get; init; }
    public Guid Id { get; init; }
    public required string Fingerprint { get; init; }
}
