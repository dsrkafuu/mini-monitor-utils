using System.Drawing;
using MiniMonitorUtils.Diagnostics;
using MiniMonitorUtils.Display;
using MiniMonitorUtils.Tray;
using Xunit;

namespace MiniMonitorUtils.Tests;

public sealed class TrayAppContextTests
{
  [Fact]
  public void TooltipFitsShellLimit()
  {
    Assert.Equal("Mini Monitor Utils", TrayAppContext.FormatTooltip(""));
    Assert.Equal("Mini Monitor Utils\n等待息屏", TrayAppContext.FormatTooltip("等待息屏"));
    var longText = TrayAppContext.FormatTooltip(new string('A', 200));
    Assert.Equal(127, longText.Length);
    Assert.EndsWith("…", longText);
  }

  [Theory]
  [InlineData(16)]
  [InlineData(20)]
  [InlineData(24)]
  [InlineData(28)]
  [InlineData(32)]
  [InlineData(44)]
  [InlineData(64)]
  public void TrayIconLoadsAtRequestedSize(int pixels)
  {
    using var icon = NativeTrayHost.LoadIcon(pixels);
    Assert.Equal(new Size(pixels, pixels), icon.Size);
  }

  [Fact]
  public void UnreadableStartupDoesNotBlockRecoveryOrExit()
  {
    var recovery = new WakeRecovery(new DisplayConfig(), _ => { });
    var updated = false;
    var exited = false;
    var menu = TrayAppContext.BuildMenu(recovery, null, null, () => updated = true,
      _ => { }, _ => { }, () => { }, () => { }, () => exited = true);
    Assert.False(menu.Single(item => item.Text == "开机启动").Enabled);
    Assert.False(menu.Single(item => item.Text == "G-SYNC：不可用").Enabled);
    var toggle = menu.Single(item => item.Text == "自动恢复");
    Assert.True(toggle.Checked);
    toggle.Click!();
    Assert.True(updated);
    Assert.False(recovery.Enabled);
    Assert.False(exited);
    menu.Single(item => item.Text == "退出").Click!();
    Assert.True(exited);
  }

  [Fact]
  public void GsyncMenuReflectsStateAndTogglesModeAndIndicator()
  {
    var recovery = new WakeRecovery(new DisplayConfig(), _ => { });
    var modes = new List<GsyncMode>();
    var indicators = new List<bool>();

    var menu = TrayAppContext.BuildMenu(recovery, true, new GsyncState(GsyncMode.Fullscreen, false),
      () => { }, modes.Add, indicators.Add, () => { }, () => { }, () => { });
    var fullscreenItem = menu.Single(item => item.Text == "G-SYNC：仅全屏");
    var windowedItem = menu.Single(item => item.Text == "G-SYNC：全屏及窗口");
    var indicatorItem = menu.Single(item => item.Text == "G-SYNC 指示器");
    Assert.True(fullscreenItem.Checked);
    Assert.False(windowedItem.Checked);
    Assert.False(indicatorItem.Checked);

    fullscreenItem.Click!();
    Assert.Empty(modes);
    windowedItem.Click!();
    Assert.Equal([GsyncMode.FullscreenAndWindowed], modes);
    indicatorItem.Click!();
    Assert.Equal([true], indicators);

    var offMenu = TrayAppContext.BuildMenu(recovery, true, new GsyncState(GsyncMode.Off, true),
      () => { }, modes.Add, indicators.Add, () => { }, () => { }, () => { });
    Assert.False(offMenu.Single(item => item.Text == "G-SYNC：未启用").Enabled);
    var offIndicator = offMenu.Single(item => item.Text == "G-SYNC 指示器");
    Assert.True(offIndicator.Enabled);
    Assert.True(offIndicator.Checked);
    offIndicator.Click!();
    Assert.Equal([true, false], indicators);

    Assert.Equal(GsyncMode.Off, GsyncControl.ResolveMode(0, 2, 2));
    Assert.Equal(GsyncMode.Fullscreen, GsyncControl.ResolveMode(1, 1, 1));
    Assert.Equal(GsyncMode.FullscreenAndWindowed, GsyncControl.ResolveMode(null, 2, 1));
    Assert.Equal(GsyncMode.FullscreenAndWindowed, GsyncControl.ResolveMode(1, null, 2));
    Assert.Null(GsyncControl.ResolveMode(1, null, null));
    Assert.False(GsyncControl.ResolveIndicator(null));
    Assert.False(GsyncControl.ResolveIndicator(0));
    Assert.True(GsyncControl.ResolveIndicator(1));
  }

  [Fact]
  public void DiagnosticsPreferActivePathsAndShowEachAvailableTargetOnce()
  {
    var redmi = new DisplayPath(new(1, 0, 0), new(1, 0, 101), "XMI3009",
      Connector.DisplayPort, true, true, Point.Empty, "3840×2160 143.988 Hz");
    var hdmi = new DisplayPath(new(1, 0, 1), new(1, 0, 102), "YCT18C0",
      Connector.HDMI, true, true, new(-3840, 0), "3840×2160 60 Hz");
    var inactive = redmi with { Active = false, Position = null, Signal = null };
    var normal = LayoutForm.Describe([inactive, hdmi, redmi], "等待息屏");
    Assert.Contains("当前布局符合", normal);
    Assert.Contains("143.988 Hz", normal);
    Assert.Contains("(-3840, 0)", normal);
    Assert.DoesNotContain("未激活", normal);

    var missing = LayoutForm.Describe([inactive, inactive, hdmi with { Position = Point.Empty }], "复查");
    Assert.Contains("当前布局不符合", missing);
    Assert.Single(missing.Split("\r\n"), s => s.Contains("未激活"));
    Assert.EndsWith("复查", missing);
  }
}
