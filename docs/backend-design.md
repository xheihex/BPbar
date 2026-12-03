# BPbar 后端设计与实现

`src/BPbar.Core/` 负责 Windows 蓝牙设备枚举、电量读取、刷新与重连协调，以及面板和托盘共用的显示模型。共用 C# 源码直接编译进 WinUI 桌面程序和独立核心测试项目，产品中的前后端在同一进程内调用。[WinUI 项目](../src/BPbar.WinUI/BPbar.WinUI.csproj) · [核心测试项目](../tests/CoreTests.csproj)

[软件需求](requirements.md) · [前端设计与实现](frontend-design.md) · [迭代历史](history/README.md)

## 模块职责

| 模块 | 职责 |
| --- | --- |
| [BluetoothCatalog](../src/BPbar.Core/BluetoothCatalog.cs) · [Reader](../src/BPbar.Core/Reader.cs) | 枚举 Windows 已知设备，匹配支持的型号，并行读取耳机和键盘并合并成快照。 |
| [RfcommBatteryReader](../src/BPbar.Core/RfcommBatteryReader.cs) · [KeyboardBatteryReader](../src/BPbar.Core/KeyboardBatteryReader.cs) | 实现 FreeClip 的 RFCOMM 电量查询与解码，以及 K380 的 Windows 电量属性与 HID++ 查询。 |
| [BatteryMonitor](../src/BPbar.Core/BatteryMonitor.cs) · [ConnectionBatteryRead](../src/BPbar.Core/ConnectionBatteryRead.cs) | 维护监控会话、刷新状态和设备缓存，协调被动连接检查与限次读取。 |
| [BluetoothReconnect](../src/BPbar.Core/BluetoothReconnect.cs) · [ReconnectFeedback](../src/BPbar.Core/ReconnectFeedback.cs) | 按设备发起手动重连，判定链路恢复，维护重连进度和失败提示的有效期。 |
| [Settings](../src/BPbar.Core/Settings.cs) · [Snapshot](../src/BPbar.Core/Snapshot.cs) · [DisplayModel](../src/BPbar.Core/DisplayModel.cs) | 定义配置和快照类型，提供设备分组、可见性、读数格式及托盘电量。 |
| [Files](../src/BPbar.Core/Files.cs) | 根据启动的 EXE 定位配置与运行记录，并写入滚动日志。 |

## 与前端对接

[TrayApplication](../src/BPbar.WinUI/Desktop/TrayApplication.cs) 是常驻模式的调用方。[前端对接说明](frontend-design.md#与后端对接)描述控件、定时器与这些方法的对应关系。

| 场景 | 前端调用 | 后端返回或通知 |
| --- | --- | --- |
| 启动、退出 | 启动时读取 `Settings` 并调用 `Normalize()`，将该对象和 `Action<Settings>`、`Action<Snapshot>` 保存回调传给 `new BatteryMonitor(...)`。订阅事件后调用 `Start()`，退出时调用 `Dispose()`。 | `Start()` 安排两台设备的首次读取并启动刷新。退出时取消重连和限次读取，正在返回的普通读取结果会被忽略。 |
| 刷新与检查连接 | 面板、菜单及轮询定时器调用 `Refresh()`。前端另用每 2 秒的定时器调用 `CheckConnections()`，后端在确认连接变化时触发刷新。 | `RefreshStarted` 表示进入读取，`IsRefreshing` 为真。`RefreshCompleted(bool refreshPending)` 表示本轮结束，取消或丢弃结果时仍可能触发，并继续使用原快照。参数为真时由后端立即续读，前端延后恢复常规轮询。参数为假时由前端按设置恢复轮询。 |
| 更新可见状态 | 从 `BatteryMonitor.Settings`、`Snapshot`、`IsRefreshing` 读取已提交状态。`DisplayModel` 为面板与托盘提供设备分组、有效性和汇总规则。 | 首次结果产生前 `Snapshot` 可为空。目标界面以 `HasLiveBattery` 和 `BatteryText` 取得每个分项的有效百分比或「未连接」。`IsRefreshing` 控制刷新入口。动画的起点、进度与面板可见性由前端处理。 |
| 应用设置 | 前端从当前配置复制，填入变更后的偏好并调用 `ApplySettings(next)`。 | 返回 `null` 表示提交成功或偏好无变化，变更成功时替换 `Settings` 对象。保存失败返回错误文字，保留原配置。 |
| 删除设备缓存 | 把待删除的可见 `DeviceGroup` 传给 `RemoveDevice(group, out error)`。 | 返回 `true` 后可重绘。返回 `false` 且有错误文字时由前端提示，`false` 加空错误表示本次未删除。 |
| 手动重连 | 把选中的 `DeviceGroup` 传给 `ReconnectDevice(group)`。在 `ReconnectStatusChanged` 或刷新事件中，以地址调用 `GetReconnectDisplayStatus(address, preparingToShow)`。 | `Idle`、`Connecting`、`Failed` 和 `Connected` 是操作反馈，供前端控制按钮与一次性失败提示。确认重连后触发读取，分项电量仍以有效快照为准。设计中只保留有调用方的双参数监控器入口。 |
| 面板生命周期 | `PanelDisplayState.Visible` 时调用 `SetReconnectPanelVisible(true)`，其余状态传入 `false`。`Preparing` 阶段读反馈时传 `preparingToShow: true`。 | 只在实际进入可见状态时推进打开序号。隐藏预热或取消打开保留待显示的失败提示。 |

WinUI 在拥有 `DispatcherQueueSynchronizationContext` 的 UI 线程创建监控器、调用方法并接收通知。监控器通过 `Task.Run` 执行设备读取、连接状态轮询和重连，等待结束后回到调用方的同步上下文提交状态、执行保存回调并通知前端。刷新进行中会忽略重复的 `Refresh()` 调用。此时检测到连接变化或拿到重连结果，可标记为本轮结束后的续读。[WinUI 应用入口](../src/BPbar.WinUI/App.xaml.cs) · [监控会话实现](../src/BPbar.Core/BatteryMonitor.cs)

常驻模式由桌面宿主提供 `JsonFiles.SaveSettings` 和 `JsonFiles.SaveSnapshot`。后端负责决定保存时机与失败处理。修改偏好或删除缓存时，写入失败会保留原有状态并返回错误。普通刷新中，保存配置或快照失败各自写入日志，内存快照仍可用于更新界面。读取异常则生成带错误状态的快照。JSON 格式、配置位置及启动入口见[前端设计与实现](frontend-design.md)。

诊断模式由 `DesktopEntry` 直接调用共用层。`--devices` 获取 `CatalogDevice[]`，`--snapshot` 读取独立的配置副本，调用 `Reader.Read(settings)` 生成单轮 `Snapshot`。`Reader` 可以在副本上补全设备地址。目标设计只输出诊断快照，避免并发诊断用旧副本覆盖常驻程序新保存的设置。当前宿主仍调用 `SaveSettings`，需要在诊断路径移除此调用。[诊断入口](../src/BPbar.WinUI/Desktop/DesktopEntry.cs)

## 设备读取与刷新

1. `BluetoothCatalog` 读取 Windows 已知设备，射频搜寻保持关闭。设置尚无地址时，`Reader` 用设备名中的 `FreeClip` 或 `K380` 匹配。两路并行读取后合并结果。
2. **FreeClip。** 只有 Windows 确认设备已连接电脑时才发起只读查询。打开 RFCOMM 通道前、释放通道后及两路读数合并前复查电脑链路，链路未确认时跳过查询或丢弃读数。协议解析处理分片、合包、校验和无效字段。分耳字段中的 0 表示未上报，字段缺失时连接状态未知，充电盒的 0 为有效读数。
3. **K380。** 确认电脑链路后优先读取 Windows 设备电量属性，结果可能来自系统缓存。必要时通过同一设备的厂商 HID++ 电量功能查询电量档位。
4. **快照提交。** `Snapshot` 记录 `CheckedUtc`、设备地址和 `DeviceValue[]`，分项顺序是左耳、右耳、充电盒和 K380 键盘。每个分项提供 `ConnectionKnown`、`Connected`、可空的 `Percent`、采样时间、来源和诊断状态。刷新提交后保存快照和匹配到的设备地址，再通知前端。

每台设备在新连接后的限次读取最多执行三次，第二、三次前分别等待 2 秒和 4 秒。耳机取得左右耳状态标记即可结束，明确未上报也算已知。键盘取得电量或确认不支持读取时结束。设备断开会取消该设备的限次读取。后端会丢弃已取消的刷新结果，并过滤跨越重连或缓存删除的旧连接检查。定时与手动刷新共用 FreeClip 的 2、4、8、10 分钟失败退避，检测到断开时清除退避。[限次读取](../src/BPbar.Core/ConnectionBatteryRead.cs) · [刷新与连接检查](../src/BPbar.Core/BatteryMonitor.cs)

## 设备分组与配置状态

- `DisplayModel` 区分整机电脑链路、分耳在线状态和有效电量。电脑链路供设备操作和缓存恢复使用。分耳状态未知时保留卡片，每个可见分项按有效性显示电量或「未连接」。充电盒采用设备最近上报的有效读数，只供面板展示。托盘只取已确认在线的有效值，FreeClip 取左右耳最低值。保留这些内部区别可避免旧电量被计入汇总。
- `Settings` 将 `Theme`、`PollSeconds`、`HideDisconnected`、`SeparateIcons` 作为用户偏好。默认跟随系统，每 60 秒刷新，保留断联设备并分设备显示托盘。界面初次加载时将刷新间隔约束在 15–3600 秒，主题值约束为 `System`、`Light` 或 `Dark`。
- `EarbudAddress`、`KeyboardAddress` 和 `RemovedDeviceAddresses` 是监控会话维护的设备状态。提交用户偏好时，以会话中的最新设备状态为准。删除缓存前复查目标仍可见且断联，并查验 Windows 链路。成功后只记录规范化地址，不改变 Windows 配对。重新确认连接后恢复该项，随刷新保存。

### 首次发现与配置保存（目标设计）

- 当前 `BluetoothLinkState.Observe` 对新地址的第一次采样只建立基准。若启动时地址为空，首次刷新识别地址后到下次检查之间发生连接变化，就可能漏掉补刷。首次提交新地址时应以本轮已确认的**电脑链路**建立基准；如果本轮链路未知，则在首次取得确定样本时安排一次补刷。沿用现有按地址的观察、合并续读及取消逻辑，避免用分耳缺失或缺少百分比推断整机断开。[刷新与连接检查](../src/BPbar.Core/BatteryMonitor.cs)
- 当前普通刷新每轮调用 `saveSettings`。目标是初次建档、用户偏好变化、设备地址变化、删除或恢复缓存列表时保存设置。普通电量更新只保存快照。宿主提供初次建档所需的文件状态，监控器在保存成功后才标记此次设置已写入；刷新中的写入失败留到后续刷新重试。显式修改或删除失败仍按原契约返回错误。
- 回归场景包括首次发现时离线、首次轮询前已上线；诊断采样同时修改偏好；连续同值刷新；首次建档失败后重试；设备地址或缓存恢复后重启。分别检查有没有及时补刷，以及磁盘上的配置是否保留最后一次成功修改。

## 手动重连与反馈

`BluetoothReconnect` 校验目标地址并复查 Windows 配对和连接。FreeClip 按设备容器 ID 匹配经典蓝牙音频终结点，经内核流属性请求连接。K380 向对应地址发起一次 HID 服务发现，等待临时连接释放后再采样，设备链路由 Windows HID 驱动与键盘建立。发起请求后约 12 秒内获取两个连续在线样本，确认成功后安排新连接读数。异常记录在日志，前端从模型读取反馈。[Windows 音频重连接口](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/kernel-streaming-considerations) · [Windows 蓝牙服务发现](https://learn.microsoft.com/en-us/windows/win32/bluetooth/bluetooth-and-wsalookupservicebegin-for-service-discovery)

`ReconnectFeedback` 按规范化地址保存状态。面板可见时的失败挂到本次打开，面板隐藏时的失败挂到下次打开。该次打开期间刷新仍可读到失败。面板实际显示后才计入打开次数，之后再打开且仍断联时按普通状态显示。重试、确认连接和删除缓存会清除旧失败状态。[重连反馈实现](../src/BPbar.Core/ReconnectFeedback.cs)

## 核心验证

从仓库根目录运行 `.\tools\Test.ps1 -CoreOnly`，执行协议和后端测试，包含报文解析、单耳与未知状态的模型投影、限次读取、断开取消、配置保存失败及重连反馈。完整测试另外运行桌面配置兼容、托盘和 WinUI 检查。运行方式见[构建与验证](../README.md#构建与验证)，历次自动与实机结果见[历史验收](history/README.md#验收档案)及[现行基线验收](history/WINUI-ACCEPTANCE.md#2026-12-02-移除-wpf-后的验证)。
