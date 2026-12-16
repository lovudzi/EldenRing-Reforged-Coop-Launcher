using System.Diagnostics;
using Microsoft.Win32;

namespace EldenRingLauncher;

internal sealed class InstallerForm : Form
{
    private readonly TextBox path=new(){Width=386,Text=Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!,"EldenRingLauncher")};
    private readonly GameCheckBox desktop=new(){Text="Ярлык на рабочем столе",AutoSize=true,Checked=true};
    private readonly GameCheckBox startMenu=new(){Text="Ярлык в меню «Пуск»",AutoSize=true,Checked=true};
    private readonly GameCheckBox launchOption=new(){Text="Открыть лаунчер",AutoSize=true,Checked=true};
    private readonly GameCheckBox pinOption=new(){Text="Как закрепить на панели задач",AutoSize=true};
    private readonly Label result=new(){AutoSize=true,AutoEllipsis=false};
    private readonly Label headline=new(){Text="Установка лаунчера",Font=new Font("Segoe UI Semibold",21F)};
    private readonly GameButton install=new(){Text="УСТАНОВИТЬ",Primary=true,Width=180,Height=40};
    private readonly GameButton browse=new(){Text="Обзор…",Width=82,Height=34};
    private readonly Control pathRow;
    private readonly FlowLayoutPanel completion=new(){
        AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,
        WrapContents=false,Padding=new Padding(8,6,8,6),Tag="mod-card",Visible=false};
    private string? installedTarget;
    private bool busy;

    internal InstallerForm() {
        Text=Branding.Title+" • Установка";
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.None;
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(540,468);
        Font=new Font("Segoe UI",10F);
        Icon=Branding.Icon;
        var panel=new Panel{Dock=DockStyle.Fill,Padding=new Padding(1),BackColor=ThemeControls.Gold};
        var frame=new Panel{Dock=DockStyle.Fill};
        var bar=new TableLayoutPanel{Dock=DockStyle.Top,Height=45,ColumnCount=4,RowCount=1,Tag="mod-card",Padding=new Padding(10,3,3,3)};
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,30));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,42));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,42));
        bar.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var title=new Label{Text="ЗОВ МЕЖДУЗЕМЬЯ  /  ELDEN RING",TextAlign=ContentAlignment.MiddleLeft,Dock=DockStyle.Fill,Tag="accent",Font=new Font("Segoe UI Semibold",10F)};
        var mark=new PictureBox{Width=22,Height=22,SizeMode=PictureBoxSizeMode.Zoom,Anchor=AnchorStyles.None,Image=Icon?.ToBitmap()};
        Disposed+=(_,_)=>mark.Image?.Dispose();
        var minimize=new WindowGlyphButton(false){Dock=DockStyle.Fill,Margin=new Padding(0),AccessibleName="Свернуть"};
        var close=new WindowGlyphButton(true){Dock=DockStyle.Fill,Margin=new Padding(0),AccessibleName="Закрыть"};
        minimize.Click+=(_,_)=>WindowState=FormWindowState.Minimized;
        close.Click+=(_,_)=>Close();
        foreach(var grip in new Control[]{bar,title,mark}) grip.MouseDown+=(_,e)=> {
            if(e.Button==MouseButtons.Left) {ReleaseCapture();SendMessage(Handle,0xA1,2,0);}
        };
        bar.Controls.Add(mark,0,0);bar.Controls.Add(title,1,0);bar.Controls.Add(minimize,2,0);bar.Controls.Add(close,3,0);
        var scroll=new Panel{Dock=DockStyle.Fill,Padding=new Padding(26,20,20,12),AutoScroll=true};
        var stack=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        var hero=new Panel{Size=new Size(478,94),Tag="mod-card"};
        var caption=new Label{Text="Установка для текущего пользователя Windows"};
        var hint=new ToolTip();
        hint.SetToolTip(launchOption,"Открыть лаунчер после завершения установки");
        hint.SetToolTip(pinOption,"Показать, как закрепить лаунчер на панели задач Windows");
        Disposed+=(_,_)=>hint.Dispose();
        hero.Controls.Add(headline);hero.Controls.Add(caption);stack.Controls.Add(hero);
        Bitmap? backdrop=null;
        hero.Paint+=(_,e)=> {
            if(hero.Width<2||hero.Height<2||backdrop==null)return;
            float scale=Math.Max((float)hero.Width/backdrop.Width,(float)hero.Height/backdrop.Height);
            var w=backdrop.Width*scale;var h=backdrop.Height*scale;
            e.Graphics.DrawImage(backdrop,new RectangleF((hero.Width-w)/2,(hero.Height-h)/2,w,h));
            using var veil=new System.Drawing.Drawing2D.LinearGradientBrush(hero.ClientRectangle,
                Color.FromArgb(246,ThemeControls.Obsidian),Color.FromArgb(164,ThemeControls.Obsidian),0F);
            e.Graphics.FillRectangle(veil,hero.ClientRectangle);
        };
        var location=new TableLayoutPanel{Size=new Size(478,44),ColumnCount=2,RowCount=1};
        location.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        location.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,86));
        location.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        path.Dock=DockStyle.Fill;browse.Dock=DockStyle.Fill;
        location.Controls.Add(path,0,0);location.Controls.Add(browse,1,0);
        pathRow=location;stack.Controls.Add(pathRow);
        completion.Controls.AddRange(new Control[]{desktop,startMenu,pinOption,launchOption});
        stack.Controls.Add(completion);
        stack.Controls.Add(install);stack.Controls.Add(result);scroll.Controls.Add(stack);
        frame.Controls.Add(scroll);frame.Controls.Add(bar);panel.Controls.Add(frame);Controls.Add(panel);
        // Keep the whole completion block in flow; its four rows must size from their
        // actual scaled checkbox heights, not from a fixed pane hidden by «Готово».
        bool reflowing=false;
        void Reflow() {
            if(reflowing||scroll.IsDisposed||scroll.ClientSize.Width<=0)return;
            reflowing=true;
            stack.SuspendLayout();
            try {
                int width=Math.Max(1,scroll.Width-scroll.Padding.Horizontal-stack.Padding.Horizontal-
                    Math.Max(hero.Margin.Horizontal,location.Margin.Horizontal)-SystemInformation.VerticalScrollBarWidth);
                hero.Width=location.Width=width;
                completion.MinimumSize=new Size(Math.Max(1,width-completion.Margin.Horizontal+hero.Margin.Horizontal),0);
                result.MaximumSize=new Size(Math.Max(1,width-result.Margin.Horizontal+hero.Margin.Horizontal),0);
                int inset=LogicalToDeviceUnits(14),gap=LogicalToDeviceUnits(4);
                int inside=Math.Max(1,width-2*inset);
                int height(Label label)=>TextRenderer.MeasureText(label.Text,label.Font,
                    new Size(inside,0),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+gap;
                int top=inset,lh=height(headline),ch=height(caption);
                headline.SetBounds(inset,top,inside,lh);
                caption.SetBounds(inset,top+lh+gap,inside,ch);
                hero.Height=top+lh+gap+ch+inset;
            } finally {stack.ResumeLayout();reflowing=false;}
        }
        scroll.SizeChanged+=(_,_)=>Reflow();
        headline.TextChanged+=(_,_)=>Reflow();
        DpiChanged+=(_,_)=>Reflow();
        completion.VisibleChanged+=(_,_)=>{if(completion.Visible&&IsHandleCreated)
            BeginInvoke(()=>{Reflow();scroll.ScrollControlIntoView(completion);});};
        string setupTheme="windows";
        using(var key=Registry.CurrentUser.OpenSubKey(SetupRules.RegistryKey))
            if(key?.GetValue("InstallLocation") is string previous) {
                path.Text=previous;
                try {
                    string settings=Path.Combine(SetupRules.Target(previous),"launcher_config.json");
                    if(Disk.FileOk(settings)) {
                        using var prefs=System.Text.Json.JsonDocument.Parse(Disk.ReadBytes(settings,128*1024));
                        if(prefs.RootElement.TryGetProperty("WebThemeMode",out var mode)&&mode.ValueKind==System.Text.Json.JsonValueKind.String)
                            setupTheme=AppearancePolicy.Normalize(mode.GetString());
                    }
                }catch(Exception e) when(ContentScan.Recoverable(e)||e is System.Text.Json.JsonException){}
            }
        browse.Click+=(_,_)=> {
            using var dialog=new FolderBrowserDialog{Description="Выберите папку на локальном диске",UseDescriptionForTitle=true};
            if(dialog.ShowDialog(this)==DialogResult.OK)path.Text=dialog.SelectedPath;
        };
        install.Click+=async(_,_)=>{if(installedTarget==null)await Install();else Finish(installedTarget);};
        FormClosing+=(_,e)=>{if(busy)e.Cancel=true;};
        var themeTimer=new System.Windows.Forms.Timer(){Interval=650};
        void RefreshScene() {
            string scene=AppearancePolicy.Scene(setupTheme,setupTheme=="windows"&&Branding.WindowsLight(),DateTime.Now.Hour);
            if(ThemeControls.InstallerScene==scene)return;
            ThemeControls.InstallerScene=scene;
            Bitmap? next=null;
            try{next=Branding.Backdrop(scene);}catch(Exception e) when(ContentScan.Recoverable(e)||e is System.Runtime.InteropServices.ExternalException){}
            backdrop?.Dispose();backdrop=next;
            ThemeControls.Style(this);
            panel.BackColor=ThemeControls.Gold;
            frame.BackColor=ThemeControls.Obsidian;
            bar.BackColor=ThemeControls.Card;title.ForeColor=ThemeControls.Gold;
            completion.BackColor=ThemeControls.Card;
            headline.BackColor=caption.BackColor=mark.BackColor=Color.Transparent;
            Invalidate(true);
        }
        themeTimer.Tick+=(_,_)=>RefreshScene();
        RefreshScene();
        AcceptButton=install;
        Shown+=(_,_)=>{ThemeControls.ClampToWorkArea(this);Reflow();themeTimer.Start();};
        Disposed+=(_,_)=>{themeTimer.Dispose();backdrop?.Dispose();ThemeControls.InstallerScene=null;};
    }

    private sealed class WindowGlyphButton(bool close) : Button {
        private bool hot;
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            var bg=hot||Focused?(close?Color.FromArgb(166,45,54):ThemeControls.Hover):ThemeControls.Card;
            g.Clear(bg);g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int x=Width/2,y=Height/2,d=LogicalToDeviceUnits(5);
            using var pen=new Pen(close&&(hot||Focused)?Color.White:ThemeControls.Text,Math.Max(1f,LogicalToDeviceUnits(2)*.75f));
            if(close){g.DrawLine(pen,x-d,y-d,x+d,y+d);g.DrawLine(pen,x+d,y-d,x-d,y+d);}
            else g.DrawLine(pen,x-d,y,x+d,y);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-3,-3),pen.Color,bg);
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hot=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=false;Invalidate();}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint SendMessage(nint hwnd,uint msg,nint wParam,nint lParam);

    private async Task Install() {
        if(busy)return;
        busy=true;install.Enabled=path.Enabled=browse.Enabled=false;
        result.ForeColor=ThemeControls.Text;result.Text="Копирую лаунчер и настраиваю ярлыки…";
        try {
            var root=SetupRules.Target(path.Text);
            using(var old=Registry.CurrentUser.OpenSubKey(SetupRules.RegistryKey))
                if(old?.GetValue("InstallLocation") is string prev&&!Same(root,prev))
                    throw new IOException("Уже зарегистрирована установка в "+prev+". Сначала удалите её через «Установленные приложения».");
            var localSource=Environment.ProcessPath??throw new IOException("Не удалось определить путь к установщику.");
            var signature=await Task.Run(()=>ToolTrust.VerifySignature(localSource));
            if(signature.State==ToolTrust.SignatureState.Unsigned) {
                var hash=await Task.Run(()=>ConflictValidator.Hash(localSource,CancellationToken.None));
                if(MessageBox.Show(this,"У этого установщика нет подписи Authenticode. SHA-256 файла:\n\n"+hash+
                    "\n\nСверьте его с хэшем из доверенного источника. Продолжить установку?",
                    "Проверка издателя",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK) {
                    result.Text="Установка отменена.";return;
                }
            } else if(signature.State!=ToolTrust.SignatureState.Valid)
                throw new IOException("Windows не подтвердила подпись установщика (0x"+signature.Code.ToString("X8")+"). Файлы не изменены.");
            var target=Path.Combine(root,SetupRules.Exe);
            if(Same(localSource,target))throw new IOException("Запустите установщик из распакованного архива, а не из папки назначения.");
            await Task.Run(()=> {
                Disk.Check(root);
                bool owned=Workspace.InstalledRoot(root)!=null;
                if(!owned&&Directory.Exists(root)&&Directory.EnumerateFileSystemEntries(root).Any())
                    throw new IOException("Папка не пуста. Выберите новую папку. Чужие файлы не будут заменены.");
                if(owned&&Process.GetProcessesByName("EldenRingLauncher").Any(proc=> {
                    using(proc)try{return Same(proc.MainModule!.FileName,target);}catch{return false;}
                }))throw new IOException("Закройте установленный лаунчер перед обновлением.");
                Directory.CreateDirectory(root);
                // Write our marker before extraction so a cancelled copy can be safely retried.
                if(!owned)Disk.Write(Path.Combine(root,Workspace.Marker),Workspace.MarkerValue+"\n");
                var work=Path.Combine(root,"workspace");Workspace.Create(work);
                Me3Runtime.InstallBundled(root,CancellationToken.None);
                TierBundle.InstallIfProvided(root,Path.GetDirectoryName(localSource)!,CancellationToken.None);
                CopyDistribution(Path.GetDirectoryName(localSource)!,root);
                VerifiedAddons.CopyDistribution(Path.GetDirectoryName(localSource)!,root);
                SetupRules.CopyAtomic(localSource,target,CancellationToken.None,owned,keepZone:true);
            });
            using(var key=Registry.CurrentUser.CreateSubKey(SetupRules.RegistryKey)) {
                key.SetValue("DisplayName",Branding.Title);
                key.SetValue("DisplayVersion",typeof(InstallerForm).Assembly.GetName().Version!.ToString(3));
                key.SetValue("InstallLocation",root);
                key.SetValue("DisplayIcon",target);
                key.SetValue("UninstallString","\""+target+"\" --uninstall");
                key.SetValue("NoModify",1,RegistryValueKind.DWord);
                key.SetValue("NoRepair",1,RegistryValueKind.DWord);
            }
            installedTarget=target;
            pathRow.Visible=false;
            completion.Visible=true;
            headline.Text="Установка завершена";
            result.Text="Выберите ярлыки и нажмите «Готово».";
            install.Text="ГОТОВО";
        } catch(UnauthorizedAccessException) {
            result.ForeColor=ThemeControls.Text;
            result.Text="Нет прав на запись. Выберите доступную пустую папку на локальном диске.";
        } catch(Exception e) {result.ForeColor=ThemeControls.Text;result.Text="Ошибка: "+e.Message;}
        finally {busy=false;if(!IsDisposed)install.Enabled=path.Enabled=browse.Enabled=true;}
    }
    private void Finish(string target) {
        var warnings=new List<string>();
        // Unchecked options never erase previously installed shortcuts.
        if(startMenu.Checked)LauncherShellShortcuts.TryShortcut("«Пуск»",()=>LauncherShellShortcuts.StartShortcut,target,true,warnings);
        if(desktop.Checked)LauncherShellShortcuts.TryShortcut("рабочий стол",()=>LauncherShellShortcuts.DesktopShortcut,target,true,warnings);
        if(launchOption.Checked) {
            try {using var launcher=Process.Start(new ProcessStartInfo(target){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(target)!});
                if(launcher==null)throw new IOException("Windows не запустила приложение.");}
            catch(Exception e){warnings.Add("Открытие лаунчера: "+e.Message);}
        }
        if(pinOption.Checked) {
            try {LauncherShellShortcuts.ShowTaskbarPinInstructions(this,target);}
            catch(Exception e){warnings.Add("Панель задач: "+e.Message);}
        }
        if(warnings.Count>0)MessageBox.Show(this,"Лаунчер установлен, но некоторые действия не выполнены:\r\n"+string.Join("\r\n",warnings),
            SetupRules.AppName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        Close();
    }

    private static void CopyDistribution(string from,string root) {
        foreach(string name in new[]{"Microsoft-NET-LICENSE.txt","Microsoft-NET-ThirdPartyNotices.txt"}) {
            string f=Path.Combine(from,name), to=Path.Combine(root,name);
            if(Disk.FileOk(f)&&new FileInfo(f).Length<=22_000_000&&!File.Exists(to))SetupRules.CopyAtomic(f,to,CancellationToken.None,false);
        }
    }
    private static bool Same(string a,string b)=>string.Equals(Path.TrimEndingDirectorySeparator(Disk.Full(a)),Path.TrimEndingDirectorySeparator(Disk.Full(b)),StringComparison.OrdinalIgnoreCase);
    internal static void Uninstall(string[] args) {
        try {
            string here=Environment.ProcessPath??throw new IOException("Не удалось определить путь к лаунчеру.");
            bool worker=args.Length==3&&args[0]=="--remove-installed";
            using var key=Registry.CurrentUser.OpenSubKey(SetupRules.RegistryKey);
            string root=SetupRules.Target((key?.GetValue("InstallLocation") as string)??throw new IOException("Установка не зарегистрирована."));
            string installed=Path.Combine(root,SetupRules.Exe);
            if(Workspace.InstalledRoot(root)==null)throw new IOException("Не найдена метка установки.");
            if(!worker) {
                if(!Same(here,installed))throw new IOException("Запустите удаление через «Установленные приложения».");
                if(MessageBox.Show("Удалить лаунчер и его ярлыки? Импортированные моды, настройки и сейвы останутся.",
                    SetupRules.AppName,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                string dir=Path.Combine(Path.GetTempPath(),"EldenRingLauncher-Remove-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                string temp=Path.Combine(dir,"RemoveLauncher.exe");
                Disk.Copy(here,temp,CancellationToken.None);
                var command=new ProcessStartInfo(temp){UseShellExecute=false,WorkingDirectory=dir};
                command.ArgumentList.Add("--remove-installed");command.ArgumentList.Add(root);
                command.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                using var launched=Process.Start(command)??throw new IOException("Не удалось запустить удаление.");
                return;
            }
            if(!Same(args[1],root)||!AutoBuilder.Inside(here,Path.GetTempPath())||!int.TryParse(args[2],out int pid)||pid<=0)
                throw new IOException("Не удалось подтвердить папку удаления.");
            try {using var parent=Process.GetProcessById(pid);if(!parent.WaitForExit(15000))throw new IOException("Закройте Elden Ring Launcher.");}
            catch(ArgumentException){}
            Disk.Check(installed);
            LauncherTray.ReplaceOwnedImage(installed,()=>File.Delete(installed));
            var warnings=new List<string>();
            try{LauncherTray.ClearStartup(installed);}catch(Exception e) when(ContentScan.Recoverable(e)||e is System.Security.SecurityException){warnings.Add("Автозапуск помощника: "+e.Message);}
            LauncherShellShortcuts.TryShortcut("«Пуск»",()=>LauncherShellShortcuts.StartShortcut,installed,false,warnings);
            LauncherShellShortcuts.TryShortcut("рабочий стол",()=>LauncherShellShortcuts.DesktopShortcut,installed,false,warnings);
            Registry.CurrentUser.DeleteSubKeyTree(SetupRules.RegistryKey,false);
            MessageBox.Show("Лаунчер удалён. Рабочая папка и настройки сохранены:\r\n"+root+
                (warnings.Count==0?"":"\r\nНе удалось убрать некоторые ярлыки: "+string.Join("; ",warnings)),SetupRules.AppName);
        } catch(Exception e) {MessageBox.Show(e.Message,SetupRules.AppName,MessageBoxButtons.OK,MessageBoxIcon.Error);}
    }
}
