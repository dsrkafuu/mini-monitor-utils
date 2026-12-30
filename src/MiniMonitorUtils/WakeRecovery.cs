using System.ComponentModel;
using MiniMonitorUtils.Display;

namespace MiniMonitorUtils;

internal enum DisplayPower { Off, On, Dim }

internal sealed class WakeRecovery(IDisplayConfig display, Action<string> log)
{
  internal const int InitialDelayMs = 4500;
  internal const int SampleIntervalMs = 1000;
  internal const int SettleDelayMs = 3000;
  internal const int LockRetryDelayMs = 2000;
  internal const int VerifyDelayMs = 3500;
  internal const int ObservationTimeoutMs = 30_000;
  internal const int RequiredNormalSamples = 4;
  internal const int RequiredMissingSamples = 3;
  private const int AccessDenied = 5;

  private DisplayPower? _power;
  private bool _armed;
  private bool _verify;
  private bool _waitingForDesktop;
  private long _wakeTime;
  private int _normalCount;
  private int _candidateCount;
  private (Endpoint Redmi, Endpoint Sculptor)? _candidate;

  public string Status { get; private set; } = "等待息屏";
  public int NextDelayMs { get; private set; }
  public int ScheduleVersion { get; private set; }
  public bool Enabled { get; private set; } = true;

  public void SetEnabled(bool enabled)
  {
    Enabled = enabled;
    _armed = false;
    Finish(enabled ? "等待息屏" : "已暂停");
  }

  public void PowerChanged(DisplayPower power, long now)
  {
    var previous = _power;
    _power = power;
    if (!Enabled || previous is null || previous == power) return;

    if (power == DisplayPower.Off)
    {
      _armed = false;
      ClearObservation();
      Schedule(0);
      try
      {
        var active = display.Query();
        _armed = Layout.IsExtended(active);
        Status = _armed ? "等待唤醒" : "息屏时布局不匹配，已跳过";
        log($"{Status} | {Layout.Describe(active)}");
      }
      catch (Win32Exception ex) { Failed(ex); }
    }
    else if (power == DisplayPower.On && _armed)
    {
      _armed = false;
      ClearObservation();
      _wakeTime = now;
      Status = "正在检查唤醒后的布局";
      Schedule(InitialDelayMs);
      log(Status);
    }
  }

  public void DisplayChanged(long now)
  {
    if (!Enabled || _verify || NextDelayMs == 0) return;
    if (now - _wakeTime >= ObservationTimeoutMs)
    {
      Finish("观察超时，未更改布局");
      return;
    }

    var hadProgress = _candidate is not null || _normalCount > 0;
    _normalCount = 0;
    _candidateCount = 0;
    _candidate = null;
    _waitingForDesktop = false;
    var remainingInitial = (int)Math.Max(0, _wakeTime + InitialDelayMs - now);
    Schedule(Math.Max(SettleDelayMs, remainingInitial));
    if (hadProgress) log("检测到显示变化，等待管线稳定后复查");
  }

  public void Tick(long now)
  {
    if (NextDelayMs == 0) return;
    Schedule(0);
    try
    {
      if (_verify)
      {
        var after = display.Query();
        var result = Layout.IsExtended(after) ? "已恢复双屏扩展" : "恢复后布局不匹配";
        Finish(result, Layout.Describe(after));
        return;
      }

      if (now - _wakeTime >= ObservationTimeoutMs)
      {
        Finish("观察超时，未更改布局");
        return;
      }

      var active = display.Query();
      _waitingForDesktop = false;
      Status = "正在检查唤醒后的布局";

      if (Layout.IsExtended(active))
      {
        _candidate = null;
        _candidateCount = 0;
        if (++_normalCount == RequiredNormalSamples) Finish("双屏正常", Layout.Describe(active));
        else Schedule(SampleIntervalMs);
        return;
      }
      _normalCount = 0;
      if (!Layout.IsSculptorOnly(active))
      {
        Finish("活动布局已变化，已跳过", Layout.Describe(active));
        return;
      }

      var sculptor = active[0].Target;
      var missing = Layout.MissingRedmi(display.Query(all: true), sculptor);
      if (missing is null)
      {
        _candidate = null;
        _candidateCount = 0;
        Schedule(SampleIntervalMs);
        log("仅副屏活动，未找到唯一可恢复的红米目标");
        return;
      }
      if (_candidate != (missing.Value, sculptor))
      {
        _candidate = (missing.Value, sculptor);
        _candidateCount = 1;
        Schedule(SampleIntervalMs);
        log($"红米 #{missing.Value.Id} 可用但未激活，等待稳定确认 (1/{RequiredMissingSamples})");
        return;
      }
      if (++_candidateCount < RequiredMissingSamples)
      {
        Schedule(SampleIntervalMs);
        log($"红米 #{missing.Value.Id} 仍未激活，继续确认 ({_candidateCount}/{RequiredMissingSamples})");
        return;
      }

      var validation = display.ValidateExtend();
      if (validation == AccessDenied)
      {
        WaitForDesktop("SetDisplayConfig(EXTEND | VALIDATE) = 5（当前桌面不可访问，等待复查）");
        return;
      }
      log($"SetDisplayConfig(EXTEND | VALIDATE) = {validation}");
      if (validation != 0)
      {
        Finish($"扩展布局验证失败 ({validation})");
        return;
      }

      log($"恢复前 | {Layout.Describe(active)} / XMI3009 DisplayPort #{missing.Value.Id} 未激活");
      var applied = display.ApplyExtend();
      log($"SetDisplayConfig(EXTEND | APPLY) = {applied}");
      if (applied != 0)
      {
        Finish($"扩展布局应用失败 ({applied})");
        return;
      }
      Status = "正在确认恢复结果";
      _verify = true;
      Schedule(VerifyDelayMs);
    }
    catch (Win32Exception ex)
    {
      if (!_verify && ex.NativeErrorCode == AccessDenied && now - _wakeTime < ObservationTimeoutMs)
        WaitForDesktop("当前桌面不可访问（可能处于锁屏），等待复查");
      else
        Failed(ex);
    }
  }

  private void WaitForDesktop(string message)
  {
    _normalCount = 0;
    _candidateCount = 0;
    _candidate = null;
    Status = "等待桌面解锁";
    Schedule(LockRetryDelayMs);
    if (_waitingForDesktop) return;
    _waitingForDesktop = true;
    log(message);
  }

  private void ClearObservation()
  {
    _verify = false;
    _waitingForDesktop = false;
    _normalCount = 0;
    _candidateCount = 0;
    _candidate = null;
  }

  private void Schedule(int delayMs)
  {
    NextDelayMs = delayMs;
    ScheduleVersion++;
  }

  private void Failed(Win32Exception ex) =>
    Finish($"查询失败 ({ex.NativeErrorCode})", ex.Message);

  private void Finish(string status, string? detail = null)
  {
    ClearObservation();
    Schedule(0);
    Status = status;
    log(detail is null ? status : $"{status} | {detail}");
  }
}
