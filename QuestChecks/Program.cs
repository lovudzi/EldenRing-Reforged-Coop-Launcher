using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
var load=Assembly.LoadFrom(Path.GetFullPath(args.Single()));
var api=load.GetType("EldenRingLauncher.CharacterQuestProgress")!;
var inspect=api.GetMethod("Inspect",BindingFlags.NonPublic|BindingFlags.Static)!;
var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".err");
const int slotSize=0x280010, summarySize=0x60010, summaryAt=0x300+10*slotSize, regSize=0x240020;
void I32(byte[] a,int i,int v)=>BinaryPrimitives.WriteInt32LittleEndian(a.AsSpan(i,4),v);
void I64(byte[] a,int i,int v)=>BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(i,8),v);
void I16(byte[] a,int i,short v)=>BinaryPrimitives.WriteInt16LittleEndian(a.AsSpan(i,2),v);
void Digest(byte[] a,int start,int len)=>MD5.HashData(a.AsSpan(start+16,len-16)).CopyTo(a,start);
int tests=0;
void Check(bool v,string title){if(!v)throw new Exception(title);tests++;Console.WriteLine("PASS "+title);}
object Prop(object o,string k)=>o.GetType().GetProperty(k)!.GetValue(o)!;
void Verify(string mode,string expected){
    byte[] before=SHA256.HashData(File.ReadAllBytes(path));
    object result=inspect.Invoke(null,[path,1,mode])!;
    Check((string)Prop(result,"Evidence")==expected,mode+" "+expected);
    var quests=((IEnumerable)Prop(result,"Quests")).Cast<object>().ToArray();
    Check(quests.Length>0&&quests.All(q=>(string)Prop(q,"State")=="unknown"&&
        ((IEnumerable)Prop(q,"Stages")).Cast<object>().All(s=>(string)Prop(s,"State")=="unknown")),"catalog only; no inferred flags");
    Check(before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))),"save unchanged");
}
var a=new byte[summaryAt+summarySize+regSize];
try{
    "BND4"u8.CopyTo(a.AsSpan());I32(a,0xc,12);I64(a,0x10,0x40);
    int d=0x300;
    for(int i=0;i<12;i++){
        int n=i<10?slotSize:i==10?summarySize:regSize;
        I64(a,0x40+0x20*i+8,n);I32(a,0x40+0x20*i+0x10,d);d+=n;
    }
    I32(a,summaryAt+16,262);a[0x1901D04]=1;
    var name=Encoding.Unicode.GetBytes("Fixture");
    name.CopyTo(a,0x1901D04+10);I32(a,0x1901D04+10+0x22,30);
    Digest(a,summaryAt,summarySize);
    const int body=0x310;
    I32(a,body,82);
    int player=body+0x20+5120*8;
    name.CopyTo(a,player+0x94);I32(a,player+0x60,30);
    int p=player+0x1B0+0xD0+0x58+0x1C+0x58+0x58+0x9010+0x74+0x8C+0x18+4+0x9C+0xC;
    "FACE"u8.CopyTo(a.AsSpan(p+4));I32(a,p+8,4);I32(a,p+12,0x120);
    p+=0x12F+0x6010+0x100+4+0x28;
    a[p++]=1;p+=0x44;
    p+=8+8+0x34+0x1B588;
    I16(a,p,174);I16(a,p+2,1);I32(a,p+4,4);
    int flags=p+12+0x1D;
    a.AsSpan(flags,0x1BF99F).Fill(0xff);
    int world=flags+0x1BF99F+1+4;
    I32(a,world,8);"CHR "u8.CopyTo(a.AsSpan(world+4));
    Digest(a,0x300,slotSize);
    File.WriteAllBytes(path,a);
    foreach(var mode in new[]{"err","errcoop","errlocal"})Verify(mode,"unverified-reforged-rules");
    a[flags]^=0xff;File.WriteAllBytes(path,a);
    Verify("err","unverified-layout");
    Digest(a,0x300,slotSize);a[world+4]=(byte)'Z';Digest(a,0x300,slotSize);File.WriteAllBytes(path,a);
    Verify("errlocal","unverified-layout");
}finally{File.Delete(path);}
Console.WriteLine(tests+" quest proof checks.");
