using System.Text.Json;
using System.Text.Json.Serialization;

namespace Modules.Workout.Application;

/// <summary>Идентификатор действия и исходная версия дневника.</summary>
internal record ChangeRequest
{
    [JsonRequired]
    public Guid OperationId { get; init; }

    [JsonRequired]
    public int Version { get; init; }
}

/// <summary>Старт занятия с локальным часовым поясом.</summary>
internal sealed record StartRequest : ChangeRequest
{
    [JsonRequired]
    public string? TimeZone { get; init; }
}

/// <summary>Выбор существующего упражнения или создание личного.</summary>
internal sealed record PickRequest : ChangeRequest
{
    public Guid? ExerciseId { get; init; }
    public string? Name { get; init; }
}

/// <summary>Изменение шага веса для упражнения.</summary>
internal sealed record StepRequest : ChangeRequest
{
    [JsonRequired]
    public int StepGrams { get; init; }
}

/// <summary>Результат подхода, введённый пользователем.</summary>
internal record EditSetRequest : ChangeRequest
{
    [JsonRequired]
    public int WeightGrams { get; init; }

    [JsonRequired]
    public int Reps { get; init; }
}

/// <summary>Новый подход в выбранном упражнении занятия.</summary>
internal sealed record AddSetRequest : EditSetRequest
{
    [JsonRequired]
    public Guid ExerciseId { get; init; }
}

/// <summary>Подтверждённое окончание и согласие сохранить пустое посещение.</summary>
internal sealed record FinishRequest : ChangeRequest
{
    [JsonRequired]
    public bool ConfirmEmpty { get; init; }

    [JsonRequired]
    [JsonConverter(typeof(UtcMomentConverter))]
    public DateTimeOffset FinishedAt { get; init; }
}

/// <summary>Состояние личного дневника после чтения или изменения.</summary>
internal sealed record WorkoutState(
    int Version,
    IReadOnlyList<ExerciseDto> Exercises,
    SessionDto? Active,
    int CompletedCount,
    SessionDto? LastCompleted);

/// <summary>Доступное упражнение и результаты его последнего выполнения.</summary>
internal sealed record ExerciseDto(
    Guid Id, string Name, bool Personal, int StepGrams, DateOnly? PreviousDate, IReadOnlyList<SetDto> PreviousSets);

/// <summary>Активное либо завершённое занятие.</summary>
internal sealed record SessionDto(
    Guid Id, DateOnly Date, string TimeZone, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, IReadOnlyList<EntryDto> Entries);

/// <summary>Упражнение, выбранное для занятия.</summary>
internal sealed record EntryDto(Guid ExerciseId, string Name, IReadOnlyList<SetDto> Sets);

/// <summary>Записанный подход и точное время его выполнения.</summary>
internal sealed record SetDto(Guid Id, int WeightGrams, int Reps, DateTimeOffset PerformedAt);

internal sealed class UtcMomentConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String &&
            reader.GetString() is { } text &&
            (text.EndsWith('Z') || text.EndsWith("+00:00", StringComparison.Ordinal)) &&
            reader.TryGetDateTimeOffset(out var value))
        {
            return value;
        }

        throw new JsonException("Expected an ISO 8601 UTC moment.");
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.UtcDateTime);
}
