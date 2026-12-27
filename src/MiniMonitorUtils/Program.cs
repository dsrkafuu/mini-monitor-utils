using MiniMonitorUtils.Tray;

namespace MiniMonitorUtils;

internal static class Program
{
  private const string Title = "Mini Monitor Utils";
  private const string InstanceMutex = @"Local\MiniMonitorUtils_SingleInstance";
  private const string LegacyMutex = @"Local\MiniRedmiWakeup_SingleInstance";

  [STAThread]
  private static void Main()
  {
    using var instance = new Mutex(false, InstanceMutex, out var first);
    if (!first) return;

    ApplicationConfiguration.Initialize();
    if (Mutex.TryOpenExisting(LegacyMutex, out var legacy))
    {
      legacy.Dispose();
      MessageBox.Show("检测到旧版 Mini Redmi Wakeup 正在运行，请先退出旧版程序后再启动 Mini Monitor Utils。",
        Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
      return;
    }

    try
    {
      using var context = new TrayAppContext();
      try { StartupManager.RefreshPath(AppLog.Write); }
      catch (Exception ex) { AppLog.Write($"开机启动路径更新失败 | {ex.Message}"); }
      Application.Run(context);
    }
    catch (Exception ex)
    {
      AppLog.Write(ex.ToString());
      MessageBox.Show(ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
  }
}
