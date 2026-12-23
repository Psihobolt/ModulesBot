using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bot.Platform.Time;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Modules.Workout.Application;
using Modules.Workout.Domain;

namespace Modules.Workout.Persistence;

internal sealed partial class EfWorkoutService(WorkoutDbContext db, IClock clock) : IWorkoutService
{
    public Task<WorkoutState> GetStateAsync(long ownerId, CancellationToken ct) =>
        InTransactionAsync(write: false, () => ReadStateAsync(ownerId, ct), ct);

    public async Task<IReadOnlyList<SessionDto>> GetHistoryAsync(long ownerId, CancellationToken ct)
    {
        var sessions = await InDateOrder(SessionDetails(db.Sessions.AsNoTracking())
                .Where(session => session.OwnerId == ownerId && session.FinishedUtcTicks != null))
            .ToListAsync(ct);
        return sessions.Select(ToSession).ToArray();
    }

    public Task<WorkoutState> StartAsync(WorkoutAction action, StartRequest request, CancellationToken ct) =>
        ChangeAsync(
            action,
            request,
            () => db.Sessions.AnyAsync(session => session.OwnerId == action.OwnerId && session.FinishedUtcTicks == null, ct),
            activeExists =>
            {
                if (activeExists)
                {
                    throw new WorkoutException(WorkoutError.ActiveExists);
                }

                var timeZone = request.TimeZone is { Length: > 0 } id ? WorkoutRules.FindIanaTimeZone(id) : null;
                if (timeZone is null)
                {
                    throw Invalid("timeZone", "Укажите часовой пояс IANA.");
                }

                var now = clock.UtcNow;
                db.Sessions.Add(new WorkoutSession
                {
                    Id = Guid.NewGuid(),
                    OwnerId = action.OwnerId,
                    Date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, timeZone).DateTime),
                    TimeZone = request.TimeZone!,
                    StartedUtcTicks = now.UtcTicks,
                });
            },
            ct);

    public Task<WorkoutState> PickAsync(WorkoutAction action, Guid sessionId, PickRequest request, CancellationToken ct)
    {
        var normalized = request with { Name = request.Name?.Trim() };
        return ChangeAsync(
            action,
            normalized,
            async () =>
            {
                var session = await OwnedSessionAsync(action.OwnerId, sessionId, ct);
                var exercise = normalized.ExerciseId is { } id && normalized.Name is null
                    ? await OwnedExerciseAsync(action.OwnerId, id, ct)
                    : null;
                var duplicate = normalized.Name is { Length: > 0 and <= 120 } name &&
                    await AvailableExercises(action.OwnerId).AnyAsync(item => item.NameKey == WorkoutRules.NameKey(name), ct);
                return (Session: session, Exercise: exercise, Duplicate: duplicate);
            },
            target =>
            {
                RequireActive(target.Session);
                var exercise = target.Exercise;
                if (exercise is null)
                {
                    if (normalized.ExerciseId is not null || normalized.Name is not { Length: > 0 and <= 120 } name)
                    {
                        throw Invalid("name", "Выберите упражнение или введите название до 120 символов.");
                    }

                    if (target.Duplicate)
                    {
                        throw new WorkoutException(WorkoutError.ExerciseExists);
                    }

                    exercise = WorkoutExercise.Create(Guid.NewGuid(), action.OwnerId, name);
                    db.Exercises.Add(exercise);
                }

                if (!target.Session.Entries.Any(entry => entry.ExerciseId == exercise.Id))
                {
                    target.Session.Entries.Add(new WorkoutEntry
                    {
                        Id = Guid.NewGuid(),
                        SessionId = sessionId,
                        ExerciseId = exercise.Id,
                        Exercise = exercise,
                        Position = target.Session.Entries.Count,
                    });
                }
            },
            ct);
    }

    public Task<WorkoutState> SetStepAsync(WorkoutAction action, Guid exerciseId, StepRequest request, CancellationToken ct) =>
        ChangeAsync(
            action,
            request,
            async () =>
            {
                await OwnedExerciseAsync(action.OwnerId, exerciseId, ct);
                return await db.Steps.FindAsync([action.OwnerId, exerciseId], ct);
            },
            step =>
            {
                if (!WorkoutRules.IsValidStep(request.StepGrams))
                {
                    throw Invalid("stepGrams", "Выберите один из доступных шагов веса.");
                }

                if (step is null)
                {
                    db.Steps.Add(new ExerciseStep { OwnerId = action.OwnerId, ExerciseId = exerciseId, Grams = request.StepGrams });
                }
                else
                {
                    step.Grams = request.StepGrams;
                }
            },
            ct);

    public Task<WorkoutState> AddSetAsync(WorkoutAction action, Guid sessionId, AddSetRequest request, CancellationToken ct) =>
        ChangeAsync(
            action,
            request,
            async () =>
            {
                var session = await OwnedSessionAsync(action.OwnerId, sessionId, ct);
                var entry = session.Entries.SingleOrDefault(item => item.ExerciseId == request.ExerciseId)
                    ?? throw new WorkoutException(WorkoutError.NotFound);
                return (Session: session, Entry: entry);
            },
            target =>
            {
                RequireActive(target.Session);
                ValidateSet(request);
                target.Entry.Sets.Add(new WorkoutSet
                {
                    Id = Guid.NewGuid(),
                    EntryId = target.Entry.Id,
                    Position = target.Entry.Sets.Count == 0 ? 0 : checked(target.Entry.Sets.Max(set => set.Position) + 1),
                    WeightGrams = request.WeightGrams,
                    Reps = request.Reps,
                    PerformedUtcTicks = clock.UtcNow.UtcTicks,
                });
            },
            ct);

    public Task<WorkoutState> EditSetAsync(
        WorkoutAction action, Guid sessionId, Guid setId, EditSetRequest request, CancellationToken ct) =>
        ChangeAsync(
            action,
            request,
            () => OwnedSetAsync(action.OwnerId, sessionId, setId, ct),
            target =>
            {
                RequireActive(target.Session);
                ValidateSet(request);
                target.Set.WeightGrams = request.WeightGrams;
                target.Set.Reps = request.Reps;
            },
            ct);

    public Task<WorkoutState> RemoveSetAsync(
        WorkoutAction action, Guid sessionId, Guid setId, ChangeRequest request, CancellationToken ct) =>
        ChangeAsync(
            action,
            request,
            () => OwnedSetAsync(action.OwnerId, sessionId, setId, ct),
            target =>
            {
                RequireActive(target.Session);
                db.Sets.Remove(target.Set);
            },
            ct);

    public Task<WorkoutState> FinishAsync(WorkoutAction action, Guid sessionId, FinishRequest request, CancellationToken ct) =>
        ChangeAsync(
            action,
            request,
            () => OwnedSessionAsync(action.OwnerId, sessionId, ct),
            session =>
            {
                RequireActive(session);
                var performedAt = session.Entries.SelectMany(entry => entry.Sets).Select(set => set.PerformedUtcTicks);
                var latest = performedAt.Select(moment => (long?)moment).Max();
                if (latest is null && !request.ConfirmEmpty)
                {
                    throw Invalid("confirmEmpty", "Подтвердите сохранение тренировки без подходов.");
                }

                var earliest = Math.Max(session.StartedUtcTicks, latest ?? session.StartedUtcTicks);
                if (request.FinishedAt.UtcTicks < earliest || request.FinishedAt > clock.UtcNow)
                {
                    throw Invalid("finishedAt", "Укажите время от начала тренировки и последнего подхода до текущего времени.");
                }

                session.FinishedUtcTicks = request.FinishedAt.UtcTicks;
            },
            ct);

    public Task<WorkoutState> RemoveSessionAsync(WorkoutAction action, Guid sessionId, ChangeRequest request, CancellationToken ct) =>
        ChangeAsync(
            action,
            request,
            () => OwnedSessionAsync(action.OwnerId, sessionId, ct),
            session =>
            {
                RequireActive(session);
                if (session.Entries.Any(entry => entry.Sets.Count > 0))
                {
                    throw new WorkoutException(WorkoutError.SessionNotEmpty);
                }

                db.Sessions.Remove(session);
            },
            ct);

    private Task<WorkoutState> ChangeAsync<T>(
        WorkoutAction action, ChangeRequest request, Func<Task<T>> loadTarget, Action<T> change, CancellationToken ct)
    {
        if (request.OperationId == Guid.Empty)
        {
            throw Invalid("operationId", "Укажите идентификатор операции.");
        }

        var fingerprint = Fingerprint(action, request);
        return InTransactionAsync(
            write: true,
            async () =>
            {
                var ownerId = action.OwnerId;
                var prior = await db.Operations.FindAsync([ownerId, request.OperationId], ct);
                if (prior is not null)
                {
                    if (prior.Fingerprint != fingerprint)
                    {
                        throw new WorkoutException(WorkoutError.OperationConflict);
                    }

                    return await ReadStateAsync(ownerId, ct);
                }

                var target = await loadTarget();
                if (request.Version < 0)
                {
                    throw Invalid("version", "Версия дневника должна быть неотрицательной.");
                }

                var diary = await db.Diaries.FindAsync([ownerId], ct);
                if ((diary?.Version ?? 0) != request.Version)
                {
                    throw new WorkoutException(WorkoutError.StaleState);
                }

                change(target);
                if (diary is null)
                {
                    diary = new Diary { OwnerId = ownerId };
                    db.Diaries.Add(diary);
                }

                diary.Version = checked(diary.Version + 1);
                db.Operations.Add(new WorkoutOperation { OwnerId = ownerId, Id = request.OperationId, Fingerprint = fingerprint });
                await db.SaveChangesAsync(ct);
                return await ReadStateAsync(ownerId, ct);
            },
            ct);
    }

    private async Task<T> InTransactionAsync<T>(bool write, Func<Task<T>> action, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            // BEGIN IMMEDIATE acquires the SQLite writer lock before checking state or the operation key.
            var connection = (SqliteConnection)db.Database.GetDbConnection();
            await using var transaction = connection.BeginTransaction(deferred: !write);
            await db.Database.UseTransactionAsync(transaction, ct);
            try
            {
                var result = await action();
                await transaction.CommitAsync(ct);
                return result;
            }
            finally
            {
                await db.Database.UseTransactionAsync(null, CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static string Fingerprint(WorkoutAction action, ChangeRequest request)
    {
        var payload = JsonSerializer.Serialize(request, request.GetType());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{action.Method}\n{action.Path}\n{payload}")));
    }

    private async Task<WorkoutSession> OwnedSessionAsync(long ownerId, Guid sessionId, CancellationToken ct) =>
        await SessionDetails(db.Sessions)
            .SingleOrDefaultAsync(session => session.Id == sessionId && session.OwnerId == ownerId, ct)
        ?? throw new WorkoutException(WorkoutError.NotFound);

    private async Task<(WorkoutSession Session, WorkoutSet Set)> OwnedSetAsync(
        long ownerId, Guid sessionId, Guid setId, CancellationToken ct)
    {
        var session = await OwnedSessionAsync(ownerId, sessionId, ct);
        var set = session.Entries.SelectMany(entry => entry.Sets).SingleOrDefault(item => item.Id == setId)
            ?? throw new WorkoutException(WorkoutError.NotFound);
        return (session, set);
    }

    private async Task<WorkoutExercise> OwnedExerciseAsync(long ownerId, Guid exerciseId, CancellationToken ct) =>
        await AvailableExercises(ownerId).SingleOrDefaultAsync(exercise => exercise.Id == exerciseId, ct)
        ?? throw new WorkoutException(WorkoutError.NotFound);

    private IQueryable<WorkoutExercise> AvailableExercises(long ownerId) =>
        db.Exercises.Where(exercise => exercise.OwnerId == 0 || exercise.OwnerId == ownerId);

    private static void RequireActive(WorkoutSession session)
    {
        if (session.FinishedUtcTicks is not null)
        {
            throw new WorkoutException(WorkoutError.StaleState);
        }
    }

    private static void ValidateSet(EditSetRequest request)
    {
        if (request.WeightGrams <= 0)
        {
            throw Invalid("weightGrams", "Вес должен быть больше нуля.");
        }

        if (request.Reps <= 0)
        {
            throw Invalid("reps", "Число повторений должно быть больше нуля.");
        }
    }

    private static WorkoutException Invalid(string name, string detail) =>
        new(WorkoutError.ValidationError, name, detail);
}
