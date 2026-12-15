using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;

namespace EldenRingLauncher;

internal static class ThemeControls
{
    internal static bool Ash {get;set;}
    internal static string? InstallerScene {get;set;}
    private static bool Bright=>InstallerScene is "morning" or "day";
    internal static Color Obsidian=>InstallerScene switch {
        "morning"=>Color.FromArgb(245,231,208),"day"=>Color.FromArgb(232,237,226),
        "evening"=>Color.FromArgb(32,23,26),"night"=>Color.FromArgb(13,15,18),
        _=>Ash?Color.FromArgb(18,20,25):Color.FromArgb(13,15,18)
    };
    internal static Color Card=>InstallerScene switch {
        "morning"=>Color.FromArgb(255,244,225),"day"=>Color.FromArgb(247,249,238),
        "evening"=>Color.FromArgb(43,30,30),"night"=>Color.FromArgb(21,24,30),
        _=>Ash?Color.FromArgb(31,35,44):Color.FromArgb(21,24,30)
    };
    internal static Color Expanded=>Bright?Card:Ash?Color.FromArgb(38,42,52):Color.FromArgb(27,31,39);
    internal static Color Gold=>InstallerScene switch {
        "morning"=>Color.FromArgb(108,65,21),"day"=>Color.FromArgb(87,68,25),
        "evening"=>Color.FromArgb(229,164,101),_=>Color.FromArgb(200,168,107)
    };
    internal static Color PrimaryInk=>Bright?Color.FromArgb(255,250,238):Obsidian;
    internal static Color Text=>Bright?Color.FromArgb(40,34,25):Color.FromArgb(234,227,210);
    internal static Color Muted=>Bright?Color.FromArgb(82,73,55):Color.FromArgb(142,148,160);
    internal static Color Hover=>Bright?Color.FromArgb(231,210,171):Color.FromArgb(43,39,34);
    internal static readonly Color Error=Color.FromArgb(255,132,125), EnabledGreen=Color.FromArgb(46,204,113),
        Line=Color.FromArgb(38,42,52), MutedBorder=Color.FromArgb(140,114,66);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control,object> Styled=new();
    internal const TextFormatFlags TextFlags=TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
    [DllImport("user32.dll")]private static extern bool ReleaseCapture();
    [DllImport("user32.dll")]private static extern IntPtr SendMessageW(IntPtr handle,int message,IntPtr w,IntPtr l);

    internal static void Drag(Form form,MouseEventArgs e) {
        if(e.Button!=MouseButtons.Left)return;
        ReleaseCapture();
        SendMessageW(form.Handle,0xA1,(IntPtr)2,IntPtr.Zero);
    }
    internal static void ClampToWorkArea(Form form) {
        var area=Screen.FromControl(form).WorkingArea;
        int w=Math.Min(form.Width,area.Width),h=Math.Min(form.Height,area.Height);
        form.Bounds=new Rectangle(Math.Clamp(form.Left,area.Left,area.Right-w),Math.Clamp(form.Top,area.Top,area.Bottom-h),w,h);
    }
    internal static void Style(Control c,Color? surface=null) {
        bool fresh=!Styled.TryGetValue(c,out _);
        if(fresh)Styled.Add(c,new());
        c.ForeColor=(c.Tag as string) switch {"accent"=>Gold,"muted"=>Muted,_=>Text};
        c.BackColor=c is TextBoxBase or ComboBox or TabPage or GroupBox or ListBox or ListView ? Card:surface??Obsidian;
        if(Equals(c.Tag,"mod-card"))c.BackColor=Card;
        if(Equals(c.Tag,"expanded"))c.BackColor=Expanded;
        if(fresh&&c is GroupBox box) {
            box.Paint+=(_,e)=> {
                e.Graphics.Clear(Card);
                int y=TextRenderer.MeasureText(box.Text,box.Font).Height/2;
                using var stroke=new Pen(MutedBorder);
                if(box.ClientSize.Width>1&&box.ClientSize.Height>y+1)
                    e.Graphics.DrawRectangle(stroke,0,y,box.ClientSize.Width-1,box.ClientSize.Height-y-1);
                var title=new Rectangle(8,0,Math.Max(0,box.ClientSize.Width-16),y*2+2);
                TextRenderer.DrawText(e.Graphics,box.Text,box.Font,title,Text,Card,TextFlags|TextFormatFlags.VerticalCenter);
            };
        }
        if(c is GameButton button) {
            button.ForeColor=button.Primary?PrimaryInk:Text;
            button.BackColor=button.Primary?Gold:Card;
        }
        if(fresh&&c is TabControl tabs) {
            tabs.DrawMode=TabDrawMode.OwnerDrawFixed;
            tabs.Padding=new Point(16,6);
            tabs.DrawItem+=(_,e)=>{
                using var background=new SolidBrush(e.Index==tabs.SelectedIndex?Card:Obsidian);
                e.Graphics.FillRectangle(background,e.Bounds);
                TextRenderer.DrawText(e.Graphics,tabs.TabPages[e.Index].Text,tabs.Font,e.Bounds,Text,
                    TextFlags|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            };
        }
        foreach(Control k in c.Controls)Style(k,c.BackColor);
    }
    internal static FlowLayoutPanel ActionRow(params Control[] widgets) {
        var row=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=new Padding(0,4,0,3)};
        row.Controls.AddRange(widgets);
        return row;
    }
    internal static TableLayoutPanel Stack() {
        var p=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Margin=new Padding(0)};
        p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));return p;
    }
    internal static void AddRow(TableLayoutPanel p,Control child) {
        int row=p.RowCount;
        p.RowCount=row+1;p.RowStyles.Add(new RowStyle(SizeType.AutoSize));p.Controls.Add(child,0,row);
    }
    internal static void WrapLabel(Control widthSource,Label label,int horizontalPadding=0) {
        void Resize()=>label.MaximumSize=new Size(Math.Max(widthSource.LogicalToDeviceUnits(100),widthSource.ClientSize.Width-
            widthSource.LogicalToDeviceUnits(horizontalPadding)),0);
        widthSource.ClientSizeChanged+=(_,_)=>Resize();
        widthSource.HandleCreated+=(_,_)=>Resize();Resize();
    }
    internal static void DrawControlText(Control owner,Graphics g,Rectangle bounds,Color color,TextFormatFlags flags) {
        TextRenderer.DrawText(g,owner.Text,owner.Font,bounds,color,TextFlags|flags);
    }
}

internal class GameButton : Button
{
    internal bool Primary{get;set;}
    private bool hot,down;
    public GameButton() {
        AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;MinimumSize=new Size(0,32);
        Padding=new Padding(10,4,10,4);FlatStyle=FlatStyle.Flat;UseVisualStyleBackColor=false;
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
    }
    public override Size GetPreferredSize(Size proposedSize) {
        var text=TextRenderer.MeasureText(Text,Font,Size.Empty,ThemeControls.TextFlags);
        return new Size(Math.Max(MinimumSize.Width,text.Width+Padding.Horizontal+LogicalToDeviceUnits(6)),
            Math.Max(LogicalToDeviceUnits(32),Math.Max(MinimumSize.Height,text.Height+Padding.Vertical+LogicalToDeviceUnits(4))));
    }
    protected override void OnPaint(PaintEventArgs e) {
        var bg=Primary?ThemeControls.Gold:Enabled&&(hot||Focused)?ThemeControls.Hover:ThemeControls.Card;
        if(Enabled&&down)bg=Primary?ControlPaint.Dark(ThemeControls.Gold,0.22f):ThemeControls.Hover;
        e.Graphics.Clear(bg);
        if(Width>1&&Height>1) {
            using var border=new Pen(Enabled?ThemeControls.Gold:ThemeControls.MutedBorder);
            e.Graphics.DrawRectangle(border,0,0,Width-1,Height-1);
        }
        ThemeControls.DrawControlText(this,e.Graphics,ClientRectangle,Primary?ThemeControls.PrimaryInk:ThemeControls.Text,
            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        if(Focused&&ShowFocusCues&&Width>8&&Height>8) {
            var r=Rectangle.Inflate(ClientRectangle,-3,-3);
            ControlPaint.DrawFocusRectangle(e.Graphics,r,Primary?ThemeControls.PrimaryInk:ThemeControls.Gold,bg);
        }
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hot=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=false;down=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);down=e.Button==MouseButtons.Left;Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);down=false;Invalidate();}
    protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);down=false;Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
}

internal sealed class GameCheckBox : CheckBox
{
    internal bool CardToggle{get;init;}
    internal bool SwitchOnly{get;init;}
    private string? caption;
    public GameCheckBox() {
        AutoSize=true;MinimumSize=new Size(0,32);FlatStyle=FlatStyle.Flat;UseVisualStyleBackColor=false;
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
    }
    internal void SetCardCaption(string name) {
        caption=name;AccessibleName=name;Appearance=Appearance.Button;
        Text=name+"\r\n"+(Checked?"ВКЛ":"ВЫКЛ");
    }
    public override Size GetPreferredSize(Size proposedSize)=>SwitchOnly?
        new Size(LogicalToDeviceUnits(52),LogicalToDeviceUnits(36)):ChoiceDrawing.Measure(this,CardToggle);
    protected override void OnPaint(PaintEventArgs e) {
        if(!SwitchOnly){ChoiceDrawing.Paint(this,e.Graphics,Checked,false,CardToggle,ShowFocusCues);return;}
        var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
        int w=LogicalToDeviceUnits(44),h=LogicalToDeviceUnits(23);
        var track=new Rectangle((Width-w)/2,(Height-h)/2,w,h);
        using var shape=PremiumArt.Rounded(track,h/2f);
        using var fill=new SolidBrush(Checked?ThemeControls.Gold:ThemeControls.Line);
        using var border=new Pen(Enabled?ThemeControls.MutedBorder:ThemeControls.Line);
        g.FillPath(fill,shape);g.DrawPath(border,shape);
        int p=LogicalToDeviceUnits(4),d=h-p*2;
        using var knob=new SolidBrush(Checked?Color.FromArgb(13,15,18):ThemeControls.Muted);
        g.FillEllipse(knob,Checked?track.Right-d-p:track.Left+p,track.Top+p,d,d);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-2,-2));
    }
    protected override void OnCheckedChanged(EventArgs e) {
        if(caption!=null)Text=caption+"\r\n"+(Checked?"ВКЛ":"ВЫКЛ");
        base.OnCheckedChanged(e);Invalidate();
    }
    protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);Invalidate();}
}

internal static class ChoiceDrawing
{
    internal static Size Measure(Control owner,bool card) {
        int px(int n)=>owner.LogicalToDeviceUnits(n);
        var text=TextRenderer.MeasureText(owner.Text,owner.Font,Size.Empty,ThemeControls.TextFlags);
        return new Size(text.Width+px(card?24:28),Math.Max(px(card?54:32),text.Height+px(card?18:8)));
    }
    internal static void Paint(Control owner,Graphics g,bool selected,bool radio,bool card,bool focusCues) {
        int px(int n)=>owner.LogicalToDeviceUnits(n);
        var bg=card?(selected?ThemeControls.Hover:ThemeControls.Card):owner.BackColor;
        g.Clear(bg);
        using var stroke=new Pen(selected||owner.Enabled?ThemeControls.Gold:ThemeControls.MutedBorder,px(selected&&card?2:1));
        using var gold=new SolidBrush(ThemeControls.Gold);
        if(card) {
            if(owner.Width>2&&owner.Height>2)g.DrawRectangle(stroke,1,1,owner.Width-3,owner.Height-3);
            ThemeControls.DrawControlText(owner,g,owner.ClientRectangle,ThemeControls.Text,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak);
        } else {
            var mark=new Rectangle(px(3),(owner.Height-px(14))/2,px(14),px(14));
            if(radio){g.SmoothingMode=SmoothingMode.AntiAlias;g.DrawEllipse(stroke,mark);}
            else g.DrawRectangle(stroke,mark);
            if(selected) {
                var inside=Rectangle.Inflate(mark,-px(3),-px(3));
                if(radio)g.FillEllipse(gold,inside);else g.FillRectangle(gold,inside);
            }
            var text=new Rectangle(px(23),0,Math.Max(0,owner.Width-px(25)),owner.Height);
            ThemeControls.DrawControlText(owner,g,text,ThemeControls.Text,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        }
        if(owner.Focused&&focusCues&&owner.Width>8&&owner.Height>8)
            ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(owner.ClientRectangle,-3,-3),ThemeControls.Gold,bg);
    }
}


internal sealed class NetworkBadge : Label
{
    internal Color Signal{get;set;}=ThemeControls.MutedBorder;
    public NetworkBadge(){Padding=new Padding(16,0,0,0);}
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        int size=LogicalToDeviceUnits(7);
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using var paint=new SolidBrush(Signal);
        e.Graphics.FillEllipse(paint,LogicalToDeviceUnits(3),(Height-size)/2,size,size);
    }
}
