using System.Text;
using System.Text.Json.Nodes;
using SGL.Core;

static class RebornChecks
{
    public static async Task Run(Dictionary<string, byte[]> runtime, ModBundle legacy, string cache)
    {
        const string url = "https://github.com/Splitgate-Architects/Splitgate-Mods/releases/download/v2.0.0/Splitgate-Reborn-v2.0.0.zip";
        const string digest = "C9BC58E348413A7C1AF1862513874F7F18EA8B82327CCDA2A45D220EE65820A5";
        string package = Path.Combine(cache, digest + ".zip");
        byte[] bytes = File.Exists(package) ? File.ReadAllBytes(package) : await Mods.Fetch(url, Mods.MaximumPackage);
        if (Json.Hash(bytes) != digest) throw new Exception("Reborn smoke package checksum mismatch.");
        File.WriteAllBytes(package, bytes);
        var files = Mods.ReadZip(bytes);
        var bundle = new ModBundle(new("v2.0.0", url, digest, Mods.Discover(files)), files);
        int checks = 0;
        void Check(bool ok, string text) { if (!ok) throw new Exception(text); checks++; }
        void Reject(Action action, string text) { bool rejected = false; try { action(); } catch (Exception error) when (error is IOException or InvalidOperationException or InvalidDataException) { rejected = true; } Check(rejected, text); }
        string work = Path.Combine(Path.GetTempPath(), "SGL-Reborn-smoke-" + Guid.NewGuid().ToString("N"));
        ModStore Store(string name, bool running = false, Action<int>? fault = null)
        {
            string root = Path.Combine(work, name); Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, GameInstallation.Executable), "Non-executable test fixture");
            return new(root, Path.Combine(work, "Data"), () => running, fault);
        }
        string FileAt(ModStore store, string path) => GameStore.Inside(store.Root, path);
        string Text(ModStore store, string path) => File.ReadAllText(FileAt(store, path));
        string modern = Mods.RebornRoot, control = modern + "mods.txt";
        Check(bundle.Release.Mods.Length == 16 && bundle.Release.Mods.All(m => m.Id != "CheatManagerEnablerMod"), "Real Reborn release discovery failed.");
        foreach (var mod in bundle.Release.Mods) _ = Mods.ModFiles(bundle, mod.Id);
        Check(true, "Real package mod/native validation failed.");

        var fresh = Store("Fresh");
        string first = fresh.Install(bundle, "BetterMusic", runtime);
        Check(fresh.Installed() is [{ Id: "BetterMusic", Enabled: true }], "Fresh Reborn install activated extra mods.");
        Check(File.Exists(FileAt(fresh, modern + "BetterMusic/bettermusic_audio.dll")), "Native audio dependency missing.");
        Check(!Directory.Exists(FileAt(fresh, modern + "WallRun")), "Optional WallRun was installed implicitly.");
        Check(File.Exists(FileAt(fresh, modern + "shared/sg2_core.lua")) && Text(fresh, "ue4ss/UE4SS-settings.ini").Contains("ControllingModsTxt = SplitgateMods/mods.txt"), "Shared loader/core not installed.");
        Check(!Text(fresh, control).Contains("CheatManagerEnablerMod : 1") && Text(fresh, control).TrimEnd().EndsWith("Keybinds : 1"), "Unsafe stock flags or Keybinds load order.");
        Check(!File.Exists(FileAt(fresh, "install_patch.bat")), "Release installer was copied to the game.");
        fresh.Toggle("BetterMusic", false); Check(!fresh.Enabled("BetterMusic"), "Reborn disable used the legacy list.");
        fresh.Toggle("BetterMusic", true); Check(fresh.Enabled("BetterMusic"), "Reborn enable used the legacy list.");
        fresh.InstallLocalScoreboard(Path.Combine(work, "FreshOutput"));
        Check(fresh.LocalScoreboardCurrent() && fresh.Enabled("BetterMusic") && Text(fresh, control).Contains("SGLStatsPoC : 1"), "Installing the stats collector after Reborn lost the active controlling list or mod state.");

        var store = Store("Migration");
        store.Install(legacy, "BotChatter", runtime);
        store.InstallLocalScoreboard(Path.Combine(work, "Output"));
        string collector = Text(store, "ue4ss/Mods/SGLStatsPoC/Scripts/main.lua");
        var config = store.Configurations("BotChatter").Single(c => c.Path.EndsWith("/config.json"));
        var personal = Json.Read(config.Text).AsObject(); personal["sglPreservationTest"] = 42;
        store.Configure("BotChatter", config, personal.ToJsonString()); store.Toggle("BotChatter", false);
        string iniPath = FileAt(store, "ue4ss/UE4SS-settings.ini");
        File.AppendAllText(iniPath, "\n[Overrides]\n+ModsFolderPaths = PersonalMods\n");
        string upgrade = store.Install(bundle, "BotChatter");
        Check(Text(store, "ue4ss/UE4SS-settings.ini").Contains("+ModsFolderPaths = PersonalMods"), "Reborn migration removed an unrelated additional mod directory.");
        Check(store.LocalScoreboardCurrent() && Text(store, "ue4ss/Mods/SGLStatsPoC/Scripts/main.lua") == collector
            && Text(store, control).Contains("SGLStatsPoC : 1"), "Reborn migration disabled or modified the stats collector.");
        Check(!store.Enabled("BotChatter") && !File.Exists(FileAt(store, "ue4ss/Mods/BotChatter/Scripts/main.lua")), "Migration changed enable state or left duplicate entry points.");
        Check(store.Configurations("BotChatter").Any(c => c.Path.StartsWith(modern) && c.Text.Contains("sglPreservationTest")), "Legacy personal config was not migrated.");
        store.Restore(upgrade);
        Check(store.ModDirectory("BotChatter").Contains(Path.Combine("ue4ss", "Mods")) && store.LocalScoreboardCurrent()
            && !Text(store, "ue4ss/UE4SS-settings.ini").Contains("ControllingModsTxt = SplitgateMods/mods.txt"), "Migration rollback did not restore legacy routing/collector.");
        store.Install(bundle, "BotChatter");
        store.Install(legacy, "MapEditorBudgetMod");
        var budget = store.Configurations("MapEditorBudgetMod").Single();
        store.Configure("MapEditorBudgetMod", budget, budget.Text.Replace("10000", "12500"));
        store.Install(bundle, "LabBudget");
        Check(!store.Enabled("MapEditorBudgetMod") && store.Enabled("LabBudget"), "Superseded budget mod stayed active.");
        Reject(() => store.Toggle("MapEditorBudgetMod", true), "Superseded budget mod could be re-enabled alongside its replacement.");
        Check(store.Configurations("LabBudget").Any(c => (int?)Json.Read(c.Text)["budget_limit"] == 12500), "Budget migration discarded the personal value.");

        var newer = new Dictionary<string, byte[]>(files, StringComparer.OrdinalIgnoreCase);
        string core = modern + "shared/sg2_core.lua";
        newer[core] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(files[core]) + "\n-- fixture next-release core\n");
        newer[modern + "LabBudget/Scripts/main.lua"] = Encoding.UTF8.GetBytes("-- fixture next-release code\n");
        newer[modern + "shared/reborn_core.json"] = Encoding.UTF8.GetBytes("{\"command_prefix\":\"/\"}");
        ModBundle Next(Dictionary<string, byte[]> source) => new(new("v2.1.0", url.Replace("2.0.0", "2.1.0"), new string('a', 64), Mods.Discover(source)), source);
        store.Install(Next(newer), "BetterMusic");
        Check(store.Installed().Where(m => m.Id is "BotChatter" or "LabBudget" or "BetterMusic").All(m => m.Version == "v2.1.0"), "Shared-core upgrade left mixed mod versions.");
        Check(Text(store, modern + "LabBudget/Scripts/main.lua").Contains("next-release") && store.Configurations("LabBudget").Any(c => c.Text.Contains("12500")), "Aligned upgrade lost code or personal config.");
        var coreConfig = store.Configurations("LabBudget").Single(c => c.Path.EndsWith("shared/reborn_core.json"));
        store.Configure("LabBudget", coreConfig, "{\"command_prefix\":\"/\",\"personal\":true}");
        Check(store.Configurations("BetterMusic").Any(c => c.Path == coreConfig.Path && c.Text.Contains("personal")), "Shared config was not available across Reborn mods.");
        var consolidated = new Dictionary<string, byte[]>(newer, StringComparer.OrdinalIgnoreCase);
        foreach (string path in consolidated.Keys.Where(p => p.StartsWith(modern + "BotChatter/", StringComparison.OrdinalIgnoreCase)).ToArray()) consolidated.Remove(path);
        store.Install(Next(consolidated), "BetterMusic");
        Check(!store.Enabled("BotChatter") && store.Installed().Single(m => m.Id == "BotChatter").DisabledReason!.Contains("Better Bots"), "Removed Reborn module was left active against a different shared core.");
        Reject(() => store.Toggle("BotChatter", true), "Removed Reborn module could be enabled without its replacement.");
        Check(store.Configurations("BetterMusic").Any(c => c.Path == coreConfig.Path && c.Text.Contains("personal")), "Core refresh reset the shared configuration.");
        Reject(() => store.Install(bundle, "WallRun"), "An old release downgraded the shared core.");
        File.AppendAllText(FileAt(store, core), "-- local edit");
        Reject(() => store.Install(Next(newer), "WallRun"), "Shared-core update overwrote local edits.");
        Check(!store.Installed().Any(m => m.Id == "WallRun"), "Rejected update committed a partial mod.");

        var busy = Store("Running", running: true);
        Reject(() => busy.Install(bundle, "LabBudget", runtime), "Reborn installed while game was running.");
        Check(!Directory.Exists(FileAt(busy, "ue4ss")), "Running-game rejection wrote files.");
        var failed = Store("Failure", fault: _ => throw new IOException("Injected write failure"));
        Reject(() => failed.Install(bundle, "BetterBots", runtime), "Reborn fault injection did not fail.");
        Check(!File.Exists(FileAt(failed, "dwmapi.dll")) && failed.Installed().Length == 0, "Reborn write failure left partial runtime or receipt.");
        var changed = new Dictionary<string, byte[]>(files, StringComparer.OrdinalIgnoreCase) { ["ue4ss/UE4SS.dll"] = [1, 2, 3] };
        var incompatible = Store("Incompatible");
        Reject(() => incompatible.Install(Next(changed), "LabBudget", runtime), "An unverified runtime was accepted.");
        Check(!Directory.Exists(FileAt(incompatible, "ue4ss")), "Runtime incompatibility rejection wrote files.");
        Console.WriteLine($"Passed {checks} Reborn checks using verified published 2.0.0 bytes: native mods, opt-in flags, shared core, JSON, migration, collector coexistence, aligned upgrades, rollback and failure guards. No mod DLL loaded. Fixtures: {work}");
    }
}
