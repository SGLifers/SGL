using System.Text.Json.Nodes;

namespace SGL.Core;

public sealed partial class ModStore
{
    // The upstream UE4SS version alone does not identify the Splitgate patch or layouts.
    const string RuntimeDll = "ue4ss/UE4SS.dll";
    const string MemberLayout = "ue4ss/MemberVariableLayout.ini";
    const string VTableLayout = "ue4ss/VTableLayout.ini";
    const string LegacyVTable = "E40CD883DC0DFED935F12343223E635C9D3E9546E68D31B1C2E1A7AFCEF3B35A";
    static readonly Dictionary<string,string> StatsFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dwmapi.dll"] = "21FAFB3E49958E2B16721D57D5C1AF3EFCAAAE6D91A430BB6124A67E80F5FB42",
        [RuntimeDll] = Mods.PatchedRuntimeHash.ToUpperInvariant(),
        [MemberLayout] = "271357B23D260098DF83183EAA111BD7FEE67EC87A111587D4400943F8572126",
        [VTableLayout] = "7567D1DAE4C75181AD0CDFE7D9803D5E60E416AAE19FCAAF0D45E2A07588D0EB",
        ["ue4ss/UE4SS_Signatures/GUObjectArray.lua"] = "A15221126C5CDF3E70351EED7968EF05629CEB2B77AA520720757B75F2999969",
        ["ue4ss/Mods/shared/UEHelpers/UEHelpers.lua"] = "7476F02EEF0C87BFEAB169F2FFE2E704363FAEAAE4BF9F1BDA574B1E34F4A0E9"
    };

    public bool StatisticsRuntimeReady
    {
        get
        {
            if (!File.Exists(Target(SettingsPath))) return false;
            var state = State();
            var owned = state["runtime"]!.AsObject();
            if (owned.Count > 0)
            {
                try { CheckRuntime(state); } catch (IOException) { return false; }
            }
            return StatsFiles.All(pair => ((string?)owned[pair.Key] ?? Hash(Target(pair.Key))) == pair.Value);
        }
    }

    void StageStatisticsRuntime(JsonObject state, Dictionary<string,byte[]> runtime,
        Dictionary<string,byte[]?> changes, Dictionary<string,string?> observed)
    {
        foreach (var (path, expected) in StatsFiles)
            if (!runtime.TryGetValue(path, out var bytes) || Json.Hash(bytes) != expected)
                throw new InvalidDataException("Incompatible stats runtime file: " + path);
        if (!runtime.ContainsKey(SettingsPath)) throw new InvalidDataException("Missing stats runtime settings.");

        var owned = state["runtime"]!.AsObject();
        if (owned.Count == 0 && !Directory.Exists(Path.Combine(Root, "ue4ss")) && !File.Exists(Target("dwmapi.dll")))
        {
            StageRuntime(state, runtime, changes, observed);
            return;
        }

        // Adopt only required files. Never replace a different proxy or rewrite mods,
        // settings, original DLL backups or the Reborn control list from the bootstrap.
        string gameHash = Hash(Path.Combine(Root, GameInstallation.Executable)) ?? throw new IOException("Missing Splitgate executable.");
        if (owned.Count > 0 && (string?)state["gameHash"] != gameHash)
            throw new IOException("Game executable changed; runtime compatibility needs review.");
        foreach (var path in StatsFiles.Keys) observed[path] = Hash(Target(path));
        if (observed["dwmapi.dll"] is string proxy && proxy != StatsFiles["dwmapi.dll"])
            throw new IOException("An unfamiliar dwmapi.dll needs review before repairing UE4SS.");
        if (owned.Count == 0 && observed[RuntimeDll] != StatsFiles[RuntimeDll]
            && !(observed[MemberLayout] == StatsFiles[MemberLayout]
                 && (observed[VTableLayout] is null or LegacyVTable || observed[VTableLayout] == StatsFiles[VTableLayout])))
            throw new IOException("Unrecognized UE4SS installation. Check the game folder and installed runtime before repairing stats.");

        foreach (var (path, expected) in StatsFiles)
        {
            if (observed[path] != expected) changes[path] = runtime[path];
            owned[path] = expected;
        }
        observed[SettingsPath] = Hash(Target(SettingsPath));
        if (observed[SettingsPath] == null) changes[SettingsPath] = runtime[SettingsPath];
        // Preserve the existing missing-file repair for other managed dependencies.
        foreach (var file in owned.Where(p => !StatsFiles.ContainsKey(p.Key)))
        {
            string? current = Hash(Target(file.Key));
            if (current == (string?)file.Value) continue;
            if (current != null || !runtime.TryGetValue(file.Key, out var original) || Json.Hash(original) != (string?)file.Value)
                throw new IOException("Managed UE4SS file needs review: " + file.Key);
            observed[file.Key] = null;
            changes[file.Key] = original;
        }
        state["gameHash"] = gameHash;
        state["runtimeVersion"] = "UE4SS 4.0.0 + Splitgate-Mods 1.1.0 patches";
    }
}
