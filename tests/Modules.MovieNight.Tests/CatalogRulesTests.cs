using Modules.MovieNight.Domain;

namespace Modules.MovieNight.Tests;

// TEST-3 (012): AC-5 (нормализация запроса), AC-7 (TitleLinkParser), AC-10 (ключ кэша)
public class CatalogRulesTests
{
    [Theory]
    [InlineData("матрица", "матрица")]
    [InlineData("  матрица ", "матрица")]
    [InlineData("мат   рица", "мат рица")]
    [InlineData("мат\nрица", "мат рица")]
    [InlineData("мат\t\r\n  рица", "мат рица")]
    [InlineData("a b", "a b")]
    [InlineData(" a ", "a")]
    [InlineData("The Matrix", "The Matrix")]
    public void AC5_Normalize_CollapsesWhitespaceRunsAndTrims(string raw, string expected)
    {
        Assert.True(CatalogRules.TryNormalizeQuery(raw, out var query));
        Assert.Equal(expected, query);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t \r")]
    [InlineData("  ")]
    public void AC5_Normalize_EmptyAfterNormalization_IsRejected(string? raw)
    {
        Assert.False(CatalogRules.TryNormalizeQuery(raw, out _));
    }

    [Fact]
    public void AC5_Normalize_Length200IsOk_201IsRejected()
    {
        Assert.Equal(200, CatalogRules.QueryMaxLength);
        Assert.True(CatalogRules.TryNormalizeQuery(new string('я', 200), out var ok));
        Assert.Equal(200, ok.Length);
        Assert.False(CatalogRules.TryNormalizeQuery(new string('я', 201), out _));
    }

    [Fact]
    public void AC5_Normalize_LengthIsStringLength_NotCodePoints()
    {
        var hundred = string.Concat(Enumerable.Repeat("😀", 100)); // 200 UTF-16 единиц
        var hundredOne = string.Concat(Enumerable.Repeat("😀", 101)); // 202 единицы

        Assert.Equal(200, hundred.Length);
        Assert.True(CatalogRules.TryNormalizeQuery(hundred, out _));
        Assert.False(CatalogRules.TryNormalizeQuery(hundredOne, out _));
    }

    [Fact]
    public void AC5_Normalize_TrimmedBeforeLengthCheck()
    {
        Assert.True(CatalogRules.TryNormalizeQuery("   " + new string('a', 200) + "   ", out var q));
        Assert.Equal(200, q.Length);
    }

    [Fact]
    public void AC10_CacheKey_IsLowerInvariant_SameForDifferentCase()
    {
        Assert.Equal("матрица", CatalogRules.CacheKey("Матрица"));
        Assert.Equal(CatalogRules.CacheKey("THE MATRIX"), CatalogRules.CacheKey("the matrix"));
        Assert.Equal("the matrix", CatalogRules.CacheKey("The Matrix"));
    }

    [Fact]
    public void AC10_Limits_MatchSpec()
    {
        Assert.Equal(20, CatalogRules.MaxSearchResults);
        Assert.Equal(1000, CatalogRules.MaxCollectionSize);
        Assert.Equal(TimeSpan.FromDays(1), CatalogRules.SearchCacheLifetime);
    }

    // ---------------- AC-7: TitleLinkParser ----------------

    [Theory]
    [InlineData("матрица")]
    [InlineData("The Matrix")]
    [InlineData("tt123456")]          // 6 цифр — не ID
    [InlineData("tt12345678901")]     // 11 цифр — не ID
    [InlineData("TT0133093")]         // регистр ID значим
    [InlineData("tt0133093x")]
    [InlineData("tt 0133093")]
    [InlineData("httpfoo")]
    [InlineData("http")]
    [InlineData("www.themoviedb.org/movie/603")]  // без схемы — не ссылка
    [InlineData("themoviedb.org/movie/603")]
    [InlineData("2001")]
    public void AC7_NotLink_IsSearchByName(string query)
    {
        Assert.IsType<TitleLink.NotALink>(TitleLinkParser.Parse(query));
    }

    [Theory]
    [InlineData("https://www.themoviedb.org/movie/603", TitleKind.Movie, 603)]
    [InlineData("https://www.themoviedb.org/movie/603-the-matrix", TitleKind.Movie, 603)]
    [InlineData("https://www.themoviedb.org/movie/603-the-matrix?language=ru", TitleKind.Movie, 603)]
    [InlineData("https://www.themoviedb.org/movie/603#cast", TitleKind.Movie, 603)]
    [InlineData("https://www.themoviedb.org/movie/603/", TitleKind.Movie, 603)]
    [InlineData("https://www.themoviedb.org/movie/603/cast", TitleKind.Movie, 603)]
    [InlineData("https://www.themoviedb.org/tv/1399-game-of-thrones/season/1", TitleKind.Series, 1399)]
    [InlineData("https://www.themoviedb.org/tv/1399", TitleKind.Series, 1399)]
    [InlineData("https://themoviedb.org/movie/603", TitleKind.Movie, 603)]
    [InlineData("http://themoviedb.org/tv/1399-x", TitleKind.Series, 1399)]
    [InlineData("HTTPS://WWW.THEMOVIEDB.ORG/movie/603", TitleKind.Movie, 603)]
    [InlineData("https://WwW.TheMovieDB.org/tv/1", TitleKind.Series, 1)]
    [InlineData("HtTp://themoviedb.org/movie/7", TitleKind.Movie, 7)]
    [InlineData("https://www.themoviedb.org/movie/2147483647", TitleKind.Movie, int.MaxValue)]
    public void AC7_Tmdb_Supported(string link, TitleKind kind, int id)
    {
        var parsed = Assert.IsType<TitleLink.Tmdb>(TitleLinkParser.Parse(link));
        Assert.Equal(kind, parsed.Kind);
        Assert.Equal(id, parsed.Id);
    }

    [Theory]
    [InlineData("https://www.themoviedb.org/movie/2147483648")]   // больше int.MaxValue
    [InlineData("https://www.themoviedb.org/movie/99999999999999999999")]
    [InlineData("https://www.themoviedb.org/movie/0")]
    [InlineData("https://www.themoviedb.org/movie/")]
    [InlineData("https://www.themoviedb.org/movie")]
    [InlineData("https://www.themoviedb.org/movie/abc")]
    [InlineData("https://www.themoviedb.org/movie/603abc")]
    [InlineData("https://www.themoviedb.org/movie/-603")]
    [InlineData("https://www.themoviedb.org/person/287-brad-pitt")]
    [InlineData("https://www.themoviedb.org/")]
    [InlineData("https://www.themoviedb.org/search?query=matrix")]
    [InlineData("https://m.themoviedb.org/movie/603")]
    [InlineData("https://api.themoviedb.org/3/movie/603")]
    [InlineData("https://evil-themoviedb.org/movie/603")]
    [InlineData("https://themoviedb.org.evil.com/movie/603")]
    [InlineData("https://evil.com/?u=https://www.themoviedb.org/movie/603")]
    [InlineData("https://www.themoviedb.org.evil.com/tv/1")]
    public void AC7_TmdbLookalikes_AreUnsupported(string link)
    {
        Assert.IsType<TitleLink.Unsupported>(TitleLinkParser.Parse(link));
    }

    [Theory]
    [InlineData("https://www.imdb.com/title/tt0133093/")]
    [InlineData("https://www.imdb.com/title/tt0133093")]
    [InlineData("https://imdb.com/title/tt0133093/")]
    [InlineData("https://m.imdb.com/title/tt0133093/?ref_=x")]
    [InlineData("https://www.imdb.com/title/tt0133093/reviews/?ref_=tt_urv")]
    [InlineData("https://www.imdb.com/title/tt0133093#cast")]
    [InlineData("https://www.imdb.com/ru/title/tt0133093/")]
    [InlineData("https://www.imdb.com/en/title/tt0133093/fullcredits")]
    [InlineData("HTTPS://WWW.IMDB.COM/title/tt0133093/")]
    [InlineData("http://IMDB.com/title/tt0133093")]
    [InlineData("tt0133093")]
    public void AC7_Imdb_Supported_YieldsId(string link)
    {
        var parsed = Assert.IsType<TitleLink.Imdb>(TitleLinkParser.Parse(link));
        Assert.Equal("tt0133093", parsed.ImdbId);
    }

    [Theory]
    [InlineData("tt1234567", "tt1234567")]
    [InlineData("tt1234567890", "tt1234567890")]
    [InlineData("https://www.imdb.com/title/tt1234567890/", "tt1234567890")]
    [InlineData("https://www.imdb.com/title/tt7654321/", "tt7654321")]
    public void AC7_Imdb_IdLengthBoundariesInclusive(string link, string id)
    {
        Assert.Equal(id, Assert.IsType<TitleLink.Imdb>(TitleLinkParser.Parse(link)).ImdbId);
    }

    [Theory]
    [InlineData("https://www.imdb.com/title/tt123456/")]           // 6 цифр
    [InlineData("https://www.imdb.com/title/tt12345678901/")]      // 11 цифр
    [InlineData("https://www.imdb.com/title/tt0133093x/")]
    [InlineData("https://www.imdb.com/title/TT0133093/")]
    [InlineData("https://www.imdb.com/title/")]
    [InlineData("https://www.imdb.com/name/nm0000206/")]
    [InlineData("https://www.imdb.com/find?q=matrix")]
    [InlineData("https://www.imdb.com/eng/title/tt0133093/")]      // не две буквы
    [InlineData("https://www.imdb.com/e/title/tt0133093/")]
    [InlineData("https://www.imdb.com/1a/title/tt0133093/")]
    [InlineData("https://www.imdb.com/ru/en/title/tt0133093/")]
    [InlineData("https://pro.imdb.com/title/tt0133093/")]
    [InlineData("https://imdb.com.evil.net/title/tt0133093/")]
    [InlineData("https://notimdb.com/title/tt0133093/")]
    [InlineData("https://evil.net/?u=https://www.imdb.com/title/tt0133093/")]
    public void AC7_ImdbLookalikes_AreUnsupported(string link)
    {
        Assert.IsType<TitleLink.Unsupported>(TitleLinkParser.Parse(link));
    }

    [Theory]
    [InlineData("https://www.kinopoisk.ru/film/301/")]
    [InlineData("https://www.kinopoisk.ru/series/404900/")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://example.com")]
    [InlineData("http://example.com/movie/603")]
    [InlineData("https://")]
    [InlineData("http://")]
    [InlineData("https://not a url")]
    [InlineData("https://[bad")]
    [InlineData("https:///movie/603")]
    [InlineData("HTTP://%%%")]
    public void AC7_OtherOrUnparsableLinks_AreUnsupported(string link)
    {
        Assert.IsType<TitleLink.Unsupported>(TitleLinkParser.Parse(link));
    }
}
