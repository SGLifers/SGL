using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SGL.Core;

public sealed partial class ModStore
{
    const string RebornListPath = Mods.RebornRoot + "mods.txt";
    const string SettingsPath = "ue4ss/UE4SS-settings.ini";
    static readonly string[] UnsafeStockMods = ["CheatManagerEnablerMod", "ConsoleEnablerMod", "SplitScreenMod", "LineTraceMod", "BPML_GenericFunctions", "BPModLoaderMod"];

    string ActiveListPath => File.Exists(Target(SettingsPath)) && Regex.IsMatch(File.ReadAllText(Target(SettingsPath)),
        @"(?im)^\s*ControllingModsTxt\s*=\s*SplitgateMods[/\\]mods\.txt\s*(?:;.*)?$") ? RebornListPath : ListPath;

    public string ModDirectory(string id)
    {
        if (!Mods.ValidId(id)) throw new InvalidDataException("Invalid mod identity.");
        var files = State()["mods"]?[id]?["files"]?.AsObject();
        string prefix = files?.Any(f => f.Key.StartsWith(Mods.RebornRoot + id + "/", StringComparison.OrdinalIgnoreCase)) == true
            ? Mods.RebornRoot : "ue4ss/Mods/";
        return Target(prefix + id);
    }

    static string RebornSettings(string text)
    {
        string Set(string input, string section, string key, string value)
        {
            string[] lines = input.Replace("\r\n", "\n").Split('\n');
            var result = new List<string>(); bool inside = false, found = false;
            foreach (string line in lines)
            {
                var header = Regex.Match(line, @"^\s*\[([^\]]+)\]");
                if (header.Success)
                {
                    if (inside && !found) { result.Add(key + " = " + value); found = true; }
                    inside = header.Groups[1].Value.Equals(section, StringComparison.OrdinalIgnoreCase);
                }
                if (inside && Regex.IsMatch(line, @"^\s*" + Regex.Escape(key) + @"\s*=", RegexOptions.IgnoreCase))
                {
                    if (key == "+ModsFolderPaths" && !Regex.IsMatch(line, @"^\s*\+ModsFolderPaths\s*=\s*SplitgateMods\s*(?:;.*)?$", RegexOptions.IgnoreCase))
                    {
                        result.Add(line); continue;
                    }
                    if (!found) result.Add(key + " = " + value);
                    found = true;
                }
                else result.Add(line);
            }
            if (!found) { if (!inside) result.Add("[" + section + "]"); result.Add(key + " = " + value); }
            return string.Join('\n', result).TrimEnd() + "\n";
        }
        text = Set(text, "Overrides", "+ModsFolderPaths", "SplitgateMods");
        text = Set(text, "Overrides", "ControllingModsTxt", "SplitgateMods/mods.txt");
        text = Set(text, "General", "bForceGUObjectArrayForIteration", "true");
        text = Set(text, "General", "DefaultExecuteInGameThreadMethod", "EngineTick");
        text = Set(text, "Hooks", "HookEngineTick", "1");
        return Set(text, "Debug", "GraphicsAPI", "opengl");
    }

    string InstallReborn(ModBundle bundle, string id, Dictionary<string, byte[]>? runtime)
    {
        _ = Mods.ModFiles(bundle, id);
        _ = Mods.ReleaseUrl(bundle.Release.Download);
        var state = State();
        string expected = Hash(StatePath) ?? "";
        var changes = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        var observed = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var oldCore = state["rebornCore"];
        if (oldCore != null && Mods.Newer((string)oldCore["version"]!, bundle.Release.Version))
            throw new InvalidOperationException("An older catalog cannot downgrade the Reborn shared core. Refresh mods first.");
        string previousList = ActiveListPath;
        if (File.Exists(Target(SettingsPath)))
        {
            var controlling = Regex.Match(File.ReadAllText(Target(SettingsPath)), @"(?im)^[ \t]*ControllingModsTxt[ \t]*=[ \t]*([^;\r\n]*)");
            string value = controlling.Groups[1].Value.Trim().Replace('\\', '/');
            if (value.Length > 0 && !value.Equals("Mods/mods.txt", StringComparison.OrdinalIgnoreCase) && !value.Equals("SplitgateMods/mods.txt", StringComparison.OrdinalIgnoreCase))
                throw new IOException("A custom controlling mods list is configured. Keep a backup and review it before migrating to Reborn.");
        }
        string list = File.Exists(Target(previousList)) ? File.ReadAllText(Target(previousList)) : "";
        bool first = state["runtime"]!.AsObject().Count == 0;
        if (first) StageRuntime(state, runtime, changes, observed);
        else CheckRuntime(state);

        void Stage(string path, byte[]? value)
        {
            if (!observed.ContainsKey(path)) observed[path] = Hash(Target(path));
            changes[path] = value;
        }
        // Reborn ships a ready-patched runtime. Accept the independently pinned
        // compatible DLL only, and never execute its bundled install_patch.bat.
        var required = new[] { "dwmapi.dll", "ue4ss/UE4SS.dll", "ue4ss/MemberVariableLayout.ini", "ue4ss/VTableLayout.ini", "ue4ss/UE4SS_Signatures/GUObjectArray.lua" };
        if (required.Any(p => !bundle.Files.ContainsKey(p)) || !Json.Hash(bundle.Files["ue4ss/UE4SS.dll"]).Equals(Mods.PatchedRuntimeHash, StringComparison.OrdinalIgnoreCase)
            || !Json.Hash(bundle.Files["dwmapi.dll"]).Equals("21FAFB3E49958E2B16721D57D5C1AF3EFCAAAE6D91A430BB6124A67E80F5FB42", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("This Reborn release needs an unverified runtime. Update SGL before installing it.");
        foreach (var file in bundle.Files.Where(p => required.Contains(p.Key, StringComparer.OrdinalIgnoreCase)
            || p.Key.StartsWith("ue4ss/UE4SS_SDK_Backends/", StringComparison.OrdinalIgnoreCase)))
        {
            string? current = Hash(Target(file.Key));
            if (!first && current != null && state["runtime"]![file.Key] == null && current != Json.Hash(file.Value))
                throw new IOException("An unmanaged runtime file would be overwritten: " + file.Key);
            Stage(file.Key, file.Value);
            state["runtime"]![file.Key] = Json.Hash(file.Value);
        }
        string settings = changes.TryGetValue(SettingsPath, out var stagedSettings) && stagedSettings != null
            ? Encoding.UTF8.GetString(stagedSettings) : File.Exists(Target(SettingsPath)) ? File.ReadAllText(Target(SettingsPath)) : "";
        Stage(SettingsPath, Encoding.UTF8.GetBytes(RebornSettings(settings)));

        var shared = new JsonObject();
        foreach (var file in bundle.Files.Where(p => p.Key.StartsWith(Mods.RebornRoot + "shared/", StringComparison.OrdinalIgnoreCase)))
        {
            if (Path.GetExtension(file.Key).ToLowerInvariant() is not (".lua" or ".json"))
                throw new InvalidDataException("Unsupported Reborn shared dependency: " + file.Key);
            string? current = Hash(Target(file.Key)), owned = (string?)oldCore?["files"]?[file.Key];
            if (current != null && owned == null && current != Json.Hash(file.Value) && !Mods.ConfigurationFile(file.Key))
                throw new IOException("Unmanaged Reborn shared code would be overwritten: " + file.Key);
            if (current != null && owned != null && current != owned && !Mods.ConfigurationFile(file.Key))
                throw new IOException("Locally edited Reborn shared code would be overwritten: " + file.Key);
            byte[] value = current != null && Mods.ConfigurationFile(file.Key) ? File.ReadAllBytes(Target(file.Key)) : file.Value;
            Stage(file.Key, value); shared[file.Key] = Json.Hash(value);
        }
        if (oldCore?["files"] is JsonObject oldShared)
            foreach (var old in oldShared.Where(p => !shared.ContainsKey(p.Key)))
            {
                if (Mods.ConfigurationFile(old.Key)) { shared[old.Key] = old.Value?.DeepClone(); continue; }
                string? current = Hash(Target(old.Key));
                if (current != null && current != (string?)old.Value) throw new IOException("A removed shared file has local edits: " + old.Key);
                Stage(old.Key, null);
            }
        // One core release serves all installed Reborn mods. Upgrade their code
        // together so a single selected install cannot leave mixed API versions.
        var selected = state["mods"]!.AsObject().Where(p => p.Value?["files"]?.AsObject().Any(f => f.Key.StartsWith(Mods.RebornRoot, StringComparison.OrdinalIgnoreCase)) == true
                && bundle.Release.Mods.Any(m => m.Id == p.Key)).Select(p => p.Key).Append(id).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (string modId in selected)
        {
            var previous = state["mods"]![modId];
            var oldFiles = previous?["files"]?.AsObject();
            var incoming = Mods.ModFiles(bundle, modId);
            var receipts = new JsonObject();
            bool enabled = previous == null || Enabled(modId);
            foreach (var file in incoming.Where(p => !p.Key.EndsWith("/enabled.txt", StringComparison.OrdinalIgnoreCase)))
            {
                string? current = Hash(Target(file.Key)), owned = (string?)oldFiles?[file.Key];
                string legacyPath = "ue4ss/Mods/" + file.Key[Mods.RebornRoot.Length..];
                byte[]? preserved = null;
                if (Mods.ConfigurationFile(file.Key))
                {
                    if (current != null) preserved = File.ReadAllBytes(Target(file.Key));
                    else if (oldFiles?[legacyPath] != null && File.Exists(Target(legacyPath))) preserved = File.ReadAllBytes(Target(legacyPath));
                    else if (modId == "LabBudget" && file.Key.EndsWith("/config.json", StringComparison.OrdinalIgnoreCase)
                        && state["mods"]?["MapEditorBudgetMod"]?["files"] is JsonObject budgetFiles)
                    {
                        string? budgetPath = budgetFiles.Select(p => p.Key).FirstOrDefault(p => p.EndsWith("/config.lua", StringComparison.OrdinalIgnoreCase));
                        if (budgetPath != null && File.Exists(Target(budgetPath)))
                        {
                            var match = Regex.Match(File.ReadAllText(Target(budgetPath)), @"\bBudgetLimit\s*=\s*([1-9][0-9]{0,6})\b");
                            if (match.Success)
                            {
                                var config = Json.Read(Encoding.UTF8.GetString(file.Value)).AsObject();
                                config["budget_limit"] = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                                preserved = Encoding.UTF8.GetBytes(config.ToJsonString());
                            }
                        }
                    }
                }
                if (current != null && preserved == null && current != owned && current != Json.Hash(file.Value))
                    throw new IOException("Locally edited or unmanaged mod code would be overwritten: " + file.Key);
                byte[] value = preserved ?? file.Value;
                Stage(file.Key, value); receipts[file.Key] = Json.Hash(value);
            }
            if (oldFiles != null)
                foreach (var old in oldFiles.Where(p => !receipts.ContainsKey(p.Key)))
                {
                    if (Mods.ConfigurationFile(old.Key)) { receipts[old.Key] = old.Value?.DeepClone(); continue; }
                    string? current = Hash(Target(old.Key));
                    if (current != null && current != (string?)old.Value) throw new IOException("A removed mod file has local edits: " + old.Key);
                    Stage(old.Key, null);
                }
            foreach (string prefix in new[] { Mods.RebornRoot, "ue4ss/Mods/" }) Stage(prefix + modId + "/enabled.txt", null);
            state["mods"]![modId] = new JsonObject { ["version"] = bundle.Release.Version, ["source"] = bundle.Release.Download,
                ["releaseHash"] = bundle.Release.Sha256, ["files"] = receipts };
            list = SetFlag(list, modId, enabled);
        }
        // Seed unseen catalog entries as disabled, regardless of upstream ZIP defaults.
        foreach (var mod in bundle.Release.Mods)
            if (!Regex.IsMatch(list, @"(?im)^\s*" + Regex.Escape(mod.Id) + @"\s*:")) list = SetFlag(list, mod.Id, false);
        void Retire(string legacy, string reason)
        {
            if (state["mods"]?[legacy] == null) return;
            list = SetFlag(list, legacy, false);
            state["mods"]![legacy]!["disabledReason"] = reason;
            Stage("ue4ss/Mods/" + legacy + "/enabled.txt", null);
            Stage(Mods.RebornRoot + legacy + "/enabled.txt", null);
        }
        if (id == "LabBudget") Retire("MapEditorBudgetMod", "Replaced by Lab Budget. Its original configuration has been kept.");
        if (id == "BetterBots" && !bundle.Release.Mods.Any(m => m.Id == "BotChatter")) Retire("BotChatter", "Replaced by Better Bots. Its original configuration has been kept.");
        if (id == "LobbyHost") foreach (string legacy in new[] { "HostAdmin", "HostMaps", "HostMutators", "HostPerformance", "HostDiagnostics" }) Retire(legacy, "Replaced by Lobby Host. Its original configuration has been kept.");
        foreach (var missing in state["mods"]!.AsObject().Where(p => p.Value?["files"]?.AsObject().Any(f => f.Key.StartsWith(Mods.RebornRoot, StringComparison.OrdinalIgnoreCase)) == true
            && !bundle.Release.Mods.Any(m => m.Id == p.Key)).Select(p => p.Key).ToArray())
            Retire(missing, missing == "BotChatter" ? "Replaced by Better Bots. Install it to enable bot names and chatter."
                : missing.StartsWith("Host", StringComparison.Ordinal) ? "Replaced by Lobby Host. Install it to enable host controls."
                : "Not included in Reborn " + bundle.Release.Version + ". Its files and configuration have been kept.");
        foreach (string unsafeMod in UnsafeStockMods) list = SetFlag(list, unsafeMod, false);
        list = SetFlag(list, "Keybinds", true);
        Stage(RebornListPath, Encoding.UTF8.GetBytes(list));
        state["rebornCore"] = new JsonObject { ["version"] = bundle.Release.Version, ["files"] = shared };
        state["runtimeVersion"] = "UE4SS 4.0.0 · Splitgate Reborn " + bundle.Release.Version;
        return Commit(changes, state, expected, "Install/update Reborn " + id, observed);
    }
}
