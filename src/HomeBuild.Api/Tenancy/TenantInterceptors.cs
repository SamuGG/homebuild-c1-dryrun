using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HomeBuild.Api.Tenancy;

/// <summary>
/// Layer 2 of tenant isolation: sets <c>app.tenant_id</c>, which the row-level security policies read, inside the transaction
/// each command runs in. <c>set_config(…, true)</c> is transaction-local, so the value never outlives the transaction on a pooled connection.
/// </summary>
internal sealed class TenantTransactionInterceptor(ITenantContext tenant) : DbTransactionInterceptor
{
    public override DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        using var command = SetTenant(connection, result);
        command?.ExecuteNonQuery();
        return result;
    }

    public override async ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        await using var command = SetTenant(connection, result);
        if (command is not null)
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return result;
    }

    private DbCommand? SetTenant(DbConnection connection, DbTransaction transaction)
    {
        if (tenant.TenantId is not { } id)
        {
            return null;
        }

        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT set_config('app.tenant_id', @tenant, true)";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "tenant";
        parameter.Value = id.ToString();
        command.Parameters.Add(parameter);
        return command;
    }
}

/// <summary>
/// For commands outside an explicit transaction (queries): prepends the setting to the same batch, which PostgreSQL runs as one
/// implicit transaction. Commands inside a transaction are left alone: the transaction interceptor already set it, and prefixing
/// SaveChanges batches would break their row counts.
/// </summary>
internal sealed class TenantCommandInterceptor(ITenantContext tenant) : DbCommandInterceptor
{
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Prefix(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Prefix(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Prefix(command);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Prefix(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Prefix(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Prefix(command);
        return ValueTask.FromResult(result);
    }

    private void Prefix(DbCommand command)
    {
        if (command.Transaction is null && tenant.TenantId is { } id)
        {
            // SET LOCAL returns no result set, so the query's own result stays first for EF's reader. The id is a parsed Guid.
            command.CommandText = $"SET LOCAL app.tenant_id = '{id}';\n" + command.CommandText;
        }
    }
}
