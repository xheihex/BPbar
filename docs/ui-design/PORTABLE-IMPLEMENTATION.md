# BPbar 便携版 UI 实现

便携版 `BPbar.exe` 使用 Win32、GDI 和 GDI+，编译为 Windows x64 Native AOT 单文件。界面以原 WinUI 3 的 XAML、[UI 2 设计规范](README.md)和[验收记录](WINUI-ACCEPTANCE.md)为基准。两个版本共用电量、设备分组、设置模型和重连反馈规则。

## 对照发现与实现

| 原版行为 | 移植初版的缺口 | 便携版实现 |
| --- | --- | --- |
| 隐藏预热与完整首帧 | 调起时直接显示窗口。等待期间无法取消，首次可见时间也和重连失败提示的消耗耦合。 | 空闲时在 DWM 隐藏状态预绘制。不启动外部输入监听。正常唤出先准备父子窗口，再在低优先级消息中显露。每次唤出有独立序号，外部点击、前台切换和关闭会使旧请求失效。DWM 隐藏不可用时，同步显示和绘制。 |
| 重连失败只在一次真正打开时显示 | 内容准备阶段无法获得下一次打开应显示的失败。 | 绘制首帧时查询待显示状态。只有真正显露后才通知共用层进入本次打开，取消则保留提示。托盘唤出和设置预览使用同一规则。 |
| 外部点击、前台切换与菜单分层收起 | 按钮轮询会漏掉短点击和不抢前台的窗口，设置预览还可能自动重新打开。 | 复用 Windows 前台事件和低级鼠标按下监听。监听范围限于准备中或可见的面板及菜单。外部点击按实际目标窗口判断，菜单与面板按 Esc 分层收起。系统拒绝焦点时保留原前台作为起点。 |
| 设置激活时的面板预览 | 轮询根据设置是否在前台反复补开面板，无法区分继续激活和重新激活。 | 设置重新获得焦点才启动预览，设置所属下拉视为内部。转到面板时预览变为普通面板。离开两者、最小化或关闭设置时结束预览。设置跨屏时跟随该屏幕的工作区。 |
| 托盘入口与靠边菜单 | 托盘键盘操作使用当前鼠标位置，汇总提示遗漏隐藏设备。靠边菜单没有预留阴影。 | 使用 Shell 回调中的图标编号、坐标或图标矩形选择显示器。禁用刷新时跳过该项，取消后把焦点还给对应托盘图标。汇总模式用完整缓存生成提示，两个弹层按工作区为系统阴影留边。显示设置变化时重算窗口位置。 |
| 刷新间隔的范围提示、延迟提交与失败回退 | 最后一次输入可被先前已排队的计时消息提前提交，短屏会剪裁错误提示或下方操作。 | 以最后一次编辑的时间为准，Enter、失焦和关闭可立即提交。无效输入保留已应用的间隔，加减从有效值开始，写入失败恢复已应用的值。短屏允许滚动设置内容。 |
| 键盘虚线焦点、高对比度与可访问控件 | 部分自绘控件会在鼠标点击后显示键盘提示，系统高对比度只覆盖了部分区域，设备读数和下拉候选没有原生可访问节点。 | 根据键盘和鼠标输入切换虚线焦点。面板、设置和弹层使用同一套 Windows 高对比度颜色。为下拉候选、当前值和数字输入提供原生可访问名称。面板以可点击穿透的只读 Windows 节点公开设备状态及各分项电量、更新时间、空状态和错误，并给重连和删除按钮加上设备名称。 |

## 模块

| 模块 | 职责 |
| --- | --- |
| [PortablePanel.cs](../../src/BPbar.Portable/PortablePanel.cs) · [PortablePanelPresentation.cs](../../src/BPbar.Portable/PortablePanelPresentation.cs) | 设备卡片、键盘横向电量条、滚动、原生裁剪、隐藏预绘制与可取消显露。 |
| [PortablePanelAccessibility.cs](../../src/BPbar.Portable/PortablePanelAccessibility.cs) | 面板的 Windows 可访问名称与只读节点。卡片移出滚动视口时隐藏对应节点。 |
| [PortableWindow.cs](../../src/BPbar.Portable/PortableWindow.cs) · [PortableTransientInput.cs](../../src/BPbar.Portable/PortableTransientInput.cs) | 窗口消息、焦点、预览会话、外部点击、缩放与工作区变化。 |
| [PortableSettings.cs](../../src/BPbar.Portable/PortableSettings.cs) · [PortableSettingsDropdown.cs](../../src/BPbar.Portable/PortableSettingsDropdown.cs) | 设置布局、即时提交与失败回退、数字输入、选中行对齐、下拉导航及原生可访问节点。 |
| [PortableMenu.cs](../../src/BPbar.Portable/PortableMenu.cs) · [NativeTray.cs](../../src/BPbar.Portable/NativeTray.cs) | 托盘数字、系统通知区事件、弹出菜单、主题配色和靠边定位。 |
| [NativeDrawing.cs](../../src/BPbar.Portable/NativeDrawing.cs) · [NativeRoundedDrawing.cs](../../src/BPbar.Portable/NativeRoundedDrawing.cs) | 深浅和系统高对比度资源、GDI 字体与缓冲、GDI+ 圆角。 |

电量面板保持 416 DIP 宽，以 20 DIP 外边距容纳设备卡片和页脚。耳机分三列，键盘使用单行横向电量条，断联操作位于卡片标题行。设置保留 Windows 标题栏和五行卡片。下拉在空间充足时对齐被选行，其余情况按工作区调整；菜单保持 284 DIP 宽，五个命令各高 36 DIP。Windows 原生文字和系统阴影随绘制路径及系统设置变化。

用户自定义应用图标和未来的仓库链接按[软件需求](../requirements.md)保留为后续事项。

## 验证

```powershell
.\tools\Test.ps1 -PortableUI
.\tools\Test-PortableRelease.ps1 -Executable .\app\BPbar.exe
```

`Test.ps1 -PortableUI` 运行蓝牙协议、共用后端和独立的 Native AOT 窗口测试。界面套件使用模拟焦点及鼠标目标、真实 Win32 窗口消息和受控设置写入，可覆盖取消首帧、重连反馈、设置预览、下拉键盘与原生可访问控件。日志位于 `intermediates/verification/portable-ui/results.txt`。

2026-12-03 的排版复验使用同一示例数据。深浅主题的面板、设置和下拉覆盖 100%、125%、150% 和 200% 离屏布局。在 Windows 125% 桌面环境中，便携版与原参考图的面板、菜单和三行下拉分别同为 520×449、355×245 和 240×148 像素，设置客户区分别为 632×378 和 633×379 像素。最终 EXE 的桌面消息测试覆盖从面板打开菜单、Esc 分层、下拉提交和取消、间隔即时保存及重开。

2026-12-04 补齐交互后的验证结果如下。

| 测试范围 | 结果 |
| --- | --- |
| Native AOT 便携 UI | 66 项断言通过。使用实际窗口验证了 DWM 隐形首帧、预热不监听、取消请求、菜单分层、设置预览、保存与回退、托盘数字和边缘、可访问名称与只读角色。高对比度使用系统颜色映射检查。 |
| Windows 桌面消息 | 用正式 EXE 的隔离副本验证面板、菜单、Esc 分层、下拉提交和取消。输入 `14` 后范围提示展开并保留 `120` 秒，使用键盘步进后提交 `121` 秒、收起提示，并在重开时保留设置。 |
| 共用与原 UI | 协议 17 项、后端 34 项、原 WinUI 115 项断言通过。 |
| 便携发布 | `BPbar.exe` 为 3,213,824 字节。独立 EXE、旧配置、两项诊断、临时目录与解包路径、登录启动项检查通过。 |

本轮尚未复测物理混合缩放双屏、讲述人完整朗读、Windows 实际重登或真实蓝牙重连。系统阴影由桌面合成，离屏绘制只检查工作区和边缘留白。
