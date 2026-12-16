using System.Buffers.Binary;
using System.Security.Cryptography;

namespace EldenRingLauncher;

/// <summary>Ephemeral protocol for numeric quest-stage IDs only. No account IDs, names, flags, save bytes, or chat.</summary>
internal static class QuestShareWire {
    internal const byte Request=8,Reply=9;
    internal const int Limit=12,LowestStageId=87010000,HighestStageId=87399999;
    private const int NonceLength=32,MaxText=NonceLength+Limit*9;
    internal static string Nonce()=>Convert.ToHexString(RandomNumberGenerator.GetBytes(NonceLength/2));
    internal static bool IsNonce(string nonce)=>nonce.Length==NonceLength&&nonce.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static bool IsStageId(int id)=>id is >=LowestStageId and <=HighestStageId;
    internal static int[] Bound(IEnumerable<int> ids)=>ids.Where(IsStageId).Distinct().Take(Limit).ToArray();
    internal static string Text(string nonce,IEnumerable<int> ids) {
        if(!IsNonce(nonce))throw new IOException("Недопустимый запрос обмена квестами.");
        var stages=Bound(ids);
        return stages.Length==0?nonce:nonce+":"+string.Join(":",stages);
    }

    internal static bool ValidText(byte kind,string text) => kind switch {
        Request=>IsNonce(text),Reply=>TryText(text,out _,out _),_=>false
    };

    internal static bool TryText(string text,out string nonce,out int[] ids) {
        nonce="";ids=[];
        if(text.Length is <NonceLength or >MaxText)return false;
        int split=text.IndexOf(':');
        var challenge=split<0?text:text[..split];
        if(!IsNonce(challenge))return false;
        if(split<0){nonce=challenge;return true;}
        if((text.Length-NonceLength)%9!=0)return false;
        var list=new int[(text.Length-NonceLength)/9];
        for(int i=0;i<list.Length;i++) {
            int offset=NonceLength+i*9;
            if(text[offset]!=':')return false;
            var raw=text.AsSpan(offset+1,8);
            int id=0;
            foreach(char c in raw) {if(!char.IsAsciiDigit(c))return false;id=(id*10)+(c-'0');}
            if(!IsStageId(id)||list.AsSpan(0,i).Contains(id))return false;
            list[i]=id;
        }
        nonce=challenge;ids=list;return true;
    }

    internal static byte[] Frame(IEnumerable<int> values) {
        var ids=Bound(values);
        byte[] frame=new byte[1+4*ids.Length];
        frame[0]=(byte)ids.Length;
        for(int i=0;i<ids.Length;i++)BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(1+i*4),ids[i]);
        return frame;
    }
    internal static int[] ReadFrame(ReadOnlySpan<byte> frame) {
        if(frame.IsEmpty||frame[0]>Limit||frame.Length!=1+4*frame[0])
            throw new IOException("Недопустимый пакет квестов.");
        var result=new int[frame[0]];
        for(int i=0;i<result.Length;i++) {
            int id=BinaryPrimitives.ReadInt32BigEndian(frame[(1+i*4)..]);
            if(!IsStageId(id)||result.AsSpan(0,i).Contains(id))throw new IOException("Недопустимый ID этапа квеста.");
            result[i]=id;
        }
        return result;
    }

    // Reuse the reviewed random-invitation AEAD exchange on the already-pinned LAN TCP peer.
    // Domain separation isolates quest frames from password/rules messages and the reverse direction.
    private static byte[] LanKey(byte[] invite,bool hostSource)
        =>HMACSHA256.HashData(invite,hostSource?"ER-QUEST-R273-host-v1"u8:"ER-QUEST-R273-guest-v1"u8);
    internal static async Task<int[]> LanExchange(Stream stream,byte[] invite,int[] local,bool hosting,CancellationToken ct) {
        if(invite.Length!=LanRuleSync.KeySize)throw new IOException("Не подтверждено LAN-приглашение.");
        byte[] hostKey=LanKey(invite,true),guestKey=LanKey(invite,false),outgoing=Frame(local);
        byte[]? incoming=null;
        try {
            // Start by authenticating the requesting guest before any host quest IDs leave this machine.
            if(hosting) {
                await LanRuleSync.Host(stream,hostKey,outgoing,ct).ConfigureAwait(false);
                incoming=await LanRuleSync.Guest(stream,guestKey,ct,1+4*Limit).ConfigureAwait(false);
            } else {
                incoming=await LanRuleSync.Guest(stream,hostKey,ct,1+4*Limit).ConfigureAwait(false);
                await LanRuleSync.Host(stream,guestKey,outgoing,ct).ConfigureAwait(false);
            }
            return ReadFrame(incoming);
        }finally {
            CryptographicOperations.ZeroMemory(hostKey);CryptographicOperations.ZeroMemory(guestKey);
            CryptographicOperations.ZeroMemory(outgoing);
            if(incoming is not null)CryptographicOperations.ZeroMemory(incoming);
        }
    }
}
