using System.Text;
namespace SGL.Core;

public static class StatisticsScoreboardMod
{
    public const string Version = "1.9.8-lobby-confirmation";
    internal static readonly Dictionary<string,string> Legacy = new(StringComparer.OrdinalIgnoreCase)
    {
        ["arena.lua"] = "51D97D0264CE534E261E9254154CBE2E790445D5F2415234C9AF6E469DB6D3FC",
        ["config.lua"] = "1E51CE78E5959FE5188733B14A0A8BEA4E3E5383279842087E982B06A9DD9531",
        ["json_encode.lua"] = "20F479AA9D7EC2893938AA97348B405C1B155294284B0124AF8894676546F7EB",
        ["main.lua"] = "F422C09D1AA1203AB218171289063CA429042E990575DEE2F79A175659C030CC",
        ["scoreboard.lua"] = "E482B095B376E216920D1AB2743C3230FA4BA84239B20598866DBC84B1C6E185",
        ["worker.lua"] = "4BBA6185986811A0668E2E49E1818BF057334236E5DB43AD2A88F447E4372643"
    };
    internal static string NormalizedHash(byte[] bytes) => Json.Hash(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n")));
    internal static bool KnownPrevious(string name, byte[] bytes)
    {
        string hash = NormalizedHash(bytes);
        if (Legacy.TryGetValue(name, out string? legacy) && hash == legacy) return true;
        var previous = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
        {
            ["main.lua"] = "FBDFFCE3D999213D5A02C8806470AF2DE27D0C9B2698862738868FE9CEF1B518",
            ["worker.lua"] = "48BAA6DCACE6632F8EA8B78AC17936A72F7DA8FC3AC3D97137BD530FBA69E728"
        };
        if (previous.TryGetValue(name, out string? known) && hash == known) return true;
        // Audited readers from a1674b9, 58af4ab, 283c2e1 and 01057b1 were also
        // installed by local preview tooling before installation receipts existed.
        return name.Equals("scoreboard.lua", StringComparison.OrdinalIgnoreCase) && new[] {
            "509BDC907EBDFCBEF0F1B96348AA4116A450410BABF1CE43A7106260C8224BC5",
            "79CD940B66AB3BD2A8A99576A1FB80691982AB4C9A94A2EE49BBF2753AF03154",
            "7DCD7B63DA69F40D45D95CCCA323DABEEBF909173645A8D2449881C78D1F2F6A",
            "8B9F1013BF7AED46A830048FAA14955D70F3F710735D8C487F75ABFC2067511D"
        }.Contains(hash, StringComparer.OrdinalIgnoreCase);
    }
    public static Dictionary<string,byte[]> Files()
    {
        var files = new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Legacy.Keys.Append("metadata.lua").Append("counters.lua").Append("counter_names.lua").Append("hosting.lua").Append("host_state.lua").Append("host_controls.lua").Append("host_selection.lua").Append("host_activity.lua").Append("host_xp.lua").Append("host_layout.lua").Append("host_spectators.lua").Append("host_bot_balance.lua").Append("host_membership.lua").Append("host_kills.lua").Append("host_lobby.lua"))
        {
            using var input = typeof(StatisticsScoreboardMod).Assembly.GetManifestResourceStream("scoreboard." + name)
                ?? throw new InvalidDataException("Bundled scoreboard collector is missing.");
            using var bytes = new MemoryStream(); input.CopyTo(bytes);
            files.Add("ue4ss/Mods/SGLStatsPoC/Scripts/" + name, bytes.ToArray());
        }
        return files;
    }
}
