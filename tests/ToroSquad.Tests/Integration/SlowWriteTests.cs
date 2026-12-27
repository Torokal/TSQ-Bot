using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using ToroSquad.Infrastructure.Hosting;
using ToroSquad.Infrastructure.Persistence;
using ToroSquad.Modules.Lfg.Application;
using ToroSquad.Modules.Live.Application;
using ToroSquad.Modules.Live.Domain;
using ToroSquad.Modules.Live.Persistence;
using ToroSquad.Modules.Live.Providers;
using ToroSquad.Tests.Support;

namespace ToroSquad.Tests.Integration;

/// <summary>
/// What a stalled database write costs and what is known about it afterwards: on real SQLite files, with another connection
/// holding the write lock as a stalled writer does.
/// </summary>
public sealed class SlowWriteTests
{
    private const string Secret = "a value that must not be logged";
    private static readonly CancellationToken Ct = CancellationToken.None;

    // ---- the log --------------------------------------------------------------------------------------------------------

    private sealed class Notes(DbContextOptions<Notes> options) : DbContext(options)
    {
        public DbSet<Note> Written => Set<Note>();
        public DbSet<Other> Others => Set<Other>();
    }

    private sealed class Note
    {
        public int Id { get; set; }
        public string Text { get; set; } = "";
    }

    private sealed class Other
    {
        public int Id { get; set; }
        public string Text { get; set; } = "";
    }

    /// <summary>A database file of its own, the interceptor with a short threshold, and what it logged.</summary>
    private sealed class Db : IAsyncDisposable
    {
        private readonly string _file = Path.Combine(Path.GetTempPath(), "torosquad-slow-" + Guid.NewGuid().ToString("N") + ".db");

        public CapturingLoggers Log { get; } = new();

        public IEnumerable<string> Warnings => Log.Lines.Where(l => l.StartsWith("slow database write", StringComparison.Ordinal) && !l.Contains("{Outcome}", StringComparison.Ordinal)); // without the template

        public static async Task<Db> CreateAsync()
        {
            var db = new Db();
            await using var context = db.Open(TimeSpan.FromHours(1));
            await context.Database.EnsureCreatedAsync(Ct);
            await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", Ct);
            return db;
        }

        public Notes Open(TimeSpan threshold, int timeoutSeconds = 30) => new(new DbContextOptionsBuilder<Notes>()
            .UseSqlite(new SqliteConnectionStringBuilder { DataSource = _file, Pooling = false, DefaultTimeout = timeoutSeconds }.ToString())
            .AddInterceptors(new Signal(this), new SlowWriteInterceptor(Log.For<SlowWriteInterceptor>(), threshold)).Options);

        /// <summary>Runs the write while another writer has the lock, which it keeps until the write gave up or for this long after it began (a second).</summary>
        public async Task WhileLockedAsync(Func<Task> write, int seconds = 1)
        {
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _file, Pooling = false }.ToString());
            await connection.OpenAsync(Ct);
            await using var transaction = connection.BeginTransaction(deferred: false);
            using var began = _began = new ManualResetEventSlim();
            using var over = new ManualResetEventSlim();
            // A thread of its own: a pool full of other tests' waiting writes must not make this lock last longer.
            var holder = new Thread(() =>
            {
                began.Wait();
                over.Wait(TimeSpan.FromSeconds(seconds));
                transaction.Rollback();
            });
            holder.Start();
            try
            {
                await write();
            }
            finally
            {
                _began = null;
                began.Set();
                over.Set();
                holder.Join();
            }
        }

        private ManualResetEventSlim? _began;

        /// <summary>Says when a write begins, so a busy machine does not turn a wait into none.</summary>
        private sealed class Signal(Db db) : IDbTransactionInterceptor, IDbCommandInterceptor
        {
            public ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
            {
                db._began?.Set();
                return ValueTask.FromResult(result);
            }

            public ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
            {
                db._began?.Set();
                return ValueTask.FromResult(result);
            }
        }

        public ValueTask DisposeAsync()
        {
            foreach (var file in new[] { _file, _file + "-wal", _file + "-shm" })
                File.Delete(file);
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task A_transaction_that_waited_for_the_lock_is_logged_once_with_what_it_wrote_and_where_the_time_went()
    {
        await using var db = await Db.CreateAsync();
        await using (var context = db.Open(TimeSpan.FromMilliseconds(300)))
        {
            context.AddRange(new Note { Text = Secret }, new Other { Text = Secret });
            await db.WhileLockedAsync(() => context.SaveChangesAsync(Ct));
        }

        var line = db.Warnings.Should().ContainSingle().Subject;
        line.Should().MatchRegex(@"^slow database write: INSERT (Written, INSERT Others|Others, INSERT Written) committed after \d+ ms: waited \d+ ms for the lock, held it for \d+ ms, of which the end took \d+ ms$");
        Number(line, @"waited (\d+) ms").Should().BeGreaterThan(300);
        db.Log.Lines.Should().NotContain(l => l.Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_transaction_that_keeps_the_lock_is_named_too()
    {
        await using var db = await Db.CreateAsync();
        await using var context = db.Open(TimeSpan.FromMilliseconds(300));
        await using (var transaction = await context.Database.BeginTransactionAsync(Ct))
        {
            await context.Written.Where(n => n.Text == Secret).ExecuteDeleteAsync(Ct);
            await Task.Delay(500, Ct);
            await transaction.RollbackAsync(Ct);
        }

        var line = db.Warnings.Should().ContainSingle().Subject;
        line.Should().StartWith("slow database write: DELETE Written rolled back after");
        Number(line, @"held it for (\d+) ms").Should().BeGreaterThan(400).And.BeGreaterThan(Number(line, @"waited (\d+) ms"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_transaction_that_is_given_up_is_named_when_its_connection_closes(bool failed)
    {
        await using var db = await Db.CreateAsync();
        await using (var context = db.Open(TimeSpan.FromMilliseconds(300)))
        {
            await using (await context.Database.BeginTransactionAsync(Ct))
            {
                await context.Written.ExecuteDeleteAsync(Ct);
                await Task.Delay(400, Ct);
                if (failed)
                {
                    var write = () => context.Database.ExecuteSqlRawAsync("INSERT INTO nowhere VALUES (1);", Ct);
                    await write.Should().ThrowAsync<SqliteException>();
                }
            }

            db.Warnings.Should().ContainSingle().Which.Should().StartWith("slow database write: DELETE Written" + (failed ? ", INSERT nowhere" : "") + " given up after");

            // The next one on the same connection is another one.
            await using var next = await context.Database.BeginTransactionAsync(Ct);
            await context.Others.ExecuteDeleteAsync(Ct);
            await next.CommitAsync(Ct);
        }

        db.Warnings.Should().ContainSingle();
    }

    [Fact]
    public async Task A_single_saved_row_is_measured_until_the_disk_has_it()
    {
        await using var db = await Db.CreateAsync();
        await using var context = db.Open(TimeSpan.FromMilliseconds(300));
        await context.Database.OpenConnectionAsync(Ct);
        // The statement returns its row before SQLite commits: a slow disk shows only after that.
        SQLitePCL.raw.sqlite3_commit_hook(((SqliteConnection)context.Database.GetDbConnection()).Handle, _ =>
        {
            Thread.Sleep(400);
            return 0;
        }, null);
        context.Add(new Note { Text = Secret });
        await context.SaveChangesAsync(Ct);
        db.Warnings.Should().ContainSingle().Which.Should().StartWith("slow database write: INSERT Written done after").And.Contain("a single statement");

        context.Written.Local.Single().Text = "another";
        await context.SaveChangesAsync(Ct);
        db.Warnings.Should().HaveCount(2).And.Contain(l => l.StartsWith("slow database write: UPDATE Written done after", StringComparison.Ordinal));
        db.Log.Lines.Should().NotContain(l => l.Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reads_and_repeated_rows_do_not_hide_what_a_transaction_wrote()
    {
        await using var db = await Db.CreateAsync();
        await using var context = db.Open(TimeSpan.Zero);
        await using (var transaction = await context.Database.BeginTransactionAsync(Ct))
        {
            for (var i = 0; i < 20; i++)
                await context.Written.Where(n => n.Id == i).ToListAsync(Ct);
            for (var i = 0; i < 20; i++)
                context.Add(new Note { Text = Secret });
            await context.SaveChangesAsync(Ct);
            await context.Others.ExecuteDeleteAsync(Ct);
            await transaction.CommitAsync(Ct);
        }

        db.Warnings.Should().ContainSingle().Which.Should().StartWith("slow database write: INSERT Written, DELETE Others committed after");
    }

    private static int Number(string line, string pattern) =>
        int.Parse(System.Text.RegularExpressions.Regex.Match(line, pattern).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_single_statement_is_logged_when_it_waited_and_when_it_gave_up()
    {
        await using var db = await Db.CreateAsync();
        await using (var context = db.Open(TimeSpan.FromMilliseconds(300)))
        {
            await db.WhileLockedAsync(() => context.Written.ExecuteUpdateAsync(s => s.SetProperty(n => n.Text, Secret), Ct));
        }

        db.Warnings.Should().ContainSingle().Which.Should().StartWith("slow database write: UPDATE Written done after");
        await using (var context = db.Open(TimeSpan.FromMilliseconds(300), timeoutSeconds: 1))
        {
            var write = () => db.WhileLockedAsync(() => context.Written.ExecuteDeleteAsync(Ct), seconds: 60);
            (await write.Should().ThrowAsync<SqliteException>()).Which.SqliteErrorCode.Should().Be(5);
        }

        db.Warnings.Should().HaveCount(2).And.Contain(l => l.StartsWith("slow database write: DELETE Written failed after", StringComparison.Ordinal));
        db.Log.Lines.Should().NotContain(l => l.Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Ordinary_writes_and_slow_reads_are_not_logged()
    {
        await using var db = await Db.CreateAsync();
        await using (var context = db.Open(SlowWriteInterceptor.DefaultThreshold))
        {
            context.AddRange(new Note { Text = "one" }, new Other { Text = "two" });
            await context.SaveChangesAsync(Ct);
            await context.Written.ExecuteDeleteAsync(Ct);
        }

        await using (var context = db.Open(TimeSpan.Zero))
        {
            (await context.Others.ToListAsync(Ct)).Should().ContainSingle();
            await context.Database.ExecuteSqlRawAsync("PRAGMA user_version;", Ct);
        }

        db.Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task The_bots_own_context_is_watched()
    {
        await using var host = await TestHost.CreateAsync();
        host.Services.GetRequiredService<SlowWriteInterceptor>().Should().NotBeNull();
        await host.InScopeAsync(sp =>
        {
            var options = sp.GetRequiredService<DbContextOptions<ToroDbContext>>();
            options.Extensions.OfType<Microsoft.EntityFrameworkCore.Infrastructure.CoreOptionsExtension>().Single().Interceptors
                .Should().Contain(sp.GetRequiredService<SlowWriteInterceptor>());
            return Task.CompletedTask;
        });
    }

    // ---- who does not need the lock --------------------------------------------------------------------------------------------

    /// <summary>The write lock of the bot's own database, taken by somebody else until it is disposed.</summary>
    private static async Task<SqliteConnection> LockAsync(TestHost host)
    {
        var connection = new SqliteConnection(DatabaseMaintenance.ConnectionString(host.Services.GetRequiredService<DatabaseLocation>().Path));
        await connection.OpenAsync(Ct);
        await using var begin = connection.CreateCommand();
        begin.CommandText = "BEGIN IMMEDIATE;";
        await begin.ExecuteNonQueryAsync(Ct);
        return connection;
    }

    private static async Task UnlockAsync(SqliteConnection connection)
    {
        await using (var end = connection.CreateCommand())
        {
            end.CommandText = "ROLLBACK;";
            await end.ExecuteNonQueryAsync(Ct);
        }

        await connection.DisposeAsync();
    }

    [Fact]
    public async Task The_minutely_lfg_expiry_does_not_wait_for_the_write_lock_when_nothing_is_due()
    {
        await using var host = await TestHost.CreateAsync();
        var blocker = await LockAsync(host);
        var pass = host.InScopeAsync(sp => sp.GetRequiredService<LfgService>().ExpireDueAsync(Ct));
        (await pass.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Should().BeEmpty();
        await UnlockAsync(blocker);
    }

    [Fact]
    public async Task A_live_answer_counts_although_the_health_of_its_provider_cannot_be_stored()
    {
        await using var bed = await LiveBed.CreateAsync();
        await bed.PollAsync();
        // Only this table refuses writes: what the stall did to the health row, without waiting for a timeout.
        await SqlAsync(bed, "CREATE TRIGGER refuse BEFORE UPDATE ON live_provider_state BEGIN SELECT RAISE(ABORT, 'synthetic'); END;");
        bed.Twitch.GoLive(LiveBed.Toro, LiveBed.Stream("t1", bed.Now, "Yayın"));
        await bed.StepAsync(TimeSpan.FromSeconds(30));
        bed.Messages.Should().ContainSingle("the stream is announced in the very round that saw it");
        (await HealthAsync(bed)).Should().OnlyContain(h => h.LastAttemptAt < bed.Now, "nothing could be stored");
        bed.Host.Services.GetRequiredService<LiveHealth>().Feed(LivePlatform.Twitch).LastSuccessAt.Should().Be(bed.Now);

        await SqlAsync(bed, "DROP TRIGGER refuse;");
        await bed.StepAsync(TimeSpan.FromSeconds(30));
        (await HealthAsync(bed)).Should().HaveCount(2).And.OnlyContain(h => h.LastAttemptAt == bed.Now && h.LastSuccessAt == bed.Now && h.ConsecutiveFailures == 0);
        bed.Messages.Should().ContainSingle();
        bed.EveryonePings.Should().Be(1);
    }

    [Fact]
    public async Task A_tick_without_a_due_provider_stores_no_health()
    {
        await using var bed = await LiveBed.CreateAsync();
        await bed.PollAsync();
        var at = bed.Now;
        await bed.StepAsync(TimeSpan.FromSeconds(10));
        bed.Twitch.Calls.Should().Be(1);
        (await HealthAsync(bed)).Should().OnlyContain(h => h.LastAttemptAt == at);
    }

    [Fact]
    public async Task One_failing_platform_and_one_healthy_one_are_each_stored_as_they_are()
    {
        await using var bed = await LiveBed.CreateAsync();
        bed.Kick.Failure = LiveProviderOutcome.TransportError;
        await bed.PollAsync();
        var health = await HealthAsync(bed);
        health.Single(h => h.Key == LivePoller.ProviderKey(LivePlatform.Twitch)).Should().Match<LiveProviderStateEntity>(h => h.ConsecutiveFailures == 0 && h.LastSuccessAt == bed.Now);
        health.Single(h => h.Key == LivePoller.ProviderKey(LivePlatform.Kick)).Should().Match<LiveProviderStateEntity>(h => h.ConsecutiveFailures == 1 && h.LastSuccessAt == null && h.LastErrorAt == bed.Now);
    }

    private static Task SqlAsync(LiveBed bed, string sql) => bed.Host.InScopeAsync(sp => sp.GetRequiredService<ToroDbContext>().Database.ExecuteSqlRawAsync(sql, Ct));

    private static Task<List<LiveProviderStateEntity>> HealthAsync(LiveBed bed) =>
        bed.Host.InScopeAsync(sp => sp.GetRequiredService<ToroDbContext>().Set<LiveProviderStateEntity>().AsNoTracking().ToListAsync(Ct));
}
