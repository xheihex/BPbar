# BPbar 设计与实现

BPbar 1.3.0 是 Windows x64 单文件应用，使用 .NET Framework 4.x 编译。WPF（Windows Presentation Foundation）负责面板、设置与菜单，Windows Forms 仅提供通知区域的 `NotifyIcon`。界面原型先覆盖三个入口，再通过共享 XAML 模板落地，后续迭代在同一套控件内调整边框、字体、文案及托盘行为。[界面规范与原型](ui-design/README.md) · [软件需求](requirements.md)

## 模块与数据流

| 模块 | 职责 |
| --- | --- |
| [Program.cs](../src/BPbar/Program.cs) | 启动与单实例协调、已知蓝牙设备枚举、设置持久化、诊断命令，以及将设备读数投影到统一快照。 |
| [RfcommBatteryReader.cs](../src/BPbar/RfcommBatteryReader.cs) | 查询 Windows 的连接状态，通过 RFCOMM 电量通道读取耳机并解析分项报文，管理失败退避。 |
| [KeyboardBatteryReader.cs](../src/BPbar/KeyboardBatteryReader.cs) | 读取 Windows 设备电量属性，必要时用厂商 HID++ 接口取得键盘电量档位。 |
| [TrayApp.cs](../src/BPbar/TrayApp.cs) · [ConnectionBatteryRead.cs](../src/BPbar/ConnectionBatteryRead.cs) | 调度定时、手动和连接事件刷新，执行每次连接的限次读取，持久化被移除的卡片。 |
| [DisplayModel.cs](../src/BPbar/DisplayModel.cs) · [TrayImage.cs](../src/BPbar/TrayImage.cs) | 分组、过滤、最低值与色阶计算，绘制完整 0–100 数字图标。 |
| [WpfWindows.cs](../src/BPbar/WpfWindows.cs) · [TrayMenu.cs](../src/BPbar/TrayMenu.cs) · [UiTheme.cs](../src/BPbar/UiTheme.cs) | 窗口、主题和菜单交互，载入[面板](../src/BPbar/Views/BatteryPanel.xaml)、[设置](../src/BPbar/Views/Settings.xaml)与[共享模板](../src/BPbar/Ui/Theme.xaml)。 |

每轮读取先枚举 Windows 已知设备，首次未配置地址时用已支持的型号匹配设备。耳机和键盘读取并行，结果包含每个分项的连接状态、可空电量、采样时间、来源及诊断信息。读取在后台执行，WPF 调度线程接收快照，再更新面板和托盘。

## 蓝牙读取与状态

- **耳机。** 以 Windows 已知的电脑连接为前提，开电量通道前与释放通道后都复查状态，任一环节发现连接不可确认或已断开便丢弃读数。协议解析处理分片、合包、校验及无效字段。已支持设备的分耳字段将 0 解释为未上报，充电盒的 0 则是有效值。缺少分耳字段时，左右耳保持未知。
- **键盘。** 先确认电脑连接，再读取 Windows 设备电量属性。属性缺失时，只访问厂商定义的 HID++ 接口查询电量功能。键盘可返回电量档位或明确报告该功能缺失。
- **重试。** 每两秒被动检查 Windows 当前连接。一次新的连接最多读取三次，前两次失败后分别等 2 秒和 4 秒。耳机收齐分耳状态标记即可结束，包括明确未上报。键盘取得电量或确认不支持时结束。断开时取消该设备的重试。常规耳机查询失败按 2、4、8、10 分钟退避，手动刷新共用退避。断开时清除退避。
- **连接与数值独立。** 卡片标题根据已知的电脑链路显示“已连接”或“未连接”。托盘计算只取在线且确认有效的 0–100 读数，耳机只使用左右耳。隐藏模式保留尚未确定分耳状态的卡片，避免把暂时未知当成已确认断开。
- **缓存删除。** 点击“删除”时复查电脑连接。仍可移除时把规范化地址写入 `RemovedDeviceAddresses`，面板和托盘随即更新。重新连接后移出该列表。程序只修改自己的设置文件。

## 界面与持久化

面板使用透明宿主和单层圆角背板，以背板描边和相邻窗口区分。电量数字用粗体 Segoe UI，真实尺寸以 DIP（设备独立像素）布局。面板按鼠标所在屏幕的工作区定位，响应窗口尺寸变化时同步重新计算原点，使隐藏或删除卡片后的边缘锚点保持一致。菜单先完成关闭，再调度可能切换焦点的命令。设置使用标准窗口，主题选择先预览，保存时持久化，取消关闭草稿。

`app/settings.json` 保存设备地址、主题、断联显示、托盘模式、刷新间隔与删除缓存列表。设置通过同目录临时文件替换。登录启动使用当前用户的 Windows `Run` 项。为兼容旧版，程序保留原单实例通信对象名和旧启动项识别。诊断日志与最新快照在 `intermediates/runtime/`。

## 构建与验证

从仓库根目录运行以下命令，Windows 自带编译器会把 XAML 资源嵌入 `app/BPbar.exe`。无需 NuGet 或第三方运行组件。

```powershell
.\tools\Build.ps1
.\tools\Test.ps1
```

### 验证

2026-11-27 从独立目录重建 BPbar 1.3.0。17 项协议断言和 97 项显示逻辑及 WPF 断言全部通过。界面测试覆盖深浅两种主题和四档离屏渲染比例（100%、125%、150%、200%）。日志分别写入 `intermediates/verification/protocol/results.txt` 和 `intermediates/verification/display/results.txt`。

新程序在真实 Windows 会话中枚举到两台设备。单次电量快照显示左耳 96%、右耳未连接、充电盒 81%、键盘 90%。`--snapshot` 返回码 `2` 对应有分项缺少读数，并已生成完整快照。启动新版前核对迁移的设置文件内容与旧版一致。新版后台运行后，再次从命令行请求设置窗口，由现有实例打开“BPbar · 设置”，实际核对了五项设置与现有的 120 秒刷新间隔。

本机验证记录见 `evidence/repository-reorganization.json`。历次原始设备记录、恢复备份及运行资料均保留在本地。手机空闲断联对比和 Windows 实际重新登录仍待验证。[早期真实单耳验证](battery-ui-validation.md) · [UI 2 历史验收](ui-design/ACCEPTANCE.md)
