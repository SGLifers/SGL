using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SGL.Core;

public sealed record HostBan(string AccountId,string Name,string Reason,string CreatedAt);

/// <summary>Local host policy, separate from Discord identities and public statistics.</summary>
public sealed class HostingBanStore(string dataRoot)
{
    readonly string folder=Path.Combine(Path.GetFullPath(dataRoot),"Hosting");
    string PathName=>Path.Combine(folder,"bans.json");
    static readonly Regex Account=new("\\Aeos:[a-f0-9]{32}\\z",RegexOptions.CultureInvariant);
    public HostBan[] Read()
    {
        if(!File.Exists(PathName))return [];
        if(new FileInfo(PathName).Length>1_000_000)throw new InvalidDataException("The local ban list is too large. The original file has been kept.");
        var value=JsonNode.Parse(File.ReadAllText(PathName))!.AsObject();
        if((int?)value["version"]!=1 || value["bans"] is not JsonArray array || array.Count>256)throw new InvalidDataException("The local ban list could not be read. The original file has been kept.");
        var bans=array.Select(v=>new HostBan((string)v!["accountId"]!,HostControlState.Text((string)v["name"]!,160),HostControlState.Text((string)v["reason"]!,120,true),(string)v["createdAt"]!)).ToArray();
        if(bans.Any(b=>!Account.IsMatch(b.AccountId) || !DateTimeOffset.TryParse(b.CreatedAt,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out _))
            || bans.Select(b=>b.AccountId).Distinct().Count()!=bans.Length)throw new InvalidDataException("The local ban list contains invalid entries. The original file has been kept.");
        return bans;
    }
    void Save(HostBan[] bans)
    {
        Directory.CreateDirectory(folder);
        if(File.Exists(PathName))
        {
            string backup=Path.Combine(folder,"BanBackups");Directory.CreateDirectory(backup);
            File.Copy(PathName,Path.Combine(backup,DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")+".json"));
        }
        SGL.Core.Json.Atomic(PathName,JsonSerializer.Serialize(new{version=1,bans=bans.Select(b=>new{accountId=b.AccountId,name=b.Name,reason=b.Reason,createdAt=b.CreatedAt})}));
    }
    public void Add(string accountId,string name,string reason)
    {
        if(!Account.IsMatch(accountId))throw new InvalidDataException("This player's account is not reliably identified yet.");
        HostControlState.Text(name,160);HostControlState.Text(reason,120,true);
        var bans=Read().Where(b=>b.AccountId!=accountId).ToList();
        if(bans.Count>=256)throw new InvalidDataException("The local ban list is full.");
        bans.Add(new(accountId,name,reason,DateTimeOffset.UtcNow.ToString("O")));Save(bans.ToArray());
    }
    public void Remove(string accountId)
    {
        var before=Read();var after=before.Where(b=>b.AccountId!=accountId).ToArray();if(after.Length!=before.Length)Save(after);
    }
}

/// <summary>Server login records only. Never interprets chat, player-supplied EOS query fields or native FUniqueNetIdRepl.</summary>
public sealed class HostingAccountResolver
{
    static readonly Regex Login=new(@"^\[[^\]\r\n]{1,64}\]\[\s*\d+\]LogNet: Login request: (?<query>\?[^\r\n]{1,4096}) userId: (?<user>[^\r\n]{1,256})$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
    static readonly Regex Eos=new(@"(?:^|[ (])EOS=\[(?<id>[a-fA-F0-9]{32})\](?:[ )]|$)|^EOS:(?<id>[a-fA-F0-9]{32})(?:\s|$)",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
    readonly Dictionary<string,HashSet<string>> names=new(StringComparer.OrdinalIgnoreCase);
    string? epoch;long lastLength;
    public static string NameKey(string name)=>name[..Math.Min(name.Length,20)].Trim().ToUpperInvariant();
    public void Observe(string line)
    {
        if(line.Length>4608)return;
        var match=Login.Match(line);if(!match.Success)return;
        var account=Eos.Matches(match.Groups["user"].Value);
        if(account.Count!=1)return;
        var fields=match.Groups["query"].Value.Split('?').Skip(1).Where(p=>p.StartsWith("Name=",StringComparison.Ordinal)).ToArray();
        if(fields.Length!=1)return;
        string name;
        try {name=Uri.UnescapeDataString(fields[0][5..].Replace('+',' '));HostControlState.Text(name,160);}catch{return;}
        string key=NameKey(name),id="eos:"+account[0].Groups["id"].Value.ToLowerInvariant();
        if(key.Length==0 || names.Count>=512 && !names.ContainsKey(key))return;
        if(!names.TryGetValue(key,out var identities))names[key]=identities=[];
        if(identities.Count<8)identities.Add(id);
    }
    public void Refresh(string log,StatisticsGameSession game)
    {
        string current=game.ProcessId+":"+game.StartedAt.ToUnixTimeMilliseconds();
        if(epoch!=current){epoch=current;lastLength=0;names.Clear();}
        var info=new FileInfo(log);
        if(!info.Exists || info.LastWriteTimeUtc<game.StartedAt.UtcDateTime)return;
        if(info.Length<lastLength){names.Clear();lastLength=0;}
        if(info.Length==lastLength)return;
        using var input=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        long start=Math.Max(0,input.Length-512*1024);input.Seek(start,SeekOrigin.Begin);
        byte[] buffer=new byte[512*1024];int total=0,n;
        while(total<buffer.Length && (n=input.Read(buffer,total,buffer.Length-total))>0)total+=n;
        string chunk=new UTF8Encoding(false,false).GetString(buffer,0,total);
        int first=start>0?chunk.IndexOf('\n')+1:0,last=chunk.LastIndexOf('\n');
        if(last>=first)foreach(string line in chunk[first..last].Split('\n').Take(12000))Observe(line.TrimEnd('\r'));
        lastLength=info.Length;
    }
    public string? Resolve(HostPlayer player,IReadOnlyList<HostPlayer> roster)
    {
        if(player.IsBot || player.IsHost)return null;
        string key=NameKey(player.Name);
        if(roster.Count(p=>!p.IsBot && NameKey(p.Name)==key)!=1)return null;
        return names.TryGetValue(key,out var ids) && ids.Count==1?ids.Single():null;
    }
}
