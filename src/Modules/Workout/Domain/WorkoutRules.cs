namespace Modules.Workout.Domain;

internal static class WorkoutRules
{
    public const int DefaultStep = 2500;

    public static bool IsValidStep(int grams) => grams is 100 or 250 or 500 or 1000 or 2500 or 5000 or 10000;

    public static string NameKey(string name) => name.ToUpperInvariant();

    public static TimeZoneInfo? FindIanaTimeZone(string id)
    {
        if (id == "UTC")
        {
            return TimeZoneInfo.Utc;
        }

        if (id.StartsWith('/') || id.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('/' or '_' or '-' or '+')))
        {
            return null;
        }

        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out var timeZone) ? timeZone : null;
    }
}
