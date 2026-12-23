# BPbar 前端设计与实现

本分支的首版前端使用 C#、MewUI 和 Direct2D。下文保留 WinUI 3 的实现说明，便于复验共用后端和对照两种窗口行为。[MewUI 窗口、控件及源码设计](ui-design/mewui-design.md) · [首版验收记录](mewui-trial/action.md)

[软件需求](requirements.md) · [界面规范与原型](ui-design/README.md) · [后端设计与实现](backend-design.md)

电量面板按可见卡片的高度和固定底栏收紧。MewUI 与 WinUI 共用目标屏高三分之二的物理像素上限，并将窗口限制在可用工作区内。MewUI 在目标 DPI 下逐卡测量，只在超限时显示卡片区滚动条。设置窗口按内容高度伸缩，托盘按原型字体分别绘制各尺寸的数字图标。[窗口定位](../src/BPbar.WinUI/Desktop/TrayPlacement.cs) · [MewUI 设计](ui-design/mewui-design.md)

## 模块职责

| 模块 | 职责 |
| --- | --- |
| `DesktopEntry`、`Program`、`App`、`TrayApplication` | 处理命令行与单实例，启动 WinUI 调度线程，构造监控器、托盘和窗口，分派命令与刷新事件。[桌面入口](../src/BPbar.WinUI/Desktop/DesktopEntry.cs) · [应用入口](../src/BPbar.WinUI/App.xaml.cs) · [TrayApplication](../src/BPbar.WinUI/Desktop/TrayApplication.cs) |
| `BatteryWindow`、`PanelPresentation`、`PanelDismissal`、`PanelInputMonitor` | 定位并预热面板，协调完整内容的显露、焦点、收起及设置预览。[窗口宿主](../src/BPbar.WinUI/Desktop) |
| `BatteryView`、`DeviceCard`、`BatteryReading` | 根据设备分组更新卡片和电量，向宿主提交刷新、设置、重连或删除操作。[WinUI 视图](../src/BPbar.WinUI/Views) |
| `TrayIcons`、`TrayImage`、`Palette`、`TrayMenuWindow`、`TrayMenu` | 通过 WinForms `NotifyIcon` 提供托盘入口，绘制图标和提示，并打开 WinUI 菜单。[托盘图标](../src/BPbar.WinUI/Desktop/TrayIcons.cs) · [图标绘制](../src/BPbar.WinUI/Desktop/TrayImage.cs) · [配色](../src/BPbar.WinUI/Desktop/Palette.cs) · [托盘菜单宿主](../src/BPbar.WinUI/Desktop/TrayMenuWindow.cs) · [菜单视图](../src/BPbar.WinUI/Views/TrayMenu.xaml.cs) |
| `SettingsWindow`、`SettingsView`、共享主题 | 承载设置窗口，校验并提交设置，响应主题和错误提示尺寸变化，提供共用控件样式。[设置窗口](../src/BPbar.WinUI/Desktop/SettingsWindow.cs) · [设置视图](../src/BPbar.WinUI/Views/SettingsView.xaml.cs) · [Theme.xaml](../src/BPbar.WinUI/Ui/Theme.xaml) |
| `JsonFiles`、`Startup` | 读写配置和运行快照，维护当前用户登录启动项。[共用 JSON 读写](../src/BPbar.Core/JsonFiles.cs) · [WinUI 登录启动](../src/BPbar.WinUI/Desktop/Startup.cs) |

## 与后端对接

WinUI 项目将 `src/BPbar.Core/` 的 C# 源码编译进应用。`TrayApplication` 和 `BatteryMonitor` 在同一进程内通过方法、属性、事件与委托对接。应用启动时安装 `DispatcherQueueSynchronizationContext`。宿主在该 UI 线程上调用监控器、处理状态事件和渲染，监控器把采样、连接检查与重连接口的后台操作交给线程池，再回到所属线程更新状态。[WinUI 项目文件](../src/BPbar.WinUI/BPbar.WinUI.csproj) · [应用入口](../src/BPbar.WinUI/App.xaml.cs) · [后端对接约定](backend-design.md#与前端对接)

| 操作 | 前端调用与输入 | 后端输出及前端处理 |
| --- | --- | --- |
| 启动与关闭 | `TrayApplication` 读取并规范化 `Settings`，注入 `JsonFiles.SaveSettings` 和 `JsonFiles.SaveSnapshot`，订阅事件并调用 `Start()`。退出时停止定时器并调用 `Dispose()`。 | 首次快照可为空。面板使用相同的分项显示规则，监控器在后台安排读取。 |
| 被动连接检查与刷新 | 前端负责两个 `DispatcherQueueTimer`。连接检查定时器每 2 秒调用 `CheckConnections()`，常规刷新定时器按用户间隔调用 `Refresh()`。面板与菜单的刷新操作也调用 `Refresh()`。 | 监控器根据连接检查结果发起或排队补刷。`RefreshStarted` 时停止常规刷新定时器，更新面板并暂时禁用面板刷新按钮和两个菜单的刷新项。`RefreshCompleted(bool refreshPending)` 时重绘面板与托盘并恢复这些入口。仅在 `refreshPending` 为 `false` 时恢复常规刷新定时器，为 `true` 时监控器立即继续补刷。 |
| 设备数据到界面 | `TrayApplication` 从监控器读取 `Snapshot`、`Settings` 和 `IsRefreshing`。视图复用 Core 的 `DisplayModel`。 | 面板按可见组渲染 `DeviceGroup` 与 `DeviceValue`。当 `ShowsHeadsetBattery` 生效时，整机读数替代左右耳两栏，卡片保留充电盒；托盘从同一设备组取值。托盘当前分别调用 `VisibleGroups`、`CachedGroups` 和 `OverallPercent`。目标是在单次托盘渲染中只构造一份分组，再得到缓存提示、可见图标与在线最低值；沿用 Core 的过滤规则及充电盒排除逻辑。设备标识仍用于选择顶边颜色，绘图方法只接收最终颜色、电量等实际使用的参数。 |
| 手动重连 | 设备卡经宿主调用 `ReconnectDevice(group)`，在 `ReconnectStatusChanged` 或刷新事件后读取 `GetReconnectDisplayStatus(address, preparingToShow)`。 | `Connecting` 禁用该卡的重连和删除，`Failed` 触发独立的操作提示，`Connected` 后自动刷新。分项文字和电量只取自读数。 |
| 面板可见性 | `BatteryWindow.DisplayStateChanged` 驱动 `SetReconnectPanelVisible(state == PanelDisplayState.Visible)`，面板更新时仅在 `Preparing` 传入 `preparingToShow = true`。 | `Preparing` 可获取下一次打开的待显示失败状态，成功显露为 `Visible` 时才记为一次打开。隐藏预热或取消唤出保留待显示提示。 |
| 删除设备缓存 | `DeviceCard` 通过宿主调用 `RemoveDevice(group, out error)`。 | 返回 `true` 时重新绘制面板与托盘。返回 `false` 时仅在有错误文本的情况下显示错误。若监控器复查发现设备已经连上，则启动刷新。 |
| 设置即时提交 | `SettingsView` 复制当前设置后提交。`TrayApplication` 调用 `ApplySettings(next)`，交给监控器保存用户偏好并保留当前设备地址和删除缓存列表。 | 返回 `null` 代表成功或偏好未变化。宿主在设置实例更新后才调整定时器或重绘。返回错误文本时保留已生效设置，设置窗口还原相应控件并显示错误。登录启动开关由宿主直接更新 Windows 注册表。 |

监控器接收新的刷新快照后调用注入的保存委托。写入失败记录到日志，内存快照仍可用于渲染。显式设置和删除操作使用返回值向对应窗口报告持久化失败。[监控器入口](../src/BPbar.Core/BatteryMonitor.cs) · [WinUI 对接代码](../src/BPbar.WinUI/Desktop/TrayApplication.cs) · [显示模型](../src/BPbar.Core/DisplayModel.cs)

## 电量面板与托盘

两个前端均使用 `DisplayModel.PanelOrder` 排列卡片。耳机排在最前，两组内均按当前区域的显示名称升序排列，忽略大小写，同名按地址排序。离线保留的卡片沿用保存的类别和名称。此排序用于面板，托盘分设备标识色仍按原有历史顺序分配。

### 面板打开与同步展示

MewUI 主版在 UI 线程预热面板，使用隐藏期间仍保留的 HWND 调用 `RegisterHotKey`，以 `MOD_NOREPEAT` 阻止长按连发。收到 `WM_HOTKEY` 时核对注册 ID、虚拟键和修饰键。退出时注销。演示、冒烟和诊断模式均不抢占正式快捷键。

只有快捷键走 `PanelHost.ToggleFromHotkey`。依据实际的 `Visible` 和 `Preparing` 判断，避免独立开关状态与托盘、Esc 或失焦操作不同步。面板可见或准备中时走 `Hide`，使未完成的首帧回调失效。隐藏时由主任务栏中心选择通知区域所在屏幕，取不到任务栏时回退到光标，沿用 `Show` 的工作区和 DPI 定位。托盘左键继续通过 `DesktopHost.OpenPanel` 直接调用 `Show`。[桌面宿主](../src/BPbar.MewUI/DesktopHost.cs) · [面板宿主](../src/BPbar.MewUI/PanelHost.cs) · [定位](../src/BPbar.MewUI/DesktopNative.cs)

- `BatteryWindow` 使用透明宿主和单层圆角背板。根据鼠标所在显示器的工作区选取托盘侧锚点，设置预览使用设置窗口中心所在的显示器。卡片高度变化时重算客户区原点。按显示器缩放将 DIP 转为物理像素，通过原生窗口区域裁剪完整客户区。位置、窗口尺寸和裁剪半径一致时复用已有区域。[BatteryWindow](../src/BPbar.WinUI/Desktop/BatteryWindow.cs) · [NativeWindow](../src/BPbar.WinUI/Desktop/NativeWindow.cs) · [应用清单](../src/BPbar.WinUI/app.manifest)
- **打开路径（目标设计）。** 启动时先用当前内存数据构造完整视图。后台启动时在 UI 线程空闲期间隐藏预热，完成绑定、测量和合成。隐藏期间随快照和主题更新内容。唤出时复用已就绪的视图，按目标屏幕的 DPI 和工作区校正布局，背板、卡片（或空状态）和底栏一起显露。首次唤出早于预热完成时，立即在本次打开路径完成必要布局和合成；蓝牙查询、文件读写和动画均不阻塞显示。显示前取消时沿用当前会话的取消逻辑。
- **时间与就绪条件。** 从打开操作触发到整块内容在桌面可见，首次及再次打开每次均须 ≤200 毫秒。已预热且内容与布局仍有效时直接显露；内容或 DPI 改变时仅更新受影响部分。在无法使用 DWM 隐藏合成的路径也须先准备完整内容。现有 `PanelPresentation` 在每次隐藏后唤出时重新等渲染通知，250 毫秒回退可以直接显露未就绪窗口。该路径及允许此行为的测试均需替换，缩短定时器本身不能验收此项需求。[呈现实现](../src/BPbar.WinUI/Desktop/PanelPresentation.cs) · [当前测试](../tests/WinUiTests.cs)

### 分项显示与电量条动画（目标设计）

- 面板与托盘共用前端的档位取色入口 `Palette.Level`。托盘传入图标所代表的有效百分比，各 `BatteryReading` 传入本分项的有效百分比，将返回的同一颜色转换为 WinUI 填充画刷。读数与主题任一变化都重新计算目标色，面板的动画过渡到该色。高对比度时由同一入口解析系统颜色，两处随系统设置一起更新。当前托盘调用 `Level`，面板由 `ShowError`、`ShowPaused` 和主题资源单独取色，深色主题的实际色值有差异。实现时合并这两条取色路径；顶边设备标识色和空轨道继续使用各自的资源。[托盘配色](../src/BPbar.WinUI/Desktop/Palette.cs) · [当前读数控件](../src/BPbar.WinUI/Views/BatteryReading.xaml.cs)
- 复用 `DeviceCard` 的标题和操作区，按设备定义的电量结构选择两种固定高度布局：多子单元 120 DIP，单电量 97 DIP。类型由设备支持的分项决定，当前有效读数个数只影响对应分项的内容。两种布局均固定外框高度，标题行预留 28 DIP 的按钮位置，失败提示与按钮同排；内容在各自固定的读数区更新。现行 XAML 由内容撑高，落地时需对整卡设置高度，并断言各状态的 `ActualHeight`。[卡片布局](../src/BPbar.WinUI/Views/DeviceCard.xaml) · [界面规范](ui-design/README.md#电量面板)
- `BatteryView` 复用常驻卡片。`DeviceCard` 对左右耳、充电盒和键盘沿用 `DisplayModel.HasLiveBattery` 与 `BatteryText`。有效时显示百分比，否则显示「未连接」与空轨道；0% 是有效电量。空快照同样处理。卡片标题保留设备名与可用操作，首次采样前底栏预留更新时间位置。读取进度仅影响刷新操作的可用性，重连失败在操作区独立反馈。
- `TrayApplication` 将现有面板可见性传给视图。隐藏、准备显示和重新打开时直接应用当前值。面板已可见时，`BatteryReading` 比较同一分项的旧目标与新目标，复用同一套填充长度和颜色过渡。首次取得有效值时从空轨道过渡到读数；升降从当前屏幕上的长度继续；保留断联卡片时文字立即改为「未连接」，填充平滑退回灰色空轨道。连续更新接续当前动画，相同目标跳过。键盘横排与耳机列共用此逻辑。
- 「隐藏断联设备」时，`BatteryView` 比较前后可见分组，断联卡片及电量条一起淡出，期间停止响应卡片操作。结束后才折叠并通知宿主调整面板高度、托盘侧位置和空状态。淡出期间若重连则取消旧收尾回调并更新原卡片；面板收起时直接提交最终布局。用户删除缓存或更改过滤设置仍立即更新。
- **实现差距。** 当前 `BatteryReading` 单独处理 `pending` 并写入破折号，`DeviceCard` 拼接连接中文字，`BatteryView` 在首读前显示等待提示并直接折叠已过滤的卡片。后续实现需移除上述展示分支，并为可见期间的过渡补上验证。[读数更新](../src/BPbar.WinUI/Views/BatteryReading.xaml.cs) · [设备卡片](../src/BPbar.WinUI/Views/DeviceCard.xaml.cs) · [面板视图](../src/BPbar.WinUI/Views/BatteryView.xaml.cs)

### 焦点、菜单与设置预览

`PanelDismissal` 管理 `Hidden`、`Preparing` 和 `Visible`。`PanelInputMonitor` 在打开期间监听 Windows 前台变化和鼠标按下目标，从打开时的实际前台窗口开始跟踪。面板显露前也可取消，隐藏或关闭时注销监听并淘汰过期回调。面板宿主的弹层算内部交互，Esc 依次关闭菜单和面板。菜单命令在弹层关闭后调度。[PanelDismissal](../src/BPbar.WinUI/Desktop/PanelDismissal.cs) · [PanelInputMonitor](../src/BPbar.WinUI/Desktop/PanelInputMonitor.cs) · [TrayMenu](../src/BPbar.WinUI/Views/TrayMenu.xaml.cs)

托盘菜单窗口以裁剪后的窗口为 `MenuFlyout` 提供 XAML 根，定位到鼠标处。托盘保持至少一个图标作为入口，数字和设备配色由 `TrayImage` 与 `Palette` 处理。[TrayMenuWindow](../src/BPbar.WinUI/Desktop/TrayMenuWindow.cs) · [TrayIcons](../src/BPbar.WinUI/Desktop/TrayIcons.cs) · [TrayImage](../src/BPbar.WinUI/Desktop/TrayImage.cs) · [Palette](../src/BPbar.WinUI/Desktop/Palette.cs)

设置复用同一个窗口。设置取得焦点时，已显示的面板直接转为同屏预览并校正位置，保持可见且不抢键盘焦点。已隐藏时才走打开流程。设置及其弹层属于内部交互，焦点移入面板后转为普通面板会话。切到外部、最小化或关闭仍持有预览的设置窗口时，关闭预览或取消打开。当前分支的测试只看最终可见性，应补查从面板打开设置的整个过程中没有中途隐藏或再次显露。已有修复参考提交 `d7eed3a`。[预览状态处理](../src/BPbar.WinUI/Desktop/PanelDismissal.cs)

应用级键盘焦点使用 WinUI 的 `FocusVisualKind.HighVisibility` 实线轮廓，面板、设置和菜单沿用同一规则。所有控件的常态、悬停、按压与焦点边缘均不使用虚线。下拉列表的已选短条与键盘焦点分别显示。[应用入口](../src/BPbar.WinUI/App.xaml.cs)

## 设置控件与实时提交

MewUI 将快捷键规范为 `Ctrl+Alt+Shift+Win` 顺序的可选修饰键和一个主键。保留键名输入，便于配置被系统或其他应用拦截的按键。启动注册失败时保留配置，在托盘悬停提示和设置中报告，可按 Enter 重试。改键先用另一 ID 注册候选，再调用 `BatteryMonitor.ApplySettings` 保存，成功后释放旧键。若注册失败则跳过保存，写入失败只注销候选。清除时先保存空字符串再释放绑定。其他偏好独立提交。[注册与校验](../src/BPbar.MewUI/PanelHotkey.cs) · [主版设置](../src/BPbar.MewUI/Views/SettingsView.cs) · [注册回归测试](../tests/MewUiHotkeyTests.cs)

`SettingsView` 在 UI 线程提交设置。主题、断联显示和托盘模式提交成功后重绘。修改刷新间隔会更新定时器，进行中的刷新完成后使用新间隔。连续编辑在约 250 毫秒后校验，Enter、离开输入框和关闭窗口会立即检查并提交有效值。重复选择跳过提交。写入失败时恢复相应控件的已生效值，并在窗口中展开错误区。[SettingsView](../src/BPbar.WinUI/Views/SettingsView.xaml.cs) · [SettingsWindow](../src/BPbar.WinUI/Desktop/SettingsWindow.cs)

- `CenteredTextBox` 把字段的垂直对齐应用到原生编辑区，`IntervalField` 使用 Segoe UI 和零垂直内边距。清除和键盘编辑沿用 TextBox 行为。[CenteredTextBox](../src/BPbar.WinUI/Ui/CenteredTextBox.cs)
- 三个下拉框共用 `SettingsChoice`。`PopupBorder` 使用 `CardSurface` 圆角和描边。字段和候选采用相同的 16 DIP 文字内缩，列表留白通过 `ItemsPresenter.Margin` 计入选中行定位。底色和短条由 `ComboBoxItem.IsSelected` 控制，悬停、按压和键盘焦点独立。定位、阴影、可访问性和提交由原生 ComboBox 负责。[共享模板](../src/BPbar.WinUI/Ui/Theme.xaml) · [界面规范](ui-design/README.md)

设置页目标设计在五项设置卡片下方预留独立一行，居中放置一个可用键盘触发的链接。左侧 GitHub 图标与文字 `xheihex/BPbar` 同属一个点击区域，均取当前主题正文色，通过系统默认浏览器打开仓库。窗口按该行和错误提示的实际高度布局。当前 `SettingsView` 尚缺此入口。[设置视图](../src/BPbar.WinUI/Views/SettingsView.xaml) · [原型](ui-design/prototype.svg)

## 桌面持久化和诊断

| 位置或入口 | 数据与行为 |
| --- | --- |
| `%LOCALAPPDATA%\BPbar\settings.json` | 保存已入列设备的 Windows 名称、身份及用户设置。同一用户移动 EXE 后继续读原配置。新的保存先写同目录临时文件，再替换目标。首次启动与旧格式的具体规则见[后端设计](backend-design.md)。 |
| 当前用户 Windows `Run` 项 | `BPbar` 指向当前 EXE，带 `--background`。识别匹配同一安装位置的旧 `FreeClipBattery` 项。 |
| 应用目录上一级的 `intermediates/runtime/` | 保存 `app.log`、`latest.json` 和 `devices.json`。快照读写兼容旧日期格式。 |
| 单实例启动 | 保留原有互斥体和事件名称。重复启动时通知已有实例显示面板，传入 `--settings` 时通知已有实例显示设置。 |
| `--devices`、`--snapshot` | 分别调用 `BluetoothCatalog.List()` 或 `Reader.Read(settings)` 输出诊断结果。采样使用独立的设置副本，设备历史由常驻监控器提交。快照含至少一项在线有效读数时返回 0，全部缺失返回 2，执行异常返回 1 并记录日志。 |

[文件位置](../src/BPbar.Core/Files.cs) · [JSON 读写](../src/BPbar.Core/JsonFiles.cs) · [登录启动](../src/BPbar.WinUI/Desktop/Startup.cs) · [诊断和单实例](../src/BPbar.WinUI/Desktop/DesktopEntry.cs)

## 构建与验证

面板快捷键切换版通过 Windows x64 Native AOT 构建、21 项协议断言、103 项后端断言、211 项 MewUI 断言及演示桌面冒烟。两个隐藏窗口实际注册并争用组合键，覆盖失败回滚、清除、释放及旧消息过滤。设置页在 100% 和 150% 缩放下离屏验证深浅主题、错误展开与重新编辑。

快捷键从重复激活改为切换显隐后，扩展了 `DesktopHost.StartSmoke` 的桌面回归。验证准备首帧时再按取消，托盘打开入口重复调用保持可见，热键收起后可再开。另用独立测试窗口注册组合键，定向投递 `WM_HOTKEY`，观察到托盘侧打开、第二次收起、第三次重开、快速连按两次保持隐藏及禁用后忽略旧消息。为避免干扰日常实例，未在正式桌面发送 F9。物理长按、跨屏和端到端时延仍需实测。此次桌面冒烟未取得设置前台，未验证前台预览。

默认的 MewUI 构建交付 Windows x64 自包含单文件 `app/BPbar.exe`，单文件目录已通过 `--devices` 实测。WinUI 分支入口为 `Build.ps1 -WinUI`，生成 `app/BPbar-WinUI.exe`。[MewUI 项目](../src/BPbar.MewUI/BPbar.MewUI.csproj) · [WinUI 项目](../src/BPbar.WinUI/BPbar.WinUI.csproj) · [构建和验证结果](mewui-trial/action.md)

`Test.ps1` 运行协议、后端和 MewUI 回归。`Test.ps1 -WinUI` 运行 WinUI 套件，覆盖配置兼容、托盘绘图及界面交互，生成浅色、深色及 100%、125%、150%、200% 缩放的离屏预览。独立后端与协议套件使用 `Test.ps1 -CoreOnly`。[WinUI 验收与实测记录](history/WINUI-ACCEPTANCE.md) · [后端设计与实现](backend-design.md)

新增验收应在真实 Windows 桌面记录触发与整块内容可见的时间，分开测试启动后立即打开、已预热后首次打开、再次打开及跨 DPI 显示。逐次核对 200 毫秒上限，并用逐帧录制检查有无空背板或分步加载。使用可控快照复验两态、升降、断联、淡出期间重连及相同读数刷新，再在桌面复核动画。历史断言和离屏图无法证明上述时延或动画已达标。[历史基线](history/WINUI-ACCEPTANCE.md#2026-12-02-移除-wpf-后的验证)
