using Microsoft.EntityFrameworkCore;

namespace TRAMSAPI.Infrastructure.Persistence;

internal static class ExecutionStrategyExtensions
{
    public static Task ExecuteInTransactionAsync(
        this DbContext context,
        Func<CancellationToken, Task> operation,
        CancellationToken ct = default) =>
        context.ExecuteInTransactionAsync(async token =>
        {
            await operation(token);
            return true;
        }, ct);

    public static async Task<TResult> ExecuteInTransactionAsync<TResult>(
        this DbContext context,
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken ct = default)
    {
        if (!context.Database.IsRelational())
        {
            var nonRelResult = await operation(ct);
            if (context is ApplicationDbContext nonRelAppDb)
                nonRelAppDb.FlushDeferredTransactionAudits();
            return nonRelResult;
        }

        // Participate in an existing ambient transaction via a PostgreSQL savepoint when nested.
        if (context.Database.CurrentTransaction != null)
        {
            var spName = $"sp_{Guid.NewGuid():N}";
            await context.Database.CurrentTransaction.CreateSavepointAsync(spName, ct);
            try
            {
                var result = await operation(ct);
                await context.Database.CurrentTransaction.ReleaseSavepointAsync(spName, ct);
                return result;
            }
            catch
            {
                if (context is ApplicationDbContext failedAppDb)
                    failedAppDb.ClearDeferredTransactionAudits();
                await context.Database.CurrentTransaction.RollbackToSavepointAsync(spName, CancellationToken.None);
                throw;
            }
        }

        var strategy = context.Database.CreateExecutionStrategy();
        var attempt = 0;

        return await strategy.ExecuteAsync(async () =>
        {
            // Clear stale tracked entities if NpgsqlRetryingExecutionStrategy retries after a transient failure.
            if (attempt++ > 0)
            {
                context.ChangeTracker.Clear();
                if (context is ApplicationDbContext retryAppDb)
                    retryAppDb.ClearDeferredTransactionAudits();
            }

            await using var tx = await context.Database.BeginTransactionAsync(ct);
            try
            {
                var result = await operation(ct);
                await tx.CommitAsync(ct);
                if (context is ApplicationDbContext committedAppDb)
                    committedAppDb.FlushDeferredTransactionAudits();
                return result;
            }
            catch
            {
                if (context is ApplicationDbContext failedAppDb)
                    failedAppDb.ClearDeferredTransactionAudits();
                await tx.RollbackAsync(CancellationToken.None);
                throw;
            }
        });
    }
}
