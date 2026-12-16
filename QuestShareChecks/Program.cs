using System.Security.Cryptography;
using System.Threading.Channels;
using EldenRingLauncher;

int passes=0;
void Check(bool value,string name) {
    if(!value)throw new Exception(name);
    Console.WriteLine("PASS: "+name);
    passes++;
}
int[] hostIds=[87010011,87010540],guestIds=[87010900];
var nonce=QuestShareWire.Nonce();
Check(QuestShareWire.ValidText(QuestShareWire.Request,nonce)&&!QuestShareWire.ValidText(QuestShareWire.Request,nonce+":87010011"),"requests never carry quest IDs");
Check(QuestShareWire.TryText(QuestShareWire.Text(nonce,hostIds),out var echo,out var sample)&&echo==nonce&&sample.SequenceEqual(hostIds),"reply contains only fixed-length nonce and bounded canonical IDs");
Check(!QuestShareWire.TryText(nonce+":87010011:87010011",out _,out _)&&!QuestShareWire.TryText(nonce+":Stas",out _,out _),"rejects duplicate IDs, names and arbitrary text");
Check(!QuestShareWire.TryText(nonce+":"+string.Join(":",Enumerable.Range(87010000,13)),out _,out _),"rejects oversized replies");
Check(!QuestShareWire.TryText(nonce+":99999999",out _,out _),"rejects non-catalog ID range");
Check(QuestShareWire.ReadFrame(QuestShareWire.Frame(guestIds)).SequenceEqual(guestIds),"LAN frames contain only bounded numeric IDs");
try{_=QuestShareWire.ReadFrame([0,5]);throw new Exception("extra bytes accepted");}
catch(IOException){Check(true,"LAN rejects any trailing data");}

var steps=new LaunchSteps(true);
steps.Advance(1);steps.Advance(2);steps.Advance(3);
Check(!steps.WorldConfirmed,"running game alone does not authorize quest sharing");
steps.Advance(4);Check(steps.WorldConfirmed,"only explicit in-world confirmation authorizes sharing");
steps.End();Check(!steps.WorldConfirmed,"ended session cannot authorize sharing");

byte[] key=RandomNumberGenerator.GetBytes(LanRuleSync.KeySize);
using(var expiry=new CancellationTokenSource(3000)) {
    var (host,guest)=Duplex.Pair();
    var h=QuestShareWire.LanExchange(host,key,hostIds,true,expiry.Token);
    var g=QuestShareWire.LanExchange(guest,key,guestIds,false,expiry.Token);
    await Task.WhenAll(h,g);
    Check(h.Result.SequenceEqual(guestIds)&&g.Result.SequenceEqual(hostIds),"mutual random-invite authentication and reciprocal LAN stage IDs");
}
using(var expiry=new CancellationTokenSource(200)) {
    var (host,guest)=Duplex.Pair();
    var h=QuestShareWire.LanExchange(host,key,hostIds,true,expiry.Token);
    var g=QuestShareWire.LanExchange(guest,RandomNumberGenerator.GetBytes(LanRuleSync.KeySize),guestIds,false,expiry.Token);
    try{await Task.WhenAll(h,g);throw new Exception("unauthenticated client accepted");}
    catch(Exception e) when(e is IOException or OperationCanceledException) {
        Check(!h.IsCompletedSuccessfully&&!g.IsCompletedSuccessfully&&host.BytesWritten==32,"wrong invite gets only the unauthenticated handshake challenge, never quest IDs");
    }
}
using(var hideCancellation=new CancellationTokenSource())
using(var guestExpiry=new CancellationTokenSource(200)) {
    var (host,guest)=Duplex.Pair();
    var h=QuestShareWire.LanExchange(host,key,hostIds,true,hideCancellation.Token);
    // Equivalent to closing/blur before the other end proves the invite.
    hideCancellation.Cancel();
    var g=QuestShareWire.LanExchange(guest,key,guestIds,false,guestExpiry.Token);
    try{await Task.WhenAll(h,g);throw new Exception("cancelled host emitted quest IDs");}
    catch(OperationCanceledException) {
        Check(!h.IsCompletedSuccessfully&&!g.IsCompletedSuccessfully&&host.BytesWritten==32,
            "revoked HUD consent aborts outstanding LAN send before any quest IDs");
    }
}
CryptographicOperations.ZeroMemory(key);
Console.WriteLine($"Passed {passes} quest-sharing tests.");

sealed class Duplex(Channel<byte[]> input,Channel<byte[]> output):Stream {
    private byte[]? pending;
    private int consumed;
    internal int BytesWritten {get;private set;}
    internal static (Duplex,Duplex) Pair() {
        var a=Channel.CreateUnbounded<byte[]>();var b=Channel.CreateUnbounded<byte[]>();
        return (new(a,b),new(b,a));
    }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken cancel=default) {
        if(pending is null||consumed==pending.Length){pending=await input.Reader.ReadAsync(cancel);consumed=0;}
        int n=Math.Min(buffer.Length,pending.Length-consumed);
        pending.AsMemory(consumed,n).CopyTo(buffer);consumed+=n;return n;
    }
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken cancel=default) {
        BytesWritten+=buffer.Length;
        return output.Writer.WriteAsync(buffer.ToArray(),cancel);
    }
    public override bool CanRead=>true;
    public override bool CanWrite=>true;
    public override bool CanSeek=>false;
    public override void Flush(){}
    public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    public override long Length=>throw new NotSupportedException();
    public override long Position {get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
    public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
    public override void SetLength(long value)=>throw new NotSupportedException();
}
