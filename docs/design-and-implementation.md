# BPbar 设计与实现

BPbar 1.3.0 使用 WinUI 3 和 .NET 10，发布为 Windows x64 自包含单文件。面板、设置和菜单沿用 UI 2 原型，Windows 通知区域使用 `NotifyIcon`。[界面规范与原型](ui-design/README.md) · [软件需求](requirements.md)

## 模块与数据流

| 模块 | 职责 |
| --- | --- |
| [Reader.cs](../src/BPbar.Core/Reader.cs) · [BluetoothCatalog.cs](../src/BPbar.Core/BluetoothCatalog.cs) | 枚举 Windows 已知设备，读取设备电量并生成统一快照。 |
| [RfcommBatteryReader.cs](../src/BPbar.Core/RfcommBatteryReader.cs) | 查询 Windows 的连接状态，通过 RFCOMM 电量通道读取耳机并解析分项报文，管理失败退避。 |
| [KeyboardBatteryReader.cs](../src/BPbar.Core/KeyboardBatteryReader.cs) | 读取 Windows 设备电量属性，必要时用厂商 HID++ 接口取得键盘电量档位。 |
| [BluetoothReconnect.cs](../src/BPbar.Core/BluetoothReconnect.cs) | 处理手动重连，向 Windows 发送目标设备的连接请求并确认链路。 |
| [BatteryMonitor.cs](../src/BPbar.Core/BatteryMonitor.cs) · [ConnectionBatteryRead.cs](../src/BPbar.Core/ConnectionBatteryRead.cs) | 协调刷新、连接变化、限次重试和设备缓存。通过回调写入设置及快照，向前端发布刷新和重连状态。 |
| [DisplayModel.cs](../src/BPbar.Core/DisplayModel.cs) | 根据连接及读数状态对设备分组和过滤，并计算最低电量。 |
| [WinUI App](../src/BPbar.WinUI/App.xaml.cs) · [TrayApplication.cs](../src/BPbar.WinUI/Desktop/TrayApplication.cs) | 使用 WinUI 调度队列连接单实例入口、共用监控、托盘、设置和窗口。窗口的每显示器 DPI 感知由[应用清单](../src/BPbar.WinUI/app.manifest)声明。 |
| [DesktopEntry.cs](../src/BPbar.WinUI/Desktop/DesktopEntry.cs) · [JsonFiles.cs](../src/BPbar.WinUI/Desktop/JsonFiles.cs) · [Startup.cs](../src/BPbar.WinUI/Desktop/Startup.cs) | 单实例协调、诊断命令、设置持久化和登录启动。 |
| [TrayIcons.cs](../src/BPbar.WinUI/Desktop/TrayIcons.cs) · [TrayImage.cs](../src/BPbar.WinUI/Desktop/TrayImage.cs) · [Palette.cs](../src/BPbar.WinUI/Desktop/Palette.cs) | 更新通知区域图标，将电量和连接状态绘成对应色阶的 0–100 数字图标。 |
| [WinUI 视图](../src/BPbar.WinUI/Views) · [Theme.xaml](../src/BPbar.WinUI/Ui/Theme.xaml) | 电量读数使用原生 ProgressBar，设置使用 ToggleSwitch、ComboBox、输入框与 InfoBar，右键菜单使用 MenuFlyout。 |
| [BatteryWindow.cs](../src/BPbar.WinUI/Desktop/BatteryWindow.cs) · [PanelPresentation.cs](../src/BPbar.WinUI/Desktop/PanelPresentation.cs) | 窗口宿主管理位置与布局。呈现模块管理后台预热、等待首帧和显露窗口。 |
| [PanelDismissal.cs](../src/BPbar.WinUI/Desktop/PanelDismissal.cs) · [PanelInputMonitor.cs](../src/BPbar.WinUI/Desktop/PanelInputMonitor.cs) | 管理打开会话、失焦、外部点击、Esc 及监听生命周期。 |

`src/BPbar.Core/` 按源码编译到 WinUI 应用和独立的后端测试项目。前端在具有同步上下文的同一线程上调用 `BatteryMonitor` 并接收其通知，设备查询在线程池执行。前端负责定时触发刷新和连接检查，并在收到完成通知后安排下一次定时刷新。仅验证共用层时，`.\tools\Test.ps1 -CoreOnly` 使用 .NET 10 独立编译并运行协议和后端测试。

每轮读取先枚举 Windows 已知设备，首次未配置地址时用已支持的型号匹配设备。耳机和键盘读取并行，结果包含每个分项的连接状态、可空电量、采样时间、来源及诊断信息。前端调度线程接收刷新通知后更新面板和托盘。

## 蓝牙读取与状态

- **耳机。** 以 Windows 已知的电脑连接为前提，开电量通道前与释放通道后都复查状态，任一环节发现连接不可确认或已断开便丢弃读数。协议解析处理分片、合包、校验及无效字段。已支持设备的分耳字段将 0 解释为未上报，充电盒的 0 则是有效值。缺少分耳字段时，左右耳保持未知。
- **键盘。** 先确认电脑连接，再读取 Windows 设备电量属性。属性缺失时，只访问厂商定义的 HID++ 接口查询电量功能。键盘可返回电量档位或明确报告该功能缺失。
- **重试。** 每两秒被动检查 Windows 当前连接。一次新的连接最多读取三次，前两次失败后分别等 2 秒和 4 秒。耳机收齐分耳状态标记即可结束，包括明确未上报。键盘取得电量或确认不支持时结束。断开时取消该设备的重试。常规耳机查询失败按 2、4、8、10 分钟退避，手动刷新共用退避。断开时清除退避。
- **连接与数值独立。** 卡片标题根据已知的电脑链路显示“已连接”或“未连接”。托盘计算只取在线且确认有效的 0–100 读数，耳机只使用左右耳。隐藏模式保留尚未确定分耳状态的卡片，避免把暂时未知当成已确认断开。
- **缓存删除。** 点击“删除”时复查电脑连接。仍可移除时把规范化地址写入 `RemovedDeviceAddresses`，面板和托盘随即更新。重新连接后移出该列表。程序只修改自己的设置文件。
- **手动重连。** 主面板只在用户点击时发起请求。先复查目标地址的 Windows 配对及连接状态。FreeClip 按设备容器 ID 匹配经典蓝牙音频终结点，通过内核流属性请求重连。K380 向目标地址发起一次空口 HID 服务发现请求，由 Windows HID 驱动和键盘建立连接。键盘需处于可连接状态。[Windows 音频重连接口](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/kernel-streaming-considerations) · [Windows 蓝牙服务发现](https://learn.microsoft.com/en-us/windows/win32/bluetooth/bluetooth-and-wsalookupservicebegin-for-service-discovery)
- **重连反馈。** 请求在后台执行，随后在约 12 秒内连续采样两次以确认连接。键盘在服务发现链路关闭后再开始采样。后端按设备地址保存当前重连状态，忽略跨越手动请求的旧连接样本。确认连上后复用新连接的电量重试流程。Windows 请求异常写入运行日志，卡片按失败提示规则更新并恢复重连按钮。诊断命令 `--devices` 和 `--snapshot` 写日志并以退出码报告异常。

共用层把每个设备的失败结果关联到一次面板打开。结果返回时面板可见就使用当前打开序号，已收起就使用下一个序号。同一次打开期间刷新会保留提示。重试、确认连接和删除设备缓存都会清除该设备的旧失败提示。WinUI 在首帧准备阶段读取下一次打开所需的显示状态，显露窗口后才记为本次打开。预热和取消唤出均保留待显示的提示，设置窗口触发的面板预览沿用相同流程。[重连反馈状态](../src/BPbar.Core/ReconnectFeedback.cs) · [WinUI 面板控制器](../src/BPbar.WinUI/Desktop/PanelDismissal.cs)

## 界面与持久化

面板使用透明宿主和单层圆角背板，以背板描边和相邻窗口区分。电量数字用粗体 Segoe UI，真实尺寸以 DIP（设备独立像素）布局。面板按鼠标所在屏幕的工作区定位，响应窗口尺寸变化时同步重新计算原点，使隐藏或删除卡片后的边缘锚点保持一致。菜单先完成关闭，再调度可能切换焦点的命令。设置保留原生标题栏和关闭键，同一时间复用一个设置窗口。

WinUI 面板的内容与外层窗口分开。面板宿主按工作区、显示器比例和 XAML 所需高度计算客户区位置。圆角裁剪覆盖完整客户区，本轮验收修正了 GDI 圆角区域在右侧和底部少覆盖的像素。

WinUI 托盘实例空闲时在 DWM 隐藏状态下预合成电量面板，随后收起宿主窗口。唤出时重新核对目标工作区、缩放和内容高度。在目标位置、裁剪半径及原生窗口实际位置和大小一致时，复用窗口布局与圆角区域。电量读取继续在后台进行，面板显示内存中的电量结果。

`PanelPresentation` 使用通用 XAML 根和窗口客户端尺寸。每次从隐藏状态唤出时，窗口先在 DWM 隐藏状态下合成，收到 `CompositionTarget.Rendered` 且根布局尺寸匹配后才显露并激活。平台无法隐藏合成时采用常规激活。合成器未发送回调时，250 毫秒的一次性兜底会完成显示。主面板省去系统窗口过渡，各设备卡片可独立更新布局。[DWM 窗口属性](https://learn.microsoft.com/windows/win32/api/dwmapi/ne-dwmapi-dwmwindowattribute) · [WinUI 渲染完成事件](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.media.compositiontarget.rendered)

增加控件或调整布局时，在面板视图和共享主题中实现，继续使用窗口宿主的首帧呈现和收起模块。首帧耗时与实际控件和数据有关。耗时内容可先展示已有数据或占位，再在后台准备完成后更新。面板回归使用生产模板，覆盖预热、首帧等待、取消、再次唤出及失焦收起。[面板回归](../tests/WinUiTests.cs)

面板首次打开时，Windows 可能仍让原窗口保持前台。控制器从打开时的实际前台窗口开始跟踪，统一检查系统前台通知和鼠标按下目标。窗口显露前复查打开会话，等待首帧时的外部点击和前台切换可取消本次呈现。窗口和菜单焦点稳定后继续检查，拥有同一面板宿主的弹层视为面板内部。收起或销毁窗口时立即撤销输入监听，取消首帧等待，并淘汰上次展开留下的待执行检查。[WinUI 3 验收](ui-design/WINUI-ACCEPTANCE.md)

设置获得焦点时，`PanelDismissal` 读取稳定后的系统前台，以设置窗口所在屏幕作为电量面板的定位基准。预览沿用 `PanelPresentation` 的首帧渲染和一次性回退，显露时保留设置窗口焦点。预览期间，设置窗口及它拥有的弹层内的点击计为内部交互。焦点转到电量面板时，会话按普通面板规则继续。离开两者或关闭仍拥有预览的设置窗口时，收起面板并取消待完成的呈现。[设置预览验收](ui-design/WINUI-ACCEPTANCE.md#2026-12-02-设置窗口预览)

`app/settings.json` 保存设备地址、主题、断联显示、托盘模式、刷新间隔与删除缓存列表。设置通过同目录临时文件替换。登录启动使用当前用户的 Windows `Run` 项。为兼容旧版，程序保留原单实例通信对象名和旧启动项识别。诊断日志与最新快照在应用目录上一级的 `intermediates/runtime/`。WinUI 自包含版本以实际 EXE 的启动目录定位 `settings.json`，可继续读取旧版设置文件。

切换主题、断联设备显示和托盘模式后，设置文件立即更新，面板和托盘随即重绘。登录启动开关直接更新当前用户的 Windows 启动项。刷新间隔只调整定时器，正在读取电量时用新间隔安排下一次定时刷新。所有变更在同一个 UI 线程串行处理，跳过相同选项和边界处的重复加减。文本输入合并约 250 毫秒内的连续编辑，关闭窗口或离开输入框前会立即提交有效输入。写入失败时恢复对应控件的上一个生效值，并在窗口内显示错误。

WinUI 默认 `TextBox` 模板把编辑区拉伸到字段高度，文字从顶部内边距处开始绘制。`CenteredTextBox` 在应用原生模板时把字段的 `VerticalContentAlignment` 传给编辑区域。`IntervalField` 使用现有 Segoe UI 数字字体并清零垂直内边距。清除、输入焦点与编辑操作沿用原生行为。

旧 WinUI 设置下拉的实际 `PopupBorder.CornerRadius` 为零。三个设置字段共用 `SettingsChoice` 模板，弹层直接应用 `CardSurface` 的圆角及描边，保留滑动容器与选项模板。原生 `ComboBox` 负责浮层定位、阴影、可访问性和提交时机。[WinUI 下拉控件](https://learn.microsoft.com/windows/apps/design/controls/combo-box) · [设置控件](ui-design/README.md#设置控件) · [验收记录](ui-design/WINUI-ACCEPTANCE.md)

设置下拉的字段、浮层、选中底色与短竖条共用主题资源。收起和展开态的文字水平内缩量均为 16 DIP。浮层的垂直留白由 `ItemsPresenter.Margin` 提供，WinUI 在计算选中行位置时会计入它。选中底色和竖条绑定 `ComboBoxItem.IsSelected`，悬停、按压及焦点反馈由控件模板另外处理。这样方向键移动时仍可辨认已应用的选项。[WinUI 浮层布局实现](https://github.com/microsoft/microsoft-ui-xaml/blob/main/dxaml/xcp/dxaml/lib/ComboBox_Partial.cpp)

WinUI 应用配置虚线焦点样式，键盘导航时显示焦点提示。鼠标点击控件或展开选项列表时沿用控件的普通边框。

## 构建与验证

从仓库根目录运行 `Build.ps1` 生成 `app/BPbar-WinUI.exe`。`Test.ps1` 运行协议、后端、配置兼容、托盘绘图和 WinUI 测试。构建和测试共用根目录的 SDK 版本锁定。WinUI 使用锁定的 NuGet 版本，测试入口编译到独立的发布目录。常规发布只编译应用入口。两个脚本仍接受 `-WinUI` 参数。[构建命令](../README.md#构建与验证)

### WinUI 3 验证

[验收记录](ui-design/WINUI-ACCEPTANCE.md)列出 WinUI 自动回归、离屏渲染、桌面操作和蓝牙实机的各自覆盖范围。

移除 WPF 参考实现后，WinUI x64 单文件发布构建通过。自动验证通过 166 项断言，其中协议 17 项、后端 34 项、WinUI 套件 115 项。WinUI 套件包含原有的配置兼容和托盘绘图检查，并生成深浅主题四档比例的离屏渲染。仅含新 EXE 的目录通过 `--devices` 验证，退出码为 0 并生成可解析的设备列表。本次验证未复测真实设备电量和重连。发布时使用本机缓存的锁定依赖，NuGet 漏洞数据源未能访问（`NU1900`）。

### WinUI 3 Native AOT 实验

分支以 `a9bffb1` 为基线。传入 `PublishAot=true` 后，项目使用单独的依赖锁和中间目录编译 x64 原生 EXE，随包发布 Windows App SDK 的原生 DLL、PRI 和语言资源。默认构建入口继续生成常规 WinUI 单文件。[构建与打包](../README.md#构建与验证)

应用保留 WinUI 3 视图、XAML 模板和现有托盘。AOT 默认禁用反射式 JSON 序列化，首次运行 `--devices` 时写入失败。现为设置、快照和设备列表生成序列化元数据，沿用原有 JSON 字段及 `/Date(...)/` 时间格式。窗口从基类转换默认呈现器在原生构建中抛出 `InvalidCastException`，改由 WinUI 显式创建并设置同类型的 `OverlappedPresenter`。自定义文本框和测试应用声明为 `partial`，以供 C#/WinRT 生成互操作代码。

`NotifyIcon` 来自 Windows Forms。为保留托盘实现，本实验配置放行 `NETSDK1175`，编译器仍报告 Windows Forms、互操作及 XAML 绑定的 AOT 警告。FreeClip 手动重连使用 `Type.GetTypeFromCLSID` 与 `ComImport`，依赖 Native AOT 缺少的内置 COM 支持。本次未执行真实设备重连。[微软裁剪兼容性说明](https://learn.microsoft.com/dotnet/core/deploying/trimming/incompatibilities#windows-forms) · [Native AOT 限制](https://learn.microsoft.com/dotnet/core/deploying/native-aot/#limitations-of-native-aot-deployment)

2026-12-04 的本机验证结果如下。

- ZIP 为 30.27 MiB，解压后 236 个文件共 80.22 MiB，其中原生 EXE 为 22.12 MiB。逐文件比对了解压内容与发布目录，EXE 的 PE 架构为 AMD64，无 CLR 头。
- 当前桌面已有 BPbar 实例。另用仅更改单实例互斥锁和事件名称的临时构建运行生产入口 `--settings`，观察到“BPbar · 设置”窗口。进程加载了 `Microsoft.UI.Xaml.dll`，模块列表中没有 `coreclr.dll` 或 `clrjit.dll`。
- 直接运行解压后的 `--devices` 和 `--snapshot`，两个命令均返回 0，读到两台已配对设备和四项有效电量，生成的设置与快照 JSON 可解析。
- 协议 17 项、后端 34 项通过。常规及 Native AOT WinUI 套件均通过 116 项，包含托盘图标创建、切换和释放，以及深浅主题和四档比例的离屏渲染。AOT 首轮在深色托盘菜单打开检查处失败，使用同一测试 EXE 单独复测全部通过，间歇性失败原因未确认。

#### Native AOT 单 EXE 分发

在 .NET SDK 10.0.404 中，对本项目同时设置 `PublishAot=true`、`PublishSingleFile=true` 和 `IncludeAllContentForSelfExtract=true` 后，发布目录仍有 247 个文件，包含独立的 WinUI DLL 和 PRI。[单文件构建脚本](../tools/Publish-AotSingleFile.ps1)从全新的 AOT 发布目录生成 ZIP，并将其作为资源编入同样使用 Native AOT 的 [x64 启动器](../src/BPbar.Launcher/Program.cs)。

启动器为每次调用创建独立的用户临时目录，解包并启动原名为 `BPbar-WinUI.exe` 的子进程，传入外层 EXE 的绝对路径和用户参数。设置、诊断输出、“打开程序文件夹”和登录启动项均按外层路径定位。启动器等待子进程结束，将其退出码返回给调用方并清理本次解包目录。强制终止启动器或遇到外部文件锁时，临时目录可能残留。[路径定位](../src/BPbar.Core/Files.cs) · [登录启动](../src/BPbar.WinUI/Desktop/Startup.cs)

2026-12-04 在只含改名后单 EXE 的中文及空格路径中完成以下验证。

- 交付 EXE 为 33,771,008 字节（32.21 MiB），使用 AMD64 Windows GUI 原生 PE。运行时展开的 236 个文件合计 80.23 MiB。
- `--devices` 和 `--snapshot` 均返回 0，枚举到两台设备并取得四项有效电量。使用预置设置和无对应设备的地址再次运行时，主题和 133 秒刷新间隔保留，缺少电量的快照返回 2。运行结束后，测试目录只有外层 EXE 和 `settings.json`，各次解包目录均已清理。
- 协议和后端 51 项通过。使用相同打包入口生成的 WinUI 测试 EXE 在浅色托盘菜单检查上出现过一次失败，同一文件单独复测通过 116/116。
- 为保留桌面上的现有实例，另用同源单 EXE 隔离通信名称并增加定时正常退出。生产入口 `--background` 启动常驻实例，第二次调用 `--settings` 返回 0，并在该实例中打开“BPbar · 设置”。进程加载了 `Microsoft.UI.Xaml.dll`，未加载 CoreCLR 或 JIT。两个启动器均返回 0，各自的临时目录均已清理。原始验证记录位于本机 `evidence/winui-native-aot/single-exe/`。

### WPF 历史验证

2026-11-27 从独立目录重建 BPbar 1.3.0。17 项协议断言和 97 项显示逻辑及 WPF 断言全部通过。界面测试覆盖深浅两种主题和四档离屏渲染比例（100%、125%、150%、200%）。日志分别写入 `intermediates/verification/protocol/results.txt` 和 `intermediates/verification/display/results.txt`。

新程序在真实 Windows 会话中枚举到两台设备。单次电量快照显示左耳 96%、右耳未连接、充电盒 81%、键盘 90%。`--snapshot` 返回码 `2` 对应有分项缺少读数，并已生成完整快照。启动新版前核对迁移的设置文件内容与旧版一致。新版后台运行后，再次从命令行请求设置窗口，由现有实例打开“BPbar · 设置”，实际核对了五项设置与现有的 120 秒刷新间隔。

本机验证记录见 `evidence/repository-reorganization.json`。历次原始设备记录、恢复备份及运行资料均保留在本地。Windows 实际重新登录仍待验证。[早期真实单耳验证](battery-ui-validation.md) · [UI 2 历史验收](ui-design/ACCEPTANCE.md)

手机空闲断联问题（R02）已按 2026-11-27 的用户确认标记为已解决。

手动重连新增 14 项 WPF 断言，覆盖按钮目标、进度、失败可重试、成功后等待电量的状态、单耳连接与隐藏模式。深浅主题分别在 100%、125%、150%、200% 渲染。复现设备枚举结果写入失败后，诊断命令记录错误并以退出码 1 结束。真实 Windows 会话确认两台设备已配对并在线，且能按 FreeClip 的设备容器找到对应的音频控制接口。两台设备均处于连接状态，实际从断开到重新连接尚待验证。

实时设置版本通过 17 项协议断言和 131 项显示及 WPF 断言。深浅主题分别在四档比例下渲染。在 Windows 会话中用隔离的配置文件验证了实时写入、主题同步、断联卡片切换、托盘模式、电量刷新定时器、关闭后保留设置和失焦时保留窗口。登录启动的即时提交和失败回退由自动测试覆盖，实际重新登录尚待验证。

控件边框调整通过 17 项协议断言和 137 项显示及 WPF 断言。新增检查覆盖深浅主题中的按钮和设置字段焦点样式，以及真实 WPF 下拉弹层展开时的默认边框。离屏预览覆盖 100%、125%、150% 和 200%。

2026-11-28 完成共用层拆分。独立后端构建通过 17 项协议断言和 24 项后端断言，包含旧偏好保留和写入失败回退。全量测试另通过 116 项显示及 WPF 断言。重构前后的 45 张离屏预览逐文件 SHA-256 相同。

隔离启动检查通过，`--background` 写出首轮快照后正常退出，`--devices` 与 `--snapshot` 均生成诊断文件，原有设置副本保留各字段。本次测试会话枚举到 0 台蓝牙设备，`--snapshot` 返回 2 并生成四个无读数的分项。设备实机读数和重连需在设备可用时验证。

2026-12-01 的定时提示试验版本通过 WPF 构建、17 项协议断言、36 项后端断言和 116 项显示及 WPF 断言。新增后端断言覆盖 1 分钟边界、窗口首次重开、多设备独立计时、重试和状态清除。模拟失败还验证了到期通知能让 WPF 卡片在无电量刷新的情况下恢复“未连接”。

同日改为每次失败仅显示一次。WPF 构建及 17 项协议断言、33 项后端断言和 118 项显示及 WPF 断言通过。测试覆盖面板打开和收起时收到失败、再次打开、重新尝试、连接成功和清除设备缓存。深浅主题下验证了模拟失败的实际卡片状态。真实蓝牙重连失败场景待实测。
