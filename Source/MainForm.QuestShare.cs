using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace EldenRingLauncher;

internal sealed partial class MainForm {
    private readonly System.Windows.Forms.Timer questShareTimer=new(){Interval=9000};
    private sealed record QuestLanAccess(LanCoopProof Guard,IPAddress Peer,bool Hosting,string Invite,CancellationToken Token);
    private volatile QuestLanAccess? questLan;
    private EasyTierPanel.QuestPeerFence? verifiedQuestPeer;
    private CancellationTokenSource? questConsent;
    private bool questShareConsent,questTransferLive,questTransferLan,questFetchPending;
    private string? questNonce;
    private long questAsked,questReceived,questLanLast;
    private int[] remoteQuestIds=[];
    private volatile int[] localQuestIds=[];

    private void InitQuestShare() {
        questShareTimer.Tick+=async(_,_)=>await QuestShareTick();
        net.QuestPacketReceived+=OnTierQuestPacket;
        overlay.QuestShareVisibilityChanged+=OnQuestShareVisibilityChanged;
    }

    private void OnQuestShareVisibilityChanged(bool visible) {
        if(!visible){ResetQuestTransport();return;}
        // The timer prepares the unicast exchange on its next tick. Do not start
        // new network work from inside the overlay paint callback.
    }

    private void SetQuestShare(bool value) {
        if(value&&(!config.Enabled.HasFlag(Mods.Coop)||!config.OverlayEnabled||!config.OverlayQuests))return;
        if(questShareConsent==value)return;
        questShareConsent=value;
        if(value&&questTransferLive)questShareTimer.Start();
        if(!value) {
            questShareTimer.Stop();
            ResetQuestTransport();
        }
        PublishWeb(force:true);
    }

    private void BeginOverlayQuestShare(bool lan,bool coop) {
        questTransferLive=coop;
        questTransferLan=lan;
        verifiedQuestPeer=null;
        net.EndQuestLaunch();
        ResetQuestTransport();
        if(coop&&questShareConsent)questShareTimer.Start();
    }

    private void EndOverlayQuestShare(bool dispose=false) {
        questShareTimer.Stop();
        questTransferLive=false;questShareConsent=false;verifiedQuestPeer=null;
        net.EndQuestLaunch();
        ResetQuestTransport();
        if(dispose) {
            net.QuestPacketReceived-=OnTierQuestPacket;
            overlay.QuestShareVisibilityChanged-=OnQuestShareVisibilityChanged;
            questShareTimer.Dispose();
        }
    }

    private bool QuestShareAllowed()=>!closing&&questTransferLive&&questShareConsent&&config.OverlayEnabled&&config.OverlayQuests&&
        gameQuiet&&lastTrace?.Steps?.WorldConfirmed==true&&overlay.QuestShareVisible;

    private void ResetQuestTransport() {
        questLan=null;net.SetQuestPeer(null);localQuestIds=[];
        questAsked=questReceived=0;questNonce=null;remoteQuestIds=[];
        var cancel=questConsent;questConsent=null;
        if(cancel is not null){cancel.Cancel();cancel.Dispose();}
    }

    private int[] RemoteOverlayQuests() {
        if(!QuestShareAllowed()||questReceived==0||
            Stopwatch.GetElapsedTime(questReceived)>TimeSpan.FromSeconds(35)||
            (questTransferLan?(questLan is not {} lan||!ReferenceEquals(lanGuard,lan.Guard)):
                (verifiedQuestPeer is not {} fence||!net.QuestBindingAlive(fence))))return [];
        return remoteQuestIds.ToArray();
    }

    private async Task QuestShareTick() {
        if(!QuestShareAllowed()||!GameLauncher.GameRunning()) {ResetQuestTransport();return;}
        localQuestIds=QuestShareWire.Bound(overlay.VerifiedQuestIds);
        if(questTransferLan) {
            if(lanGuard is not {} guard||launchSelection is not {Transport:LaunchTransport.Lan,Peer:{} peer}||
                (config.LanHosting?lanHostInvite:lanGuestInvite) is not string invite) {ResetQuestTransport();return;}
            var access=questLan;
            if(access is null||!ReferenceEquals(access.Guard,guard)||access.Invite!=invite||access.Hosting!=config.LanHosting) {
                ResetQuestTransport();
                questConsent=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                questLan=access=new(guard,peer,config.LanHosting,invite,questConsent.Token);
                localQuestIds=QuestShareWire.Bound(overlay.VerifiedQuestIds);
                Interlocked.Exchange(ref questLanLast,0);
            }
            if(access.Hosting||questFetchPending||!LanRuleSync.TryInvite(access.Invite,out var key))return;
            questFetchPending=true;
            try {
                int[] ids=await guard.FetchQuests(key,localQuestIds,access.Token);
                if(ReferenceEquals(access,questLan)&&!access.Token.IsCancellationRequested&&QuestShareAllowed())RememberQuests(ids);
            }catch(Exception e) when(ContentScan.Recoverable(e)||e is OperationCanceledException or SocketException or CryptographicException){}
            finally{questFetchPending=false;CryptographicOperations.ZeroMemory(key);}
            return;
        }

        if(verifiedQuestPeer is not {} fence||!net.QuestBindingAlive(fence)){ResetQuestTransport();return;}
        net.SetQuestPeer(fence);
        questNonce=QuestShareWire.Nonce();questAsked=Stopwatch.GetTimestamp();
        try{net.SendQuest(fence,QuestShareWire.Request,questNonce);}
        catch(IOException){ResetQuestTransport();}
    }

    private async Task ServeLanQuests(LanCoopProof guard,IPAddress source,Stream stream,CancellationToken socketToken) {
        var access=questLan;
        if(access is null||!access.Hosting||!ReferenceEquals(guard,access.Guard)||!source.Equals(access.Peer)||
            !overlay.QuestShareVisible||access.Token.IsCancellationRequested||
            !LanRuleSync.TryInvite(access.Invite,out var key))return;
        try {
            long last=Interlocked.Read(ref questLanLast);
            if(last!=0&&Stopwatch.GetElapsedTime(last)<TimeSpan.FromSeconds(4))return;
            Interlocked.Exchange(ref questLanLast,Stopwatch.GetTimestamp());
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(access.Token,socketToken);
            var snapshot=localQuestIds;
            if(!overlay.QuestShareVisible||!ReferenceEquals(access,questLan))return;
            timeout.Token.ThrowIfCancellationRequested();
            var ids=await QuestShareWire.LanExchange(stream,key,snapshot,true,timeout.Token).ConfigureAwait(false);
            if(IsHandleCreated)BeginInvoke((Action)(()=>{
                if(ReferenceEquals(access,questLan)&&!access.Token.IsCancellationRequested&&QuestShareAllowed())RememberQuests(ids);
            }));
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is InvalidOperationException or OperationCanceledException or SocketException or CryptographicException){}
        finally{CryptographicOperations.ZeroMemory(key);}
    }

    private void OnTierQuestPacket(EasyTierPanel.QuestPeerFence fence,RoomMessage packet) {
        if(!QuestShareAllowed()||questTransferLan||!ReferenceEquals(fence,verifiedQuestPeer)||!net.QuestBindingAlive(fence))return;
        if(packet.Type==QuestShareWire.Request) {
            if(!QuestShareWire.IsNonce(packet.Text))return;
            try{net.SendQuest(fence,QuestShareWire.Reply,QuestShareWire.Text(packet.Text,overlay.VerifiedQuestIds));}
            catch(IOException){}
            return;
        }
        if(packet.Type!=QuestShareWire.Reply||questNonce is null||questAsked==0||
            Stopwatch.GetElapsedTime(questAsked)>TimeSpan.FromSeconds(8)||
            !QuestShareWire.TryText(packet.Text,out var challenge,out var ids)||challenge!=questNonce)return;
        questNonce=null;
        RememberQuests(ids);
    }

    private void RememberQuests(int[] ids) {
        remoteQuestIds=ids.Length==0?[]:QuestShareWire.Bound(ids);
        questReceived=Stopwatch.GetTimestamp();
    }
}
