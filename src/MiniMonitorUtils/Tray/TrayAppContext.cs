using System.Diagnostics;
using MiniMonitorUtils.Diagnostics;
using MiniMonitorUtils.Display;

namespace MiniMonitorUtils.Tray;

internal sealed class TrayAppContext : ApplicationContext
{
  private const string Title = "Mini Monitor Utils";
  private const int MaxTooltipLength = 127;
  private readonly DisplayConfig _display = new();
  private readonly WakeRecovery _recovery;
  private readonly NativeTrayHost _host;
  private readonly System.Windows.Forms.Timer _timer = new();
  private LayoutForm? _layout;
  private int _scheduleVersion;
  private bool _menuOpen;
  private bool _disposed;

  public TrayAppContext()
  {
    NativeTrayMenu.EnableDarkMode();
    _recovery = new WakeRecovery(_display, AppLog.Write);
    _host = new NativeTrayHost(FormatTooltip(_recovery.Status), power =>
    {
      _recovery.PowerChanged(power, Environment.TickCount64);
      UpdateStatus();
    });
    _host.MenuRequested += ShowMenu;
    _host.DisplayChanged += OnDisplayChanged;
    _timer.Tick += (_, _) =>
    {
      _timer.Stop();
      _recovery.Tick(Environment.TickCount64);
      UpdateStatus();
    };
  }

  internal static string FormatTooltip(string status)
  {
    var text = string.IsNullOrWhiteSpace(status) ? Title : $"{Title}\n{status}";
    return text.Length <= MaxTooltipLength ? text : text[..(MaxTooltipLength - 1)] + "…";
  }

  private void OnDisplayChanged()
  {
    _recovery.DisplayChanged(Environment.TickCount64);
    UpdateStatus();
  }

  private void UpdateStatus()
  {
    // Power notifications can arrive while the shell is registering the icon.
    _host?.UpdateTooltip(FormatTooltip(_recovery.Status));
    if (_scheduleVersion == _recovery.ScheduleVersion) return;
    _scheduleVersion = _recovery.ScheduleVersion;
    _timer.Stop();
    if (_recovery.NextDelayMs > 0)
    {
      _timer.Interval = _recovery.NextDelayMs;
      _timer.Start();
    }
  }

  private void ShowMenu(Point position)
  {
    if (_disposed || _menuOpen) return;
    _menuOpen = true;
    try
    {
      bool? startup = null;
      try { startup = StartupManager.IsEnabled(); }
      catch (Exception ex) { AppLog.Write($"开机启动状态读取失败 | {ex.Message}"); }

      GsyncState? gsync = null;
      try { gsync = GsyncControl.GetState(); }
      catch (Exception ex) { AppLog.Write($"G-SYNC 状态读取失败 | {ex.Message}"); }

      var items = BuildMenu(_recovery, startup, gsync, UpdateStatus, SetGsyncMode, SetGsyncIndicator,
        ShowLayout, OpenLogs, ExitThread);
      NativeTrayMenu.Show(_host.Handle, position, items);
    }
    catch (Exception ex)
    {
      AppLog.Write(ex.Message);
      MessageBox.Show(ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
    finally { _menuOpen = false; }
  }

  internal static IReadOnlyList<TrayMenuItem> BuildMenu(WakeRecovery recovery, bool? startup,
    GsyncState? gsync, Action updateStatus, Action<GsyncMode> setGsyncMode, Action<bool> setGsyncIndicator,
    Action showLayout, Action openLogs, Action exit)
  {
    var items = new List<TrayMenuItem>
    {
      new(recovery.Status, Enabled: false),
      TrayMenuItem.Separator,
      new("自动恢复", () =>
      {
        recovery.SetEnabled(!recovery.Enabled);
        updateStatus();
      }, recovery.Enabled),
      new("开机启动", () => StartupManager.SetEnabled(startup == false), startup == true, Enabled: startup.HasValue),
      TrayMenuItem.Separator
    };

    if (gsync is { } state)
    {
      if (state.Mode is GsyncMode.Fullscreen or GsyncMode.FullscreenAndWindowed)
      {
        items.Add(new("G-SYNC：仅全屏",
          () => { if (state.Mode != GsyncMode.Fullscreen) setGsyncMode(GsyncMode.Fullscreen); },
          Checked: state.Mode == GsyncMode.Fullscreen));
        items.Add(new("G-SYNC：全屏及窗口",
          () => { if (state.Mode != GsyncMode.FullscreenAndWindowed) setGsyncMode(GsyncMode.FullscreenAndWindowed); },
          Checked: state.Mode == GsyncMode.FullscreenAndWindowed));
      }
      else
      {
        items.Add(new("G-SYNC：未启用", Enabled: false));
      }
      items.Add(new("G-SYNC 指示器", () => setGsyncIndicator(!state.Indicator), Checked: state.Indicator));
    }
    else
    {
      items.Add(new("G-SYNC：不可用", Enabled: false));
    }

    items.Add(TrayMenuItem.Separator);
    items.Add(new("查看显示布局…", showLayout));
    items.Add(new("打开日志文件夹", openLogs));
    items.Add(TrayMenuItem.Separator);
    items.Add(new("退出", exit));
    return items;
  }

  private static void SetGsyncMode(GsyncMode mode)
  {
    GsyncControl.SetMode(mode);
    AppLog.Write($"G-SYNC 模式已切换 | {GsyncControl.FormatMode(mode)}");
  }

  private static void SetGsyncIndicator(bool enabled)
  {
    GsyncControl.SetIndicator(enabled);
    AppLog.Write($"G-SYNC 指示器已{(enabled ? "开启" : "关闭")}");
  }

  private void ShowLayout()
  {
    if (_layout is null || _layout.IsDisposed)
      _layout = new LayoutForm(_display, () => _recovery.Status);
    _layout.ShowDetails();
  }

  private static void OpenLogs()
  {
    Directory.CreateDirectory(AppLog.Folder);
    Process.Start(new ProcessStartInfo(AppLog.Folder) { UseShellExecute = true });
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing && !_disposed)
    {
      _disposed = true;
      _host.MenuRequested -= ShowMenu;
      _host.DisplayChanged -= OnDisplayChanged;
      _timer.Dispose();
      _layout?.Dispose();
      _host.Dispose();
    }
    base.Dispose(disposing);
  }
}
