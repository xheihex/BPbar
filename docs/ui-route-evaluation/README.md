# BPbar 的 Windows 界面路线评估

2026-12-05 · 需求基线为 `codex/organize-project-docs@114ba51`。本次工作包括核对源码和发布件、查看历史界面对照图、检索框架文档与开发者实测。文中 BPbar 的桌面操作和自动测试结果均取自既有验收记录。

## 选型意见

**现有两版继续并列比较。若同机使用时体验接近，优先选 Win32/GDI + Native AOT。** 它已经能以 3.07 MiB 的独立 EXE 交付，原版 WinUI 与 GDI 的卡片、菜单和下拉框也已有同数据对照图。若 WinUI 在设置预览、焦点、文字或动画上有用户清楚感知的优势，32.21 MiB 的 WinUI AOT 版本值得保留，取舍是每次启动外层 EXE 都会展开资源，以及仍需处理的托盘和重连兼容问题。两版均缺少按最新需求完成的桌面对比。

**新增框架中，最贴近本项目的是 MewUI 的 Direct2D 后端。** 现成的下拉框、数字输入、开关、电量条和弹层有机会省掉 GDI 版大量控件代码，同时保留 C# 和 Native AOT。它适合在两版体验都不理想，尤其是 GDI 的设置页和文字需要持续手工打磨时，成为第一个替代候选。若问题只出在中文字形或细线，现有 Win32 宿主局部使用 DirectWrite / Direct2D 的改动范围更小。若优先需要成熟的样式、键盘和无障碍体系，并能接受携带渲染库，Avalonia 是另一个有产品迁移实绩的选择。[MewUI Windows 样例与控件](https://mewui.aprillz.net/) · [Direct2D 与 GDI 互操作](https://learn.microsoft.com/en-us/windows/win32/direct2d/interoperability-overview) · [UniGetUI 维护方迁移回顾](https://devolutions.net/blog/development-evolutions-at-devolutions/)

## 分支状态

| 分支 | 状态与用途 |
| --- | --- |
| `codex/organize-project-docs@114ba51` | **需求文档已完成**。以其中的 `docs/requirements.md` 为准，下一步逐项核对前后端设计与实际调用路径。该提交相对 `main@a9bffb1` 在 `src/`、`tests/`、`tools/` 下无差异。 |
| `codex/portable-ui-rework@9ab8a1f` | Win32/GDI 与 GDI+ 的 Native AOT 实物，作为轻量路线的比较对象。 |
| `codex/winui-native-aot@df8a580` | 保留 XAML 控件的 WinUI 3 Native AOT 实物，作为另一比较对象。 |
| `codex/winui-exe-size@721fe77` | 早于上述两版的 WinUI 压缩实验，用于比较打包方式。 |

## 三次体积实验

| 已有产物 | 交付大小 | 目标机器实际承担的成本 | 已有证据 |
| --- | ---: | --- | --- |
| 常规 WinUI 自包含单文件，`721fe77` | 203.69 → **80.23 MiB** | 同一批二进制启用单文件压缩，运行时解包 | 523 个解包文件逐一比对路径和 SHA-256 全同。这一对可以单独归因于压缩。 |
| 同分支 Compact 实验 | **17.37 MiB**（18,208,768 B） | 已安装 .NET 10 Desktop Runtime x64，首次在程序旁展开。另有 5,734,519 B 的 7z 还需 Windows App Runtime | Compact 是附加实验，该分支的默认自包含交付仍为 80.23 MiB。 |
| GDI 便携单 EXE，`9ab8a1f` | **3.07 MiB**（3,213,824 B） | 无启动解包，使用 Windows 系统 DLL，无需另装 .NET 或 Windows App Runtime | 核对了归档 EXE。既有隔离验收覆盖旧设置、诊断和临时目录，便携 UI 66 项断言通过，另有桌面窗口消息验证。 |
| WinUI 3 AOT 单 EXE，`df8a580` | **32.21 MiB**（33,771,008 B） | 自带运行所需资源。外层原生启动器每次调用向独立临时目录展开 236 个文件、约 80.23 MiB。正常退出清理，异常中止可能残留 | 核对了当前 EXE。归档诊断读到两台设备四项有效电量；使用隔离通信名称的同源程序验证后台启动和再次调用打开设置。 |
| 同路线 AOT ZIP | **30.27 MiB**（31,743,573 B） | 完整解压运行。该批次 236 个文件合计 80.22 MiB，内层 EXE 为 22.12 MiB | ZIP 是另一种交付形式。只拿内层 EXE 无法启动完整界面。 |

两个 BPbar AOT 单 EXE 相差 **29.14 MiB，约 10.5 倍**。GDI 和 WinUI AOT 两支虽来自同一个 `main` 基线，却连同控件、托盘、运行库、压缩和互操作实现一起改变。这个比值适合回答用户要下载多大；内存、功耗、首次启动和面板响应各需独立测量。现行需求明确 x64 单文件，20 MB 与零解包是既有便携优化目标。最终以实际交互、正式需求和交付偏好共同决定。

来源可由 `git show 721fe77:docs/design-and-implementation.md`、`git show 9ab8a1f:docs/ui-design/PORTABLE-IMPLEMENTATION.md` 复核。WinUI AOT 的打包与运行记录见 `git show df8a580:docs/design-and-implementation.md`，启动器源码见 `git show df8a580:src/BPbar.Launcher/Program.cs`。

## 从现有界面能看出什么

两张归档图的**左栏是原 WinUI，右栏是 GDI 便携版**。浅色图中可直接对照“未连接”、设置字段与菜单字体，右侧字形边缘更硬，下拉箭头也更细。深色图里可比较开关轮廓、按钮文字和三行菜单的边缘。两边的三列电量、底部操作以及标题行上的离线按钮位置十分接近。采集和显示缩放都会影响观感，宜按原尺寸查看。[浅色原图](light.png) · [深色原图](dark.png)

125% 桌面的历史记录里，两个版本的面板均为 520×449 像素，菜单均为 355×245，三行下拉均为 240×148。设置客户区相差约一像素。图中的固定设备名、旧托盘默认值也反映了样例当时的版本。AOT 套件另有自己的离屏图，可核对其 XAML 控件；三种记录都无法说明鼠标点下后是否闪了一帧，或者键盘焦点是否曾被预览抢走。AOT 离屏图保存在原 AOT 工作树的 `intermediates/winui-native-aot/single-exe/ui-regression/`。

| 日常交互 | GDI 版 | WinUI 3 Native AOT 版 |
| --- | --- | --- |
| 托盘打开完整面板 | DWM 隐藏预绘、在显露之前准备父子窗口，按打开序号处理取消。真实窗口测过取消和菜单分层。完整上屏是否每次 ≤200 ms 待测。 | 保留 XAML、隐藏预热和首帧等待。现有 250 ms 回退仍可显露未完成布局的窗口，与新要求冲突。旧 WinUI 的首开 22.2 ms、再开 4.6 ms 是进程内调用到渲染回调的中位数。 |
| 下拉、键盘与无障碍 | 已有编辑控件、可访问节点、候选导航及设置回退。仅设置与下拉两个文件就有 1,127 行 C#。读屏完整播报和物理混合 DPI 待测。 | ComboBox、TextBox 和菜单已有系统交互基础，可沿用主题模板。AOT 的菜单打开测试曾间歇失败，原文件复测通过。具体原因和真实桌面概率未知。 |
| 读数变化和断联 | 当前从目标百分比直接计算每次绘制的长度。平滑接续、静止时停止重绘、离线淡出需要由前端负责。 | XAML 控件和合成动画有现成基础，但当前卡片仍有直接折叠及独立的读数着色路径。获得 AOT 发布件本身没有补上这些交互。 |
| 后端完整性 | 使用显式原生 COM 调用，已有可供两版参考的耳机重连路径。真实断开到重连待核验。 | 已验证真实电量查询。耳机手动重连仍使用依赖内置 COM 的路径，WinForms 托盘还放行了裁剪限制。正式选择前需分别验证。 |

WinUI 历史上十次打开的 DWM 状态与渲染先后顺序、原版桌面操作和 AOT 分支复测范围都有记录。[WinUI 首帧与桌面验收](../history/WINUI-ACCEPTANCE.md) · [当前首帧回退](../../src/BPbar.WinUI/Desktop/PanelPresentation.cs) · [当前读数更新](../../src/BPbar.WinUI/Views/BatteryReading.xaml.cs) · AOT 项目配置见 `git show df8a580:src/BPbar.WinUI/BPbar.WinUI.csproj`。

## 替代框架的适配度

下表的外部体积均为作者所列版本与口径。各个样例拥有不同功能，MB 与 MiB 沿用原单位。BPbar 本轮没有移植到这些框架。

| 候选 | 给 BPbar 带来的具体收益 | 需要付出的成本或验证的边界 |
| --- | --- | --- |
| **MewUI + Direct2D / DirectWrite** | .NET 10、纯 C#、Native AOT。Windows x64 的 Hello World 主 EXE 为 **3.65 MB**，完整控件 Gallery 主 EXE **8.83 MB**；同一框架的 GDI 后端分别为 3.59、8.74 MB。具备 ComboBox、NumericUpDown、ToggleSwitch、ProgressBar、原生弹出窗口和无主窗口常驻方式。可保留已有托盘及 Core。 | 现有 XAML 和 GDI 视图均需重写。作者说明小版本间 API 仍可能变化。框架自动化树默认关闭，需单独核验 Windows 讲述人、展开后的焦点和高对比度。样例的数字只覆盖其主程序。[作者公布的 Windows 数据与控件 Gallery](https://mewui.aprillz.net/) · [维护状态](https://github.com/aprillz/MewUI) · [自动化与字体开关](https://mewui.aprillz.net/docs/buildswitches/) · [原生弹层与无主窗口支持](https://github.com/aprillz/MewUI/releases) |
| **Avalonia + FluentTheme + Native AOT** | C#、声明式布局、主题、动画、键盘和自动化支持成熟。Windows 使用 Win32 宿主，可取得 HWND。已有实用程序 UniGetUI 从 WinUI 迁移到 Avalonia 的作者复盘。 | WinUI 模板须移植，FluentTheme 的字距和弹层需重新对照。Otto.Theme 的 x64 AOT Gallery 完整未压缩目录 **32.1 MiB**，其中 EXE 14.1 MiB，Skia、HarfBuzz、ANGLE 共 18.0 MiB。社区有静态链接方案，需另维护匹配的原生库。其 Windows 托盘菜单实现也会创建弹窗并监听失焦。[官方 AOT 文档](https://docs.avaloniaui.net/docs/deployment/native-aot) · [作者发布测量](https://github.com/keytrap-x86/Otto.Theme#native-aot) · [托盘实现](https://github.com/AvaloniaUI/Avalonia/blob/master/src/Windows/Avalonia.Win32/TrayIconImpl.cs) · [社区静态链接实践](https://github.com/AvaloniaUI/Avalonia/discussions/21660) |
| **现有 Win32 宿主 + 局部 Direct2D / DirectWrite** | 保留窗口、托盘、设置保存和键盘行为，先改善中文小字、圆角和电量条。可对现有 GDI 设备上下文画指定区域，依赖 Windows 自带图形组件。 | 属于既有 GDI 路线的改良方向。仍需自己处理动画、缩放、绘图资源重建和自绘区域的访问语义。若真正困难的是下拉与焦点，单换绘图 API 收益有限。[微软的互操作示例](https://learn.microsoft.com/en-us/windows/win32/direct2d/interoperability-overview) · [Windows 控件与 UI Automation](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-providersoverview) |
| **WiceAot** | Windows 专用 C# 组合引擎，可调用系统 Composition、Direct2D 和 DirectWrite。适合特别看重合成动画时比较。 | 自有控件与布局。采用前需为锁定的 .NET 10 核对兼容版本、读屏和分发条款。作者发布流程会尝试 UPX，下载 EXE 的数字需要核对压缩口径。[作者说明](https://github.com/aelyo-softworks/Wice) · [工程目标](https://github.com/aelyo-softworks/Wice/blob/main/WiceAot/WiceAot.csproj) · [发布流程](https://github.com/aelyo-softworks/Wice/blob/main/.github/workflows/build.yml) |
| **Slint、Qt Quick / Widgets** | Slint 和 Qt Quick 适合声明式动画，Qt Widgets 有成熟的桌面控件。Qt 已提供将 C# 后端接到 QML 的官方技术预览。 | Slint 的 C# 绑定属社区工作。Qt 的 C# Bridge 面向 QML，Widgets 仍涉及另外的互操作接口；Windows 部署还需清点平台插件、QML 和运行库。对已有两份可运行 C# 前端的 BPbar，迁移成本高。[Slint 官方支持语言](https://slint.dev/faqs) · [C# 绑定作者讨论](https://github.com/slint-ui/slint/discussions/3550) · [Qt Bridges 状态](https://doc.qt.io/qtbridges/) · [Qt C# 接口范围](https://doc.qt.io/qtbridge-csharp/introduction.html) · [Qt Windows 部署](https://doc.qt.io/qt-6/windows-deployment.html) |
| **WPF UI / WinForms / Eto、Tauri** | 前一组可接 C#，WPF 系列还有 BPbar 的历史 UI 可参考。Tauri 可快速实现网页样式和动画。 | WPF 与 WinForms 当前的 SDK 裁剪支持受限，Eto 在 Windows 优先用 WPF。Tauri 的小应用体积依赖目标机的 WebView2，离线携带运行时需另计。上述方案缺少相对两份现有成品的明确收益。[.NET 裁剪限制](https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/incompatibilities) · [Eto 的 Windows 后端](https://eto.picoe.ca/docs/quickstart/supported-platforms/) · [Tauri 的 Windows 分发](https://v2.tauri.app/distribute/windows-installer/) |

### MewUI 的源码构建约定

若选用 MewUI，BPbar 与用到的 MewUI 模块均从固定提交的源码构建。此次检查的版本为 0.22.1，提交为 `84dd74c88e752b26177da6c402baeb55a668c575`。Windows Direct2D 后端通过 `ProjectReference` 引用 Core 和 Win32 宿主，因此可以直接引用该后端工程，省去上游预编译的 MewUI NuGet 包、DLL 和 Gallery EXE。采用源码引用时，还应核对原先由 NuGet 的 `buildTransitive` 传递的构建设置。上游分析器与源码生成器也有工程源码，其编译依赖微软 Roslyn 包。此次核对了工程引用，源码编译与最终 EXE 验证留到路线试验阶段。[Direct2D 工程](https://github.com/aprillz/MewUI/blob/84dd74c88e752b26177da6c402baeb55a668c575/src/MewUI.Backend.Direct2D/MewUI.Backend.Direct2D.csproj) · [Core 工程与构建设置](https://github.com/aprillz/MewUI/blob/84dd74c88e752b26177da6c402baeb55a668c575/src/MewUI/MewUI.csproj)

### 开发者经历如何影响判断

- **文字可以单独改善。** TrafficMonitor 的维护记录提到，为特定任务栏窗口的字体锯齿增加 Direct2D，也单独修过多屏 DPI。对 BPbar，可先在实际屏幕核对 125% 和 150% 下的“未连接”、设备名、100% 数字与细边，再决定是否值得更换整个控件体系。[TrafficMonitor 更新记录](https://github.com/zhongyang219/TrafficMonitor/blob/master/UpdateLog/update_log_en-us.md)
- **首帧与焦点得靠真实窗口。** WinUI 应用开发者报告过深色窗口先闪白再出现内容。H.NotifyIcon 为 WinUI 提供多种菜单宿主，PowerToys 在显示原生托盘菜单前显式处理前台窗口。EarTrumpet 的维护者也修过高 DPI 下设备增多出现滚动条后的渲染错误和自动隐藏任务栏时的弹层高度。它们为 BPbar 提供了具体的复验场景。[WinUI 开发者反馈](https://github.com/microsoft/microsoft-ui-xaml/issues/7892) · [H.NotifyIcon](https://github.com/HavenDV/H.NotifyIcon#winui-context-menu) · [PowerToys 托盘代码](https://github.com/microsoft/PowerToys/blob/main/src/runner/tray_icon.cpp) · [EarTrumpet 更新记录](https://github.com/File-New-Project/EarTrumpet/blob/master/CHANGELOG.md)
- **已有产品也经历过视觉接近之后的打磨。** UniGetUI 的维护方回顾，第一版 Avalonia 前端已接近 WinUI 外观，之后仍花时间修整，约两个月后才移除旧前端。这一经历支持给 BPbar 保留可并排操作的两个版本；项目规模差异很大，工期须按 BPbar 另估。[Devolutions 迁移回顾](https://devolutions.net/blog/development-evolutions-at-devolutions/)
- **压缩收益取决于运行库如何交付。** 微软的 Contoso Camera 样例使用 Native AOT 后，框架依赖包约缩为原来的八分之一，自包含包约为二分之一。对于 BPbar，可比证据仍是上文列出的完整发布件和启动后实际展开的文件。[Windows App SDK 团队的原始测试](https://blogs.windows.com/windowsdeveloper/2024/09/04/whats-new-in-windows-app-sdk-1-6/)

## 已完成需求与设计、代码之间的差距

以下是本轮影响选型的抽查，完整需求审计仍是文档分支的下一项工作。复核对应版本可以直接使用 `git show 114ba51:docs/requirements.md`、`git show 114ba51:docs/frontend-design.md` 和 `git show 114ba51:docs/backend-design.md`。

| 已完成需求中的约定 | 设计或代码的现状 | 对路线比较的影响 |
| --- | --- | --- |
| 无配置时在用户本地目录写入空对象，默认 120 秒、汇总图标；从另一目录启动可读回同一历史 | 前端设计的持久化表和两个旧实现仍使用 EXE 旁的配置。共用 Settings 默认 60 秒、分设备图标，后端设计也记载了旧默认值。 | 两版应使用同一配置、设备历史和迁移规则。旧 JSON 能读回只验证了部分兼容性。 |
| 任意设备首次读到有效电量（含有效的 0%）才建档，使用 Windows 名称；删除后须重连且读到有效值才能再入列 | Reader 仍按两个名称匹配，DisplayModel 用固定组构造卡片，托盘按固定槽数创建图标。设计中的模块说明仍描述两台设备。设备协议特有的“0 表示未上报”还需保留。 | 不同框架展示同一组动态卡片和空状态，避免把旧名单或数据模型的问题算到界面头上。 |
| 两类卡片分别等高，读数与托盘按相同档位着色，变化从当前位置平滑过渡，隐藏时淡出 | 前端设计已说明目标和 WinUI 的差距。WinUI 仍有等待占位和按内容撑高；GDI 按当前读数直接绘条。 | 观察首次显示、连续刷新、断开及淡出过程中重新连接，检查卡片位置和未变电量条是否稳定。 |
| 每次首次及再次打开都在 200 ms 内完整可见，设置预览保留键盘焦点 | 设计已指出 WinUI 250 ms 回退及只看最终可见性的旧测试。GDI 已有预绘和取消逻辑，两版都缺同条件逐帧上屏数据。 | 同时量触发到完整内容的时间，记录中途隐藏、空白、抢焦点及漏收起。 |
| 全部控件和主题均用实线键盘焦点，设置页有可操作的仓库链接 | 前端设计写 HighVisibility，WinUI 入口仍设 DottedLine，GDI 多处仍用 DrawFocusRect。现有设置页也缺需求中的仓库入口。 | 历史下拉、Tab 回归及截图检查须按新标准解读。 |

## 哪些代码值得共用

两条分支都直接编译 `src/BPbar.Core/*.cs`。便携工程还直接链接了 WinUI 树中的 `Palette`、`PanelInputMonitor`、`TrayPlacement`。GDI 专用目录有 16 个 C# 文件、3,678 行；WinUI AOT 的前端目录有 30 个 C#/XAML 文件、2,430 行，外层启动器另计。行数包含空行和注释，反映的是现在需要照看的代码量。[WinUI 工程](../../src/BPbar.WinUI/BPbar.WinUI.csproj) · [输入监听](../../src/BPbar.WinUI/Desktop/PanelInputMonitor.cs) · [托盘位置](../../src/BPbar.WinUI/Desktop/TrayPlacement.cs)

- **优先共用设备与交互规则。** 设备发现、有效电量、历史、旧设置迁移、重连结果仅显示一次、托盘最低值和目标颜色可各有一处定义。新设备接入和四个阈值边界由同一组样例驱动两个前端。配置读写可共用序列化契约，诊断输出与常驻保存时机按正式需求核对。
- **已有 Windows 代码可按职责复用。** 两边都需要托盘事件、工作区定位、外部点击和失焦判定。GDI 分支的原生托盘及显式 COM 调用值得评估给 WinUI AOT 复用，可同时处理对 WinForms 和内置 COM 的依赖。直接搬用前须核对 HWND 所属线程、UI 调度及调用时机，并验证真实蓝牙重连。
- **控件和画面分别实现。** 可共享“显示什么、何时更新、目标值和颜色”，GDI 或 Direct2D 的画笔与计时、WinUI 的模板与合成、各自的键盘焦点和可访问节点可留在各自宿主。把这些强行包成统一控件库会扩大两版的共同维护面。

## 决定选型的同机对比

| 比较场景 | 可判断输赢的观察方法 |
| --- | --- |
| 真实托盘点击到完整首帧 | 同机、同屏、同缩放和同数据，交替打开两个版本。分别记录启动后立即首次唤出、预热后首次、再次唤出和跨屏。用带点击标记的桌面高帧率录像逐帧看背板、卡片或空状态与页脚是否一起出现。列逐次值及最大值，靠近 200 ms 时注明一帧的测量误差。EXE 启动、解包耗时另计。 |
| 设置预览与焦点 | 从已开面板进入设置，展开三个下拉、用方向键／Enter／Esc、输入刷新间隔、切换主题，再切出、回到设置、最小化。留意短暂闪灭、预览夺走键盘、两个 Esc 的次序、高对比度焦点，以及错误提示遮挡。 |
| 日常可读性与动作 | 同时看空列表、多设备、0%、100%、中英文长名、单耳、断联和重连。浅深主题下交替使用鼠标和键盘；在 125%／150% 和混合缩放双屏上核对字体、滚动、锚点、菜单命中和讲述人。让两版回放相同的电量升降、连续同值与淡出中重连，再由用户比较。 |
| 分发与常驻 | 同时列下载大小、完整运行文件、每次启动写入位置、是否需另装运行库。分别测冷启动、已常驻时打开面板、空闲 CPU 和私有工作集，并记录窗口状态、设备和刷新间隔。真机断开再重连另留一项。 |

当两版均满足交互要求且实际感受相近，GDI 的零解包和较小发布件足以决定选型。当用户明确偏好 WinUI 的交互且能接受其分发方式，选择 WinUI AOT 的依据同样充分。若两版共同失分在数据、预览规则或交互设计，应先核对共同问题。若失分集中在 GDI 的控件手感、WinUI 的包体和窗口呈现，再比较 MewUI 能否同时改善这两点。
