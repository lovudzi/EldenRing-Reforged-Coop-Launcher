using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EldenRingLauncher;

int passed = 0;
var v1 = new Version(264, 0, 0, 0);
using var signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
using var notSigner = ECDsa.Create(ECCurve.NamedCurves.nistP256);

void Expect(bool check, string name)
{
    if (!check) throw new Exception(name);
    passed++;
    Console.WriteLine("PASS: " + name);
}
void Reject(Action a, string name)
{
    try { a(); }
    catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or JsonException or CryptographicException or InvalidOperationException)
    { Expect(true, name); return; }
    throw new Exception("Accepted forbidden: " + name);
}
static string Hash(byte[] value) => Convert.ToHexString(SHA256.HashData(value));
static byte[] FakePe()
{
    byte[] b = new byte[512];
    "MZ"u8.CopyTo(b);
    BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(60), 64);
    "PE\0\0"u8.CopyTo(b.AsSpan(64));
    BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(68), 0x8664);
    BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(86), 2);
    BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(88), 0x20b);
    return b;
}
var original = FakePe();
var target = original.ToArray();
target[^1] = 123;
byte[] MakeDelta(long start = 0, bool tail = false)
{
    using var payload = new MemoryStream();
    using var bw = new BinaryWriter(payload);
    bw.Write("ELD1"u8);
    bw.Write((byte)0); bw.Write(start); bw.Write(511U);
    bw.Write((byte)1); bw.Write(1U); bw.Write((byte)123);
    bw.Write((byte)255);
    if (tail) bw.Write((byte)0);
    return payload.ToArray();
}
MemoryStream Package(byte[]? payload = null, bool wrongSigner = false, bool tamper = false, string? extra = null,
    string targetVersion = "265.0.0.0", bool duplicateField = false, bool fakeSha = false, bool delta = false)
{
    payload ??= target;
    var manifest = JsonSerializer.Serialize(new { format = 1, baseVersion = v1.ToString(),
        targetVersion, baseSha256 = Hash(original), targetSha256 = fakeSha ? Hash(original) : Hash(target),
        targetSize = target.Length, kind = delta ? "delta" : "full",
        payloadSha256 = Hash(payload), payloadSize = payload.Length });
    if (duplicateField) manifest = manifest[..^1] + ",\"kind\":\"full\"}";
    var manifestBytes = Encoding.UTF8.GetBytes(manifest);
    var sig = (wrongSigner ? notSigner : signing).SignData(manifestBytes,
        HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    if (tamper) { payload = payload.ToArray(); payload[^1] ^= 0x80; }
    var stream = new MemoryStream();
    using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
    {
        void Put(string name, byte[] bytes) { using var f = zip.CreateEntry(name).Open(); f.Write(bytes); }
        Put("manifest.json", manifestBytes);
        Put("manifest.sig", sig);
        Put(delta ? "launcher.delta" : "launcher.exe", payload);
        if (extra != null) Put(extra, new byte[4]);
    }
    stream.Position = 0;
    return stream;
}
void TestValid(MemoryStream data, string name)
{
    using (data)
    using (var zip = new ZipArchive(data, ZipArchiveMode.Read))
    using (var source = new MemoryStream(original))
    using (var output = new MemoryStream())
    {
        var info = LauncherUpdate.ReadPackage(zip, signing, v1);
        LauncherUpdate.BuildTarget(zip, source, output, info);
        Expect(output.ToArray().SequenceEqual(target), name);
    }
}
void Inspect(MemoryStream data, Version? version = null)
{
    using (data)
    using (var zip = new ZipArchive(data, ZipArchiveMode.Read))
        _ = LauncherUpdate.ReadPackage(zip, signing, version ?? v1);
}
void TestBadDelta(byte[] bytes, string name)
{
    Reject(() =>
    {
        using var data = Package(bytes, delta: true);
        using var zip = new ZipArchive(data, ZipArchiveMode.Read);
        using var source = new MemoryStream(original);
        using var output = new MemoryStream();
        LauncherUpdate.BuildTarget(zip, source, output, LauncherUpdate.ReadPackage(zip, signing, v1));
    }, name);
}
Expect(!LauncherUpdate.Availability, "missing production pin fails closed");
Reject(() => LauncherUpdate.InspectLocal("whatever.elp"), "missing pin rejects local inspection");
TestValid(Package(), "valid signature and full PE");
TestValid(Package(MakeDelta(), delta: true), "valid signature and real binary delta");
Reject(() => Inspect(Package(wrongSigner: true)), "wrong signing key");
Reject(() => Inspect(Package(tamper: true)), "changed payload bytes");
Reject(() => Inspect(Package(extra: "../eldenring.exe")), "ZIP path traversal");
Reject(() => Inspect(Package(extra: "launcher.exe")), "duplicate ZIP filename");
Reject(() => Inspect(Package(extra: "script.ps1")), "extraneous executable script");
Reject(() => Inspect(Package(targetVersion: "263.0.0.0")), "downgrade");
Reject(() => Inspect(Package(targetVersion: "264.0.0.0")), "same version");
Reject(() => Inspect(Package(), new Version(263, 0, 0, 0)), "wrong base version");
Reject(() => Inspect(Package(duplicateField: true)), "duplicate signed manifest property");
Reject(() => Inspect(Package(fakeSha: true)), "full target SHA inconsistent");
TestBadDelta(MakeDelta(-1), "delta negative base offset");
TestBadDelta(MakeDelta(2), "delta base overrun");
TestBadDelta(MakeDelta(tail: true), "delta trailing bytes");
TestBadDelta(MakeDelta()[..^2], "delta truncated literal");
var bad = MakeDelta(); bad[4] = 42;
TestBadDelta(bad, "delta unknown op");
Reject(() =>
{
    using var data = Package();
    using var zip = new ZipArchive(data, ZipArchiveMode.Read);
    using var source = new MemoryStream(new byte[512]);
    using var output = new MemoryStream();
    LauncherUpdate.BuildTarget(zip, source, output, LauncherUpdate.ReadPackage(zip, signing, v1));
}, "incorrect base executable hash");
const string owner = "https://github.com/lovudzi/EldenRing-Reforged-Coop-Launcher/releases/download/";
byte[] Release(string path, string tag = "R265", bool draft = false, long size = 123, string suffix = "zip") =>
    JsonSerializer.SerializeToUtf8Bytes(new { draft, prerelease = false, tag_name = tag, assets =
        new[] { new { name = "Launcher_Update_R265." + suffix, browser_download_url = path, state = "uploaded", size } } });
Expect(LauncherUpdate.FindReleaseAsset(Release(owner + "R265/Launcher_Update_R265.zip")).Revision == 265,
    "exact GitHub release URL and ZIP");
Expect(LauncherUpdate.FindReleaseAsset(Release(owner + "v265.0.0/Launcher_Update_R265.elp",
    "v265.0.0", suffix:"elp")).Revision == 265, "canonical alternative tag and ELP");
Reject(() => LauncherUpdate.FindReleaseAsset(Release("https://example.com/Launcher_Update_R265.zip")), "untrusted download host");
Reject(() => LauncherUpdate.FindReleaseAsset(Release(owner + "R265/Launcher_Update_R265.zip?x=1")), "altered release URI");
Reject(() => LauncherUpdate.FindReleaseAsset(Release(owner + "R265/Launcher_Update_R265.zip", draft: true)), "draft release");
Reject(() => LauncherUpdate.FindReleaseAsset(Release(owner + "R265/Launcher_Update_R265.zip", tag: "../")), "bad GitHub tag");
Reject(() => LauncherUpdate.FindReleaseAsset(Release(owner + "R265/Launcher_Update_R265.zip", size: Int64.MaxValue)), "oversized release");
using (var package = Package()) LauncherUpdate.ValidateZipDirectory(package);
Expect(true, "ZIP central directory bounded before parsing");
Reject(() => { using var tooMany = Package(extra: "launcher.delta"); LauncherUpdate.ValidateZipDirectory(tooMany); },
    "ZIP central directory rejects additional entries");
Reject(() =>
{
    using var package = Package();
    var bytes = package.ToArray();
    bytes[^2] = 1;
    using var wrong = new MemoryStream(bytes);
    LauncherUpdate.ValidateZipDirectory(wrong);
}, "noncanonical ZIP comment rejected before parser");
if (args.Length is 4 or 5 && args[0] == "--packager-cross-check")
{
    using var releaseKey = ECDsa.Create();
    releaseKey.ImportFromPem(File.ReadAllText(args[1]));
    using var file = File.OpenRead(args[2]);
    LauncherUpdate.ValidateZipDirectory(file);
    using var archive = new ZipArchive(file, ZipArchiveMode.Read);
    var result = LauncherUpdate.ReadPackage(archive, releaseKey, args.Length == 5 ? Version.Parse(args[4]) : v1);
    using var baseExe = File.OpenRead(args[3]);
    using var newExe = new MemoryStream();
    LauncherUpdate.BuildTarget(archive, baseExe, newExe, result);
    Expect(Hash(newExe.ToArray()) == result.TargetSha256 && result.Kind == "delta", "OpenSSL package to C# delta round trip");
}
Expect(LauncherUpdate.ReleaseRevision(Release(owner+"R265/Launcher_Update_R265.zip"))==265,"read-only GitHub revision");
Reject(()=>LauncherUpdate.ReleaseRevision(Release(owner+"R265/Launcher_Update_R265.zip",draft:true)),"read-only check refuses a draft");
Expect(LauncherUpdate.FullReleaseVersion(Release(owner+"v265.0.1/Launcher_Update_R265.zip","v265.0.1"))==new Version(265,0,1,0),"patch-release version retains build number");
Expect(LauncherUpdate.FindReleaseAsset(Release(owner+"v265.0.1/Launcher_Update_R265.zip","v265.0.1")).Revision==265,"patch release asset uses same R number");
Reject(()=>LauncherUpdate.FindReleaseAsset(Release(owner+"v265.00.1/Launcher_Update_R265.zip","v265.00.1")),"noncanonical patch release version");
var otherBase=new Version(263,0,0,0);
bool correctClassification=false;
using(var mismatch=Package(delta:true))
try{Inspect(mismatch,otherBase);}
catch(UpdateBaseMismatchException e){correctClassification=e.Package.BaseVersion==v1&&e.Package.TargetSha256==Hash(target);}
Expect(correctClassification,"signed delta mismatch exposes authenticated target metadata");
correctClassification=false;
using(var corruptMismatch=Package(tamper:true,delta:true))
try{Inspect(corruptMismatch,otherBase);}
catch(InvalidDataException){correctClassification=true;}
Expect(correctClassification,"damaged delta cannot activate installer fallback");

var expectedVersion=new Version(265,0,0,0);
var installerPath=owner+"v265.0.0/EldenRingLauncher_Setup.exe";
var signedTarget=new UpdatePackageInfo(v1,expectedVersion,Hash(original),Hash(target),target.Length,"delta",Hash(target),1);
byte[] InstallerMetadata(string? url=null,string? digest=null,int? size=null,bool duplicate=false,
    string tag="v265.0.0",string state="uploaded",bool omitDigest=false) {
    var asset=new Dictionary<string,object>{
        ["name"]="EldenRingLauncher_Setup.exe",["browser_download_url"]=url??installerPath,
        ["state"]=state,["size"]=size??target.Length
    };
    if(!omitDigest)asset["digest"]=digest??"sha256:"+Hash(target).ToLowerInvariant();
    return JsonSerializer.SerializeToUtf8Bytes(new{tag_name=tag,draft=false,prerelease=false,
        assets=duplicate?new[]{asset,asset}:new[]{asset}});
}
Expect(LauncherUpdate.FindVerifiedInstaller(InstallerMetadata(),signedTarget)?.Url.AbsoluteUri==installerPath,
    "only official full installer matching publisher-signed target is offered");
Expect(LauncherUpdate.FindVerifiedInstaller(InstallerMetadata(url:"https://github.com/other/project/releases/download/v265.0.0/EldenRingLauncher_Setup.exe"),signedTarget)==null,
    "installer URL from a different repository rejected");
Expect(LauncherUpdate.FindVerifiedInstaller(InstallerMetadata(digest:"sha256:"+Hash(original)),signedTarget)==null,
    "installer SHA-256 not bound to signed target rejected");
Expect(LauncherUpdate.FindVerifiedInstaller(InstallerMetadata(size:511),signedTarget)==null,"installer with wrong size rejected");
Expect(LauncherUpdate.FindVerifiedInstaller(InstallerMetadata(duplicate:true),signedTarget)==null,"duplicate installer assets rejected");
Expect(LauncherUpdate.FindVerifiedInstaller(InstallerMetadata(tag:"v265.0.1"),signedTarget)==null,"installer release with mismatched version rejected");
Expect(LauncherUpdate.FindVerifiedInstaller(InstallerMetadata(state:"new"),signedTarget)==null,"installer not fully uploaded rejected");
Expect(LauncherUpdate.FindVerifiedInstaller(InstallerMetadata(omitDigest:true),signedTarget)==null,"installer without digest rejected");
Console.WriteLine($"Passed {passed} updater checks.");
