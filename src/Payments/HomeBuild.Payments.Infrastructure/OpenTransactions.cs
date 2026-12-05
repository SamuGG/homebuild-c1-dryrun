using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HomeBuild.Payments.Infrastructure;

/// <summary>
/// C8 Lab 4: the transactions EF Core started in this scope (one request). Npgsql clears a transaction's
/// <see cref="DbTransaction.Connection"/> once it commits or rolls back, and throws from it once disposed, so "open" needs no bookkeeping.
/// </summary>
public sealed class OpenTransactions
{
    private readonly List<DbTransaction> started = [];

    public bool Any
    {
        get
        {
            lock (started)
            {
                return started.Exists(IsOpen);
            }
        }
    }

    private static bool IsOpen(DbTransaction transaction)
    {
        try
        {
            return transaction.Connection is not null;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    internal void Add(DbTransaction transaction)
    {
        lock (started)
        {
            started.RemoveAll(t => !IsOpen(t));
            started.Add(transaction);
        }
    }
}

/// <summary>C8 Lab 4: registered on every context, so the Stripe adapter can see a transaction any module opened.</summary>
public sealed class TrackOpenTransactions(OpenTransactions open) : DbTransactionInterceptor
{
    public override DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        open.Add(result);
        return result;
    }

    public override ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        open.Add(result);
        return ValueTask.FromResult(result);
    }
}
