# BPbar 设计与实现

BPbar 1.3.0 是 Windows x64 单文件应用，使用 .NET Framework 4.x 编译。WPF（Windows Presentation Foundation）负责面板、设置与菜单，Windows Forms 仅提供通知区域的 `NotifyIcon`。界面原型先覆盖三个入口，再通过共享 XAML 模板落地，后续迭代在同一套控件内调整边框、字体、文案及托盘行为。[界面规范与原型](ui-design/README.md) · [软件需求](requirements.md)

## 模块与数据流

| 模块 | 职责 |
| --- | --- |
| [Reader.cs](../src/BPbar.Core/Reader.cs) · [BluetoothCatalog.cs](../src/BPbar.Core/BluetoothCatalog.cs) | 枚举 Windows 已知设备，读取设备电量并生成统一快照。 |
| [RfcommBatteryReader.cs](../src/BPbar.Core/RfcommBatteryReader.cs) | 查询 Windows 的连接状态，通过 RFCOMM 电量通道读取耳机并解析分项报文，管理失败退避。 |
| [KeyboardBatteryReader.cs](../src/BPbar.Core/KeyboardBatteryReader.cs) | 读取 Windows 设备电量属性，必要时用厂商 HID++ 接口取得键盘电量档位。 |
| [BluetoothReconnect.cs](../src/BPbar.Core/BluetoothReconnect.cs) | 处理手动重连，向 Windows 发送目标设备的连接请求并确认链路。 |
| [BatteryMonitor.cs](../src/BPbar.Core/BatteryMonitor.cs) · [ConnectionBatteryRead.cs](../src/BPbar.Core/ConnectionBatteryRead.cs) | 协调刷新、连接变化、限次重试和设备缓存。通过回调写入设置及快照，向前端发布刷新和重连状态。 |
| [DisplayModel.cs](../src/BPbar.Core/DisplayModel.cs) | 根据连接及读数状态对设备分组和过滤，并计算最低电量。 |
| [Program.cs](../src/BPbar/Program.cs) · [JsonFiles.cs](../src/BPbar/JsonFiles.cs) · [Startup.cs](../src/BPbar/Startup.cs) | WPF 程序入口、单实例协调、诊断命令、.NET Framework JSON 持久化和登录启动。 |
| [TrayApp.cs](../src/BPbar/TrayApp.cs) · [TrayImage.cs](../src/BPbar/TrayImage.cs) · [Palette.cs](../src/BPbar/Palette.cs) | 管理托盘生命周期与 WPF 界面定时器，将电量和连接状态绘成对应色阶的 0–100 数字图标。 |
| [WpfWindows.cs](../src/BPbar/WpfWindows.cs) · [TrayMenu.cs](../src/BPbar/TrayMenu.cs) · [UiTheme.cs](../src/BPbar/UiTheme.cs) | 窗口、主题和菜单交互，载入[面板](../src/BPbar/Views/BatteryPanel.xaml)、[设置](../src/BPbar/Views/Settings.xaml)与[共享模板](../src/BPbar/Ui/Theme.xaml)。 |

`src/BPbar.Core/` 是按源码引用的共用层。WPF 构建将共用代码和桌面入口编译进同一个 EXE。前端在具有同步上下文的同一线程上调用 `BatteryMonitor` 并接收其通知，设备查询在线程池执行。前端负责定时触发刷新和连接检查，并在收到完成通知后安排下一次定时刷新。仅验证共用层时，`.\tools\Test.ps1 -CoreOnly` 独立编译并运行协议和后端测试。

每轮读取先枚举 Windows 已知设备，首次未配置地址时用已支持的型号匹配设备。耳机和键盘读取并行，结果包含每个分项的连接状态、可空电量、采样时间、来源及诊断信息。WPF 调度线程接收刷新通知后更新面板和托盘。

## 蓝牙读取与状态

- **耳机。** 以 Windows 已知的电脑连接为前提，开电量通道前与释放通道后都复查状态，任一环节发现连接不可确认或已断开便丢弃读数。协议解析处理分片、合包、校验及无效字段。已支持设备的分耳字段将 0 解释为未上报，充电盒的 0 则是有效值。缺少分耳字段时，左右耳保持未知。
- **键盘。** 先确认电脑连接，再读取 Windows 设备电量属性。属性缺失时，只访问厂商定义的 HID++ 接口查询电量功能。键盘可返回电量档位或明确报告该功能缺失。
- **重试。** 每两秒被动检查 Windows 当前连接。一次新的连接最多读取三次，前两次失败后分别等 2 秒和 4 秒。耳机收齐分耳状态标记即可结束，包括明确未上报。键盘取得电量或确认不支持时结束。断开时取消该设备的重试。常规耳机查询失败按 2、4、8、10 分钟退避，手动刷新共用退避。断开时清除退避。
- **连接与数值独立。** 卡片标题根据已知的电脑链路显示“已连接”或“未连接”。托盘计算只取在线且确认有效的 0–100 读数，耳机只使用左右耳。隐藏模式保留尚未确定分耳状态的卡片，避免把暂时未知当成已确认断开。
- **缓存删除。** 点击“删除”时复查电脑连接。仍可移除时把规范化地址写入 `RemovedDeviceAddresses`，面板和托盘随即更新。重新连接后移出该列表。程序只修改自己的设置文件。
- **手动重连。** 主面板只在用户点击时发起请求。先复查目标地址的 Windows 配对及连接状态。FreeClip 按设备容器 ID 匹配经典蓝牙音频终结点，通过内核流属性请求重连。K380 向目标地址发起一次空口 HID 服务发现请求，由 Windows HID 驱动和键盘建立连接。键盘需处于可连接状态。[Windows 音频重连接口](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/kernel-streaming-considerations) · [Windows 蓝牙服务发现](https://learn.microsoft.com/en-us/windows/win32/bluetooth/bluetooth-and-wsalookupservicebegin-for-service-discovery)
- **重连反馈。** 请求在后台执行，随后在约 12 秒内连续采样两次以确认连接。键盘在服务发现链路关闭后再开始采样。UI 调度器按设备地址保存当前重连状态，忽略跨越手动请求的旧连接样本。确认连上后复用新连接的电量重试流程。Windows 请求异常写入运行日志，卡片显示失败并恢复重连按钮。诊断命令 `--devices` 和 `--snapshot` 写日志并以退出码报告异常。

## 界面与持久化

面板使用透明宿主和单层圆角背板，以背板描边和相邻窗口区分。电量数字用粗体 Segoe UI，真实尺寸以 DIP（设备独立像素）布局。面板按鼠标所在屏幕的工作区定位，响应窗口尺寸变化时同步重新计算原点，使隐藏或删除卡片后的边缘锚点保持一致。菜单先完成关闭，再调度可能切换焦点的命令。设置保留原生标题栏和关闭键，同一时间复用一个设置窗口。

`app/settings.json` 保存设备地址、主题、断联显示、托盘模式、刷新间隔与删除缓存列表。设置通过同目录临时文件替换。登录启动使用当前用户的 Windows `Run` 项。为兼容旧版，程序保留原单实例通信对象名和旧启动项识别。诊断日志与最新快照在 `intermediates/runtime/`。

切换主题、断联设备显示和托盘模式后，设置文件立即更新，面板和托盘随即重绘。登录启动开关直接更新当前用户的 Windows 启动项。刷新间隔只调整定时器，正在读取电量时用新间隔安排下一次定时刷新。所有变更在同一个 UI 线程串行处理，跳过相同选项和边界处的重复加减。文本输入合并约 250 毫秒内的连续编辑，关闭窗口或离开输入框前会立即提交有效输入。写入失败时恢复对应控件的上一个生效值，并在窗口内显示错误。

WinUI 3 的 `TrayApplication` 将当前设置窗口交给 `BatteryWindow`。面板失焦、设置激活状态变化和面板菜单关闭后，面板在 UI 队列中统一检查系统前台窗口。设置窗口及其拥有的窗口在前台时，面板按设置所在屏幕定位，并通过 `AppWindow.Show(false)` 显示，键盘焦点留在设置中。焦点移到面板时恢复普通面板交互，离开两者时收起。关闭设置会结束由该窗口打开的预览。[AppWindow.Show](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.windowing.appwindow.show)

鼠标点击也会让控件获得键盘焦点，原模板的焦点触发器因此会高亮边框。共享模板现在使用在键盘导航时显示的虚线焦点样式，控件普通边框也适用于选项列表展开时。[WPF 焦点视觉样式](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/styling-for-focus-in-controls-and-focusvisualstyle)

## 构建与验证

从仓库根目录运行以下命令，Windows 自带编译器会把 XAML 资源嵌入 `app/BPbar.exe`。无需 NuGet 或第三方运行组件。

```powershell
.\tools\Build.ps1
.\tools\Test.ps1
```

### 验证

2026-11-27 从独立目录重建 BPbar 1.3.0。17 项协议断言和 97 项显示逻辑及 WPF 断言全部通过。界面测试覆盖深浅两种主题和四档离屏渲染比例（100%、125%、150%、200%）。日志分别写入 `intermediates/verification/protocol/results.txt` 和 `intermediates/verification/display/results.txt`。

新程序在真实 Windows 会话中枚举到两台设备。单次电量快照显示左耳 96%、右耳未连接、充电盒 81%、键盘 90%。`--snapshot` 返回码 `2` 对应有分项缺少读数，并已生成完整快照。启动新版前核对迁移的设置文件内容与旧版一致。新版后台运行后，再次从命令行请求设置窗口，由现有实例打开“BPbar · 设置”，实际核对了五项设置与现有的 120 秒刷新间隔。

本机验证记录见 `evidence/repository-reorganization.json`。历次原始设备记录、恢复备份及运行资料均保留在本地。Windows 实际重新登录仍待验证。[早期真实单耳验证](battery-ui-validation.md) · [UI 2 历史验收](ui-design/ACCEPTANCE.md)

手机空闲断联问题（R02）已按 2026-11-27 的用户确认标记为已解决。

手动重连新增 14 项 WPF 断言，覆盖按钮目标、进度、失败可重试、成功后等待电量的状态、单耳连接与隐藏模式。深浅主题分别在 100%、125%、150%、200% 渲染。复现设备枚举结果写入失败后，诊断命令记录错误并以退出码 1 结束。真实 Windows 会话确认两台设备已配对并在线，且能按 FreeClip 的设备容器找到对应的音频控制接口。两台设备均处于连接状态，实际从断开到重新连接尚待验证。

实时设置版本通过 17 项协议断言和 131 项显示及 WPF 断言。深浅主题分别在四档比例下渲染。在 Windows 会话中用隔离的配置文件验证了实时写入、主题同步、断联卡片切换、托盘模式、电量刷新定时器、关闭后保留设置和失焦时保留窗口。登录启动的即时提交和失败回退由自动测试覆盖，实际重新登录尚待验证。

控件边框调整通过 17 项协议断言和 137 项显示及 WPF 断言。新增检查覆盖深浅主题中的按钮和设置字段焦点样式，以及真实 WPF 下拉弹层展开时的默认边框。离屏预览覆盖 100%、125%、150% 和 200%。

2026-11-28 完成共用层拆分。独立后端构建通过 17 项协议断言和 24 项后端断言，包含旧偏好保留和写入失败回退。全量测试另通过 116 项显示及 WPF 断言。重构前后的 45 张离屏预览逐文件 SHA-256 相同。

隔离启动检查通过，`--background` 写出首轮快照后正常退出，`--devices` 与 `--snapshot` 均生成诊断文件，原有设置副本保留各字段。本次测试会话枚举到 0 台蓝牙设备，`--snapshot` 返回 2 并生成四个无读数的分项。设备实机读数和重连需在设备可用时验证。

2026-12-01，设置预览通过 WinUI 3 x64 发布构建及仓库现有的 157 项断言。Windows 桌面在 125% 缩放下用独立实例和测试配置，验证了从面板、托盘与 `--settings` 进入设置、展开主题下拉、切换主题后重绘面板，以及切走、返回、最小化和关闭时的可见性。桌面测试日志保存在 `intermediates/settings-preview/`。
