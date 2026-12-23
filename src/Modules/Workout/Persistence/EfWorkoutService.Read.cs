using Microsoft.EntityFrameworkCore;
using Modules.Workout.Application;
using Modules.Workout.Domain;

namespace Modules.Workout.Persistence;

internal sealed partial class EfWorkoutService
{
    private async Task<WorkoutState> ReadStateAsync(long ownerId, CancellationToken ct)
    {
        var version = await db.Diaries.AsNoTracking().Where(diary => diary.OwnerId == ownerId)
            .Select(diary => diary.Version)
            .SingleOrDefaultAsync(ct);

        var sessions = SessionDetails(db.Sessions.AsNoTracking()).Where(session => session.OwnerId == ownerId);
        var active = await sessions.SingleOrDefaultAsync(session => session.FinishedUtcTicks == null, ct);
        var completed = sessions.Where(session => session.FinishedUtcTicks != null);
        var lastCompleted = await completed.OrderByDescending(session => session.FinishedUtcTicks)
            .ThenByDescending(session => session.StartedUtcTicks)
            .ThenByDescending(session => session.Id)
            .FirstOrDefaultAsync(ct);
        var count = await completed.CountAsync(ct);

        var exercises = await AvailableExercises(ownerId).AsNoTracking()
            .OrderBy(exercise => exercise.NameKey)
            .ThenBy(exercise => exercise.Id)
            .ToListAsync(ct);
        var steps = await db.Steps.AsNoTracking().Where(step => step.OwnerId == ownerId)
            .ToDictionaryAsync(step => step.ExerciseId, step => step.Grams, ct);

        // Fetch only the latest finished entry with results for each exercise.
        var entriesWithResults = db.Entries.AsNoTracking().Where(entry =>
            entry.Session.OwnerId == ownerId && entry.Session.FinishedUtcTicks != null && entry.Sets.Any());
        var previous = await entriesWithResults
            .Where(entry => entry.Id == entriesWithResults
                .Where(candidate => candidate.ExerciseId == entry.ExerciseId)
                .OrderByDescending(candidate => candidate.Session.FinishedUtcTicks)
                .ThenByDescending(candidate => candidate.Session.StartedUtcTicks)
                .ThenByDescending(candidate => candidate.SessionId)
                .Select(candidate => candidate.Id)
                .First())
            .Include(entry => entry.Session)
            .Include(entry => entry.Sets)
            .ToDictionaryAsync(entry => entry.ExerciseId, ct);

        return new WorkoutState(
            version,
            exercises.Select(exercise =>
            {
                previous.TryGetValue(exercise.Id, out var entry);
                return new ExerciseDto(
                    exercise.Id,
                    exercise.Name,
                    exercise.OwnerId != 0,
                    steps.GetValueOrDefault(exercise.Id, WorkoutRules.DefaultStep),
                    entry?.Session.Date,
                    entry is null ? [] : ToSets(entry));
            }).ToArray(),
            active is null ? null : ToSession(active),
            count,
            lastCompleted is null ? null : ToSession(lastCompleted));
    }

    private static IQueryable<WorkoutSession> SessionDetails(IQueryable<WorkoutSession> sessions) =>
        sessions.Include(session => session.Entries).ThenInclude(entry => entry.Exercise)
            .Include(session => session.Entries).ThenInclude(entry => entry.Sets);

    private static IOrderedQueryable<WorkoutSession> InDateOrder(IQueryable<WorkoutSession> sessions) =>
        sessions.OrderByDescending(session => session.Date)
            .ThenByDescending(session => session.StartedUtcTicks)
            .ThenByDescending(session => session.Id);

    private static SessionDto ToSession(WorkoutSession session) => new(
        session.Id,
        session.Date,
        session.TimeZone,
        UtcMoment(session.StartedUtcTicks),
        session.FinishedUtcTicks is { } finished ? UtcMoment(finished) : null,
        session.Entries.OrderBy(entry => entry.Position)
            .Select(entry => new EntryDto(entry.ExerciseId, entry.Exercise.Name, ToSets(entry)))
            .ToArray());

    private static SetDto[] ToSets(WorkoutEntry entry) => entry.Sets.OrderBy(set => set.Position)
        .Select(set => new SetDto(set.Id, set.WeightGrams, set.Reps, UtcMoment(set.PerformedUtcTicks)))
        .ToArray();

    private static DateTimeOffset UtcMoment(long ticks) => new(ticks, TimeSpan.Zero);
}
