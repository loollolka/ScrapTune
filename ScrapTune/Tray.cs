using System.Windows;
using ScrapTune.Core;
using Forms = System.Windows.Forms;

namespace ScrapTune;

/// <summary>Tray icon and Windows notifications. Lets ScrapTune keep watching players and Rust+ with the window closed.</summary>
public static class Tray
{
    static Forms.NotifyIcon? _icon;
    static Action? _onNotificationClick;

    public static bool ExitRequested { get; set; }

    public static void Init()
    {
        if (_icon != null) return;
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))!.Stream;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(Loc.T("Открыть ScrapTune", "Open ScrapTune"), null, (_, _) => ShowMainWindow());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Loc.T("Выход", "Quit"), null, (_, _) => Exit());

        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream),
            Text = "ScrapTune",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => ShowMainWindow();
        _icon.BalloonTipClicked += (_, _) =>
        {
            var action = _onNotificationClick;
            _onNotificationClick = null;
            (action ?? ShowMainWindow)();
        };
        RefreshIconSnapshot();
    }

    /// <summary>
    /// Windows keeps a picture of every program's tray icon in the registry and shows it in notifications.
    /// It is not refreshed when a program's icon changes, so an old icon stays there forever; ScrapTune rewrites its own entry.
    /// </summary>
    static void RefreshIconSnapshot()
    {
        try
        {
            if (Environment.ProcessPath is not { } exe) return;
            if (IconFramePng(32) is not { } png) return;

            using var root = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
            if (root == null) return;
            foreach (var name in root.GetSubKeyNames())
            {
                using var key = root.OpenSubKey(name, writable: true);
                if (key?.GetValue("ExecutablePath") is not string path || !path.Equals(exe, StringComparison.OrdinalIgnoreCase)) continue;
                if (key.GetValue("IconSnapshot") is byte[] old && old.AsSpan().SequenceEqual(png)) continue;
                key.SetValue("IconSnapshot", png, Microsoft.Win32.RegistryValueKind.Binary);
                Log.Write("tray icon picture for notifications refreshed");
            }
        }
        catch (Exception e)
        {
            Log.Error("tray icon snapshot", e);
        }
    }

    /// <summary>
    /// The PNG picture of one size straight out of app.ico (its frames are stored as PNG).
    /// Converting through System.Drawing turns such frames into noise, so the bytes are copied as they are.
    /// </summary>
    static byte[]? IconFramePng(int size)
    {
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))!.Stream;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return FramePng(memory.ToArray(), size);
    }

    public static byte[]? FramePng(byte[] ico, int size)
    {
        if (ico.Length < 6) return null;
        int count = BitConverter.ToUInt16(ico, 4);
        for (int i = 0; i < count; i++)
        {
            int entry = 6 + 16 * i;
            if (entry + 16 > ico.Length || ico[entry] != size) continue;
            int length = BitConverter.ToInt32(ico, entry + 8), offset = BitConverter.ToInt32(ico, entry + 12);
            if (offset < 0 || length < 8 || offset + length > ico.Length) return null;
            var frame = ico.AsSpan(offset, length);
            // Only a real PNG is usable as the picture.
            return frame[0] == 0x89 && frame[1] == 0x50 && frame[2] == 0x4E && frame[3] == 0x47 ? frame.ToArray() : null;
        }
        return null;
    }

    /// <summary>Shows a Windows notification. Clicking it opens ScrapTune (or runs <paramref name="onClick"/>).</summary>
    public static void Notify(string title, string text, Action? onClick = null)
    {
        Log.Write($"notify: {title} — {text}");
        if (!Settings.Current.WindowsNotifications) return;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            Init();
            _onNotificationClick = onClick;
            _icon!.ShowBalloonTip(8000, title, text, Forms.ToolTipIcon.None);
        });
    }

    public static void ShowMainWindow()
    {
        if (Application.Current?.MainWindow is not { } w) return;
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        w.Topmost = true;  // bring to front even if another app has focus
        w.Topmost = false;
    }

    public static void Exit()
    {
        ExitRequested = true;
        Application.Current.Shutdown();
    }

    public static void Dispose()
    {
        if (_icon == null) return;
        _icon.Visible = false;
        _icon.Dispose();
        _icon = null;
    }
}
