using System.Diagnostics;
using System.Globalization;
namespace EldenRingLauncher;

internal enum OverlayHotkey { ShiftF2, Insert }
internal enum OverlayCorner { TopLeft, TopRight }
internal enum OverlaySignal { Neutral, Good, Fair, Poor }
internal readonly record struct OverlayPing(string Source,int Peers,double? Milliseconds) {
    internal OverlaySignal Signal=>Milliseconds switch {
        double ms when double.IsFinite(ms)&&ms is >=0 and <65=>OverlaySignal.Good,
        double ms when double.IsFinite(ms)&&ms is >=65 and <125=>OverlaySignal.Fair,
        double ms when double.IsFinite(ms)&&ms>=125=>OverlaySignal.Poor,_=>OverlaySignal.Neutral
    };
    internal string Text=>Signal==OverlaySignal.Neutral?(Source.Length==0?"—":Source+" · нет замера"):
        $"{Source} · {Math.Round(Milliseconds!.Value,MidpointRounding.AwayFromZero):0} мс";
}
internal readonly record struct OverlayFrames(double Fps,double Milliseconds);
internal sealed class PresentCsv
{
    private int pidColumn=-1,chainColumn=-1,frameColumn=-1;
    private readonly Dictionary<string,(int Count,double Total)> chains=new(StringComparer.OrdinalIgnoreCase);
    private long epoch;
    internal OverlayFrames? Feed(string line,int pid,long now) {
        if(line.Length>4096)return null;
        var col=line.Split(',');
        if(col.Length<3)return null;
        if(col[0].Trim('"','\uFEFF').Equals("Application",StringComparison.OrdinalIgnoreCase)) {
            int Find(string n)=>Array.FindIndex(col,x=>x.Trim('"').Equals(n,StringComparison.OrdinalIgnoreCase));
            pidColumn=Find("ProcessID");chainColumn=Find("SwapChainAddress");frameColumn=Find("MsBetweenPresents");
            epoch=0; chains.Clear();return null;
        }
        if(pidColumn<0||chainColumn<0||frameColumn<0||Math.Max(frameColumn,Math.Max(chainColumn,pidColumn))>=col.Length||
            !int.TryParse(col[pidColumn],out int reported)||reported!=pid||
            !double.TryParse(col[frameColumn],NumberStyles.Float,CultureInfo.InvariantCulture,out double ms)||
            !double.IsFinite(ms)||ms is <0.1 or >2000)return null;
        string chain=col[chainColumn];
        if(chain.Length is <1 or >22||chains.Count>=16&&!chains.ContainsKey(chain))return null;
        if(epoch==0)epoch=now;
        chains.TryGetValue(chain,out var old);
        chains[chain]=(old.Count+1,old.Total+ms);
        if(Stopwatch.GetElapsedTime(epoch,now).TotalMilliseconds<800)return null;
        var primary=chains.OrderByDescending(c=>c.Value.Count).First().Value;
        epoch=now;chains.Clear();
        return new(1000*primary.Count/primary.Total,primary.Total/primary.Count);
    }
}
