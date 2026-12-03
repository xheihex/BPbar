# BPbar 前端设计与实现

BPbar 1.3.0 使用 C#、WinUI 3 和 .NET 10。前端负责 Windows 通知区域、窗口、用户操作和桌面持久化，由 `BPbar.Core` 提供蓝牙监控和设备数据。

[软件需求](requirements.md) · [界面规范与原型](ui-design/README.md) · [后端设计与实现](backend-design.md)

## 模块职责

| 模块 | 职责 |
| --- | --- |
| `DesktopEntry`、`Program`、`App`、`TrayApplication` | 处理命令行与单实例，启动 WinUI 调度线程，构造监控器、托盘和窗口，分派命令与刷新事件。[桌面入口](../src/BPbar.WinUI/Desktop/DesktopEntry.cs) · [应用入口](../src/BPbar.WinUI/App.xaml.cs) · [TrayApplication](../src/BPbar.WinUI/Desktop/TrayApplication.cs) |
| `BatteryWindow`、`PanelPresentation`、`PanelDismissal`、`PanelInputMonitor` | 定位面板，协调首帧、显露、焦点、关闭以及设置预览。[窗口宿主](../src/BPbar.WinUI/Desktop) |
| `BatteryView`、`DeviceCard`、`BatteryReading` | 根据设备分组更新卡片和电量，向宿主提交刷新、设置、重连或删除操作。[WinUI 视图](../src/BPbar.WinUI/Views) |
| `TrayIcons`、`TrayImage`、`Palette`、`TrayMenuWindow`、`TrayMenu` | 通过 WinForms `NotifyIcon` 提供托盘入口，绘制图标和提示，并打开 WinUI 菜单。[托盘图标](../src/BPbar.WinUI/Desktop/TrayIcons.cs) · [图标绘制](../src/BPbar.WinUI/Desktop/TrayImage.cs) · [配色](../src/BPbar.WinUI/Desktop/Palette.cs) · [托盘菜单宿主](../src/BPbar.WinUI/Desktop/TrayMenuWindow.cs) · [菜单视图](../src/BPbar.WinUI/Views/TrayMenu.xaml.cs) |
| `SettingsWindow`、`SettingsView`、共享主题 | 承载设置窗口，校验并提交设置，响应主题和错误提示尺寸变化，提供共用控件样式。[设置窗口](../src/BPbar.WinUI/Desktop/SettingsWindow.cs) · [设置视图](../src/BPbar.WinUI/Views/SettingsView.xaml.cs) · [Theme.xaml](../src/BPbar.WinUI/Ui/Theme.xaml) |
| `JsonFiles`、`Startup` | 读写配置和运行快照，维护当前用户登录启动项。[JSON 读写](../src/BPbar.WinUI/Desktop/JsonFiles.cs) · [登录启动](../src/BPbar.WinUI/Desktop/Startup.cs) |

## 与后端对接

WinUI 项目将 `src/BPbar.Core/` 的 C# 源码编译进应用。`TrayApplication` 和 `BatteryMonitor` 在同一进程内通过方法、属性、事件与委托对接。应用启动时安装 `DispatcherQueueSynchronizationContext`。宿主在该 UI 线程上调用监控器、处理状态事件和渲染，监控器把采样、连接检查与重连接口的后台操作交给线程池，再回到所属线程更新状态。[WinUI 项目文件](../src/BPbar.WinUI/BPbar.WinUI.csproj) · [应用入口](../src/BPbar.WinUI/App.xaml.cs) · [后端对接约定](backend-design.md#与前端对接)

| 操作 | 前端调用与输入 | 后端输出及前端处理 |
| --- | --- | --- |
| 启动与关闭 | `TrayApplication` 读取并规范化 `Settings`，将其和 `JsonFiles.SaveSettings`、`JsonFiles.SaveSnapshot` 注入 `BatteryMonitor`。订阅事件后调用 `Start()`。退出时停止定时器并调用 `Dispose()`。 | 首次快照产生前使用占位内容。监控器协调首次读取，退出时清理重连和限次读取。 |
| 被动连接检查与刷新 | 前端负责两个 `DispatcherQueueTimer`。连接检查定时器每 2 秒调用 `CheckConnections()`，常规刷新定时器按用户间隔调用 `Refresh()`。面板与菜单的刷新操作也调用 `Refresh()`。 | 监控器根据连接检查结果发起或排队补刷。`RefreshStarted` 时停止常规刷新定时器，更新面板并暂时禁用面板刷新按钮和两个菜单的刷新项。`RefreshCompleted(bool refreshPending)` 时重绘面板与托盘并恢复这些入口。仅在 `refreshPending` 为 `false` 时恢复常规刷新定时器，为 `true` 时监控器立即继续补刷。 |
| 设备数据到界面 | `TrayApplication` 从监控器读取 `Snapshot`、`Settings` 和 `IsRefreshing`。`BatteryView` 和 `TrayIcons` 调用 Core 的 `DisplayModel`。 | 两处用 `VisibleGroups` 取得可见设备。面板使用 `DeviceGroup` 与 `DeviceValue` 渲染，托盘按模式使用 `TrayPercent` 或 `OverallPercent`，另用 `CachedGroups` 组织汇总提示。 |
| 手动重连 | 设备卡将当前 `DeviceGroup` 交给 `ReconnectDevice(group)`。面板按设备地址调用 `GetReconnectDisplayStatus(address, preparingToShow)` 获取展示状态。 | `ReconnectStatusChanged` 触发面板更新，重连结果也可随刷新事件呈现。卡片根据 `Connecting`、`Failed`、`Connected` 或 `Idle` 更新状态文字及操作可用性。连接与读数的处理规则由后端维护。 |
| 面板可见性 | `BatteryWindow.DisplayStateChanged` 驱动 `SetReconnectPanelVisible(state == PanelDisplayState.Visible)`，面板更新时仅在 `Preparing` 传入 `preparingToShow = true`。 | `Preparing` 可获取下一次打开的待显示失败状态，成功显露为 `Visible` 时才记为一次打开。隐藏预热或取消唤出保留待显示提示。 |
| 删除设备缓存 | `DeviceCard` 通过宿主调用 `RemoveDevice(group, out error)`。 | 返回 `true` 时重新绘制面板与托盘。返回 `false` 时仅在有错误文本的情况下显示错误。若监控器复查发现设备已经连上，则启动刷新。 |
| 设置即时提交 | `SettingsView` 复制当前设置后提交。`TrayApplication` 调用 `ApplySettings(next)`，交给监控器保存用户偏好并保留当前设备地址和删除缓存列表。 | 返回 `null` 代表成功或偏好未变化。宿主在设置实例更新后才调整定时器或重绘。返回错误文本时保留已生效设置，设置窗口还原相应控件并显示错误。登录启动开关由宿主直接更新 Windows 注册表。 |

监控器接收新的刷新快照后调用注入的保存委托。写入失败记录到日志，内存快照仍可用于渲染。显式设置和删除操作使用返回值向对应窗口报告持久化失败。[监控器入口](../src/BPbar.Core/BatteryMonitor.cs) · [WinUI 对接代码](../src/BPbar.WinUI/Desktop/TrayApplication.cs) · [显示模型](../src/BPbar.Core/DisplayModel.cs)

## 电量面板与托盘

### 内容、定位与首帧

- `BatteryWindow` 使用透明宿主和单层圆角背板。根据鼠标所在显示器的工作区选取托盘侧锚点，设置预览使用设置窗口中心所在的显示器。卡片高度变化时重算客户区原点。按显示器缩放将 DIP 转为物理像素，通过原生窗口区域裁剪完整客户区。位置、窗口尺寸和裁剪半径一致时复用已有区域。[BatteryWindow](../src/BPbar.WinUI/Desktop/BatteryWindow.cs) · [NativeWindow](../src/BPbar.WinUI/Desktop/NativeWindow.cs) · [应用清单](../src/BPbar.WinUI/app.manifest)
- `PanelPresentation` 封装隐藏、首帧及显露。后台空闲时在 DWM 隐藏状态下预合成。唤出时，收到 `CompositionTarget.Rendered` 后检查 XAML 根已加载且尺寸与客户区匹配，再显露窗口。渲染事件缺失时用 250 毫秒的一次性回退，DWM 隐藏合成不可用时使用常规显示路径。宿主关闭系统窗口过渡。面板使用内存快照，电量读取在后台进行。[PanelPresentation](../src/BPbar.WinUI/Desktop/PanelPresentation.cs)
- 设备卡片与进度条常驻，刷新时就地更新。耳机和键盘的读数区域有最小高度，减少读数与不可用文字切换时的布局变动。有效读数写入原生进度条的 `Value`，无可用读数时清空进度。调整面板控件或布局时沿用共享主题、窗口宿主和呈现机制。等待时间较长的内容可先展示已有数据或占位，待后台数据就绪再更新。[读数更新](../src/BPbar.WinUI/Views/BatteryReading.xaml.cs) · [共享主题](../src/BPbar.WinUI/Ui/Theme.xaml)

### 焦点、菜单与设置预览

`PanelDismissal` 管理 `Hidden`、`Preparing` 和 `Visible`。`PanelInputMonitor` 在一次打开期间监听 Windows 前台变化和鼠标按下目标，从打开时的实际前台窗口开始跟踪。等待首帧时也可取消，隐藏或关闭时注销监听并淘汰过期回调。面板宿主的弹层算内部交互，Esc 依次关闭菜单和面板。菜单命令在弹层关闭后调度。[PanelDismissal](../src/BPbar.WinUI/Desktop/PanelDismissal.cs) · [PanelInputMonitor](../src/BPbar.WinUI/Desktop/PanelInputMonitor.cs) · [TrayMenu](../src/BPbar.WinUI/Views/TrayMenu.xaml.cs)

托盘菜单窗口以裁剪后的窗口为 `MenuFlyout` 提供 XAML 根，定位到鼠标处。托盘保持至少一个图标作为入口，数字和设备配色由 `TrayImage` 与 `Palette` 处理。[TrayMenuWindow](../src/BPbar.WinUI/Desktop/TrayMenuWindow.cs) · [TrayIcons](../src/BPbar.WinUI/Desktop/TrayIcons.cs) · [TrayImage](../src/BPbar.WinUI/Desktop/TrayImage.cs) · [Palette](../src/BPbar.WinUI/Desktop/Palette.cs)

设置复用同一个窗口。设置取得焦点后，检查稳定的前台窗口并启动预览。设置及其弹层属于内部交互，显露预览时保留设置窗口的焦点。焦点进入电量面板后转为普通面板会话。切出两者、最小化设置或关闭仍持有预览的设置窗口时，关闭预览或取消正在准备的显示。[设置窗口](../src/BPbar.WinUI/Desktop/SettingsWindow.cs) · [预览状态处理](../src/BPbar.WinUI/Desktop/PanelDismissal.cs)

## 设置控件与实时提交

`SettingsView` 在 UI 线程提交设置。主题、断联显示和托盘模式提交成功后重绘。修改刷新间隔会更新定时器，进行中的刷新完成后使用新间隔。连续编辑在约 250 毫秒后校验，Enter、离开输入框和关闭窗口会立即检查并提交有效值。重复选择跳过提交。写入失败时恢复相应控件的已生效值，并在窗口中展开错误区。[SettingsView](../src/BPbar.WinUI/Views/SettingsView.xaml.cs) · [SettingsWindow](../src/BPbar.WinUI/Desktop/SettingsWindow.cs)

- `CenteredTextBox` 把字段的垂直对齐应用到原生编辑区，`IntervalField` 使用 Segoe UI 和零垂直内边距。清除和键盘编辑沿用 TextBox 行为。[CenteredTextBox](../src/BPbar.WinUI/Ui/CenteredTextBox.cs)
- 三个下拉框共用 `SettingsChoice`。`PopupBorder` 使用 `CardSurface` 圆角和描边。字段和候选采用相同的 16 DIP 文字内缩，列表留白通过 `ItemsPresenter.Margin` 计入选中行定位。底色和短条由 `ComboBoxItem.IsSelected` 控制，悬停、按压和键盘焦点独立。定位、阴影、可访问性和提交由原生 ComboBox 负责。[共享模板](../src/BPbar.WinUI/Ui/Theme.xaml) · [界面规范](ui-design/README.md)

项目仓库链接的目标位置与主题样式见软件需求和原型。[设置需求](requirements.md#3-设置主题与导航) · [原型](ui-design/prototype.svg)

## 桌面持久化和诊断

| 位置或入口 | 数据与行为 |
| --- | --- |
| EXE 同目录的 `settings.json` | 保存设备地址、主题、托盘模式、断联显示、刷新间隔和移除缓存列表。路径来自启动进程的 EXE，保存通过同目录临时文件替换。沿用旧配置字段，配置缺失或无法解析时使用默认值。 |
| 当前用户 Windows `Run` 项 | `BPbar` 指向当前 EXE，带 `--background`。识别匹配同一安装位置的旧 `FreeClipBattery` 项。 |
| 应用目录上一级的 `intermediates/runtime/` | 保存 `app.log`、`latest.json` 和 `devices.json`。快照读写兼容旧日期格式。 |
| 单实例启动 | 保留原有互斥体和事件名称。重复启动时通知已有实例显示面板，传入 `--settings` 时通知已有实例显示设置。 |
| `--devices`、`--snapshot` | 由宿主分别直接调用 `BluetoothCatalog.List()` 或 `Reader.Read(settings)`，写入 `devices.json` 或 `latest.json`。`--snapshot` 同时读取和保存配置，可写入首次匹配到的设备地址。成功返回 0，快照含缺失读数时返回 2，异常返回 1 并记录日志。 |

[文件位置](../src/BPbar.Core/Files.cs) · [JSON 读写](../src/BPbar.WinUI/Desktop/JsonFiles.cs) · [登录启动](../src/BPbar.WinUI/Desktop/Startup.cs) · [诊断和单实例](../src/BPbar.WinUI/Desktop/DesktopEntry.cs)

## 构建与验证

`tools/Build.ps1` 使用仓库锁定的 .NET SDK 和 NuGet 依赖发布 Windows x64 自包含单文件。常规应用与 WinUI 回归测试使用不同的发布入口和目录，构建及测试保留 `-WinUI` 兼容参数。[构建与验证命令](../README.md#构建与验证)

`Test.ps1` 运行协议、后端和 WinUI 回归，WinUI 套件覆盖配置兼容、托盘绘图及界面交互，生成浅色、深色及 100%、125%、150%、200% 缩放的离屏预览。托盘、焦点、设置和登录启动在真实 Windows 会话验证，设备读数及连接行为由相应蓝牙实机场景复验。独立后端与协议套件使用 `Test.ps1 -CoreOnly`。[WinUI 验收与实测记录](history/WINUI-ACCEPTANCE.md) · [后端设计与实现](backend-design.md)

历史验收将自动断言、离屏渲染、桌面操作和蓝牙实机分开记录。基线 `a9bffb1` 已记录发布、全量自动测试及单 EXE 的 `--devices` 检查，真实设备电量和主动重连留待对应条件下复验。[迭代历史](history/README.md) · [基线验证](history/WINUI-ACCEPTANCE.md#2026-12-02-移除-wpf-后的验证)
