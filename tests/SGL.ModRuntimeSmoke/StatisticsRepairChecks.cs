using System.Text;
using SGL.Core;

static class StatisticsRepairChecks
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static async Task Run(string fixture, string cache, Dictionary<string,byte[]> files)
    {
        const string dll = "ue4ss/UE4SS.dll", layout = "ue4ss/VTableLayout.ini";
        const string list = "ue4ss/Mods/mods.txt", settings = "ue4ss/UE4SS-settings.ini";
        string output = Path.Combine(fixture, "StatsOutput"), data = Path.Combine(fixture, "RepairData");
        string root = Path.Combine(fixture, "External");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, GameInstallation.Executable), "Not a runnable game");
        string At(string key) => Path.Combine(root,key);
        foreach (string key in new[]{"dwmapi.dll",dll,layout,"ue4ss/MemberVariableLayout.ini",settings,
            "ue4ss/Mods/shared/UEHelpers/UEHelpers.lua","ue4ss/UE4SS_Signatures/GUObjectArray.lua",list})
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(key))!);
            File.WriteAllBytes(At(key),files[key]);
        }
        File.WriteAllText(At(list),"MapEditorBudgetMod : 1\nKeybinds : 1\n");
        File.AppendAllText(At(settings),"\n; retained user setting\n");
        var originalSettings = File.ReadAllBytes(At(settings));
        var legacyLayout = Encoding.UTF8.GetString(files[layout]).Split("\n[UObject]\n")[0];
        File.WriteAllText(At(layout),legacyLayout);
        Check(Json.Hash(File.ReadAllBytes(At(layout))).StartsWith("E40CD883DC0D"),"Legacy layout mismatch");
        File.WriteAllText(At(dll),"older UE4SS build");
        var store = new ModStore(root,data,()=>false);
        // Simulate the 0.6.8 collector-only receipt alongside a pre-existing mod installation.
        store.InstallLocalScoreboard(output);
        string originalList = File.ReadAllText(At(list));
        Check(!store.LocalScoreboardCurrent() && !store.RuntimeInstalled,"External runtime incorrectly accepted");
        int prepared = 0;
        Task<string?> Setup(ModStore target) => StatisticsSetup.EnsureAsync(target,cache,output,
            prepareRuntime:()=>{prepared++;return Task.FromResult(files);});
        var interrupted = new ModStore(root,data,()=>false,n=>{if(n==2)throw new IOException("Interrupted");});
        try { await Setup(interrupted); throw new Exception("Repair fault ignored"); } catch(IOException) { }
        Check(File.ReadAllText(At(layout))==legacyLayout && File.ReadAllText(At(dll))=="older UE4SS build"
            && !store.RuntimeInstalled,"Interrupted legacy upgrade did not roll back");
        var backup = await Setup(store) ?? throw new Exception("External install was skipped");
        Check(store.LocalScoreboardCurrent() && store.RuntimeInstalled && files[dll].SequenceEqual(File.ReadAllBytes(At(dll)))
            && files[layout].SequenceEqual(File.ReadAllBytes(At(layout))),"Did not repair both the layout and DLL");
        Check(File.ReadAllText(At(list))==originalList && originalSettings.SequenceEqual(File.ReadAllBytes(At(settings))),
            "Repair changed existing mods or settings");
        Check(await Setup(store)==null && prepared==2,"Healthy setup ran twice");
        store.Restore(backup);
        Check(!store.RuntimeInstalled && File.ReadAllText(At(layout))==legacyLayout
            && File.ReadAllText(At(dll))=="older UE4SS build","Restoring external setup failed");
        File.Delete(At(layout));
        await Setup(store);
        Check(store.LocalScoreboardCurrent(),"Missing legacy layout remained missing");
        File.Delete(At(dll));
        await Setup(store);
        Check(store.LocalScoreboardCurrent(),"Missing managed DLL remained missing");
        File.AppendAllText(At("ue4ss/Mods/SGLStatsPoC/Scripts/main.lua"),"-- user edit");
        try { await Setup(store); throw new Exception("Overwrote collector edit"); } catch(IOException) { }
        Check(File.ReadAllText(At("ue4ss/Mods/SGLStatsPoC/Scripts/main.lua")).EndsWith("-- user edit"),"Lost collector edit");
        Console.WriteLine("Verified external runtime upgrade, preserved settings and mods, rollback, restore, missing files and repeat setup.");
    }
}
