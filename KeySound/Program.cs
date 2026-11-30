using System.Diagnostics;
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

    readonly NotifyIcon _tray;
    readonly SoundEngine _sound;
    readonly KeyboardHook _hook;
    readonly bool[] _pressed = new bool[256];
    bool _enabled = true;

    public TrayApp()
    {
        _sound = new SoundEngine(Path.Combine(AppContext.BaseDirectory, "Sounds"));
        _sound.Volume = LoadVolume() / 100f;

        _hook = new KeyboardHook(OnKey);

        var menu = new ContextMenuStrip();

        var enabledItem = new ToolStripMenuItem("Enabled") { Checked = true, CheckOnClick = true };
        enabledItem.CheckedChanged += (s, e) => _enabled = enabledItem.Checked;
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
                _sound.Volume = v / 100f;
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
            Icon = SystemIcons.Application,
            Text = "KeySound",
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.DoubleClick += (s, e) => enabledItem.Checked = !enabledItem.Checked;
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

        if (_enabled) _sound.Play(vk, isDown);
    }

    void Exit()
    {
        _hook.Dispose();
        _sound.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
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