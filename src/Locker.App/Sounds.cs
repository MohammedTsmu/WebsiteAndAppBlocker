using System.IO;
using System.Media;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using Forms = System.Windows.Forms;

namespace Locker.App;

/// <summary>Five short sounds. A try to open a locked app has none, on purpose: a sound there would feel like blame.</summary>
static class Sounds
{
    static readonly Dictionary<string, byte[]> loaded = [];
    public static bool Wanted { get; set; }

    /// <summary>False when the program was built without the sound files, which have their own terms (see THIRD-PARTY.txt).</summary>
    public static bool Included { get; } = File("lock") is not null;

    static Stream? File(string name)
    {
        try { return Application.GetResourceStream(new Uri($"pack://application:,,,/Locker.App;component/Assets/{name}.wav"))?.Stream; }
        catch (IOException) { return null; }
    }

    /// <summary>"lock", "end", "rest", "ask" or "near".</summary>
    public static void Play(string name)
    {
        if (!Included || !Wanted || Away()) return;
        if (!loaded.TryGetValue(name, out var bytes))
        {
            using var from = File(name);
            if (from is null) return;
            using var to = new MemoryStream();
            from.CopyTo(to);
            loaded[name] = bytes = to.ToArray();
        }
        // Played to the end on another thread, so the bytes stay where they are until Windows is done with them.
        Task.Run(() =>
        {
            try { using var player = new SoundPlayer(new MemoryStream(bytes)); player.PlaySync(); }
            catch (Exception e) when (e is InvalidOperationException or IOException or TimeoutException or ExternalException) { } // no speakers: nothing to hear
        });
    }

    /// <summary>A film, a game or a presentation fills the screen, or nobody is signed in at it.</summary>
    static bool Away() => SHQueryUserNotificationState(out var state) == 0 && state is >= 1 and <= 4;

    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
}

/// <summary>A notice next to the clock without the sound Windows adds, which would cover ours.</summary>
static class QuietNotice
{
    const uint Modify = 1, HasInfo = 0x10, NoSound = 0x10;
    static readonly FieldInfo? Id = Field("_id", "id"), Window = Field("_window", "window");

    static FieldInfo? Field(params string[] names) =>
        names.Select(n => typeof(Forms.NotifyIcon).GetField(n, BindingFlags.Instance | BindingFlags.NonPublic)).FirstOrDefault(f => f is not null);

    /// <summary>False when Windows Forms keeps its icon in another way. The usual notice still works then.</summary>
    public static bool Show(Forms.NotifyIcon icon, string title, string text)
    {
        if (Window?.GetValue(icon) is not Forms.NativeWindow { Handle: not 0 } window || Id?.GetValue(icon) is not { } id) return false;
        var data = new Data { Size = (uint)Marshal.SizeOf<Data>(), Window = window.Handle, Id = Convert.ToUInt32(id), Flags = HasInfo, Tip = "", Title = Cut(title, 63), Info = Cut(text, 255), InfoFlags = NoSound };
        return Shell_NotifyIcon(Modify, ref data);
    }

    static string Cut(string text, int most) => text.Length <= most ? text : text[..most];

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Data
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint message, ref Data data);
}
