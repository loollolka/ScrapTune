namespace ScrapTune.Core;

/// <summary>Periodic jobs that keep running while ScrapTune sits in the tray (player tracking, server wipes, Rust+).</summary>
public static class Background
{
    sealed record Job(string Name, TimeSpan Every, Func<CancellationToken, Task> Run);

    static readonly List<Job> Jobs = new()
    {
        new("tracking", TimeSpan.FromSeconds(60), PlayerTracker.PollAsync),
        new("server-wipes", TimeSpan.FromMinutes(5), ServerWatch.PollFavoritesAsync),
        new("rustplus", TimeSpan.FromSeconds(15), RustPlusService.PollAsync),
    };

    static CancellationTokenSource? _cts;

    public static void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        foreach (var job in Jobs) _ = Loop(job, _cts.Token);
    }

    public static void Stop()
    {
        _cts?.Cancel();
        _cts = null;
    }

    static async Task Loop(Job job, CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), ct).ContinueWith(_ => { });
        while (!ct.IsCancellationRequested)
        {
            try { await job.Run(ct); }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { Log.Error($"background {job.Name}", e); }
            try { await Task.Delay(job.Every, ct); }
            catch (OperationCanceledException) { return; }
        }
    }
}
