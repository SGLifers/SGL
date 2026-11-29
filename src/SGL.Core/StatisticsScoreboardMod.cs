using System.Text;
namespace SGL.Core;

public static class StatisticsScoreboardMod
{
    public const string Version = "0.3.2-team-ids";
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
    public static Dictionary<string,byte[]> Files()
    {
        var files = new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Legacy.Keys)
        {
            using var input = typeof(StatisticsScoreboardMod).Assembly.GetManifestResourceStream("scoreboard." + name)
                ?? throw new InvalidDataException("Bundled scoreboard collector is missing.");
            using var bytes = new MemoryStream(); input.CopyTo(bytes);
            files.Add("ue4ss/Mods/SGLStatsPoC/Scripts/" + name, bytes.ToArray());
        }
        return files;
    }
}
