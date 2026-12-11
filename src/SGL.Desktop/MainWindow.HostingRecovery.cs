using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    bool hostingRecovering;
    CancellationTokenSource? hostingRecoveryCancel;
    string? HostingRecoveryPath => hostingActor==null?null:Path.Combine(dataRoot,"Hosting","Active",StatisticsLog.Hash(HostingEndpoint+"\n"+hostingActor)+".json");
    void SaveHostingRecovery()
    {
        if(HostingRecoveryPath is not string path)return;
        try
        {
            if(hostingOpenCode.Length==0 || hostingAnnouncementId==null){if(File.Exists(path))File.Delete(path);return;}
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            SGL.Core.Json.Atomic(path,new JsonObject{["announcementId"]=hostingAnnouncementId,["collectStats"]=HostingCollectStats.IsChecked==true}.ToJsonString());
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException){ }
    }
    async void HostingReconnect(object sender,RoutedEventArgs e)=>await ReconnectHostingLobby();
    async Task ReconnectHostingLobby()
    {
        if(hostingRecovering || hostingLobbyBusy || hostingActor==null || string.IsNullOrWhiteSpace(HostingEndpoint))return;
        var session=Session(LibraryRoot).Load();
        string actor=hostingActor,endpoint=HostingEndpoint;
        if((string?)session?["user"]?["id"]!=actor || (string?)session?["token"] is not string token)return;
        int generation=hostingGeneration;
        using var cancel=new CancellationTokenSource();hostingRecoveryCancel=cancel;hostingRecovering=true;
        RefreshHostingLobbyButtons();HostingAnnouncementStatus.Text="Checking your open Discord lobby…";
        bool Current()=>!statisticsClosed && actor==hostingActor && endpoint==HostingEndpoint && generation==hostingGeneration && token==(string?)Session(LibraryRoot).Load()?["token"];
        try
        {
            var lobby=await HostingAnnouncements.Current(endpoint,token,cancel.Token,hostingTransport);
            if(!Current())return;
            if(lobby==null)
            {
                hostingOpenCode="";hostingAnnouncementId=null;ResetStatisticsChoice();SaveHostingRecovery();
                HostingAnnouncementStatus.Text="No recent open Discord lobby was found. Create a custom lobby in Splitgate, then choose Open Lobby.";
                return;
            }
            JsonObject saved=new();
            try {if(HostingRecoveryPath is string path && File.Exists(path) && new FileInfo(path).Length<=8192)saved=SGL.Core.Json.Read(File.ReadAllText(path)).AsObject();}catch{ }
            bool same=(string?)saved["announcementId"]==(string?)lobby["announcementId"];
            if(hostingAnnouncementId!=(string?)lobby["announcementId"])StopStatistics();
            string mode=(string?)lobby["gamemode"]??"",map=(string?)lobby["map"]??"";
            renderingHosting=true;
            try
            {
                hostingOpenCode=(string)lobby["code"]!;hostingAnnouncementId=(string)lobby["announcementId"]!;
                HostingLobbyCode.Text=hostingOpenCode;HostingLobbyName.Text=(string?)lobby["lobbyName"]??"";
                hostingPublishedDetails=new(mode,map,"announcement");
                HostingCollectStats.IsChecked=same && (bool?)saved["collectStats"]==true;
            }
            finally {renderingHosting=false;}
            if (HostingCollectStats.IsChecked==true) StartStatistics(actor,token);
            SaveHostingRecovery();
            HostingAnnouncementStatus.Text="Open lobby restored. Game details update automatically; choose Close Lobby when finished.";
            _=RefreshStatisticsView();
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested){ }
        catch(Exception error)
        {
            if(Current())HostingAnnouncementStatus.Text=error is HostingApiException api?api.Message:"Open lobby could not be verified. Choose Reconnect lobby to retry; no message was posted.";
        }
        finally
        {
            if(ReferenceEquals(hostingRecoveryCancel,cancel)){hostingRecoveryCancel=null;hostingRecovering=false;RefreshHostingLobbyButtons();}
        }
    }
}
