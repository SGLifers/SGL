using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SGL.Core;

public sealed record HostBan(string Fingerprint, string Name, string Reason, DateTimeOffset CreatedAt)
{
    public string Label => $"{Name}  ·  {Fingerprint[..8]}  ·  {CreatedAt.LocalDateTime:g}" +
        (Reason.Length == 0 ? "" : $"  ·  {Reason}");
}

public sealed record GlobalBanList(long Revision, HostBan[] Bans)
{
    // This key is stable across hosts, without putting raw EOS IDs in the cloud.
    public static string Fingerprint(string account)
    {
        if (!Regex.IsMatch(account, @"\Aeos:[0-9a-f]{32}\z")) throw new InvalidDataException("No verified player account.");
        return StatisticsLog.Hash("sgl:global-ban:v1:" + account);
    }

    public static GlobalBanList Parse(string json)
    {
        var list = JsonNode.Parse(json);
        if (list?["revision"] is not JsonValue version || !version.TryGetValue<long>(out var revision) || revision < 0 ||
            list["bans"] is not JsonArray items || items.Count > 256)
            throw new InvalidDataException("Invalid global ban list.");
        var bans = new List<HostBan>();
        var seen = new HashSet<string>();
        foreach (var item in items)
        {
            if (item is not JsonObject row || (string?)row["fingerprint"] is not string key ||
                !Regex.IsMatch(key, @"\A[0-9a-f]{64}\z") || !seen.Add(key) ||
                (string?)row["name"] is not string name || (string?)row["reason"] is not string reason ||
                row["createdAt"] is not JsonValue time || !time.TryGetValue<long>(out var seconds))
                throw new InvalidDataException("Invalid global ban entry.");
            bans.Add(new(key, HostControlState.Text(name,160), HostControlState.Text(reason,120,true),
                DateTimeOffset.FromUnixTimeSeconds(seconds)));
        }
        return new(revision, bans.OrderByDescending(b => b.CreatedAt).ToArray());
    }

    public static async Task<GlobalBanList> Sync(string endpoint, string token, JsonObject? change,
        CancellationToken cancel, HttpMessageHandler? handler = null)
    {
        if (!Regex.IsMatch(token, @"\A[A-Za-z0-9_-]{32,512}\z")) throw new InvalidDataException("Sign in with Discord.");
        using var client = handler == null ? new HttpClient(new HttpClientHandler { AllowAutoRedirect=false }) : new HttpClient(handler,false);
        client.Timeout = TimeSpan.FromSeconds(15);
        client.MaxResponseContentBufferSize = 600 * 1024;
        using var request = new HttpRequestMessage(change == null ? HttpMethod.Get : HttpMethod.Post,
            new Uri(HostingAnnouncements.Endpoint(endpoint), "bans"));
        request.Headers.Authorization = new("Bearer", token);
        if (change != null) request.Content = new StringContent(change.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request, cancel);
        if (!response.IsSuccessStatusCode)
            throw new HostingApiException(response.StatusCode, response.StatusCode switch {
                System.Net.HttpStatusCode.Unauthorized => "Sign in with Discord again.",
                System.Net.HttpStatusCode.Forbidden => "Only authorized hosts can access global bans.",
                System.Net.HttpStatusCode.Conflict => "Another host changed the list. Refresh and review before retrying.",
                System.Net.HttpStatusCode.UnprocessableEntity => "The global ban list is full.",
                System.Net.HttpStatusCode.BadRequest => "Check the player name and reason.",
                _ => "Global bans unavailable. Try refreshing later."
            });
        return Parse(await response.Content.ReadAsStringAsync(cancel));
    }
}

/// <summary>Server connection/login records only. Never interprets chat, player-supplied EOS query fields or native FUniqueNetIdRepl.</summary>
public sealed class HostingAccountResolver
{
    static readonly Regex Login=new(@"^\[[^\]\r\n]{1,64}\]\[\s*\d+\]LogNet: Login request: (?<query>\?[^\r\n]{1,4096}) userId: (?<user>[^\r\n]{1,256})$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
    static readonly Regex Eos=new(@"(?:^|[ (])EOS=\[(?<id>[a-fA-F0-9]{32})\](?:[ )]|$)|^EOS:(?<id>[a-fA-F0-9]{32})(?:\s|$)",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
    static readonly Regex Connection=new(@"^\[[^\]\r\n]{1,64}\]\[\s*\d+\]LogNet: AddClientConnection: Added client connection: \[UNetConnection\] RemoteAddr: EOS:(?<id>[a-fA-F0-9]{32}):GameNetDriver:[0-9]{1,10}, Name: (?<connection>IpConnection_[0-9]{1,20}), Driver: [^\r\n]{1,512}, IsServer: YES, PC: [^\r\n]{1,512}, Owner: [^\r\n]{1,512}, UniqueId: [^\r\n]{1,256}$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
    static readonly Regex Placeholder=new(@"\A(?:\[[0-9]+\]\s*)?Player [0-9]+\z",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(50));
    static readonly Regex RosterPrefix=new(@"\A\[[0-9]+\]\s+",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
    readonly Dictionary<string,HashSet<string>> names=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,HashSet<string>> connections=new(StringComparer.Ordinal);
    readonly Dictionary<string,string> loginNames=new(StringComparer.Ordinal);
    string? epoch,logPath;long lastLength;DateTime creation;
    public static string NameKey(string name)
    {name=RosterPrefix.Replace(name,"");return name[..Math.Min(name.Length,20)].Trim().ToUpperInvariant();}
    public void Observe(string line)
    {
        if(line.Length>4608)return;
        var connection=Connection.Match(line);
        if(connection.Success)
        {
            string connectionKey=connection.Groups["connection"].Value,connectionAccount="eos:"+connection.Groups["id"].Value.ToLowerInvariant();
            if(!connections.TryGetValue(connectionKey,out var ids))
            {if(connections.Count>=4096)return;connections[connectionKey]=ids=[];}
            if(ids.Count<8)ids.Add(connectionAccount);
            return;
        }
        var match=Login.Match(line);if(!match.Success)return;
        var account=Eos.Matches(match.Groups["user"].Value);
        if(account.Count!=1)return;
        var query=match.Groups["query"].Value.Split('?').Skip(1).ToArray();
        var fields=query.Where(p=>p.StartsWith("Name=",StringComparison.Ordinal)).ToArray();
        if(fields.Length!=1)return;
        string name;
        try {name=Uri.UnescapeDataString(fields[0][5..].Replace('+',' '));HostControlState.Text(name,160);}catch{return;}
        string key=NameKey(name),id="eos:"+account[0].Groups["id"].Value.ToLowerInvariant();
        // Restore accidental Player N labels locally, preserving intentional anonymity.
        if(query.Any(p=>p.Equals("Anonymous",StringComparison.OrdinalIgnoreCase)||p.StartsWith("Anonymous=",StringComparison.OrdinalIgnoreCase)))loginNames.Remove(id);
        else if(loginNames.Count<4096 || loginNames.ContainsKey(id))loginNames[id]=name;
        if(key.Length==0 || names.Count>=512 && !names.ContainsKey(key))return;
        if(!names.TryGetValue(key,out var identities))names[key]=identities=[];
        if(identities.Count<8)identities.Add(id);
    }
    public void Refresh(string log,StatisticsGameSession game)
    {
        string current=game.ProcessId+":"+game.StartedAt.ToUnixTimeMilliseconds();
        if(epoch!=current)
        {epoch=current;logPath=null;lastLength=0;names.Clear();connections.Clear();loginNames.Clear();}
        var info=new FileInfo(log);
        if(!info.Exists || info.LastWriteTimeUtc<game.StartedAt.UtcDateTime)return;
        if(epoch!=current || logPath!=info.FullName || creation!=info.CreationTimeUtc || info.Length<lastLength)
        {epoch=current;logPath=info.FullName;creation=info.CreationTimeUtc;lastLength=0;names.Clear();connections.Clear();loginNames.Clear();}
        if(info.Length==lastLength)return;
        using var input=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        // Incremental bounded reads retain early connection evidence even when
        // SGL opens late in a long session. Advance only past complete lines.
        long start=lastLength;input.Seek(start,SeekOrigin.Begin);
        byte[] buffer=new byte[512*1024];int total=0,n;
        while(total<buffer.Length && (n=input.Read(buffer,total,buffer.Length-total))>0)total+=n;
        if(total==0)return;
        int last=Array.LastIndexOf(buffer,(byte)'\n',total-1,total);
        if(last<0){if(total==buffer.Length)lastLength=start+total;return;}
        string chunk=new UTF8Encoding(false,false).GetString(buffer,0,last+1);
        foreach(string raw in chunk.Split('\n'))
        {
            string line=raw.TrimEnd('\r');
            if(line.Length<25 || line[0]!='[' || !DateTimeOffset.TryParseExact(line.AsSpan(1,23),"yyyy.MM.dd-HH.mm.ss:fff",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var timestamp)
                || timestamp<game.StartedAt)continue;
            Observe(line);
        }
        lastLength=start+last+1;
    }
    public string? Resolve(HostPlayer player,IReadOnlyList<HostPlayer> roster)
    {
        if(player.IsBot || player.IsHost)return null;
        if(player.ConnectionId.Length>0)
        {
            if(roster.Count(p=>!p.IsBot && p.ConnectionId==player.ConnectionId)!=1)return null;
            return connections.TryGetValue(player.ConnectionId,out var accounts) && accounts.Count==1?accounts.Single():null;
        }
        string key=NameKey(player.Name);
        if(roster.Count(p=>!p.IsBot && NameKey(p.Name)==key)!=1)return null;
        return names.TryGetValue(key,out var ids) && ids.Count==1?ids.Single():null;
    }
    public string DisplayName(HostPlayer player,IReadOnlyList<HostPlayer> roster)
    {
        if(!Placeholder.IsMatch(player.Name) || player.ConnectionId.Length==0)return player.Name;
        string? account=Resolve(player,roster);
        return account!=null && loginNames.TryGetValue(account,out var name)?name[..Math.Min(name.Length,20)].Trim():player.Name;
    }
}
