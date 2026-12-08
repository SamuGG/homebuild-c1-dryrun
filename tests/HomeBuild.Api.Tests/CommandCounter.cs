using System.Data.Common;

using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HomeBuild.Api.Tests;

/// <summary>C3 Lab 4: counts the SQL commands EF Core sends, across every context it's added to.</summary>
public sealed class CommandCounter : DbCommandInterceptor
{
    private int _count;
    private readonly List<string> _commands = [];

    public int Count => _count;

    public IReadOnlyList<string> Commands { get { lock (_commands) { return [.. _commands]; } } }

    public void Reset()
    {
        Interlocked.Exchange(ref _count, 0);
        lock (_commands) { _commands.Clear(); }
    }

    private void Record(DbCommand command)
    {
        Interlocked.Increment(ref _count);
        lock (_commands) { _commands.Add(command.CommandText); }
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Record(command);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Record(command);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Record(command);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }
}