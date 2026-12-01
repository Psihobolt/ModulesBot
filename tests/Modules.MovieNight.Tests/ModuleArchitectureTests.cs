using System.Text.RegularExpressions;

namespace Modules.MovieNight.Tests;

// TEST-* (012): архитектурные правила слоёв модуля (спека 012 «Контракты модуля»). Проверяются исходники src/Modules/MovieNight,
// а не сборка: ссылки в телах методов рефлексия не видит.
public class ModuleArchitectureTests
{
    private static readonly Lazy<string> Root = new(() =>
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "global.json")) && Directory.Exists(Path.Combine(dir.FullName, "src", "Modules", "MovieNight")))
            {
                return Path.Combine(dir.FullName, "src", "Modules", "MovieNight");
            }
        }

        throw new InvalidOperationException("Не найден каталог src/Modules/MovieNight.");
    });

    private static IReadOnlyList<(string File, string Text)> Sources(string folder)
    {
        var dir = Path.Combine(Root.Value, folder);
        Assert.True(Directory.Exists(dir), $"Нет каталога {folder}");
        var files = Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => (Path.GetRelativePath(Root.Value, f), File.ReadAllText(f)))
            .ToList();
        Assert.NotEmpty(files); // контроль: без файлов проверка ничего не доказывает
        return files;
    }

    private static List<string> Offenders(string folder, params string[] forbidden)
    {
        var pattern = new Regex(@"^\s*(?:global\s+)?using\s+(?:static\s+)?(?:\w+\s*=\s*)?(" + string.Join("|", forbidden.Select(Regex.Escape)) + @")\b",
            RegexOptions.Multiline);
        var qualified = new Regex(@"\b(" + string.Join("|", forbidden.Select(Regex.Escape)) + @")\.");
        var result = new List<string>();
        foreach (var (file, text) in Sources(folder))
        {
            foreach (Match m in pattern.Matches(text)) result.Add($"{file}: using {m.Groups[1].Value}");
            foreach (Match m in qualified.Matches(text)) result.Add($"{file}: {m.Groups[1].Value}.");
        }

        return result;
    }

    [Fact]
    public void Arch_Domain_HasNoEfAspNetTelegramHttpOrOtherLayers()
    {
        var offenders = Offenders("Domain",
            "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Telegram.Bot", "System.Net.Http", "Microsoft.Extensions.Http",
            "Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.Logging", "Microsoft.Extensions.Configuration", "Bot.Platform",
            "Modules.MovieNight.Application", "Modules.MovieNight.Api", "Modules.MovieNight.Persistence", "Modules.MovieNight.Telegram",
            "Modules.MovieNight.Providers");

        Assert.Empty(offenders);
    }

    [Fact]
    public void Arch_Application_DoesNotDependOnEfAspNetTelegramApiPersistenceOrProviders()
    {
        var offenders = Offenders("Application",
            "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Telegram.Bot", "Modules.MovieNight.Api",
            "Modules.MovieNight.Persistence", "Modules.MovieNight.Telegram", "Modules.MovieNight.Providers");

        Assert.Empty(offenders);
    }

    [Fact]
    public void Arch_ApiAndTelegram_DoNotReferenceDomain()
    {
        // Бот и API работают с моделями Application, а не с сущностями Domain (Domain ← Application ← Api/Telegram).
        Assert.Empty(Offenders("Api", "Modules.MovieNight.Domain"));
        Assert.Empty(Offenders("Telegram", "Modules.MovieNight.Domain"));
    }

    [Fact]
    public void Arch_ApiAndTelegram_DoNotReferencePersistenceOrProviders()
    {
        Assert.Empty(Offenders("Api", "Modules.MovieNight.Persistence", "Modules.MovieNight.Providers", "Microsoft.EntityFrameworkCore"));
        Assert.Empty(Offenders("Telegram", "Modules.MovieNight.Persistence", "Modules.MovieNight.Providers", "Microsoft.EntityFrameworkCore", "Modules.MovieNight.Api"));
    }

    [Fact]
    public void Arch_Providers_DoNotReferenceApiPersistenceOrTelegram()
    {
        Assert.Empty(Offenders("Providers", "Modules.MovieNight.Api", "Modules.MovieNight.Persistence", "Modules.MovieNight.Telegram",
            "Microsoft.EntityFrameworkCore", "Telegram.Bot"));
    }

    [Fact]
    public void Arch_Persistence_DoesNotReferenceApiTelegramOrProviders()
    {
        Assert.Empty(Offenders("Persistence", "Modules.MovieNight.Api", "Modules.MovieNight.Telegram", "Modules.MovieNight.Providers"));
    }

    [Fact]
    public void Arch_Module_DoesNotReferenceOtherModulesOrHost_InSourcesAndCsproj()
    {
        foreach (var (file, text) in Sources("."))
        {
            foreach (Match m in Regex.Matches(text, @"\bModules\.(\w+)"))
            {
                Assert.True(m.Groups[1].Value == "MovieNight", $"{file}: ссылка на другой модуль Modules.{m.Groups[1].Value}");
            }

            Assert.DoesNotContain("Bot.Host", text, StringComparison.Ordinal);
        }

        var csproj = File.ReadAllText(Path.Combine(Root.Value, "Modules.MovieNight.csproj"));
        var refs = Regex.Matches(csproj, "<ProjectReference Include=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(["..\\..\\Bot.Platform\\Bot.Platform.csproj"], refs);
    }

    [Fact]
    public void Arch_DomainLayer_ContainsCatalogTypes()
    {
        // Контроль, что проверка видит новый код 012: типы каталога существуют в слое Domain.
        var names = typeof(MovieNightModule).Assembly.GetTypes()
            .Where(t => t.Namespace == "Modules.MovieNight.Domain").Select(t => t.Name).ToHashSet();

        Assert.Contains("CatalogRules", names);
        Assert.Contains("TitleLinkParser", names);
        Assert.Contains("Title", names);
        Assert.Contains("CollectionEntry", names);
    }
}
