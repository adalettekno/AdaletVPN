using System.Runtime.InteropServices;
using System.Windows.Interop;
using DrawingIcon = System.Drawing.Icon;

namespace AdaletVPN.Desktop;

internal sealed class TrayIcon : IDisposable
{
    private const int Callback = 0x8001;
    private readonly Guid identifier = Guid.NewGuid();
    private readonly HwndSource source;
    private readonly int taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private bool visible, disposed;
    private string text = "AdaletVPN";
    public DrawingIcon? Icon { get; set; }
    public System.Windows.Forms.ContextMenuStrip? ContextMenuStrip { get; set; }
    public event EventHandler? OpenRequested;

    public TrayIcon()
    {
        source = new HwndSource(new HwndSourceParameters("AdaletVPN notification icon")
        {
            Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000),
            // The notification message window must never take activation from
            // the real main window during startup.
            ExtendedWindowStyle = 0x08000000 | 0x80
        });
        source.AddHook(HandleMessage);
    }

    public string Text
    {
        get => text;
        set { text = value.Length <= 127 ? value : value[..127]; if (visible) Update(1); }
    }

    public bool Visible
    {
        get => visible;
        set
        {
            if (disposed || visible == value) return;
            if (value) visible = Update(0);
            else { Update(2); visible = false; }
        }
    }

    private bool Update(int command)
    {
        var data = new IconData
        {
            Size = Marshal.SizeOf<IconData>(), Window = source.Handle, Id = 1,
            Flags = 1 | 2 | 4 | 0x20, CallbackMessage = Callback,
            Icon = Icon?.Handle ?? IntPtr.Zero, Tip = text, Guid = identifier,
            Info = "", InfoTitle = ""
        };
        return Shell_NotifyIcon(command, ref data);
    }

    private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == taskbarCreated && visible) visible = Update(0);
        if (message != Callback || disposed) return IntPtr.Zero;
        var action = (int)(lParam.ToInt64() & 0xffff);
        // Open on left-button release, without waiting for a second click.
        // Shell keyboard activation remains supported as well.
        if (action is 0x202 or 0x400 or 0x401) OpenRequested?.Invoke(this, EventArgs.Empty);
        else if (action is 0x205 or 0x7b && ContextMenuStrip is { } menu)
        {
            SetForegroundWindow(source.Handle);
            menu.Show(System.Windows.Forms.Cursor.Position);
        }
        handled = true;
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (disposed) return;
        Visible = false;
        disposed = true;
        source.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public int Size;
        public IntPtr Window;
        public uint Id, Flags, CallbackMessage;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public IntPtr BalloonIcon;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Shell_NotifyIcon(int command, ref IconData data);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
}
