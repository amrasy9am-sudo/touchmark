using System.Threading.Channels;
using Hangfire;

namespace Touchmark.Api.Platform;

/// <summary>
/// The outbox. A job is written in the same transaction as the change that needs it, so work is never promised
/// without being remembered. After the commit this service hands it to Hangfire, which runs and retries it.
/// </summary>
public sealed class JobQueue
{
    private readonly Channel<bool> _bell = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    public void Ring() => _bell.Writer.TryWrite(true);
    public async Task Wait(TimeSpan most, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop); limit.CancelAfter(most);
        try { await _bell.Reader.ReadAsync(limit.Token); } catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
    }
}

public sealed class OutboxDispatcher(Db db, JobQueue queue, IBackgroundJobClient hangfire, ILogger<OutboxDispatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using (var tx = await db.System())
                {
                    // Also takes back work that has gone quiet, because its server stopped half way. Every job is safe to run twice.
                    var due = await tx.Rows("""
                        update job set state = 'running', started_at = now(), seen_at = now() where id in (select id from job
                          where (state = 'waiting' and run_after <= now()) or (state = 'running' and coalesce(seen_at, started_at) < now() - interval '45 seconds')
                          order by run_after limit 20 for update skip locked) returning id
                        """);
                    foreach (var j in due) { var id = j.Get<long>("id"); hangfire.Enqueue<JobRunner>(r => r.Run(id, null, CancellationToken.None)); }
                    await tx.Commit();
                }
                await queue.Wait(TimeSpan.FromSeconds(15), stop);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { log.LogError(e, "The dispatcher stumbled"); await Task.Delay(5000, stop).ContinueWith(_ => { }, CancellationToken.None); }
        }
    }
}

public sealed class JobRunner(Db db, IServiceProvider services, ILogger<JobRunner> log)
{
    private const int Tries = 4;

    /// <summary>
    /// One page is read at a time, because reading takes memory. The gate lives in this process and dies with it.
    /// A lock kept in the database would outlive a server that stopped half way, and hold up everybody's work.
    /// </summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>The job table decides what is tried again and when. Hangfire only runs it, so there is one record of the truth.</summary>
    [AutomaticRetry(Attempts = 0)]
    public async Task Run(long id, Hangfire.Server.PerformContext? context, CancellationToken stop)
    {
        await Gate.WaitAsync(stop);
        try
        {
            Row? job;
            await using (var tx = await db.System()) { job = await tx.One("update job set tries = tries + 1, state = 'running', started_at = now(), seen_at = now() where id = @id and state in ('waiting', 'running') returning tenant_id, kind, target, tries", new { id }); await tx.Commit(); }
            if (job is null) return;
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var alive = StayAlive(id, over.Token);
            try
            {
                switch (job.Get<string>("kind"))
                {
                    case "read": await services.GetRequiredService<Reading.ReadingService>().Run(job.Get<Guid>("tenantId"), job.Get<Guid>("target"), stop); break;
                    case "bank_live": await Modules.Suppliers.MakeLive(db, job.Get<Guid>("tenantId"), job.Get<Guid>("target")); break;
                    default: throw new InvalidOperationException("Unknown kind of job");
                }
                await Finish(id, "done", null, null);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // The server is closing. The next one starts it afresh, and this try does not count.
                await using var tx = await db.System(); await tx.Run("update job set state = 'waiting', tries = tries - 1, run_after = now() where id = @id", new { id }); await tx.Commit();
            }
            catch (Exception e)
            {
                log.LogWarning(e, "Job {Id} failed", id);
                var tries = job.Get<int>("tries"); var why = e is Problem p ? p.Title : "Something unexpected happened. The details are in the server log.";
                if (tries >= Tries) await Finish(id, "stuck", why, null); else await Finish(id, "waiting", why, Pauses[tries - 1]);
            }
            finally { await over.CancelAsync(); await alive; }
        }
        finally { Gate.Release(); }
    }

    private static readonly int[] Pauses = [15, 60, 300];

    private async Task StayAlive(long id, CancellationToken over)
    {
        while (true)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), over);
                await using var tx = await db.System(); await tx.Run("update job set seen_at = now() where id = @id and state = 'running'", new { id }); await tx.Commit();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { log.LogWarning(e, "Job {Id} could not say that it is alive", id); }
        }
    }

    private async Task Finish(long id, string state, string? message, int? pause)
    {
        await using var tx = await db.System();
        await tx.Run("update job set state = @state, message = @message, finished_at = case when @state = 'waiting' then null else now() end, run_after = now() + make_interval(secs => @pause) where id = @id", new { id, state, message, pause = pause ?? 0 });
        await tx.Commit();
    }

    /// <summary>Demo companies end after two hours. Everything they own goes with them.</summary>
    public async Task Sweep()
    {
        await using var tx = await db.System();
        foreach (var t in await tx.Rows("select id from tenant where expires_at < now() limit 50")) await Demo.Seeder.Remove(tx, t.Get<Guid>("id"));
        await tx.Run("delete from user_session where expires_at < now()");
        await tx.Run("delete from job where state = 'done' and finished_at < now() - interval '7 days'");
        await tx.Commit();
    }
}
