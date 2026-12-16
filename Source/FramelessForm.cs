using System.Runtime.InteropServices;

namespace EldenRingLauncher;

internal class FramelessForm : Form
{
    private const int HitClient=1,HitCaption=2,HitLeft=10,HitRight=11,HitTop=12,HitTopLeft=13,
        HitTopRight=14,HitBottom=15,HitBottomLeft=16,HitBottomRight=17;
    private const int WM_NCCALCSIZE=0x83,WM_NCHITTEST=0x84,WM_GETMINMAXINFO=0x24,WM_NCLBUTTONDOWN=0xA1;
    private bool customChrome;
    private bool sizingBorder;
    private int Grip=>Math.Max(5,LogicalToDeviceUnits(6));

    protected void UseFramelessChrome(bool active=true,bool resize=true)
    {
        if(customChrome==active&&sizingBorder==resize)return;
        customChrome=active;sizingBorder=resize;
        FormBorderStyle=active?FormBorderStyle.None:resize?FormBorderStyle.Sizable:FormBorderStyle.FixedDialog;
        ApplyChromePadding();
    }

    protected override CreateParams CreateParams {
        get {
            var cp=base.CreateParams;
            if(customChrome&&sizingBorder)cp.Style|=0x00040000|0x00010000|0x00020000|0x00080000; // size, max/min, system menu
            return cp;
        }
    }

    private void ApplyChromePadding() {
        var next=new Padding(customChrome&&sizingBorder&&WindowState==FormWindowState.Normal?Grip:0);
        if(Padding!=next)Padding=next;
    }
    // This is our HWND only. Keep WS_THICKFRAME for native resize/snap but do
    // not let Windows 11 draw a separate bright outline around the WebView.
    protected void RepairOwnedChrome() {
        if(!customChrome||!OperatingSystem.IsWindows()||!IsHandleCreated||IsDisposed)return;
        ApplyChromePadding();
        if(OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)) {
            const int DwmBorderColor=34;
            uint noBorder=0xFFFFFFFE;
            _=DwmSetWindowAttribute(Handle,DwmBorderColor,in noBorder,sizeof(uint));
        }
        // FRAMECHANGED sends NCCALCSIZE and recomputes the full client area
        // without changing window position, activation or z-order.
        _=SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x0001|0x0002|0x0004|0x0010|0x0020|0x0200);
        Invalidate(true);
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        if(customChrome)RepairOwnedChrome();
    }
    protected override void OnResize(EventArgs e){base.OnResize(e);ApplyChromePadding();}
    protected override void OnDpiChanged(DpiChangedEventArgs e){base.OnDpiChanged(e);RepairOwnedChrome();}
    protected override void OnSystemColorsChanged(EventArgs e){base.OnSystemColorsChanged(e);RepairOwnedChrome();}


    protected void ToggleWindowMaximize() {
        if(!sizingBorder&&customChrome)return;
        WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;
    }

    /// <summary>Trusted local UI only. Renderer never supplies a screen coordinate or native message.</summary>
    protected void DragWindowFromWeb(bool compactNavigation = false) {
        if(!customChrome||!OperatingSystem.IsWindows()||!Visible||Form.ActiveForm!=this||
            !IsHandleCreated||!GetCursorPos(out var cursor)||(GetAsyncKeyState(1)&0x8000)==0)return;
        var local=PointToClient(new Point(cursor.X,cursor.Y));
        int width=ClientSize.Width-Padding.Horizontal;
        bool stacked=width<=LogicalToDeviceUnits(480);
        int nav=LogicalToDeviceUnits(stacked?0:(compactNavigation||width<=LogicalToDeviceUnits(950))?66:222);
        int top=LogicalToDeviceUnits(stacked?48:0);
        int bottom=LogicalToDeviceUnits(stacked?110:width<=LogicalToDeviceUnits(690)?56:64);
        if(local.X<Padding.Left+nav||local.X>=ClientSize.Width-Padding.Right||local.Y<Padding.Top+top||
            local.Y>=Padding.Top+bottom)return;
        ReleaseCapture();
        var packed=unchecked((int)((ushort)cursor.X|((uint)(ushort)cursor.Y<<16)));
        PostMessage(Handle,WM_NCLBUTTONDOWN,new IntPtr(HitCaption),new IntPtr(packed));
    }

    internal static int HitBorder(Size size,Point p,int grip) {
        if(p.X<0||p.Y<0||p.X>=size.Width||p.Y>=size.Height)return HitClient;
        bool left=p.X<grip,right=p.X>=size.Width-grip,top=p.Y<grip,bottom=p.Y>=size.Height-grip;
        if(top)return left?HitTopLeft:right?HitTopRight:HitTop;
        if(bottom)return left?HitBottomLeft:right?HitBottomRight:HitBottom;
        if(left)return HitLeft;if(right)return HitRight;
        return HitClient;
    }

    protected override void WndProc(ref Message m) {
        if(customChrome&&m.Msg==WM_NCCALCSIZE) {
            // Keep the system resizing/snap behavior but use the full surface for our client.
            m.Result=IntPtr.Zero;return;
        }
        if(customChrome&&sizingBorder&&m.Msg==WM_GETMINMAXINFO&&m.LParam!=IntPtr.Zero) {
            base.WndProc(ref m);
            var timer=Marshal.PtrToStructure<MinMaxInfo>(m.LParam);
            var screen=Screen.FromHandle(m.HWnd);
            Rectangle work=screen.WorkingArea,full=screen.Bounds;
            timer.MaxPosition=new() {X=work.X-full.X,Y=work.Y-full.Y};
            timer.MaxSize=new() {X=work.Width,Y=work.Height};
            var min=MinimumSize;
            timer.MinTrackSize=new() {X=Math.Min(work.Width,Math.Max(min.Width,timer.MinTrackSize.X)),
                Y=Math.Min(work.Height,Math.Max(min.Height,timer.MinTrackSize.Y))};
            Marshal.StructureToPtr(timer,m.LParam,false);return;
        }
        if(customChrome&&sizingBorder&&WindowState==FormWindowState.Normal&&m.Msg==WM_NCHITTEST) {
            long l=m.LParam.ToInt64();
            var point=PointToClient(new Point(unchecked((short)l),unchecked((short)(l>>16))));
            m.Result=(IntPtr)HitBorder(ClientSize,point,Grip);return;
        }
        base.WndProc(ref m);
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MinMaxInfo {
        public NativePoint Reserved,MaxSize,MaxPosition,MinTrackSize,MaxTrackSize;
    }
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,in uint value,int size);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool ReleaseCapture();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hwnd,int message,IntPtr wparam,IntPtr lparam);
}
