# Mini Monitor Utils

Windows 显示器实用托盘小工具（原 Mini Redmi Wakeup），当前包含两项功能：

1. **红米主屏息屏唤醒恢复**：显示器从息屏唤醒后，如果只剩 Sculptor 副屏出画、红米主屏仍连接但退出桌面，自动恢复 Windows 保存的扩展布局。
2. **NVIDIA G-SYNC 快捷切换**：直接通过 NVAPI 在「仅全屏」与「全屏及窗口」之间无黑屏切换，并支持开关 G-SYNC 屏幕指示器。

## 使用

1. 在 Windows 11 x64 上安装 .NET 10 Desktop Runtime x64。如需使用息屏唤醒恢复，确认两块屏已设为「扩展这些显示器」并将红米设为主显示器。
2. 将单文件程序 `MiniMonitorUtils-v<版本号>-win-x64.exe` 放到固定目录并运行。程序以当前用户身份运行，每个会话只保留一个实例。
3. 右键橙色显示器托盘图标，选择「查看显示布局」可确认双屏恢复条件；需要登录时自动运行可勾选「开机启动」。

### 从旧版 Mini Redmi Wakeup 升级

1. 先右键退出正在运行的旧版 `MiniRedmiWakeup`。
2. 删除旧版 exe，将新版 `MiniMonitorUtils-v<版本号>-win-x64.exe` 放到目标目录并启动一次。
3. 若旧版已开启「开机启动」，首次启动新版会自动将 `HKCU\...\Run` 中的 `MiniRedmiWakeup` 迁移为 `MiniMonitorUtils` 并清理旧项；如果旧版仍在运行，新版会弹窗提醒避免双开冲突。

| 屏幕 | PnP 型号 | 接口 |
| --- | --- | --- |
| 红米主屏 | `XMI3009` | DisplayPort |
| Sculptor 副屏 | `YCT18C0` | HDMI |

唤醒恢复仅适配上表的组合。正常唤醒、息屏前手动切到单屏、红米已拔掉、复制模式和其他活动布局都会跳过恢复。如果红米在 Windows 中仍处于活动状态但面板黑屏，程序也会保持现有布局。

## 托盘和日志

- 「自动恢复」每次启动默认开启。取消勾选会立即停止本轮观察，重新勾选后从下一次息屏开始。
- 「开机启动」默认关闭，使用当前用户的 Run 注册表项 `MiniMonitorUtils`。已开启时，升级或移动目录后退出旧程序，再从新位置启动一次即可自动更新路径；带参数的自定义启动命令会保留。
- 「G-SYNC：仅全屏 / 全屏及窗口」按需读取 NVIDIA 驱动全局配置，在两种模式间切换且不关闭 G-SYNC（不触发黑屏重连）；「G-SYNC 指示器」控制驱动 G-SYNC 状态叠加提示（`0x10029538`）。若 G-SYNC 全局未启用或未检测到 NVIDIA 接口，相应菜单项置灰。
- 「查看显示布局」列出活动屏幕的主副屏角色、分辨率、刷新率和桌面坐标，也会显示已连接但未激活的目标。可手动刷新或复制结果。
- 「打开日志文件夹」打开 `%LOCALAPPDATA%\MiniMonitorUtils\logs`。日志 `app.log` 记录息屏快照、唤醒判断、恢复结果、自启迁移与 G-SYNC 切换，满 1 MiB 后保留一份旧日志。
- 「退出」关闭本次运行。永久停用时先取消「开机启动」。

## 开发与构建

使用 mise 管理全局 .NET 10 SDK，在项目根目录执行以下命令。

```powershell
mise exec -- dotnet build -c Release
mise exec -- dotnet test -c Release --no-build
./package-release.ps1 -Dotnet (mise which dotnet)
```

日常构建产物位于 `src/MiniMonitorUtils/bin/Release/net10.0-windows/win-x64/`。发布脚本生成 `src/MiniMonitorUtils/bin/MiniMonitorUtils-v<版本号>-win-x64.exe`，内嵌托盘图标，使用系统安装的 .NET 10 Desktop Runtime x64。运行 `./tools/generate-icons.ps1` 可重新生成多尺寸图标。

[技术方案与实机验收](docs/technical-plan.md)包含触发条件、NVAPI 细节和验证步骤。
