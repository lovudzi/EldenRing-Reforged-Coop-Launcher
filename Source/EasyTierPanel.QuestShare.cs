using System.Diagnostics;
using System.Net;

namespace EldenRingLauncher;

internal sealed partial class EasyTierPanel {
    internal sealed record QuestPeerFence(int Generation,int Epoch,RoomPeer Peer);
    private int questEpoch;
    private QuestPeerFence? questAuthorizedPeer;
    private volatile QuestPeerFence? questPeer;
    private long lastQuestAsk,lastQuestAnswer;
    internal event Action<QuestPeerFence,RoomMessage>? QuestPacketReceived;

    // A validated password+build proof is mandatory, including for non-Reforged.
    // Pin exactly one peer from this launch; a new room member or a reused address
    // must not inherit permission to receive quest IDs mid-session.
    internal QuestPeerFence? ConfirmQuestPeer(CoopSessionProof proof) {
        if(!chatReady||!view.Ready||connection.Refreshing||room is null||view.Peers.Count!=1||
            checkProof is not {} previous||Stamp(previous)!=Stamp(proof)||
            !CoopSessionProof.PasswordMatches(previous.Password,proof.Password??""))return null;
        var peer=view.Peers[0];
        if(!completedChecks.TryGetValue(peer.Ip,out var check)||check.Nick!=peer.Nick||
            DateTime.UtcNow-check.At>TimeSpan.FromMinutes(3)||Mismatch(check.Result) is not null)return null;
        return questAuthorizedPeer=new(generation,questEpoch,peer);
    }
    internal bool QuestBindingAlive(QuestPeerFence fence) {
        if(finished||!ReferenceEquals(fence,questAuthorizedPeer)||generation!=fence.Generation||questEpoch!=fence.Epoch||!chatReady||!view.Ready||connection.Refreshing||
            room is null||view.Peers.Count!=1)return false;
        var now=view.Peers[0];
        return now.Ip.Equals(fence.Peer.Ip)&&now.Nick==fence.Peer.Nick;
    }
    private void RevokeMissingQuestPeer() {
        if(questAuthorizedPeer is {} pinned&&!QuestBindingAlive(pinned))EndQuestLaunch();
    }

    internal void EndQuestLaunch() {
        questAuthorizedPeer=null;
        questEpoch++;
        SetQuestPeer(null);
    }

    internal void SetQuestPeer(QuestPeerFence? next) {
        if(ReferenceEquals(questPeer,next))return;
        questPeer=next;
        Interlocked.Exchange(ref lastQuestAsk,0);
        Interlocked.Exchange(ref lastQuestAnswer,0);
    }
    private bool AllowIncomingQuestPacket(int active,RoomPeer peer,byte type) {
        var pinned=questPeer;
        if(pinned is null||active!=pinned.Generation||peer.Nick!=pinned.Peer.Nick||!peer.Ip.Equals(pinned.Peer.Ip))return false;
        // RoomChat calls us on one receive loop. Bound accepted quest work even from an authorized peer.
        ref long last=ref (type==QuestShareWire.Request ? ref lastQuestAsk : ref lastQuestAnswer);
        long old=Interlocked.Read(ref last);
        if(old!=0&&Stopwatch.GetElapsedTime(old)<TimeSpan.FromSeconds(4))return false;
        Interlocked.Exchange(ref last,Stopwatch.GetTimestamp());
        return true;
    }
    internal void SendQuest(QuestPeerFence fence,byte kind,string payload) {
        if(!ReferenceEquals(fence,questPeer)||!QuestBindingAlive(fence))
            throw new IOException("Подтверждённый игрок отсутствует в комнате.");
        traffic.SendTo(kind,payload,fence.Peer.Ip);
    }
}
