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
        if(runtime!=null && new[]{"dwmapi.dll","ue4ss/UE4SS.dll","ue4ss/UE4SS-settings.ini","ue4ss/Mods/shared/UEHelpers/UEHelpers.lua"}.Any(p=>!runtime.ContainsKey(p)))
            throw new InvalidDataException("Prepared stats runtime is missing a required dependency.");
        return store.InstallLocalScoreboard(output, runtime);
    }
}
