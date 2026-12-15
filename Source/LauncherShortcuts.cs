using System.Drawing;
namespace EldenRingLauncher;

internal enum LauncherAction { Reforged,Coop,Voice,Quest,Fps,Build,Solo }
internal static class LauncherShortcuts {
    internal readonly record struct Hint(LauncherAction Action,int Key,string Chord,string Caption) {
        internal string Text=>Caption+" ("+Chord+")";
    }
    internal static readonly Hint[] All=[
        new(LauncherAction.Reforged,0x31,"Ctrl + Shift + 1","Вкл/выкл Elden Ring Reforged"),
        new(LauncherAction.Coop,0x32,"Ctrl + Shift + 2","Вкл/выкл Seamless Co-op"),
        new(LauncherAction.Voice,0x33,"Ctrl + Shift + 3","Вкл/выкл русскую озвучку SHIMON"),
        new(LauncherAction.Quest,0x34,"Ctrl + Shift + 4","Вкл/выкл журнал квестов"),
        new(LauncherAction.Fps,0x35,"Ctrl + Shift + 5","Вкл/выкл UnlockTheFps"),
        new(LauncherAction.Build,0x52,"Ctrl + Shift + R","Адаптированная сборка / оригинальные файлы"),
        new(LauncherAction.Solo,0x53,"Ctrl + Shift + S","Соло: выключить Co-op и сеть лаунчера")
    ];
    internal static LauncherAction? Find(int key,bool exactModifiers) {
        if(!exactModifiers)return null;
        if(key is >=0x61 and <=0x65)key-=0x30; // Numeric keypad, where it supplies VK_NUMPADn.
        foreach(var hint in All)if(hint.Key==key)return hint.Action;
        return null;
    }
    internal static bool Locked(bool gameRunning,bool preparing,bool closing)=>gameRunning||preparing||closing;
    internal static bool Execute(bool active,bool repeat,bool locked)=>active&&!repeat&&!locked;
    internal static string HintFor(LauncherAction action)=>All.Single(h=>h.Action==action).Text;
    internal const string GameBlocked="Заблокировано во время игры";
    internal const string BusyBlocked="Недоступно во время подготовки лаунчера";
}
internal static class HintGeometry {
    // Prefer a free rectangle beside the anchor. Fall back above/below without covering
    // either the hovered switch or another visible button; hide if there is no such space.
    internal static Rectangle? Place(Rectangle anchor,Size size,Rectangle work,int gap,IEnumerable<Rectangle> avoid) {
        if(size.Width<=0||size.Height<=0||size.Width>work.Width||size.Height>work.Height)return null;
        int x=Math.Clamp(anchor.Left,work.Left,work.Right-size.Width);
        int y=Math.Clamp(anchor.Top+(anchor.Height-size.Height)/2,work.Top,work.Bottom-size.Height);
        Rectangle[] candidates=[
            new(anchor.Right+gap,y,size.Width,size.Height),
            new(anchor.Left-gap-size.Width,y,size.Width,size.Height),
            new(x,anchor.Bottom+gap,size.Width,size.Height),
            new(x,anchor.Top-gap-size.Height,size.Width,size.Height),
            new(work.Left,work.Top,size.Width,size.Height),
            new(work.Right-size.Width,work.Bottom-size.Height,size.Width,size.Height)
        ];
        foreach(var candidate in candidates)
            if(work.Contains(candidate)&&!anchor.IntersectsWith(candidate)&&!avoid.Any(b=>b.IntersectsWith(candidate)))return candidate;
        return null;
    }
}
