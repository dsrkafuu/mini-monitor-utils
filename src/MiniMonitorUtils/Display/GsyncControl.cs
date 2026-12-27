using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace MiniMonitorUtils.Display;

internal enum GsyncMode : uint
{
  Off = 0,
  Fullscreen = 1,
  FullscreenAndWindowed = 2
}

internal readonly record struct GsyncState(GsyncMode Mode, bool Indicator);

internal static unsafe class GsyncControl
{
  private const uint InitId = 0x0150E828;
  private const uint UnloadId = 0xD22BDD7E;
  private const uint CreateSessionId = 0x0694D52E;
  private const uint DestroySessionId = 0xDAD9CFF8;
  private const uint LoadSettingsId = 0x375DBD6B;
  private const uint SaveSettingsId = 0xFCBC7E14;
  private const uint GetBaseProfileId = 0xDA8466A0;
  private const uint GetSettingInternalId = 0xEA99498D;
  private const uint GetSettingPublicId = 0x73BF8338;
  private const uint SetSettingInternalId = 0x8A2CF5F5;
  private const uint SetSettingPublicId = 0x577DD202;

  private const uint VrrGlobalFeatureId = 0x1094F157;
  private const uint VrrGlobalModeId = 0x1094F1F7;
  private const uint VrrAppModeId = 0x1194F158;
  private const uint GsyncIndicatorOverlayId = 0x10029538;

  private const int NvApiOk = 0;
  private const int NvApiSettingNotFound = -160;
  private const int SettingSize = 12320;
  private const uint SettingVersion = (1u << 16) | SettingSize;
  private const int OffsetSettingId = 4100;
  private const int OffsetSettingType = 4104;
  private const int OffsetCurrentValue = 8220;

  private static readonly Lazy<NvApi?> Api = new(LoadApi);

  public static GsyncState? GetState()
  {
    if (Api.Value is not { } api) return null;
    return WithBaseProfile(api, (session, profile) =>
    {
      var feature = ReadU32(api, session, profile, VrrGlobalFeatureId);
      var globalMode = ReadU32(api, session, profile, VrrGlobalModeId);
      var appMode = ReadU32(api, session, profile, VrrAppModeId);
      if (ResolveMode(feature, globalMode, appMode) is not { } mode) return (GsyncState?)null;
      var indicator = ResolveIndicator(ReadU32(api, session, profile, GsyncIndicatorOverlayId));
      return new GsyncState(mode, indicator);
    });
  }

  public static void SetMode(GsyncMode mode)
  {
    if (mode is not (GsyncMode.Fullscreen or GsyncMode.FullscreenAndWindowed))
      throw new ArgumentOutOfRangeException(nameof(mode), mode, "仅支持在全屏与全屏及窗口模式之间切换。");
    if (Api.Value is not { } api)
      throw new InvalidOperationException("未检测到可用的 NVIDIA 驱动接口（nvapi64.dll）。");

    WithBaseProfile(api, (session, profile) =>
    {
      var feature = ReadU32(api, session, profile, VrrGlobalFeatureId);
      var globalMode = ReadU32(api, session, profile, VrrGlobalModeId);
      var appMode = ReadU32(api, session, profile, VrrAppModeId);
      if (ResolveMode(feature, globalMode, appMode) == GsyncMode.Off)
        throw new InvalidOperationException("G-SYNC 当前未启用，请先在 NVIDIA 控制面板中开启。");

      WriteU32(api, session, profile, VrrGlobalModeId, (uint)mode);
      WriteU32(api, session, profile, VrrAppModeId, (uint)mode);
      Check(api.SaveSettings(session), "NvAPI_DRS_SaveSettings");
      return true;
    });
  }

  public static void SetIndicator(bool enabled)
  {
    if (Api.Value is not { } api)
      throw new InvalidOperationException("未检测到可用的 NVIDIA 驱动接口（nvapi64.dll）。");

    WithBaseProfile(api, (session, profile) =>
    {
      WriteU32(api, session, profile, GsyncIndicatorOverlayId, enabled ? 1u : 0u);
      Check(api.SaveSettings(session), "NvAPI_DRS_SaveSettings");
      return true;
    });
  }

  internal static GsyncMode? ResolveMode(uint? feature, uint? globalMode, uint? appMode)
  {
    if (feature == 0) return GsyncMode.Off;
    return (globalMode ?? appMode) switch
    {
      0 => GsyncMode.Off,
      1 => GsyncMode.Fullscreen,
      2 => GsyncMode.FullscreenAndWindowed,
      _ => null
    };
  }

  internal static bool ResolveIndicator(uint? raw) => raw == 1;

  internal static string FormatMode(GsyncMode mode) => mode switch
  {
    GsyncMode.Fullscreen => "仅全屏",
    GsyncMode.FullscreenAndWindowed => "全屏及窗口",
    _ => "未启用"
  };

  private static T WithBaseProfile<T>(NvApi api, Func<nint, nint, T> action)
  {
    Check(api.Init(), "NvAPI_Initialize");
    nint session = 0;
    try
    {
      Check(api.CreateSession(&session), "NvAPI_DRS_CreateSession");
      Check(api.LoadSettings(session), "NvAPI_DRS_LoadSettings");
      nint profile = 0;
      Check(api.GetBaseProfile(session, &profile), "NvAPI_DRS_GetBaseProfile");
      return action(session, profile);
    }
    finally
    {
      if (session != 0) _ = api.DestroySession(session);
      _ = api.Unload();
    }
  }

  private static uint? ReadU32(NvApi api, nint session, nint profile, uint settingId)
  {
    var buffer = new byte[SettingSize];
    BinaryPrimitives.WriteUInt32LittleEndian(buffer, SettingVersion);
    int status;
    fixed (byte* ptr = buffer)
      status = api.GetSetting(session, profile, settingId, ptr);
    if (status == NvApiSettingNotFound) return null;
    Check(status, $"NvAPI_DRS_GetSetting(0x{settingId:X8})");
    return BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(OffsetCurrentValue));
  }

  private static void WriteU32(NvApi api, nint session, nint profile, uint settingId, uint value)
  {
    var buffer = new byte[SettingSize];
    BinaryPrimitives.WriteUInt32LittleEndian(buffer, SettingVersion);
    BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(OffsetSettingId), settingId);
    BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(OffsetSettingType), 0u);
    BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(OffsetCurrentValue), value);
    int status;
    fixed (byte* ptr = buffer)
      status = api.SetSetting(session, profile, ptr);
    Check(status, $"NvAPI_DRS_SetSetting(0x{settingId:X8})");
  }

  private static void Check(int status, string api)
  {
    if (status != NvApiOk)
      throw new InvalidOperationException($"{api} 失败 ({status})");
  }

  private static NvApi? LoadApi()
  {
    if (!NativeLibrary.TryLoad("nvapi64.dll", out var module)) return null;
    if (!NativeLibrary.TryGetExport(module, "nvapi_QueryInterface", out var queryPtr)) return null;
    var query = (delegate* unmanaged[Cdecl]<uint, nint>)queryPtr;

    var init = query(InitId);
    var unload = query(UnloadId);
    var createSession = query(CreateSessionId);
    var destroySession = query(DestroySessionId);
    var loadSettings = query(LoadSettingsId);
    var saveSettings = query(SaveSettingsId);
    var getBaseProfile = query(GetBaseProfileId);
    var getSettingInternal = query(GetSettingInternalId);
    var getSettingPublic = getSettingInternal == 0 ? query(GetSettingPublicId) : 0;
    var setSettingInternal = query(SetSettingInternalId);
    var setSettingPublic = setSettingInternal == 0 ? query(SetSettingPublicId) : 0;
    if (init == 0 || unload == 0 || createSession == 0 || destroySession == 0
      || loadSettings == 0 || saveSettings == 0 || getBaseProfile == 0
      || (getSettingInternal == 0 && getSettingPublic == 0)
      || (setSettingInternal == 0 && setSettingPublic == 0))
      return null;

    return new NvApi(
      (delegate* unmanaged[Cdecl]<int>)init,
      (delegate* unmanaged[Cdecl]<int>)unload,
      (delegate* unmanaged[Cdecl]<nint*, int>)createSession,
      (delegate* unmanaged[Cdecl]<nint, int>)destroySession,
      (delegate* unmanaged[Cdecl]<nint, int>)loadSettings,
      (delegate* unmanaged[Cdecl]<nint, int>)saveSettings,
      (delegate* unmanaged[Cdecl]<nint, nint*, int>)getBaseProfile,
      (delegate* unmanaged[Cdecl]<nint, nint, uint, byte*, uint*, int>)getSettingInternal,
      (delegate* unmanaged[Cdecl]<nint, nint, uint, byte*, int>)getSettingPublic,
      (delegate* unmanaged[Cdecl]<nint, nint, byte*, uint, uint, int>)setSettingInternal,
      (delegate* unmanaged[Cdecl]<nint, nint, byte*, int>)setSettingPublic);
  }

  private sealed class NvApi(
    delegate* unmanaged[Cdecl]<int> init,
    delegate* unmanaged[Cdecl]<int> unload,
    delegate* unmanaged[Cdecl]<nint*, int> createSession,
    delegate* unmanaged[Cdecl]<nint, int> destroySession,
    delegate* unmanaged[Cdecl]<nint, int> loadSettings,
    delegate* unmanaged[Cdecl]<nint, int> saveSettings,
    delegate* unmanaged[Cdecl]<nint, nint*, int> getBaseProfile,
    delegate* unmanaged[Cdecl]<nint, nint, uint, byte*, uint*, int> getSettingInternal,
    delegate* unmanaged[Cdecl]<nint, nint, uint, byte*, int> getSettingPublic,
    delegate* unmanaged[Cdecl]<nint, nint, byte*, uint, uint, int> setSettingInternal,
    delegate* unmanaged[Cdecl]<nint, nint, byte*, int> setSettingPublic)
  {
    public delegate* unmanaged[Cdecl]<int> Init { get; } = init;
    public delegate* unmanaged[Cdecl]<int> Unload { get; } = unload;
    public delegate* unmanaged[Cdecl]<nint*, int> CreateSession { get; } = createSession;
    public delegate* unmanaged[Cdecl]<nint, int> DestroySession { get; } = destroySession;
    public delegate* unmanaged[Cdecl]<nint, int> LoadSettings { get; } = loadSettings;
    public delegate* unmanaged[Cdecl]<nint, int> SaveSettings { get; } = saveSettings;
    public delegate* unmanaged[Cdecl]<nint, nint*, int> GetBaseProfile { get; } = getBaseProfile;

    public int GetSetting(nint session, nint profile, uint settingId, byte* setting)
    {
      if (getSettingInternal != null)
      {
        uint flags = 0;
        return getSettingInternal(session, profile, settingId, setting, &flags);
      }
      return getSettingPublic(session, profile, settingId, setting);
    }

    public int SetSetting(nint session, nint profile, byte* setting) =>
      setSettingInternal != null
        ? setSettingInternal(session, profile, setting, 0, 0)
        : setSettingPublic(session, profile, setting);
  }
}
