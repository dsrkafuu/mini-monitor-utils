using Microsoft.Win32;
using MiniMonitorUtils.Tray;
using Xunit;

namespace MiniMonitorUtils.Tests;

public sealed class StartupManagerTests
{
  private const string Current = @"D:\软件 目录\MiniMonitorUtils.exe";
  private const string Name = StartupManager.Name;
  private const string LegacyName = StartupManager.LegacyName;

  [Theory]
  [InlineData("", null)]
  [InlineData("MiniMonitorUtils.exe", null)]
  [InlineData(@"C:\App\MiniMonitorUtils.exe", @"C:\App\MiniMonitorUtils.exe")]
  [InlineData("\"D:\\软件 目录\\MiniMonitorUtils.exe\"", Current)]
  [InlineData(@"C:\App\MiniMonitorUtils-v0.2.0-win-x64.exe", @"C:\App\MiniMonitorUtils-v0.2.0-win-x64.exe")]
  [InlineData("\"C:\\Old\\MiniMonitorUtils.exe\" --custom", null)]
  [InlineData("\"C:\\Old\\MiniMonitorUtils.exe", null)]
  [InlineData(@"C:\launcher.exe D:\MiniMonitorUtils.exe", null)]
  [InlineData(@"C:\Other.exe", null)]
  public void ParsesOnlyStandaloneApplicationPaths(string command, string? expected) =>
    Assert.Equal(expected, StartupManager.ParsePath(command));

  [Fact]
  public void RepairsOnlyAnExistingPlainAppEntry()
  {
    var subkey = $@"Software\MiniMonitorUtils.Tests-{Guid.NewGuid():N}";
    using var key = Registry.CurrentUser.CreateSubKey(subkey, true, RegistryOptions.Volatile);
    try
    {
      StartupManager.RefreshPath(key, null, Current);
      Assert.Null(key.GetValue(Name));

      const string custom = "\"C:\\MiniMonitorUtils.exe\" --custom";
      key.SetValue(Name, custom);
      StartupManager.RefreshPath(key, null, Current);
      Assert.Equal(custom, key.GetValue(Name));

      const string old = "\"C:\\Old App\\MiniMonitorUtils-v0.2.0.exe\"";
      key.SetValue(Name, old, RegistryValueKind.ExpandString);
      StartupManager.RefreshPath(key, null, Current);
      Assert.Equal(old, key.GetValue(Name));

      key.SetValue(Name, old, RegistryValueKind.String);
      StartupManager.RefreshPath(key, null, @"C:\Program Files\dotnet\dotnet.exe");
      Assert.Equal(old, key.GetValue(Name));
      StartupManager.RefreshPath(key, null, Current);
      Assert.Equal($"\"{Current}\"", key.GetValue(Name));
      StartupManager.RefreshPath(key, null, Current.ToUpperInvariant());
      Assert.Equal($"\"{Current}\"", key.GetValue(Name));
    }
    finally { Registry.CurrentUser.DeleteSubKey(subkey); }
  }

  [Fact]
  public void MigratesLegacyMiniRedmiWakeupStartupSafely()
  {
    var id = Guid.NewGuid().ToString("N");
    var runSubkey = $@"Software\MiniMonitorUtils.Tests.MigrateRun-{id}";
    var approvedSubkey = $@"Software\MiniMonitorUtils.Tests.MigrateApproved-{id}";
    using var runKey = Registry.CurrentUser.CreateSubKey(runSubkey, true, RegistryOptions.Volatile);
    using var approvedKey = Registry.CurrentUser.CreateSubKey(approvedSubkey, true, RegistryOptions.Volatile);
    try
    {
      const string legacyExe = "\"C:\\PortableApps\\MiniTools\\MiniRedmiWakeup-v0.1.4-win-x64.exe\"";

      // 1. Enabled legacy entry migrates to new name and removes old entry.
      runKey.SetValue(LegacyName, legacyExe, RegistryValueKind.String);
      StartupManager.RefreshPath(runKey, approvedKey, @"C:\Program Files\dotnet\dotnet.exe");
      Assert.Equal(legacyExe, runKey.GetValue(LegacyName));
      Assert.Null(runKey.GetValue(Name));

      StartupManager.RefreshPath(runKey, approvedKey, Current);
      Assert.Equal($"\"{Current}\"", runKey.GetValue(Name));
      Assert.Null(runKey.GetValue(LegacyName));
      Assert.True(StartupManager.IsEnabled(runKey, approvedKey, Current));

      // 2. Disabled legacy entry in Task Manager is cleaned without re-enabling startup.
      runKey.DeleteValue(Name);
      runKey.SetValue(LegacyName, legacyExe, RegistryValueKind.String);
      approvedKey.SetValue(LegacyName, new byte[] { 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
      StartupManager.RefreshPath(runKey, approvedKey, Current);
      Assert.Null(runKey.GetValue(Name));
      Assert.Null(runKey.GetValue(LegacyName));
      Assert.Null(approvedKey.GetValue(LegacyName));

      // 3. Custom legacy command with arguments is never touched.
      const string legacyCustom = "\"C:\\Old\\MiniRedmiWakeup.exe\" --keep";
      runKey.SetValue(LegacyName, legacyCustom, RegistryValueKind.String);
      StartupManager.RefreshPath(runKey, approvedKey, Current);
      Assert.Equal(legacyCustom, runKey.GetValue(LegacyName));
      Assert.Null(runKey.GetValue(Name));

      // 4. Duplicate plain legacy entry is cleaned when new entry already exists or is toggled.
      runKey.SetValue(LegacyName, legacyExe, RegistryValueKind.String);
      StartupManager.SetEnabled(runKey, approvedKey, true, Current);
      Assert.Equal($"\"{Current}\"", runKey.GetValue(Name));
      Assert.Null(runKey.GetValue(LegacyName));
    }
    finally
    {
      Registry.CurrentUser.DeleteSubKey(runSubkey, throwOnMissingSubKey: false);
      Registry.CurrentUser.DeleteSubKey(approvedSubkey, throwOnMissingSubKey: false);
    }
  }

  [Fact]
  public void DetectsAndClearsDisabledStartupApprovedEntries()
  {
    var id = Guid.NewGuid().ToString("N");
    var runSubkey = $@"Software\MiniMonitorUtils.Tests.Run-{id}";
    var approvedSubkey = $@"Software\MiniMonitorUtils.Tests.Approved-{id}";
    using var runKey = Registry.CurrentUser.CreateSubKey(runSubkey, true, RegistryOptions.Volatile);
    using var approvedKey = Registry.CurrentUser.CreateSubKey(approvedSubkey, true, RegistryOptions.Volatile);
    try
    {
      runKey.SetValue(Name, $"\"{Current}\"", RegistryValueKind.String);
      Assert.True(StartupManager.IsEnabled(runKey, null, Current));
      Assert.True(StartupManager.IsEnabled(runKey, approvedKey, Current));

      approvedKey.SetValue(Name, new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
      Assert.True(StartupManager.IsEnabled(runKey, approvedKey, Current));

      approvedKey.SetValue(Name, new byte[] { 0x01, 0, 0, 0, 0x37, 0x23, 0x9C, 0x51, 0xD4, 0x8A, 0xDD, 0x01 }, RegistryValueKind.Binary);
      Assert.False(StartupManager.IsEnabled(runKey, approvedKey, Current));

      approvedKey.SetValue(Name, new byte[] { 0x03, 0, 0, 0, 0x74, 0x6E, 0x89, 0xBC, 0xEB, 0x59, 0xDD, 0x01 }, RegistryValueKind.Binary);
      Assert.False(StartupManager.IsEnabled(runKey, approvedKey, Current));

      StartupManager.SetEnabled(runKey, approvedKey, true, Current);
      Assert.True(StartupManager.IsEnabled(runKey, approvedKey, Current));
      Assert.Null(approvedKey.GetValue(Name));

      approvedKey.SetValue(Name, new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
      StartupManager.SetEnabled(runKey, approvedKey, false, Current);
      Assert.Null(runKey.GetValue(Name));
      Assert.Null(approvedKey.GetValue(Name));
    }
    finally
    {
      Registry.CurrentUser.DeleteSubKey(runSubkey, throwOnMissingSubKey: false);
      Registry.CurrentUser.DeleteSubKey(approvedSubkey, throwOnMissingSubKey: false);
    }
  }
}
