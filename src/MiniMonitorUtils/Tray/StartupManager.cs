using Microsoft.Win32;

namespace MiniMonitorUtils.Tray;

internal static class StartupManager
{
  private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
  private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
  internal const string Name = "MiniMonitorUtils";
  internal const string LegacyName = "MiniRedmiWakeup";
  private static string Executable => Environment.ProcessPath
    ?? throw new InvalidOperationException("无法确定程序路径");

  private static string? ReadPath(RegistryKey? key, string valueName, string appName)
  {
    if (key?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string command
      || key.GetValueKind(valueName) != RegistryValueKind.String) return null;
    return ParsePath(command, appName);
  }

  // The app writes one quoted executable. Never migrate an argument list or a launcher.
  internal static string? ParsePath(string command) => ParsePath(command, Name);

  internal static string? ParsePath(string command, string appName)
  {
    var path = command.Trim();
    if (path.Length >= 2 && path[0] == '"' && path[^1] == '"')
      path = path[1..^1];
    else if (path.Any(char.IsWhiteSpace)) return null;

    if (!Path.IsPathFullyQualified(path) || path.Contains('"')) return null;
    var file = Path.GetFileName(path);
    return file.Equals(appName + ".exe", StringComparison.OrdinalIgnoreCase)
      || (file.StartsWith(appName + "-", StringComparison.OrdinalIgnoreCase)
        && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) ? path : null;
  }

  internal static bool IsApproved(RegistryKey? approvedKey, string valueName = Name) =>
    approvedKey?.GetValue(valueName) is not byte[] data || data.Length == 0 || (data[0] & 1) == 0;

  internal static bool IsEnabled(RegistryKey? runKey, RegistryKey? approvedKey, string executable) =>
    string.Equals(ReadPath(runKey, Name, Name), executable, StringComparison.OrdinalIgnoreCase)
      && IsApproved(approvedKey, Name);

  public static bool IsEnabled()
  {
    using var runKey = Registry.CurrentUser.OpenSubKey(RunKey);
    using var approvedKey = Registry.CurrentUser.OpenSubKey(ApprovedKey);
    return IsEnabled(runKey, approvedKey, Executable);
  }

  public static void RefreshPath(Action<string>? log = null)
  {
    using var runKey = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
    if (runKey is null) return;
    using var approvedKey = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
    RefreshPath(runKey, approvedKey, Executable, log);
  }

  internal static void RefreshPath(RegistryKey runKey, RegistryKey? approvedKey, string executable,
    Action<string>? log = null)
  {
    if (ParsePath($"\"{executable}\"", Name) is null) return;

    if (ReadPath(runKey, Name, Name) is { } previous)
    {
      if (!previous.Equals(executable, StringComparison.OrdinalIgnoreCase))
      {
        runKey.SetValue(Name, $"\"{executable}\"", RegistryValueKind.String);
        log?.Invoke($"开机启动路径已更新 | {executable}");
      }
      CleanupLegacy(runKey, approvedKey, log);
      return;
    }

    if (runKey.GetValue(Name) is not null) return;
    if (ReadPath(runKey, LegacyName, LegacyName) is null) return;

    var legacyApproved = IsApproved(approvedKey, LegacyName);
    if (legacyApproved)
    {
      runKey.SetValue(Name, $"\"{executable}\"", RegistryValueKind.String);
      if (!IsApproved(approvedKey, Name))
        approvedKey!.DeleteValue(Name, throwOnMissingValue: false);
      log?.Invoke($"开机启动已从 {LegacyName} 迁移 | {executable}");
    }
    else
    {
      log?.Invoke($"已清理已禁用的旧版开机启动项 | {LegacyName}");
    }
    runKey.DeleteValue(LegacyName, throwOnMissingValue: false);
    approvedKey?.DeleteValue(LegacyName, throwOnMissingValue: false);
  }

  public static void SetEnabled(bool enabled)
  {
    using var runKey = Registry.CurrentUser.CreateSubKey(RunKey);
    using var approvedKey = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
    SetEnabled(runKey, approvedKey, enabled, enabled ? Executable : string.Empty);
  }

  internal static void SetEnabled(RegistryKey runKey, RegistryKey? approvedKey, bool enabled, string executable)
  {
    if (runKey.GetValue(Name) is not null && ReadPath(runKey, Name, Name) is null)
      throw new InvalidOperationException("已存在自定义启动命令，请先在 Windows 中检查该启动项。");
    if (enabled)
    {
      var command = $"\"{executable}\"";
      if (ParsePath(command, Name) is null) throw new InvalidOperationException("请使用 MiniMonitorUtils.exe 启动程序。");
      runKey.SetValue(Name, command, RegistryValueKind.String);
      if (!IsApproved(approvedKey, Name))
        approvedKey!.DeleteValue(Name, throwOnMissingValue: false);
    }
    else
    {
      runKey.DeleteValue(Name, throwOnMissingValue: false);
      approvedKey?.DeleteValue(Name, throwOnMissingValue: false);
    }
    CleanupLegacy(runKey, approvedKey);
  }

  private static void CleanupLegacy(RegistryKey runKey, RegistryKey? approvedKey, Action<string>? log = null)
  {
    if (ReadPath(runKey, LegacyName, LegacyName) is null) return;
    runKey.DeleteValue(LegacyName, throwOnMissingValue: false);
    approvedKey?.DeleteValue(LegacyName, throwOnMissingValue: false);
    log?.Invoke($"已清理旧版开机启动项 | {LegacyName}");
  }
}
