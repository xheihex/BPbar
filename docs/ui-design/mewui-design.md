# BPbar MewUI 首版设计

用户从通知区域查看和刷新已连接到本机的蓝牙设备电量。程序常驻时可以没有任何可见窗口。界面的验收依据是[正式需求](../requirements.md)和[尺寸、颜色及键盘操作规范](README.md)。本页记录技术选择及交互约定，已跑过的场景与发现的差距见[行动记录](../mewui-trial/action.md)。

下图来自本次 Windows x64 Native AOT 发布件的演示模式，使用固定的耳机和键盘样例。面板截自深色主题，设置截自通过键盘切换到浅色之后。

| 电量面板 | 设置 |
| --- | --- |
| ![深色面板显示三项耳机电量和一台键盘](mewui/panel-dark.png) | ![浅色设置窗口，键盘焦点位于外观主题字段](mewui/settings-light.png) |

## 为什么这样引用框架

| 上游事实 | BPbar 的选择 |
| --- | --- |
| Windows 元包还包含 GDI 和 MewVG；Direct2D 工程已经传递引用 Core 与 Win32。 | 只 ProjectReference Direct2D。从固定提交编译上游源码和编译时生成器。生成器与分析器使用 Roslyn，发布件无需 IDE 或 Roslyn。 |
| 以源码工程引用库时，NuGet 的 buildTransitive targets 不会自动到达应用。Automation 默认关闭，预览由环境变量打开。 | 应用显式导入上游 Core.targets，设置 MewUIAutomation=true、MEWUI_PREVIEW=0 并关闭热重载和开发工具。Windows 文字采用 DirectWrite。SVG 远程载入和 WebView2 属于另外的扩展工程。 |
| 框架允许无主窗口运行，Windows TrayIcon 自带菜单、键盘入口与通知区回调。 | 创建 MewUI 应用、注册 Win32 和 Direct2D，再创建一个桌面宿主。显式退出结束消息循环，关闭设置或收起面板后继续监控。托盘、面板菜单和设置使用同一个 UI 线程。 |
| Windows 点击坐标以设备像素返回，MewUI 布局按 DIP，焦点分别属于各自窗口。 | 根据输入点或设置窗所在屏幕取工作区和 DPI。把尺寸和边距换算到目标屏幕，窗口坐标与控件尺寸各转换一次。预览使用不激活显示，保留设置输入焦点。 |

固定版资料：[源码工程](https://github.com/aprillz/MewUI/blob/84dd74c88e752b26177da6c402baeb55a668c575/src/MewUI.Backend.Direct2D/MewUI.Backend.Direct2D.csproj) · [构建开关](https://github.com/aprillz/MewUI/blob/84dd74c88e752b26177da6c402baeb55a668c575/docs/BuildSwitches.md) · [生命周期](https://github.com/aprillz/MewUI/blob/84dd74c88e752b26177da6c402baeb55a668c575/docs/ApplicationLifecycle.md) · [托盘](https://github.com/aprillz/MewUI/blob/84dd74c88e752b26177da6c402baeb55a668c575/docs/TrayIcon.md) · [焦点与 Tab](https://github.com/aprillz/MewUI/blob/84dd74c88e752b26177da6c402baeb55a668c575/docs/FocusAndTabNavigation.md)

## 数据与职责

设备连接、查询、历史、重连和最低电量归 Core。展示层接收设备分组、查询时间、刷新状态和重连结果。读数变化可以重绘卡片，窗口打开无需等待蓝牙。后台发出的完成通知切回 UI 线程，供面板、托盘和设置预览共同更新。诊断入口可以在没有窗口的情况下执行。[后端接口与存储](../backend-design.md) · [MewUI 源码](../../src/BPbar.MewUI)

- 托盘汇总取在线有效读数，排除充电盒。耳机提供分耳状态时展示左右耳；专用通道暂不可用且整机仍连接时，若能读取同一设备的整体电量，就在原卡片显示来源和数值，保留充电盒一栏。分设备模式按可见设备分配图标，无可见项仍提供一个入口。色带按设备区分，背景按照与电量条共用的电量等级生成。
- 用稳定设备身份维护卡片，标题取 Windows 名称。按卡型保留固定高度和操作空间；未读到值与有效 0% 拥有不同的文字和目标色。显示前直接赋当前值，显示中再让发生变化的条过渡。需要释放整卡高度时，把窗口底边重新锚定至原工作区。
- 正常实例持有操作系统单实例句柄，重复启动将显示请求交给首个进程。演示和自动桌面测试使用独立会话及样例数据，避免演示操作影响真实历史和登录项。

## 面板高度与滚动

面板每次刷新都按耳机优先、组内名称升序核对实际子控件的位置。以设备身份复用卡片，把新卡插入对应位置。淡出的卡片在原排序中保留至动画完成。

先按目标屏幕的 DPI 把每张卡片换算为物理像素并分别取整，再加上卡间 12 DIP、上下各 20 DIP、底栏前 12 DIP 和底栏 54 DIP。这样连续多张 97 DIP 的卡片在分数缩放下也能完整显示。没有卡片时，卡区换成 64 DIP 高的空状态。100% 缩放下，空面板高 170 px，一张单电量卡高 203 px，一张多分项卡加一张单电量卡高 335 px。

取自然高度、完整屏高三分之二向下取整、工作区可用高度三者中的最小值。在托盘侧固定窗口的角，卡片增减时从这个角展开或收回。仅卡区使用纵向自动滚动条，短列表不预留滚动条位置，超过上限时仍可操作底栏。断联淡出结束才释放卡高，恢复短列表时清除旧的滚动偏移。位置、工作区和 DPI 改变时重新计算。[卡片测量](../../src/BPbar.MewUI/Views/BatteryView.cs) · [窗口定位](../../src/BPbar.MewUI/DesktopNative.cs) · [18 张卡片的桌面截图](mewui/panel-overflow.png)

## 托盘数字的绘制

每种目标像素尺寸都由 Direct2D 和 DirectWrite 直接绘制。实色铺满正方形，顶边色带贯穿全宽、高度占八分之一。色带下方采用 Segoe UI Bold，按原型缩放字形并居中。三位数使用较小字号；断联用按底色选择前景的破折号。汇总顶边为浅蓝色，首个多分项设备为蓝色，首个单电量设备为紫色。其余设备按同类设备在历史列表中的次序分配颜色，切换离线可见性或设备改名时沿用原色。读数和配色不变时复用该托盘位的图像。[绘制代码](../../src/BPbar.MewUI/TrayIconImage.cs) · [原型](prototype.svg)

![托盘原尺寸样张，从 16 到 64 像素，含 0、18、35、81、100 及深浅色断联状态](mewui/tray-icons.png)

## 窗口和焦点的设计约定

| 事件 | 界面与输入的预期 |
| --- | --- |
| 启动或收到后台数据 | 建立卡片和底栏，常规刷新在后台执行。预热期间窗口不应对用户可见，也不消费待展示的重连失败。 |
| 从托盘唤出 | 确定目标屏幕、准备最新布局、收到完整帧后显露。请求途中用户点击外部或切走时取消；稍后到达的旧回调应失效。 |
| 全局快捷键 | 默认 F9，自定义键行为相同。隐藏时在主任务栏所在屏幕打开，已显示时收起，准备首帧时取消。长按不重复切换。托盘左键仍只调用打开入口。 |
| 设置取得焦点 | 在同一屏幕托盘侧展示面板预览。下拉、键入、切换主题时仍由设置及其弹层接收输入。转入面板则按独立面板处理。外部切换、最小化、关闭设置时收起其预览。 |
| 菜单或下拉展开 | 面板和托盘菜单依次提供「立即刷新」「设置」「打开程序文件夹」「退出」。选中后先收起菜单，再执行命令。Esc 先关闭弹层，再按一次收起面板或设置。 |
| 用户请求重连 | Core 重新检查目标，在后台执行连接并刷新。卡片在操作期间禁用重连和删除。失败反馈独立于电量文本；确认实际打开后才消费一次。 |

面板的右键菜单是一个单独的 Win32 弹窗。面板为了隐藏任务栏按钮，也有自己的隐藏所有者。旧实现只检查最外层所有者，菜单内的鼠标按下被当成外部点击，面板会在菜单收到鼠标释放前收起。现在从命中窗口逐级检查所有者，遇到面板就保留这次点击；同一隐藏窗口下的其他窗口仍按外部点击处理。「打开程序文件夹」把当前 EXE 的目录交给 Windows Shell 打开。[点击归属判断](../../src/BPbar.WinUI/Desktop/PanelInputMonitor.cs) · [菜单命令](../../src/BPbar.MewUI/DesktopHost.cs)

MewUI 的 FrameRendered 表示框架完成一帧。DWM 合成、系统调度和显示器刷新仍在其后，200 ms 的需求单独用真实输入到实际内容上屏来验收。[上游渲染循环](https://github.com/aprillz/MewUI/blob/84dd74c88e752b26177da6c402baeb55a668c575/docs/RenderLoop.md)

## 设置与交互

登录启动在 Windows 当前用户下生效。主题、断联可见性、托盘模式和有效刷新间隔各自独立提交。编辑间隔时保留草稿及上次有效值；短暂停顿、Enter、移出焦点和关窗时提交有效输入。设置窗的错误随布局展开。仓库入口打开系统默认浏览器，资源使用本地内嵌图标。

设置窗口客户区宽 520 DIP，高度由内容决定。正常状态从顶边起依次是 20 DIP 留白、314 DIP 设置卡片（含描边）、32 DIP 仓库链接行，总高 366 DIP。16 DIP 图标在末行居中，距窗口内容底边约 8 DIP。校验错误出现在卡片与链接之间，按实际行数增高，超过 436 DIP 的客户区上限时可纵向滚动。改回有效值后，窗口恢复紧凑高度。原生标题栏的高度另计。[设置视图](../../src/BPbar.MewUI/Views/SettingsView.cs)

上方截图保留首版五项布局。当前第六行「面板快捷键」沿用刷新间隔的 196 DIP 控件区，输入框旁的 × 立即清除。即使其他应用拦截了按键，也可以输入键名并按 Enter 验证。报错后可重试或重设。[快捷键处理](../../src/BPbar.MewUI/PanelHotkey.cs)

上游 ComboBox 默认在字段下方展开，方向键会改变选值。BPbar 的 PreferenceChoice 复用字段和弹层生命周期，单独保留候选焦点。方向键只移动焦点，Enter 或点击后提交，Esc 返回字段。浮层按已选行与字段中线对齐，空间不足时限制在窗口范围内。讲述人的完整播报仍需在真实桌面验证。[BPbar 下拉控件](../../src/BPbar.MewUI/Views/PreferenceChoice.cs) · [上游 ComboBox 源码](https://github.com/aprillz/MewUI/blob/84dd74c88e752b26177da6c402baeb55a668c575/src/MewUI/Controls/ComboBox.cs)

## 实现入口

| 行为 | 负责模块 |
| --- | --- |
| 正常实例、诊断、隔离演示、消息循环 | [Program](../../src/BPbar.MewUI/Program.cs) 选择模式，[DesktopHost](../../src/BPbar.MewUI/DesktopHost.cs) 绑定定时器、后台回调与操作。Win32 宿主的 SynchronizationContext 将异步监控结果送回 UI 线程。 |
| 面板唤出或取消、设置预览切换 | [PanelHost](../../src/BPbar.MewUI/PanelHost.cs) 记录每次打开的序号，结合外部输入、前台窗口和 FrameRendered 决定何时显露；[DesktopNative](../../src/BPbar.MewUI/DesktopNative.cs) 处理目标工作区、DPI 和窗口遮盖。 |
| 托盘数字与卡片电量 | [TrayPresenter](../../src/BPbar.MewUI/TrayPresenter.cs) 生成不同像素大小的托盘图像；[BatteryView](../../src/BPbar.MewUI/Views/BatteryView.cs) 保留各卡的布局和动画状态。两者调用[同一配色](../../src/BPbar.MewUI/Views/BatteryColors.cs)。 |
| 偏好设置 | [SettingsView](../../src/BPbar.MewUI/Views/SettingsView.cs) 组合开关、三种下拉、限值文本框与清除和加减按钮，区分编辑草稿和已提交值。离屏测试通过真实控件输入路由验证提交与取消。[视图回归](../../tests/MewUiViewTests.cs) |
