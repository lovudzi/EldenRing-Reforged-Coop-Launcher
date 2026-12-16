using System.Security.Cryptography;
using System.Text;
namespace EldenRingLauncher;

internal sealed partial class EasyTierPanel {
    internal sealed record WebFriendRow(string Id,string Nick,bool Present,bool CanAct);
    private readonly byte[] friendUiKey=RandomNumberGenerator.GetBytes(32);
    private string FriendId(string scope,params string[] parts)=>Convert.ToHexString(
        HMACSHA256.HashData(friendUiKey,Encoding.UTF8.GetBytes(scope+"\0"+string.Join("\0",parts))));
    private bool FriendActionsAllowed=>!finished&&!processing&&coopEnabled;
    private bool FriendRoomReady=>chatReady&&view.Ready&&!connection.Refreshing&&room is not null;
    private IEnumerable<RoomPeer> EligibleFriendCandidates()=>FriendRoomReady
        ?view.Peers.Where(p=>!p.Local&&RoomCode.ValidNick(p.Nick))
            .GroupBy(p=>p.Nick,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()==1).Select(g=>g.First())
        :Enumerable.Empty<RoomPeer>();
    private string BookmarkedFriendId(SavedFriend f)=>FriendId("saved",f.Link,f.Nick);
    private string CandidateFriendId(RoomPeer p)=>FriendId("peer",generation.ToString(System.Globalization.CultureInfo.InvariantCulture),p.Ip.ToString(),p.Nick);
    internal WebFriendRow[] WebFriends {
        get {
            var peers=EligibleFriendCandidates().ToArray();
            return prefs.Friends.Distinct().Select(f=>new WebFriendRow(BookmarkedFriendId(f),f.Nick,
                room?.Link==f.Link&&peers.Any(p=>p.Nick.Equals(f.Nick,StringComparison.OrdinalIgnoreCase)),
                FriendActionsAllowed)).ToArray();
        }
    }
    internal WebFriendRow[] WebFriendCandidates=>EligibleFriendCandidates()
        .Where(p=>!prefs.Friends.Any(f=>f.Link==room?.Link&&f.Nick.Equals(p.Nick,StringComparison.OrdinalIgnoreCase)))
        .Take(64).Select(p=>new WebFriendRow(CandidateFriendId(p),p.Nick,true,FriendActionsAllowed)).ToArray();
    internal void WebSaveFriend(string id) {
        if(!FriendActionsAllowed||room is not RoomCode active)return;
        var peer=EligibleFriendCandidates().Take(256).SingleOrDefault(p=>CandidateFriendId(p)==id);
        if(peer is null)throw new IOException("Участник уже недоступен. Обновите список игроков.");
        PersistFriend(peer,active);
    }
    internal void WebRemoveFriend(string id) {
        if(!FriendActionsAllowed)return;
        var list=prefs.Friends.Where(f=>BookmarkedFriendId(f)!=id).ToList();
        if(list.Count==prefs.Friends.Count)return;
        Persist(prefs with {Friends=list});RebuildFriends();status.Text="Друг убран из списка на этом ПК.";
    }
    internal async Task WebJoinFriend(string id) {
        if(!FriendActionsAllowed)return;
        var friend=prefs.Friends.FirstOrDefault(f=>BookmarkedFriendId(f)==id);
        if(friend is null)throw new IOException("Этой записи уже нет в списке друзей.");
        await TryJoin(friend.Link);
    }
}
