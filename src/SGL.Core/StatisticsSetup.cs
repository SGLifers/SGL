namespace SGL.Core;

/// <summary>Install only the stats collector and its pinned runtime, in one backed-up transaction.</summary>
public static class StatisticsSetup
{
    public static async Task<string?> EnsureAsync(ModStore store, string cache, string output,
        CancellationToken cancel = default, HttpMessageHandler? handler = null,
        Func<Task<Dictionary<string, byte[]>>>? prepareRuntime = null)
    {
        cancel.ThrowIfCancellationRequested();
        if (store.LocalScoreboardCurrent()) return null;
        if (store.GameIsRunning) throw new InvalidOperationException("Close Splitgate to finish automatic stats setup.");
        Dictionary<string, byte[]>? runtime = null;
        if (!store.StatisticsRuntimeReady)
            runtime = prepareRuntime == null ? await ModRuntime.Prepare(cache, cancel, handler) : await prepareRuntime();
        cancel.ThrowIfCancellationRequested();
        return store.InstallLocalScoreboard(output, runtime);
    }
}
