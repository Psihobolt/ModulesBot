using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Modules.MovieNight.Application;
using Modules.MovieNight.Domain;

namespace Modules.MovieNight.Tests.Helpers;

/// <summary>Текст исключения со всеми вложенными и сообщениями OptionsValidationException.</summary>
public static class ExceptionText
{
    public static string Flatten(Exception e)
    {
        var parts = new List<string>();
        for (Exception? x = e; x is not null; x = x.InnerException)
        {
            parts.Add(x.Message);
            if (x is Microsoft.Extensions.Options.OptionsValidationException v) parts.AddRange(v.Failures);
            if (x is AggregateException a) parts.AddRange(a.InnerExceptions.Select(Flatten));
        }

        return string.Join("\n", parts);
    }
}

/// <summary>
/// Подмена ITitleMetadataProvider (012 TEST-1): настраиваемые ответы, null (нет тайтла), исключения, шлюзы (задержка),
/// счётчики вызовов по методам. Отсутствующий ключ в словарях = провайдер вернул null.
/// </summary>
public sealed class FakeTitleProvider : ITitleMetadataProvider
{
    private int _search, _get, _find, _poster;

    public string Source => "tmdb";

    public bool IsEnabled { get; set; } = true;

    public Func<string, IReadOnlyList<TitleSearchHit>> OnSearch { get; set; } = _ => [];

    public ConcurrentDictionary<(TitleKind Kind, string Id), TitleMetadata> Metadata { get; } = new();

    public ConcurrentDictionary<string, TitleSearchHit> ImdbHits { get; } = new();

    public ConcurrentDictionary<(string Size, string File), PosterBytes> Posters { get; } = new();

    public Exception? SearchFailure { get; set; }

    public Exception? GetFailure { get; set; }

    public Exception? FindFailure { get; set; }

    public Exception? PosterFailure { get; set; }

    /// <summary>Шлюзы: вызываются после учёта вызова и до ответа (управляемый порядок шагов в гонках).</summary>
    public Func<Task>? BeforeSearch { get; set; }

    public Func<Task>? BeforeGet { get; set; }

    public Func<Task>? BeforePoster { get; set; }

    public ConcurrentQueue<string> SearchQueries { get; } = new();

    public int SearchCalls => Volatile.Read(ref _search);

    public int GetCalls => Volatile.Read(ref _get);

    public int FindCalls => Volatile.Read(ref _find);

    public int PosterCalls => Volatile.Read(ref _poster);

    public int TotalCalls => SearchCalls + GetCalls + FindCalls + PosterCalls;

    public void Add(TitleMetadata metadata) => Metadata[(metadata.Ref.Kind, metadata.Ref.ExternalId)] = metadata;

    public async Task<IReadOnlyList<TitleSearchHit>> SearchAsync(string query, CancellationToken ct)
    {
        Interlocked.Increment(ref _search);
        SearchQueries.Enqueue(query);
        if (BeforeSearch is { } gate) await gate();
        if (SearchFailure is { } failure) throw failure;
        return OnSearch(query);
    }

    public async Task<TitleMetadata?> GetAsync(TitleKind kind, string externalId, CancellationToken ct)
    {
        Interlocked.Increment(ref _get);
        if (BeforeGet is { } gate) await gate();
        if (GetFailure is { } failure) throw failure;
        return Metadata.TryGetValue((kind, externalId), out var m) ? m : null;
    }

    public Task<TitleSearchHit?> FindByImdbIdAsync(string imdbId, CancellationToken ct)
    {
        Interlocked.Increment(ref _find);
        if (FindFailure is { } failure) throw failure;
        return Task.FromResult(ImdbHits.TryGetValue(imdbId, out var h) ? h : null);
    }

    public async Task<PosterBytes?> GetPosterAsync(string size, string file, CancellationToken ct)
    {
        Interlocked.Increment(ref _poster);
        if (BeforePoster is { } gate) await gate();
        if (PosterFailure is { } failure) throw failure;
        return Posters.TryGetValue((size, file), out var p) ? p : null;
    }
}

public sealed record RecordedRequest(HttpMethod Method, Uri Uri, string? Authorization, string? Accept);

/// <summary>Фейковый primary handler именованного HttpClient: запись запросов, ответы из Responder. По умолчанию падает на любой запрос.</summary>
public sealed class FakeHttpHandler(string name) : HttpMessageHandler
{
    private readonly ConcurrentQueue<RecordedRequest> _requests = new();

    public IReadOnlyList<RecordedRequest> Requests => _requests.ToArray();

    public Func<HttpRequestMessage, HttpResponseMessage> Responder { get; set; } = r =>
        throw new InvalidOperationException($"Unexpected request to fake handler '{name}': {r.Method} {r.RequestUri}");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _requests.Enqueue(new RecordedRequest(
            request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), request.Headers.Accept.ToString()));
        try
        {
            return Task.FromResult(Responder(request));
        }
        catch (Exception e)
        {
            return Task.FromException<HttpResponseMessage>(e);
        }
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Bytes(HttpStatusCode status, byte[] data, string contentType)
    {
        var content = new ByteArrayContent(data);
        content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        return new HttpResponseMessage(status) { Content = content };
    }
}

/// <summary>Точка сбора: каждый участник ждёт, пока придут все (страховочный таймаут — только чтобы не повесить прогон).</summary>
public sealed class Rendezvous(int parties)
{
    private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _arrived;

    public int Arrived => Volatile.Read(ref _arrived);

    public bool Complete => _all.Task.IsCompletedSuccessfully;

    public async Task ArriveAsync()
    {
        if (Interlocked.Increment(ref _arrived) >= parties) _all.TrySetResult();
        await Task.WhenAny(_all.Task, Task.Delay(TimeSpan.FromSeconds(5)));
    }
}

/// <summary>Хуки хранилища каталога: журнал вызовов и шлюз перед вызовом метода (по имени).</summary>
public sealed class StoreHooks
{
    private readonly ConcurrentQueue<string> _calls = new();

    public IReadOnlyList<string> Calls => _calls.ToArray();

    public Func<string, Task>? Before { get; set; }

    internal void Record(string method) => _calls.Enqueue(method);

    internal Task BeforeAsync(string method) => Before?.Invoke(method) ?? Task.CompletedTask;
}

/// <summary>Обёртка над реальным ICatalogStore: пропускает вызовы через StoreHooks, не меняя поведение.</summary>
public class HookedStoreProxy : DispatchProxy
{
    public ICatalogStore Inner { get; set; } = null!;

    public StoreHooks Hooks { get; set; } = null!;

    public static ICatalogStore Wrap(ICatalogStore inner, StoreHooks hooks)
    {
        var proxy = Create<ICatalogStore, HookedStoreProxy>();
        var self = (HookedStoreProxy)(object)proxy;
        self.Inner = inner;
        self.Hooks = hooks;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var method = targetMethod!;
        Hooks.Record(method.Name);
        var type = method.ReturnType;
        if (type == typeof(Task)) return InvokeVoid(method, args);
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
        {
            return typeof(HookedStoreProxy)
                .GetMethod(nameof(InvokeGeneric), BindingFlags.Instance | BindingFlags.NonPublic)!
                .MakeGenericMethod(type.GetGenericArguments()[0])
                .Invoke(this, [method, args]);
        }

        return Call(method, args);
    }

    private async Task InvokeVoid(MethodInfo method, object?[]? args)
    {
        await Hooks.BeforeAsync(method.Name);
        await (Task)Call(method, args)!;
    }

    private async Task<T> InvokeGeneric<T>(MethodInfo method, object?[]? args)
    {
        await Hooks.BeforeAsync(method.Name);
        return await (Task<T>)Call(method, args)!;
    }

    private object? Call(MethodInfo method, object?[]? args)
    {
        try
        {
            return method.Invoke(Inner, args);
        }
        catch (TargetInvocationException e)
        {
            ExceptionDispatchInfo.Capture(e.InnerException!).Throw();
            throw;
        }
    }
}

/// <summary>Данные для тестов каталога.</summary>
public static class Samples
{
    public static ExternalTitleRef Ref(TitleKind kind, int id) => new("tmdb", kind, id.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static TitleMetadata Matrix(int id = 603, string? imdb = "tt0133093") => new(
        Ref(TitleKind.Movie, id), "Матрица", "The Matrix", 1999, ["Боевик", "Фантастика"], 136, null, null,
        "Программист Нео узнаёт правду о мире.", "abc123.jpg", imdb);

    public static TitleMetadata Breaking(int id = 1396, string? imdb = "tt0903747") => new(
        Ref(TitleKind.Series, id), "Во все тяжкие", "Breaking Bad", 2008, ["Драма", "Криминал"], null, 47, 5,
        "Учитель химии становится наркобароном.", "bb1.png", imdb);

    /// <summary>Тайтл с минимумом данных (все необязательные поля null / пусто).</summary>
    public static TitleMetadata Bare(TitleKind kind, int id, string name = "Безымянный", string? imdb = null) => new(
        Ref(kind, id), name, null, null, [], null, null, null, null, null, imdb);

    public static TitleSearchHit Hit(TitleMetadata m) => new(m.Ref, m.Name, m.OriginalName, m.Year, m.PosterFile);

    public static byte[] Png(int length = 64) => Enumerable.Range(0, length).Select(i => (byte)(i % 251)).ToArray();

    public static string KindText(TitleKind kind) => kind == TitleKind.Movie ? "movie" : "series";
}
