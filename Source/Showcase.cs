using System.Diagnostics;
using System.Drawing;

namespace EldenRingLauncher;

internal enum BannerScene { VanillaSolo, SoloVoice, ErrSolo, CoopVanilla, ErrCoop }
internal sealed record BannerSpec(string File,string Caption,float FocusX,float FocusY,bool Poster=false);

internal static class Showcase
{
    internal static BannerScene Select(Mods enabled) {
        bool err=(enabled&Mods.Reforged)!=0,coop=(enabled&Mods.Coop)!=0,voice=(enabled&Mods.Voice)!=0;
        return (err,coop,voice) switch {
            (true,true,_)=>BannerScene.ErrCoop,
            (true,false,_)=>BannerScene.ErrSolo,
            (false,true,_)=>BannerScene.CoopVanilla,
            (false,false,true)=>BannerScene.SoloVoice,
            _=>BannerScene.VanillaSolo
        };
    }
    internal static BannerSpec Describe(BannerScene scene)=>scene switch {
        BannerScene.VanillaSolo=>new("banner_vanilla_solo.png","ОДИНОЧНАЯ ИГРА",0.5f,0.41f),
        BannerScene.SoloVoice=>new("banner_solo_voice.png","СОЛО С РУССКОЙ ОЗВУЧКОЙ",0.41f,0.59f),
        BannerScene.ErrSolo=>new("banner_err_solo.png","REFORGED  /  СОЛО",0.45f,0.64f),
        BannerScene.CoopVanilla=>new("banner_coop_vanilla.png","SEAMLESS CO-OP",0.5f,0.53f),
        BannerScene.ErrCoop=>new("banner_err_coop.png","REFORGED  /  SEAMLESS CO-OP",0.5f,0.46f,true),
        _=>throw new ArgumentOutOfRangeException(nameof(scene))
    };

    internal static RectangleF Cover(Size source,Size target,float focusX,float focusY) {
        if(source.Width<=0||source.Height<=0||target.Width<=0||target.Height<=0)return RectangleF.Empty;
        float scale=Math.Max(target.Width/(float)source.Width,target.Height/(float)source.Height);
        float w=Math.Min(source.Width,target.Width/scale),h=Math.Min(source.Height,target.Height/scale);
        return new((source.Width-w)*Math.Clamp(focusX,0f,1f),(source.Height-h)*Math.Clamp(focusY,0f,1f),w,h);
    }

    internal static Rectangle Contain(Size source,Rectangle target) {
        if(source.Width<=0||source.Height<=0||target.Width<=0||target.Height<=0)return Rectangle.Empty;
        float scale=Math.Min(target.Width/(float)source.Width,target.Height/(float)source.Height);
        int w=Math.Min(target.Width,Math.Max(1,(int)Math.Round(source.Width*scale)));
        int h=Math.Min(target.Height,Math.Max(1,(int)Math.Round(source.Height*scale)));
        return new Rectangle(target.Left+(target.Width-w)/2,target.Top+(target.Height-h)/2,w,h);
    }
}

internal sealed class BannerTransition(Func<long>? timer=null)
{
    internal static readonly TimeSpan Duration=TimeSpan.FromMilliseconds(360);
    private readonly Func<long> time=timer??Stopwatch.GetTimestamp;
    private long started;
    private bool pending;
    internal BannerScene Current{get;private set;}=BannerScene.VanillaSolo;
    internal BannerScene Previous{get;private set;}=BannerScene.VanillaSolo;
    internal bool IsMoving=>pending&&Linear()<1;
    internal float Alpha {
        get {float t=Linear();return t*t*(3-2*t);}
    }
    private float Linear()=>pending?Math.Clamp((float)((time()-started)/((double)Stopwatch.Frequency*Duration.TotalSeconds)),0f,1f):1f;
    internal void Set(BannerScene next,bool animate) {
        if(next==Current) {if(!animate)Finish();return;}
        var outgoing=IsMoving&&Alpha<0.5f?Previous:Current;
        Previous=outgoing;Current=next;started=time();pending=animate&&outgoing!=next;
    }
    internal void Finish(){Previous=Current;pending=false;}
}
