using System.Drawing.Drawing2D;

namespace EldenRingLauncher;

internal static class PremiumArt
{
    internal static GraphicsPath Rounded(RectangleF r,float c) {
        var path=new GraphicsPath();
        if(r.Width<=0||r.Height<=0)return path;
        c=Math.Min(c,Math.Min(r.Width,r.Height)/2);
        if(c<1){path.AddRectangle(r);return path;}
        float d=c*2;
        path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);path.CloseFigure();
        return path;
    }
    internal static void Rings(Graphics g,Rectangle bounds,Color gold) {
        if(bounds.Width<1||bounds.Height<1)return;
        var state=g.Save();
        g.TranslateTransform(bounds.Left,bounds.Top);g.ScaleTransform(bounds.Width/60f,bounds.Height/60f);
        using var glow=new Pen(Color.FromArgb(50,gold),5);using var line=new Pen(gold,1.35f);
        void Draw(Pen p) {
            g.DrawEllipse(p,15,8,30,30);g.DrawEllipse(p,8,18,28,28);g.DrawEllipse(p,24,18,28,28);
            g.DrawArc(p,12,25,36,23,23,135);g.DrawLine(p,30,3,30,56);g.DrawLine(p,23,53,37,53);
        }
        Draw(glow);Draw(line);g.Restore(state);
    }
}
internal class AccentFrame : Panel
{
    private bool highlighted;
    internal bool Highlighted {get=>highlighted;set{if(highlighted!=value){highlighted=value;Invalidate();}}}
    internal AccentFrame() {
        Tag="mod-card";Dock=DockStyle.Top;AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;
        Margin=new Padding(2,4,2,7);Padding=new Padding(11);
        SetStyle(ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer,true);
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);if(Width<6||Height<6)return;
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using var border=PremiumArt.Rounded(new Rectangle(1,1,Width-3,Height-3),LogicalToDeviceUnits(7));
        using var pen=new Pen(Highlighted?ThemeControls.Gold:ThemeControls.Line);
        e.Graphics.DrawPath(pen,border);
    }
}
