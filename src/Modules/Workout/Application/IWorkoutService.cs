namespace Modules.Workout.Application;

internal readonly record struct WorkoutAction(long OwnerId, string Method, string Path);

internal interface IWorkoutService
{
    Task<WorkoutState> GetStateAsync(long ownerId, CancellationToken ct);
    Task<IReadOnlyList<SessionDto>> GetHistoryAsync(long ownerId, CancellationToken ct);
    Task<WorkoutState> StartAsync(WorkoutAction action, StartRequest request, CancellationToken ct);
    Task<WorkoutState> PickAsync(WorkoutAction action, Guid sessionId, PickRequest request, CancellationToken ct);
    Task<WorkoutState> SetStepAsync(WorkoutAction action, Guid exerciseId, StepRequest request, CancellationToken ct);
    Task<WorkoutState> AddSetAsync(WorkoutAction action, Guid sessionId, AddSetRequest request, CancellationToken ct);
    Task<WorkoutState> EditSetAsync(WorkoutAction action, Guid sessionId, Guid setId, EditSetRequest request, CancellationToken ct);
    Task<WorkoutState> RemoveSetAsync(WorkoutAction action, Guid sessionId, Guid setId, ChangeRequest request, CancellationToken ct);
    Task<WorkoutState> FinishAsync(WorkoutAction action, Guid sessionId, FinishRequest request, CancellationToken ct);
    Task<WorkoutState> RemoveSessionAsync(WorkoutAction action, Guid sessionId, ChangeRequest request, CancellationToken ct);
}

internal enum WorkoutError
{
    NotFound,
    StaleState,
    ActiveExists,
    ExerciseExists,
    OperationConflict,
    SessionNotEmpty,
    ValidationError,
}

internal sealed class WorkoutException(WorkoutError error, string? field = null, string? detail = null) : Exception
{
    public WorkoutError Error { get; } = error;
    public string? Field { get; } = field;
    public string? Detail { get; } = detail;
}
