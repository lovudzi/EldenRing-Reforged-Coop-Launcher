using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using EldenRingLauncher;

static void Yes(bool value,string label) { if(!value)throw new Exception(label); }

var official=args.FirstOrDefault()??"r274/Source/Tools/me3-windows-amd64.zip";
using(var zip=ZipFile.OpenRead(official)) {
    byte[] Read(string entry) {
        using var member=zip.GetEntry(entry)!.Open();
        using var memory=new MemoryStream(); member.CopyTo(memory);
        return memory.ToArray();
    }
    var cli=Read("bin/me3.exe");var host=Read("bin/me3_mod_host.dll");
    Yes(Convert.ToHexString(SHA256.HashData(cli))=="203A726AB40ECAC6EE9DEABA1AA96F741D87E12DEF549CDEB48F99E5FE16D52D","Official v0.13.0 CLI pin");
    Yes(GameIntroLogos.HasVendorMarkers(cli,host),"Bundled Windows binaries carry both supported intro markers");
    Yes(!GameIntroLogos.HasVendorMarkers("skip_logos"u8,host),"CLI descriptor required");
    Yes(!GameIntroLogos.HasVendorMarkers(cli,"show-logos"u8),"Host hook marker required");
}

ProcessStartInfo Info(string exe,string verb) {
    var p=new ProcessStartInfo(exe);p.ArgumentList.Add(verb);return p;
}
var on=Info("me3.exe","launch");
Yes(GameIntroLogos.AddArgument(on,true,true)&&on.ArgumentList.SequenceEqual(new[]{"launch","--show-logos=false"}),"skip switch");
Yes(!GameIntroLogos.AddArgument(on,false,true)&&on.ArgumentList.Count==2,"no duplicate");
var off=Info("me3.exe","launch");
Yes(GameIntroLogos.AddArgument(off,false,true)&&off.ArgumentList.Last()=="--show-logos=true","explicitly restore logos");
var unknown=Info("me3.exe","launch");
Yes(!GameIntroLogos.AddArgument(unknown,true,false)&&unknown.ArgumentList.Count==1,"unconfirmed build untouched");
var probe=Info("me3.exe","profile");
Yes(!GameIntroLogos.AddArgument(probe,true,true)&&probe.ArgumentList.Count==1,"non-launch operation untouched");
foreach(string exe in new[]{"ReforgedLauncher.exe","steam.exe","ersc_launcher.exe","modengine2_launcher.exe"}) {
    var untouched=Info(exe,"launch");
    Yes(!GameIntroLogos.AddArgument(untouched,true,true)&&untouched.ArgumentList.Count==1,exe+" untouched");
}
Console.WriteLine("PASS: official v0.13.0 CLI pin and binary markers, skip/show argument, no duplicates, and unchanged fallback routes.");
