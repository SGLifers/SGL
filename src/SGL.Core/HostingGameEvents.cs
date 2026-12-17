using System.Text;
using System.Text.RegularExpressions;

namespace SGL.Core;

/// <summary>Log notifications only invalidate memory snapshots; no log value is displayed or used as a command target.</summary>
public sealed class HostingGameEvents : IDisposable
{
    readonly string path;
    readonly FileSystemWatcher watcher;
    long offset;
    string partial="";
    int dirty,reset;
    public bool LostContinuity {get;private set;}
    public bool MatchChanged {get;private set;}
    public bool Joined {get;private set;}
    public string? Issue {get;private set;}
    static readonly Regex Record=new(@"\A\[\d{4}\.\d{2}\.\d{2}-\d{2}\.\d{2}\.\d{2}:\d{3,6}\]\[\s*\d+\](Log[A-Za-z0-9_]+): (.*)\z",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
    public HostingGameEvents(string path)
    {
        this.path=Path.GetFullPath(path);
        watcher=new(Path.GetDirectoryName(this.path)!,Path.GetFileName(this.path)){NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.Size|NotifyFilters.FileName};
        watcher.Changed+=(_,_)=>Interlocked.Exchange(ref dirty,1);
        watcher.Created+=(_,_)=>Reset();watcher.Deleted+=(_,_)=>Reset();watcher.Renamed+=(_,_)=>Reset();watcher.Error+=(_,_)=>Reset();
        watcher.EnableRaisingEvents=true;
        // Do not replay old match/connection events when SGL starts mid-match.
        try {using var file=Open();offset=file.Length;}catch(Exception error)when(error is IOException or UnauthorizedAccessException){Issue="Game notifications unavailable. Use Refresh players until the game log is accessible.";}
    }
    FileStream Open()=>new(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
    void Reset(){Interlocked.Exchange(ref reset,1);Interlocked.Exchange(ref dirty,1);}
    public static bool Relevant(string line)
    {
        if(line.Length>65536)return false;
        var match=Record.Match(line);if(!match.Success)return false;
        string category=match.Groups[1].Value,message=match.Groups[2].Value;
        return category=="LogGF1047Experience" && message.StartsWith("Starting experience load (",StringComparison.Ordinal)
            || category=="LogLoad" && message.StartsWith("LoadMap: ",StringComparison.Ordinal)
            || category=="LogNet" && (message.StartsWith("Join succeeded: ",StringComparison.Ordinal)
                || message.StartsWith("AddClientConnection: ",StringComparison.Ordinal)
                || message.StartsWith("UNetConnection::Close:",StringComparison.Ordinal)
                || message.StartsWith("Browse: ",StringComparison.Ordinal)
                || message.StartsWith("DestroyNamedNetDriver ",StringComparison.Ordinal));
    }
    public bool Consume()
    {
        LostContinuity=false;
        MatchChanged=Joined=false;
        if(Interlocked.Exchange(ref dirty,0)==0)return false;
        bool changed=Interlocked.Exchange(ref reset,0)!=0;
        try
        {
            using var file=Open();
            Issue=null;
            if(changed || file.Length<offset){offset=file.Length;partial="";LostContinuity=MatchChanged=true;return true;}
            // On an event burst/overflow, request one current memory snapshot
            // rather than replaying an unbounded backlog of old transitions.
            if(file.Length-offset>256*1024){offset=file.Length;partial="";LostContinuity=MatchChanged=true;return true;}
            file.Position=offset;byte[] bytes=new byte[(int)(file.Length-offset)];file.ReadExactly(bytes);offset+=bytes.Length;
            string text=partial+Encoding.UTF8.GetString(bytes);int start=0;
            for(int i=0;i<text.Length;i++)if(text[i]=='\n')
            {
                string line=text[start..i].TrimEnd('\r');
                start=i+1;
                if(!Relevant(line))continue;
                changed=true;
                Joined|=line.Contains("]LogNet: Join succeeded: ",StringComparison.Ordinal);
                MatchChanged|=line.Contains("LogGF1047Experience:",StringComparison.Ordinal)||line.Contains("LogLoad:",StringComparison.Ordinal)
                    ||line.Contains("Browse: ",StringComparison.Ordinal)||line.Contains("DestroyNamedNetDriver ",StringComparison.Ordinal);
            }
            partial=text[start..];if(partial.Length>65536){partial="";changed=true;LostContinuity=MatchChanged=true;}
            return changed;
        }
        catch(Exception error)when(error is IOException or UnauthorizedAccessException)
        {partial="";LostContinuity=MatchChanged=true;bool first=Issue==null;Issue="Game notifications unavailable. Use Refresh players until the game log is accessible.";return first;}
    }
    public void Dispose()=>watcher.Dispose();
}
