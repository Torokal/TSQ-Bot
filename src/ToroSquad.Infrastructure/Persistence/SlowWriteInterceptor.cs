using System.Data.Common;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ToroSquad.Infrastructure.Persistence;

/// <summary>
/// Logs every database write that took unusually long, and where the time went: SQLite has one writer at a time, so a write
/// that waited, a transaction that was held open and a commit the disk was slow to confirm look the same from outside
/// ("database is locked" somewhere else). One warning per transaction, or per statement that runs outside of one, naming the
/// tables written (which tells the part of the bot) — never a value, a parameter or the statement itself.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A transaction that is given up (an exception, an early return) is only disposed, which no interceptor is told: it is
/// noticed when its connection is closed right after.</item>
/// <item>A saved single row is a statement that returns something, outside of a transaction: SQLite commits it when its reader
/// is closed, so it is measured until then.</item>
/// <item>A write that never got the lock is an exception for its caller; the one that kept the lock is what is logged here.
/// Reads are not looked at: in WAL mode they neither block a writer nor wait for one.</item>
/// </list>
/// </remarks>
public sealed partial class SlowWriteInterceptor(ILogger<SlowWriteInterceptor> logger, TimeSpan threshold) : IDbTransactionInterceptor, IDbCommandInterceptor, IDbConnectionInterceptor
{
    public static readonly TimeSpan DefaultThreshold = TimeSpan.FromSeconds(2);

    private const int MaxTables = 16;

    private readonly ConditionalWeakTable<DbTransaction, Held> _transactions = [];

    /// <summary>The transaction last started on a connection: SQLite has at most one at a time.</summary>
    private readonly ConditionalWeakTable<DbConnection, Held> _connections = [];

    /// <summary>Single statements whose reader is still open, with the time they took so far.</summary>
    private readonly ConditionalWeakTable<DbDataReader, Reading> _readers = [];

    public SlowWriteInterceptor(ILogger<SlowWriteInterceptor> logger)
        : this(logger, DefaultThreshold)
    {
    }

    /// <summary>One transaction: how long it waited for the lock, since when it has it, and what it wrote.</summary>
    private sealed class Held(TimeSpan waited)
    {
        private string? _last;

        public TimeSpan Waited { get; } = waited;
        public long Since { get; } = Stopwatch.GetTimestamp();
        public List<string> Tables { get; } = [];
        public bool Ended { get; set; }

        public void Ran(string statement)
        {
            // Rows of one kind come as the same statement again and again.
            if (ReferenceEquals(statement, _last) || !MayWrite(statement))
                return;
            _last = statement;
            foreach (var table in TablesOf(statement))
            {
                if (Tables.Count < MaxTables && !Tables.Contains(table))
                    Tables.Add(table);
            }
        }
    }

    private sealed record Reading(TimeSpan Executed);

    // ---- transactions ------------------------------------------------------------------------------------------------

    public DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        Abandoned(connection);
        var held = new Held(eventData.Duration);
        _transactions.AddOrUpdate(result, held);
        _connections.AddOrUpdate(connection, held);
        return result;
    }

    public ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(TransactionStarted(connection, eventData, result));

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => Ended(transaction, eventData.Duration, "committed");

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Ended(transaction, eventData.Duration, "committed");
        return Task.CompletedTask;
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => Ended(transaction, eventData.Duration, "rolled back");

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Ended(transaction, eventData.Duration, "rolled back");
        return Task.CompletedTask;
    }

    public void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData) => Ended(transaction, eventData.Duration, "failed");

    public Task TransactionFailedAsync(DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Ended(transaction, eventData.Duration, "failed");
        return Task.CompletedTask;
    }

    public void ConnectionClosed(DbConnection connection, ConnectionEndEventData eventData) => Abandoned(connection);

    public Task ConnectionClosedAsync(DbConnection connection, ConnectionEndEventData eventData)
    {
        Abandoned(connection);
        return Task.CompletedTask;
    }

    private void Ended(DbTransaction transaction, TimeSpan ending, string outcome)
    {
        if (_transactions.TryGetValue(transaction, out var held))
            Log(held, ending, outcome);
    }

    private void Abandoned(DbConnection connection)
    {
        if (_connections.TryGetValue(connection, out var held))
            Log(held, TimeSpan.Zero, "given up");
    }

    private void Log(Held held, TimeSpan ending, string outcome)
    {
        if (held.Ended)
            return;
        held.Ended = true;
        var open = Stopwatch.GetElapsedTime(held.Since);
        if (held.Waited + open < threshold)
            return;
        logger.LogWarning("slow database write: {Tables} {Outcome} after {TotalMs} ms: waited {WaitMs} ms for the lock, held it for {HeldMs} ms, of which the end took {EndMs} ms",
            held.Tables.Count > 0 ? string.Join(", ", held.Tables) : "a transaction without a write", outcome, (long)(held.Waited + open).TotalMilliseconds, (long)held.Waited.TotalMilliseconds,
            (long)open.TotalMilliseconds, (long)ending.TotalMilliseconds);
    }

    // ---- statements ----------------------------------------------------------------------------------------------------

    public DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        if (!InTransaction(command) && MayWrite(command.CommandText))
            _readers.AddOrUpdate(result, new Reading(eventData.Duration));
        return result;
    }

    public ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(ReaderExecuted(command, eventData, result));

    /// <summary>Called once the reader is closed, which is when SQLite has committed the statement.</summary>
    public InterceptionResult DataReaderDisposing(DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
    {
        if (_readers.TryGetValue(eventData.DataReader, out var reading))
        {
            _readers.Remove(eventData.DataReader);
            Single(command, reading.Executed + eventData.Duration, "done");
        }

        return result;
    }

    public int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        if (!InTransaction(command))
            Single(command, eventData.Duration, "done");
        return result;
    }

    public ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(NonQueryExecuted(command, eventData, result));

    public void CommandFailed(DbCommand command, CommandErrorEventData eventData)
    {
        if (!InTransaction(command))
            Single(command, eventData.Duration, "failed");
    }

    public Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        CommandFailed(command, eventData);
        return Task.CompletedTask;
    }

    /// <summary>Notes what the statement wrote if it is part of a transaction, which is logged as a whole.</summary>
    private bool InTransaction(DbCommand command)
    {
        if (command.Transaction is not { } transaction || !_transactions.TryGetValue(transaction, out var held))
            return false;
        held.Ran(command.CommandText);
        return true;
    }

    private void Single(DbCommand command, TimeSpan took, string outcome)
    {
        if (took >= threshold && MayWrite(command.CommandText) && string.Join(", ", TablesOf(command.CommandText).Distinct(StringComparer.Ordinal).Take(MaxTables)) is { Length: > 0 } tables)
            logger.LogWarning("slow database write: {Tables} {Outcome} after {TotalMs} ms (a single statement: waiting, writing and commit together)", tables, outcome, (long)took.TotalMilliseconds);
    }

    private static bool MayWrite(string statement) => !statement.StartsWith("SELECT", StringComparison.Ordinal) && !statement.StartsWith("PRAGMA", StringComparison.Ordinal);

    /// <summary>What a statement writes, as "UPDATE table": the verb and the table's name are all that is taken from it.</summary>
    private static IEnumerable<string> TablesOf(string statement) => Write().Matches(statement).Select(m => m.Groups[1].Value + " " + m.Groups[2].Value);

    [GeneratedRegex("""(?:^|;)\s*(INSERT|UPDATE|DELETE)(?:\s+OR\s+[A-Z]+)?(?:\s+INTO|\s+FROM)?\s+"?([A-Za-z_][A-Za-z0-9_]*)""")]
    private static partial Regex Write();
}
