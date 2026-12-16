using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
namespace EldenRingLauncher;

internal sealed record LanIdentity(ulong Account,string Password,string Slot)
{
    public override string ToString()=>"LAN identity (."+Slot+")";
    internal static LanIdentity Read(LauncherConfig c,string folder) {
        var ini=new IniDocument(Path.Combine(folder,"ersc_settings.ini"));
        var password=ini.Get("PASSWORD/cooppassword");
        if(!IniDocument.PasswordOk(password))password=AutoBuilder.SteamPassword(c,folder);
        if(!IniDocument.PasswordOk(password))throw new IOException("LAN: укажите общий пароль в «Параметры Seamless Co-op».");
        return new(LanStage.CurrentAccount(),password!,AutoBuilder.CoopSaveExtension(c));
    }
}

internal static class LanProofWire
{
    internal const int Length=97;
    internal static byte[] Proof(ReadOnlySpan<byte> key,LanIdentity id,byte direction) {
        var p=new byte[Length];p[0]=id.Slot switch {"errcoop"=>1,"co2"=>2,"errlocal"=>3,_=>throw new IOException("LAN: слот сохранения не поддерживается.")};
        Span<byte> account=stackalloc byte[9];account[0]=1;BinaryPrimitives.WriteUInt64LittleEndian(account[1..],id.Account);
        HMACSHA256.HashData(key,account,p.AsSpan(1,32));
        byte[] password=Encoding.UTF8.GetBytes("\0"+id.Password);
        try{HMACSHA256.HashData(key,password,p.AsSpan(33,32));}finally{CryptographicOperations.ZeroMemory(password);}
        p[65]=direction;
        HMACSHA256.HashData(key,p.AsSpan(0,66)).AsSpan(0,31).CopyTo(p.AsSpan(66));
        return p;
    }
    internal static string? Check(ReadOnlySpan<byte> key,LanIdentity local,ReadOnlySpan<byte> remote,byte direction) {
        if(remote.Length!=Length||remote[65]!=direction||
            !CryptographicOperations.FixedTimeEquals(remote[66..],HMACSHA256.HashData(key,remote[..66]).AsSpan(0,31)))
            return "LAN: не подтверждён ответ второго лаунчера.";
        var expected=Proof(key,local,direction);
        if(remote[0]!=expected[0])return "LAN: разные слоты сохранения (.errcoop, .errlocal или .co2).";
        if(CryptographicOperations.FixedTimeEquals(remote.Slice(1,32),expected.AsSpan(1,32)))
            return "LAN: одинаковый SteamID64 у обоих игроков. Используйте разные профили, не переименовывайте сейвы.";
        if(!CryptographicOperations.FixedTimeEquals(remote.Slice(33,32),expected.AsSpan(33,32)))
            return "LAN: пароли Seamless Co-op не совпадают.";
        return null;
    }
}

// One peer on the already discovered physical link. ECDH protects the comparison
// from passive observers; this is not authentication against an active LAN MITM.
internal sealed class LanCoopProof : IDisposable
{
    internal const int Port=47596;
    private readonly IPAddress local,peer;
    private readonly TcpListener listener;
    private readonly int interfaceIndex;
    private readonly CancellationTokenSource stop=new();
    private readonly Task worker;
    private readonly Func<LauncherConfig> config;
    private readonly Func<IPAddress,Stream,CancellationToken,Task>? syncRules;
    internal Func<LanCoopProof,IPAddress,Stream,CancellationToken,Task>? ShareQuests {private get;init;}
    internal LanCoopProof(IPAddress local,IPAddress peer,Func<LauncherConfig> current,int interfaceIndex=0,Func<IPAddress,Stream,CancellationToken,Task>? syncRules=null) {
        this.local=local;this.peer=peer;config=current;this.interfaceIndex=interfaceIndex;this.syncRules=syncRules;
        listener=new TcpListener(local,Port){ExclusiveAddressUse=true};
        try{AutoLanDiscovery.PinUnicast(listener.Server,interfaceIndex);listener.Start(4);}
        catch{stop.Dispose();listener.Stop();throw;}
        worker=Task.Run(()=>Serve(stop.Token));
    }
    internal bool Matches(IPAddress address,IPAddress other)=>address.Equals(local)&&other.Equals(peer);
    private static byte[] Public(ECDiffieHellman key) {
        var e=key.ExportParameters(false);
        var bytes=new byte[68];"ERL2"u8.CopyTo(bytes);
        e.Q.X!.CopyTo(bytes,4);e.Q.Y!.CopyTo(bytes,36);return bytes;
    }
    private static byte[] Shared(ECDiffieHellman local,byte[] remote) {
        if(remote.Length!=68||!remote.AsSpan(0,4).SequenceEqual("ERL2"u8))throw new IOException("LAN: несовместимая версия проверки.");
        using var key=ECDiffieHellman.Create(new ECParameters{Curve=ECCurve.NamedCurves.nistP256,
            Q=new ECPoint{X=remote[4..36],Y=remote[36..68]}});
        return local.DeriveKeyFromHash(key.PublicKey,HashAlgorithmName.SHA256,null,"ER-LAN-COOP-R255"u8.ToArray());
    }
    private async Task Serve(CancellationToken ct) {
        try {
            while(!ct.IsCancellationRequested) {
                using var socket=await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                if(socket.Client.RemoteEndPoint is not IPEndPoint source||(!source.Address.Equals(peer)&&syncRules is null))continue;
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                try {
                    var c=config();
                    if(!c.Enabled.HasFlag(Mods.Coop))continue;
                    using var stream=socket.GetStream();
                    byte[] hello=new byte[68];
                    await stream.ReadExactlyAsync(hello.AsMemory(0,4),timeout.Token).ConfigureAwait(false);
                    if(hello.AsSpan(0,4).SequenceEqual("ERS8"u8)) {
                        if(syncRules!=null)await syncRules(source.Address,stream,timeout.Token).ConfigureAwait(false);
                        continue;
                    }
                    if(source.Address.Equals(peer)&&hello.AsSpan(0,4).SequenceEqual("ERQ1"u8)) {
                        if(ShareQuests is {} share)await share(this,source.Address,stream,timeout.Token).ConfigureAwait(false);
                        continue;
                    }
                    if(!source.Address.Equals(peer)||!hello.AsSpan(0,4).SequenceEqual("ERL2"u8))continue;
                    var folder=AutoBuilder.CoopForEditor(c);
                    if(folder is null)continue;
                    var id=LanIdentity.Read(c,folder);
                    using var ecdh=ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
                    await stream.ReadExactlyAsync(hello.AsMemory(4),timeout.Token).ConfigureAwait(false);
                    var secret=Shared(ecdh,hello);
                    try {
                        await stream.WriteAsync(Public(ecdh),timeout.Token).ConfigureAwait(false);
                        var proof=new byte[LanProofWire.Length];
                        // Compare a client proof before returning any account/password equality token.
                        await stream.ReadExactlyAsync(proof,timeout.Token).ConfigureAwait(false);
                        var error=LanProofWire.Check(secret,id,proof,1);
                        byte code=error is null?(byte)0:error.Contains("слот",StringComparison.Ordinal)?(byte)1:
                            error.Contains("SteamID64",StringComparison.Ordinal)?(byte)2:error.Contains("парол",StringComparison.Ordinal)?(byte)3:(byte)4;
                        if(code!=0) {
                            // Return only one authenticated reason, not the proof of the real password.
                            await stream.WriteAsync(new[]{code},timeout.Token).ConfigureAwait(false);
                            await stream.WriteAsync(HMACSHA256.HashData(secret,new byte[]{0x53,code}),timeout.Token).ConfigureAwait(false);
                        }else{
                            await stream.WriteAsync(new byte[]{0},timeout.Token).ConfigureAwait(false);
                            await stream.WriteAsync(LanProofWire.Proof(secret,id,2),timeout.Token).ConfigureAwait(false);
                        }
                    }finally{CryptographicOperations.ZeroMemory(secret);}
                }catch(Exception e) when(ContentScan.Recoverable(e)||e is CryptographicException or OperationCanceledException or SocketException){}
            }
        }catch(Exception e) when(e is OperationCanceledException or ObjectDisposedException or SocketException){}
    }
    internal async Task<int[]> FetchQuests(byte[] key,int[] localIds,CancellationToken cancel) {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel,stop.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        using var socket=new TcpClient(new IPEndPoint(local,0));
        AutoLanDiscovery.PinUnicast(socket.Client,interfaceIndex);
        await socket.ConnectAsync(peer,Port,timeout.Token).ConfigureAwait(false);
        using var stream=socket.GetStream();
        await stream.WriteAsync("ERQ1"u8.ToArray(),timeout.Token).ConfigureAwait(false);
        return await QuestShareWire.LanExchange(stream,key,localIds,false,timeout.Token).ConfigureAwait(false);
    }
    internal async Task<byte[]> FetchRules(byte[] key,CancellationToken cancel) {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel,stop.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        using var socket=new TcpClient(new IPEndPoint(local,0));
        AutoLanDiscovery.PinUnicast(socket.Client,interfaceIndex);
        await socket.ConnectAsync(peer,Port,timeout.Token).ConfigureAwait(false);
        using var stream=socket.GetStream();
        await stream.WriteAsync("ERS8"u8.ToArray(),timeout.Token).ConfigureAwait(false);
        return await LanRuleSync.Guest(stream,key,timeout.Token).ConfigureAwait(false);
    }
    internal async Task Validate(LanIdentity id,CancellationToken cancel) {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        try {
            while(true) {
                using var socket=new TcpClient(new IPEndPoint(local,0));
                AutoLanDiscovery.PinUnicast(socket.Client,interfaceIndex);
                try{await socket.ConnectAsync(peer,Port,timeout.Token).ConfigureAwait(false);}
                catch(SocketException){await Task.Delay(350,timeout.Token).ConfigureAwait(false);continue;}
                using var stream=socket.GetStream();
                using var ecdh=ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
                await stream.WriteAsync(Public(ecdh),timeout.Token).ConfigureAwait(false);
                var hello=new byte[68];
                try{await stream.ReadExactlyAsync(hello,timeout.Token).ConfigureAwait(false);}
                catch(EndOfStreamException){throw new IOException("LAN: второй лаунчер не подготовил Co-op. Проверьте пароль, путь к моду и что оба выбрали друг друга.");}
                var secret=Shared(ecdh,hello);
                try {
                    await stream.WriteAsync(LanProofWire.Proof(secret,id,1),timeout.Token).ConfigureAwait(false);
                    byte[] code=new byte[1];await stream.ReadExactlyAsync(code,timeout.Token).ConfigureAwait(false);
                    if(code[0]!=0) {
                        var token=new byte[32];await stream.ReadExactlyAsync(token,timeout.Token).ConfigureAwait(false);
                        if(!CryptographicOperations.FixedTimeEquals(token,HMACSHA256.HashData(secret,new byte[]{0x53,code[0]})))
                            throw new IOException("LAN: не подтверждён ответ второго лаунчера.");
                        throw new IOException(code[0] switch{1=>"LAN: разные слоты сохранения (.errcoop, .errlocal или .co2).",
                            2=>"LAN: одинаковый SteamID64. Используйте разные профили.",3=>"LAN: пароли Seamless Co-op не совпадают.",
                            _=>"LAN: второй лаунчер отклонил проверку."});
                    }
                    var response=new byte[LanProofWire.Length];await stream.ReadExactlyAsync(response,timeout.Token).ConfigureAwait(false);
                    if(LanProofWire.Check(secret,id,response,2) is string mismatch)throw new IOException(mismatch);
                    return;
                }finally{CryptographicOperations.ZeroMemory(secret);}
            }
        }catch(OperationCanceledException) when(!cancel.IsCancellationRequested) {
            throw new IOException("LAN: сверка с другим лаунчером не ответила. Проверьте R255 на обоих ПК, прямой IPv4 и входящий TCP 47596.");
        }
    }
    public void Dispose() {
        stop.Cancel();listener.Stop();
        _=worker.ContinueWith(t=>{_=t.Exception;stop.Dispose();},TaskScheduler.Default);
    }
}
