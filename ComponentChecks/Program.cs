using System.Text;
using System.Text.Json;

const string repository="https://github.com/YmdElfDev/EldenRing-UnlockTheFps/releases/download/";
const string officialHash="3d71dd48db5a98d3ce4eea11fe606dc801a30278823d7a1776569c238e528505";
int checks=0;
void Check(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);checks++;}
(string,string) Parse(string tag="v0.4.4",string digest="sha256:"+officialHash,string? url=null,bool pre=false,bool draft=false,bool duplicate=false) {
  string file="UnlockTheFps-"+tag+"-win64.zip";
  var asset=new {name=file,browser_download_url=url??repository+tag+"/"+file,digest};
  var bytes=JsonSerializer.SerializeToUtf8Bytes(new {tag_name=tag,draft,prerelease=pre,assets=duplicate?new[]{asset,asset}:new[]{asset}});
  using var stream=new MemoryStream(bytes);
  return Policy.ParseFpsMetadata(stream);
}
void Fail(Action f,string name){try{f();}catch(IOException){Check(true,name);return;}throw new Exception("Accepted "+name);}
Check(Parse().Item2==officialHash,"known upstream ZIP digest");
Check(Parse("v1.2.3",digest:"sha256:"+new string('a',64)).Item1.EndsWith("v1.2.3/UnlockTheFps-v1.2.3-win64.zip"),"stable future exact ZIP");
Fail(()=>Parse(digest:"sha256:"+new string('b',64)),"pin mismatch");
Fail(()=>Parse(digest:""),"missing digest");
Fail(()=>Parse(url:"https://evil.example/UnlockTheFps-v0.4.4-win64.zip"),"foreign URL");
Fail(()=>Parse(pre:true),"prerelease");
Fail(()=>Parse(draft:true),"draft");
Fail(()=>Parse(duplicate:true),"duplicate");
Fail(()=>Parse(tag:"x/relative"),"tag path");
Check(Policy.AllowedRedirect("github.com","release-assets.githubusercontent.com"),"GitHub CDN");
Check(Policy.AllowedRedirect("go.microsoft.com","msedge.sf.dl.delivery.mp.microsoft.com"),"WebView CDN");
Check(!Policy.AllowedRedirect("go.microsoft.com","download.microsoft.com.example"),"Microsoft suffix impersonation");
Check(!Policy.AllowedRedirect("npcap.com","github.com"),"Npcap never redirects");
Console.WriteLine($"PASS {checks} dependency policies");
