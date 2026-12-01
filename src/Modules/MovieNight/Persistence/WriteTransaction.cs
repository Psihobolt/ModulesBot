using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Modules.MovieNight.Persistence;

/// <summary>
/// Транзакция записи SQLite: BEGIN IMMEDIATE (блокировка записи сразу), поэтому «прочитать → проверить → записать»
/// сериализуется между запросами. SQLITE_BUSY/LOCKED/CONSTRAINT — повтор всей операции (до MaxAttempts).
/// </summary>
internal static class WriteTransaction
{
    private const int MaxAttempts = 3;
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;
    private const int SqliteConstraint = 19;

    public static async Task<T> RunAsync<T>(DbContext db, ILogger logger, Func<Task<T>> operation, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            db.ChangeTracker.Clear();
            try
            {
                return await RunOnceAsync(db, operation, ct);
            }
            catch (Exception e) when (attempt < MaxAttempts && IsRetryable(e))
            {
                logger.LogWarning(
                    "MovieNight write attempt {Attempt} failed with a retryable database error ({Type}).",
                    attempt,
                    e.GetType().Name);
            }
        }
    }

    private static async Task<T> RunOnceAsync<T>(DbContext db, Func<Task<T>> operation, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var connection = (SqliteConnection)db.Database.GetDbConnection();
            await using var transaction = connection.BeginTransaction(deferred: false);
            await db.Database.UseTransactionAsync(transaction, ct);
            try
            {
                var result = await operation();
                await transaction.CommitAsync(ct);
                return result;
            }
            finally
            {
                await db.Database.UseTransactionAsync(null, ct);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static bool IsRetryable(Exception? exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (e is SqliteException { SqliteErrorCode: SqliteBusy or SqliteLocked or SqliteConstraint })
            {
                return true;
            }
        }

        return false;
    }
}
