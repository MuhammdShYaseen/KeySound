using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace KeySound;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, "KeySound_SingleInstance", out bool isNew);
        if (!isNew) return; // already running

        Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.AboveNormal;

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
    }
}

sealed class TrayApp : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string SettingsKey = @"Software\KeySound";
    const string AppName = "KeySound";

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);

    readonly string _soundsFolder = Path.Combine(AppContext.BaseDirectory, "Sounds");
    readonly NotifyIcon _tray;
    readonly KeyboardHook _hook;
    readonly System.Windows.Forms.Timer _deviceTimer;
    readonly Icon _iconOn, _iconOff;
    readonly bool[] _pressed = new bool[256];

    SoundEngine _sound; // null when there is no audio device
    float _volume;
    bool _enabled = true;

    public TrayApp()
    {
        _volume = LoadVolume() / 100f;
        StartSound();

        _hook = new KeyboardHook(OnKey);

        _iconOn = CreateIcon(Color.FromArgb(0, 120, 215));
        _iconOff = CreateIcon(Color.FromArgb(128, 128, 128));

        var menu = new ContextMenuStrip();

        var enabledItem = new ToolStripMenuItem("Enabled") { Checked = true, CheckOnClick = true };
        enabledItem.CheckedChanged += (s, e) =>
        {
            _enabled = enabledItem.Checked;
            _tray.Icon = _enabled ? _iconOn : _iconOff;
            _tray.Text = _enabled ? "KeySound (On)" : "KeySound (Off)";
        };
        menu.Items.Add(enabledItem);

        var volumeMenu = new ToolStripMenuItem("Volume");
        int currentVolume = LoadVolume();
        foreach (int v in new[] { 25, 50, 75, 100 })
        {
            var item = new ToolStripMenuItem(v + "%") { Checked = v == currentVolume };
            item.Click += (s, e) =>
            {
                foreach (ToolStripMenuItem other in volumeMenu.DropDownItems) other.Checked = false;
                item.Checked = true;
                _volume = v / 100f;
                if (_sound != null) _sound.Volume = _volume;
                SaveVolume(v);
            };
            volumeMenu.DropDownItems.Add(item);
        }
        menu.Items.Add(volumeMenu);

        var startupItem = new ToolStripMenuItem("Start with Windows") { Checked = IsStartupEnabled(), CheckOnClick = true };
        startupItem.CheckedChanged += (s, e) => SetStartup(startupItem.Checked);
        menu.Items.Add(startupItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (s, e) => Exit());

        _tray = new NotifyIcon
        {
            Icon = _iconOn,
            Text = "KeySound (On)",
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.DoubleClick += (s, e) => enabledItem.Checked = !enabledItem.Checked;

        // Follow the default audio device (headphones plugged in / out, etc.)
        _deviceTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        _deviceTimer.Tick += (s, e) => CheckDevice();
        _deviceTimer.Start();
    }

    void StartSound()
    {
        try
        {
            _sound = new SoundEngine(_soundsFolder) { Volume = _volume };
        }
        catch
        {
            _sound = null; // no usable audio device right now; CheckDevice retries
        }
    }

    void CheckDevice()
    {
        string current = SoundEngine.GetDefaultDeviceId();
        if (current == _sound?.DeviceId) return;

        _sound?.Dispose();
        _sound = null;

        if (current != null) StartSound();
    }

    void OnKey(int vk, bool isDown)
    {
        if (vk < 0 || vk > 255) return;

        if (isDown)
        {
            if (_pressed[vk]) return; // auto-repeat while held
            _pressed[vk] = true;
        }
        else
        {
            if (!_pressed[vk]) return;
            _pressed[vk] = false;
        }

        if (_enabled) _sound?.Play(vk, isDown);
    }

    void Exit()
    {
        _deviceTimer.Stop();
        _deviceTimer.Dispose();
        _hook.Dispose();
        _sound?.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _iconOn.Dispose();
        _iconOff.Dispose();
        ExitThread();
    }

    // Draws a small keycap with a "K" on it
    static Icon CreateIcon(Color color)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using (var basePath = RoundedRect(new Rectangle(1, 2, 30, 28), 7))
            using (var baseBrush = new SolidBrush(color))
                g.FillPath(baseBrush, basePath);

            var topRect = new Rectangle(5, 4, 22, 19);
            using (var topPath = RoundedRect(topRect, 5))
            using (var topBrush = new SolidBrush(ControlPaint.Light(color, 0.6f)))
                g.FillPath(topBrush, topPath);

            using var font = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(ControlPaint.Dark(color, 0.3f));
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("K", font, textBrush, topRect, format);
        }

        IntPtr handle = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(handle).Clone();
        DestroyIcon(handle);
        return icon;
    }

    static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    static int LoadVolume()
    {
        using var key = Registry.CurrentUser.OpenSubKey(SettingsKey);
        return key?.GetValue("Volume") is int v ? v : 75;
    }

    static void SaveVolume(int v)
    {
        using var key = Registry.CurrentUser.CreateSubKey(SettingsKey);
        key.SetValue("Volume", v, RegistryValueKind.DWord);
    }

    static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(AppName) != null;
    }

    static void SetStartup(bool on)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
        if (key == null) return;
        if (on) key.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
        else key.DeleteValue(AppName, false);
    }
}