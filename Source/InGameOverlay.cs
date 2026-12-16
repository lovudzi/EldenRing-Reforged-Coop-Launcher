using System.Diagnostics;
using System.Runtime.InteropServices;
namespace EldenRingLauncher;

internal sealed class InGameOverlay : IDisposable
{
    private readonly System.Windows.Forms.Timer tick=new(){Interval=32};
    private OverlayWindow? surface;
    private PresentCapture? capture;
    private Task? endingCapture;
    private OverlayLanLatency? lan;
    private OverlayQuestSampling? quests;
    private OverlayQuestSampling.Source? questSource;
    private Func<int[]>? peerQuests;
    private bool questsEnabled=true;
    private bool questHudVisible;
    internal bool QuestShareVisible => Volatile.Read(ref questHudVisible);
    internal event Action<bool>? QuestShareVisibilityChanged;
    private void SetQuestShareVisible(bool visible) {
        if(questHudVisible==visible)return;
        Volatile.Write(ref questHudVisible,visible);
        QuestShareVisibilityChanged?.Invoke(visible);
    }
    internal int[] VerifiedQuestIds => QuestShareVisible ?
        Volatile.Read(ref quests)?.Current.Lines.Select(x=>x.Id).ToArray()??[] : [];
    private Func<OverlayPing>? tier;
    private string? lanPeer;
    private int? cap;
    private bool useLan,active,enabled,wantVisible,keyWasDown,right=true,insert;
    private int opacity=78,gamePid;
    private IntPtr foreground,gameWindow;
    private long drew,lastTargetCheck;

    internal InGameOverlay() => tick.Tick+=(_,_)=>Update();
    internal void Options(LauncherConfig c) {
        enabled=c.OverlayEnabled;right=c.OverlayRight;insert=c.OverlayUseInsert;opacity=Math.Clamp(c.OverlayOpacity,35,100);
        questsEnabled=c.OverlayQuests;
        if(!questsEnabled){SetQuestShareVisible(false);quests?.Dispose();quests=null;}
        if(!active)return;
        if(!enabled) {Suspend();return;}
        Enable();
    }
    internal void Begin(int? fpsCap,bool useLan,string? host,Func<OverlayPing>? easyTier,
        OverlayQuestSampling.Source? questData=null,Func<int[]>? remote=null) {
        End();active=true;cap=fpsCap;this.useLan=useLan;lanPeer=host;tier=easyTier;questSource=questData;peerQuests=remote;
        if(enabled)Enable();
    }
    private void Enable() {
        if(tick.Enabled)return;
        tick.Interval=55;keyWasDown=Pressed();tick.Start();
    }
    private void Suspend() {
        tick.Stop();
        surface?.Dispose();surface=null;
        ReleaseMeasurements();
        foreground=gameWindow=IntPtr.Zero;gamePid=0;drew=lastTargetCheck=0;
        wantVisible=false;keyWasDown=false;
    }
    private void ReleaseMeasurements() {
        SetQuestShareVisible(false);
        if(capture!=null) {
            capture.Dispose();endingCapture=capture.Completion;capture=null;
        }
        lan?.Dispose();lan=null;
        quests?.Dispose();quests=null;drew=0;
    }
    internal void End(){active=false;Suspend();tier=null;lanPeer=null;useLan=false;questSource=null;peerQuests=null;}
    public void Dispose(){End();tick.Dispose();}
    private bool Pressed()=>insert?Down(0x2D):Down(0x10)&&Down(0x71);
    private static bool Down(int key)=>(GetAsyncKeyState(key)&0x8000)!=0;

    private void Update() {
        var fg=GetForegroundWindow();
        bool pressed=Pressed();
        bool newForeground=fg!=foreground;
        if(newForeground||lastTargetCheck==0||Stopwatch.GetElapsedTime(lastTargetCheck).TotalSeconds>1) {
            lastTargetCheck=Stopwatch.GetTimestamp();foreground=fg;
            var pid=Target(fg);
            if(pid!=0) {
                if(gamePid!=0&&pid!=gamePid)ReleaseMeasurements();
                gamePid=pid;gameWindow=fg;
            }else if(gameWindow!=IntPtr.Zero&&(fg==gameWindow||!IsWindow(gameWindow))) {
                gameWindow=IntPtr.Zero;gamePid=0;ReleaseMeasurements();
            }
        }
        bool inGame=fg!=IntPtr.Zero&&fg==gameWindow&&gamePid>0&&!IsIconic(gameWindow);
        if(inGame&&pressed&&!keyWasDown)wantVisible=!wantVisible;
        keyWasDown=pressed;
        if(!inGame||!wantVisible||!GameBounds(gameWindow,out var bounds)) {
            if(surface?.Visible==true)surface.Hide();
            ReleaseMeasurements();
            tick.Interval=55;
            return;
        }
        tick.Interval=32;
        // Do not start a second capture while the owned previous process is being
        // stopped (a quick hide/show or focus change can otherwise overlap).
        if(capture==null && (endingCapture==null||endingCapture.IsCompleted)) {
            endingCapture=null;capture=new PresentCapture(gamePid);
        }
        if(surface==null)surface=new OverlayWindow();
        if(useLan && lan==null)lan=new OverlayLanLatency(lanPeer);
        if(questsEnabled && quests==null && questSource is {} source)quests=new OverlayQuestSampling(source);
        var now=Stopwatch.GetTimestamp();
        if(!surface.Visible||drew==0||Stopwatch.GetElapsedTime(drew,now).TotalMilliseconds>=250) {
            drew=now;
            var sample=capture?.Snapshot()??(Frames:null,Issue:null);
            OverlayPing ping;
            if(lan!=null){var value=lan.Read();ping=new("LAN",value.Count,value.Ms);}
            else ping=tier?.Invoke()??new("",0,null);
            var other=questsEnabled && peerQuests is not null ? OverlayQuestSampling.FromIds(peerQuests()) : [];
            surface.Render(bounds,gameWindow,right,opacity,cap,sample.Frames,sample.Issue,ping,quests?.Current,other);
            SetQuestShareVisible(questsEnabled && surface.Visible);
        }
    }

    internal static bool ForegroundGameCovers(Rectangle window) {
        var front=GetForegroundWindow();
        return Target(front)>0 && GameBounds(front,out var bounds) && bounds.Contains(window);
    }

    private static int Target(IntPtr window) {
        if(window==IntPtr.Zero)return 0;
        _=GetWindowThreadProcessId(window,out uint pid);
        if(pid is 0 or >int.MaxValue)return 0;
        try {
            using var p=Process.GetProcessById((int)pid);
            // Match executable process name, never read or attach to process memory.
            return p.ProcessName.Equals("eldenring",StringComparison.OrdinalIgnoreCase)?(int)pid:0;
        }catch(Exception e) when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){return 0;}
    }
    private static bool GameBounds(IntPtr h,out Rectangle bounds) {
        bounds=Rectangle.Empty;
        if(!GetClientRect(h,out var client)||!ClientToScreen(h,ref client.Origin))return false;
        bounds=Rectangle.Intersect(new(client.Origin.X,client.Origin.Y,client.Right,client.Bottom),Screen.FromHandle(h).Bounds);
        return bounds.Width>=240&&bounds.Height>=100;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Pt {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] private struct Rect {public Pt Origin;public int Right,Bottom;}
    [DllImport("user32.dll")]private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
    [DllImport("user32.dll")]private static extern bool GetClientRect(IntPtr h,out Rect r);
    [DllImport("user32.dll")]private static extern bool ClientToScreen(IntPtr h,ref Pt p);
}

internal sealed class OverlayWindow : Form
{
    private const int NoActivate=0x08000000,Transparent=0x20,ToolWindow=0x80,Layered=0x80000;
    private readonly Font strong=new("Segoe UI Semibold",11);
    private readonly Font plain=new("Segoe UI",9);
    private static readonly Color Light=Color.FromArgb(245,231,201),Sub=Color.FromArgb(202,204,217);
    private string fps="",note="",latency="";
    private OverlaySignal signal;
    private string[] questRows=[];
    internal OverlayWindow() {
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;TopMost=true;DoubleBuffered=true;BackColor=Color.FromArgb(15,18,24);
    }
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=NoActivate|Transparent|ToolWindow|Layered;return p;}}
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x84){m.Result=new IntPtr(-1);return;} // HTTRANSPARENT
        if(m.Msg==0x21){m.Result=new IntPtr(3);return;} // MA_NOACTIVATE
        base.WndProc(ref m);
    }
    internal void Render(Rectangle game,IntPtr hwnd,bool right,int opacity,int? cap,OverlayFrames? frames,string? issue,
        OverlayPing ping,OverlayQuestSampling.Snapshot? own,OverlayQuestSampling.Line[] peer) {
        uint dpi=GetDpiForWindow(hwnd);if(dpi==0)dpi=96;
        int d(int n)=>Math.Max(1,(int)Math.Round(n*dpi/96.0));
        var rows=new List<string>(6);
        if(own is not null) {
            rows.Add(own.Lines.Length==0?"Квесты · "+own.Status:"Мои квесты · подтверждённые этапы");
            foreach(var q in own.Lines)rows.Add(q.Quest+" · "+q.Stage);
        }
        if(peer.Length>0) {
            rows.Add("Квесты друга · подтверждённые этапы");
            foreach(var q in peer)rows.Add(q.Quest+" · "+q.Stage);
        }
        int margin=d(18),width=Math.Max(1,Math.Min(d(rows.Count==0?286:340),game.Width-2*margin));
        int maxRows=Math.Max(0,(game.Height-margin-d(99))/d(22));
        var displayRows=rows.Take(maxRows).ToArray();
        int height=Math.Min(d(99+22*displayRows.Length),game.Height-margin);
        int x=right?game.Right-width-margin:game.Left+margin;
        var rect=new Rectangle(x,game.Top+margin,width,height);
        string current=frames is {} data?$"FPS {data.Fps:0}   ·   {data.Milliseconds:0.0} мс":"FPS —   ·   — мс";
        string info=(cap is int limit?$"Лимит профиля: {limit} FPS":"Лимит профиля: неизвестен");
        if(frames is null&&!string.IsNullOrEmpty(issue))info+=" · нет ETW";
        double op=opacity/100d;if(Opacity!=op)Opacity=op;
        SetLayeredWindowAttributes(Handle,0,(byte)Math.Round(op*255),2);
        if(Bounds!=rect||!Visible) {
            SetWindowPos(Handle,new IntPtr(-1),x,game.Top+margin,width,height,0x10);
            if(!Visible)Show();
        }
        if(fps!=current||note!=info||latency!=ping.Text||signal!=ping.Signal||!questRows.SequenceEqual(displayRows)) {
            fps=current;note=info;latency=ping.Text;signal=ping.Signal;questRows=displayRows;Invalidate();
        }
    }
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        int d(int n)=>Math.Max(1,LogicalToDeviceUnits(n));
        using var edge=new Pen(Color.FromArgb(161,134,85));e.Graphics.DrawRectangle(edge,0,0,ClientSize.Width-1,ClientSize.Height-1);
        using var strip=new SolidBrush(Color.FromArgb(201,165,101));e.Graphics.FillRectangle(strip,d(1),d(1),d(3),ClientSize.Height-d(2));
        Color tone=signal switch{OverlaySignal.Good=>Color.FromArgb(120,225,164),OverlaySignal.Fair=>Color.FromArgb(255,209,111),
            OverlaySignal.Poor=>Color.FromArgb(255,135,128),_=>Sub};
        void Row(string s,Font f,Color c,int top,int h)=>TextRenderer.DrawText(e.Graphics,s,f,
            new Rectangle(d(14),d(top),Math.Max(1,ClientSize.Width-d(26)),d(h)),c,
            TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        Row(fps,strong,Light,9,25);
        Row(note,plain,Sub,35,22);
        Row("Пинг: "+latency,plain,tone,63,23);
        for(int i=0;i<questRows.Length;i++)Row(questRows[i],plain,
            questRows[i].StartsWith("Мои квесты",StringComparison.Ordinal)||
            questRows[i].StartsWith("Квесты друга",StringComparison.Ordinal)?Light:Sub,91+22*i,21);
    }
    protected override void Dispose(bool disposing){if(disposing){strong.Dispose();plain.Dispose();}base.Dispose(disposing);}
    [DllImport("user32.dll")]private static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
    [DllImport("user32.dll")]private static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int hgt,uint flags);
    [DllImport("user32.dll")]private static extern uint GetDpiForWindow(IntPtr h);
}
