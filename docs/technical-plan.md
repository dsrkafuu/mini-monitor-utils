# 技术方案与实机验收

## 一、红米主屏唤醒恢复

2026-12-03 记录的故障中，两块屏仍连接，Windows 却只把 Sculptor 纳入活动桌面。红米在 144 Hz 和 60 Hz 下都出现过这个现象。手动重新应用已保存的扩展布局曾让红米恢复出画并重新成为主屏。掉屏原因仍待定位。

### 触发过程

1. 隐藏的 WinForms 窗口注册 [GUID_SESSION_DISPLAY_STATUS](https://learn.microsoft.com/windows/win32/power/power-setting-guids)，校验电源消息的 GUID、长度和状态值。首次通知只建立初始状态，日常待机时没有轮询。
2. 亮屏或变暗转为熄屏时，通过 [QueryDisplayConfig](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-querydisplayconfig) 查询活动路径。仅当有两个独立显示源，且红米 XMI3009 走 DP、坐标为 (0, 0)，Sculptor YCT18C0 走 HDMI、坐标非原点时，记录本轮可恢复。设备型号来自目标设备路径。
3. 下次点亮后等待 4.5 秒，再每秒检查一次，观察窗口为 30 秒。连续 4 次双屏正常、出现其他活动布局、再次息屏或出现非锁屏查询错误时结束本轮。观察期内如收到 `WM_DISPLAYCHANGE`，清零稳定计数并额外静置 3 秒，避免在显卡驱动或系统自身切换拓扑的过程中并发调用 `SetDisplayConfig`。
4. 仅剩 Sculptor 为主屏时查询全部路径。按适配器 LUID 和目标 ID 去重，核对活动路径仍为同一副屏，且唯一额外可用的目标为未激活的红米。连续 3 次采样必须匹配同一对目标，短暂恢复、显示变动或目标不可用会清零计数。若查询或验证阶段因锁屏/安全桌面返回 `ERROR_ACCESS_DENIED (5)`，不急于中止，而是以 2 秒间隔在观察窗口内等待解锁后重新完成稳定采样。
5. 调用 [SetDisplayConfig](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setdisplayconfig)，路径与模式数组均为空。先用 `SDC_TOPOLOGY_EXTEND | SDC_VALIDATE` 验证，成功后执行一次 `SDC_TOPOLOGY_EXTEND | SDC_APPLY`。布局、刷新率及颜色配置由 Windows 决定。应用成功后等 3.5 秒，读回主副屏、信号分辨率、刷新率及色深/HDR 状态。应用阶段任何失败均不重试并直接结束本轮。

在观察窗口内主动切到仅副屏，可能与故障呈现相同的路径状态。需要在唤醒时切换布局，可先暂停自动恢复。

## 二、NVIDIA G-SYNC 模式与指示器切换

- 通过动态加载系统自带 `nvapi64.dll` 与 `nvapi_QueryInterface` 调用 NVAPI DRS（Driver Settings）接口（优先使用未过滤私有键的内部读写入口 `0xEA99498D` / `0x8A2CF5F5`），零第三方依赖，保持当前用户权限（`asInvoker`）运行。
- 每次弹出右键菜单时读取一次 Base Profile，写入时调用 `NvAPI_DRS_SaveSettings` 落盘，不做后台进程轮询：
  - `0x1094F157`（`VRRFEATUREINDICATOR`）：全局 G-SYNC 总开关，只读不写；当其为 `0` 时禁用模式切换，避免误开启 G-SYNC 引发黑屏重连。
  - `0x1094F1F7`（`VRRREQUESTSTATE`）与 `0x1194F158`（`VRR_MODE`）：仅在 `1`（仅全屏）与 `2`（全屏及窗口）之间同步写入，与 NVIDIA 控制面板保持一致。
  - `0x10029538`（`GSYNC - Indicator Overlay`）：对应 NVIDIA 控制面板「显示 → G-SYNC 兼容指示器」（`0` 关 / `1` 开；未配置 `-160` 视为关）。

## 三、托盘、诊断与自启迁移

单个隐藏窗口同时接收电源和任务栏消息。托盘使用 `Shell_NotifyIconW`，根据任务栏 DPI 从内嵌 ICO 选取图像，收到 `TaskbarCreated` 后重新注册。仅在注册失败时每 3 秒重试，成功后停止。右键菜单按需创建，优先锚定到托盘图标的位置。

「查看显示布局」按需在后台读取全部路径。同一目标有多条路径时优先展示活动路径。诊断窗口只读，刷新不会触发或重置唤醒检测。

程序以当前用户权限运行，使用 `Local\MiniMonitorUtils_SingleInstance` 互斥锁防止重复运行，启动时同时检测旧版 `Local\MiniRedmiWakeup_SingleInstance` 避免新旧并存。`StartupManager.RefreshPath` 在启动时仅更新已有的普通 `MiniMonitorUtils` 路径；若新项不存在但存在旧版普通 `MiniRedmiWakeup` 启动项，则在任务管理器未禁用的前提下自动迁移到 `MiniMonitorUtils` 并清理旧项（旧项已被禁用时仅清理旧项，不擅自重新启用；带参数的自定义启动命令始终保留）。读取启动项或 NVAPI 失败时，其余托盘功能仍可使用。

## 四、实机验收

- 先用「查看显示布局」确认识别结果。在方便时让两块屏正常息屏约 45–60 秒，再唤醒。检查托盘状态和日志。
- 若复现仅副屏亮起，确认日志中的 VALIDATE、APPLY 返回码均为 0，红米重新出画并恢复主屏角色。检查 Windows 高级显示设置中的 4K 144 Hz、色深和 HDR 状态。日志能确认活动路径，实际出画仍要目视确认。
- 若双屏正常唤醒，日志应为「双屏正常」，本轮无布局应用记录。息屏前手动改为仅副屏时，应保持单屏。
- 右键托盘分别切换「G-SYNC：仅全屏」「G-SYNC：全屏及窗口」及「G-SYNC 指示器」，确认无黑屏、重开 NVIDIA 控制面板后选中状态同步变化，且 `%LOCALAPPDATA%\MiniMonitorUtils\logs\app.log` 有对应记录。
- 自动测试使用模拟的显示路径与临时注册表挥发键，测试过程中不会切换桌面布局或改动真实开机启动项。
