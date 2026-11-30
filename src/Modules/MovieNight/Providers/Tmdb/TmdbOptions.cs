namespace Modules.MovieNight.Providers.Tmdb;

public sealed class TmdbOptions
{
    public const string SectionName = "MovieNight:Tmdb";

    /// <summary>TMDB «API Read Access Token» (v4, Bearer). Секрет: только из конфигурации.</summary>
    public string? AccessToken { get; set; }
}
