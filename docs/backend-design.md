# BPbar 后端设计与实现

MewUI 和 WinUI 将同一份 C# 监控代码编译进各自的 Windows 程序。后端只交付设备身份、读数、用户偏好和重连状态。界面可以在蓝牙查询尚未结束时显示现有快照，设置窗口和托盘始终订阅同一个监控会话。[软件需求](requirements.md) · [MewUI 试验设计](ui-design/mewui-design.md) · [前端设计](frontend-design.md)

## 从设备发现到入列

1. 常驻程序启动时读取用户配置并执行首次刷新。连接检查定时器每两秒枚举 Windows 已知经典蓝牙设备，枚举参数关闭射频搜寻。监控器比较两次已连接地址集合，新增地址安排限次读取，消失地址取消该地址的待执行或进行中的限次读取，并安排刷新。用户手动刷新和定时刷新走同一条路径。[设备枚举](../src/BPbar.Core/BluetoothCatalog.cs) · [刷新协调](../src/BPbar.Core/BatteryMonitor.cs)
2. 读取层为每个连接到本机的地址选择读数来源。普通设备先按 Windows 设备容器读取系统电量属性。HID++ 回退通过容器、VID、PID 和厂商 HID 集合筛选已适配的 Logitech 设备。FreeClip 的多分项来自既有 Huawei 只读 RFCOMM 查询。设备名称和旧地址仅用于识别对应的专用协议。可读的其他型号经通用属性通道入列。[设备读取](../src/BPbar.Core/Reader.cs) · [Windows 属性与 HID++](../src/BPbar.Core/KeyboardBatteryReader.cs) · [RFCOMM 与协议解码](../src/BPbar.Core/RfcommBatteryReader.cs)
3. 一个新的电脑连接最多读取三次，第二、三次分别等待 2、4 秒。耳机常规刷新遇到通道错误或只有设备汇总时沿用此上限。取得分项报告（含明确不可用）、链路断开或取消时提前结束。同一地址串行读取，整轮通道失败才按 2、4、8、10 分钟退避，手动刷新也遵守剩余时间。成功读取或新连接重置退避。所有设备本轮 I/O 完成后再复查电脑链路。[限次读取](../src/BPbar.Core/ConnectionBatteryRead.cs) · [耳机查询会话](../src/BPbar.Core/EarbudQuerySession.cs)
4. 首个有效的 0–100% 读数、确认的电脑连接和 Windows 显示名称共同建立历史。地址是身份键，两个同名设备可分别入列。历史持有入列时的名称、单电量或分耳结构、音频类型及最近的盒电量。已有设备缺失读数仍保留记录。删除后需重新满足入列条件，再采用当时的 Windows 名称。[历史提交](../src/BPbar.Core/Reader.cs) · [数据结构](../src/BPbar.Core/Snapshot.cs)

FreeClip 专用通道退避时，旧实现没有尝试该设备的 Windows 电量属性，整机仍连接也会丢失托盘读数。现在保留三项原始分耳、充电盒数据，并在设备组的可选字段 `HeadsetBattery` 中单独保存本次可用的整体读数。两耳可用性均未知时，优先使用 Huawei 响应中的整体电量，其次通过已连接地址对应的 Windows 设备容器读取系统电量属性。系统值可能来自缓存，时间戳表示本次读取属性的时间。明确报告两耳不可用、连接中断或最终链路复查失败时，均排除整体读数。该路径仅访问本机现有属性，原 RFCOMM 查询退避保持有效。旧快照缺少该字段时仍按原有分项展示。
当前枚举范围由 Windows 经典蓝牙 API 决定。仅通过 Bluetooth Low Energy 广播、GATT Battery Service 或其他厂商私有协议提供电量的设备，仍需要相应的枚举和读取适配。Windows 设备属性可能是系统缓存，不能据此推断分耳实时在线。[Microsoft 的设备枚举说明](https://learn.microsoft.com/en-us/windows/win32/api/bluetoothapis/nf-bluetoothapis-bluetoothfindfirstdevice)

对 BLE-only 设备，后续可验证 Windows 已配对的 AssociationEndpoint 是否同时提供稳定设备身份、匹配的 PnP 容器与明确为真的 `System.Devices.Aep.IsConnected`，再按容器读取 Windows 已有电量属性，并在提交前复查同一端点的链路。验证样例应覆盖同名、双模、断开后系统保留旧电量，以及重新连接的设备。PnP 节点在场、已配对和广播可连接均不能单独证明本机连接。本次只读检查了本机 14 个蓝牙类 PnP 节点，其中没有 BTHLE 外设节点可做实机对照。[Windows 设备属性](https://learn.microsoft.com/en-us/windows/apps/develop/devices-sensors/device-information-properties) · [已配对 BLE 枚举选择器](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.bluetoothledevice.getdeviceselectorfrompairingstate)

## 设备、读数与显示

旧版收到首个有效电量帧便关闭套接字，先到的整体通知可能遮住同一批字节或后续分片中的分耳应答。现在查询在同一个 6.5 秒截止时间内继续解码，收到明确分项即结束。只取得汇总时保留本轮最近的设备汇总；补读失败也能交给原有兜底流程。断开、连接未知或本次连接已取消时丢弃结果。协议中的整体字段和左、右、盒三项分别解码。[协议参考](https://github.com/melianmiko/OpenFreebuds/blob/main/openfreebuds/driver/huawei/handler/battery.py)

创建 RFCOMM 套接字时指定 `WSA_FLAG_NO_HANDLE_INHERIT`，防止诊断或桌面宿主启动的子进程延长通道占用。创建、连接、发送及等待读取的错误分别写入运行日志；快照在退避期间仍带最近失败阶段和错误码。整机汇总和 Windows 属性均不用于推断左右耳。[Windows 套接字句柄](https://learn.microsoft.com/en-us/windows/win32/api/winsock2/nf-winsock2-wsasocketw)

设备历史新增可选分类字段 `Headset`。已识别的分耳设备，以及 Windows 经典蓝牙 Audio/Video 类中的 Wearable Headset、Hands-free、Headphones 子类进入耳机组。旧历史中的分耳结构直接适用，其余设备在 Windows 枚举提供子类后补记。音箱和分类未知的设备进入其他组。[Bluetooth SIG 设备类别表 §2.8.2.4](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/Assigned_Numbers/out/en/index-en.html)

| 数据 | 所属层及含义 |
| --- | --- |
| `Settings.Devices[]` | 已入列设备的持久化历史。新配置为空。移动 EXE 后继续使用同一用户的历史。 |
| `Snapshot.Devices[]` | 本次已入列设备的显示顺序和当前状态。`Snapshot.Values[]` 同时提供平铺的诊断读数。旧四列快照有专用读取适配。 |
| `DeviceGroup.ComputerConnected` | 电脑链路为已连接、已断开或未知。开始刷新前从历史生成占位卡时标记未知。 |
| `DeviceValue` | 对应一个分项。仅连接已确认并且百分比有效时展示数值。耳机左右耳独立判定；充电盒在整机在线且本轮未上报时可沿用最近的有效盒读数。 |
| `TrayPercent` | 单电量设备取其有效读数；分耳已有报告时取在线左右耳有效值的最低值；分耳未知且整机仍连接时允许本次取得的整体读数。托盘跨组再取最低值。全部缺失时返回 `null`。 |
| `ReconnectFeedback` | 按地址保存进行中、已连接或失败反馈。每次失败只分配给一次真实打开，后续同屏刷新持续可读。 |

首次刷新完成前按已保存历史建立占位卡。无历史时没有设备卡片。隐藏断联设备只改变投影，切回变灰立即重新显示。分耳状态未知的已入列设备保持可见，缺失分项展示「未连接」。只有可见的离线卡片允许删除，执行时再次取 Windows 连接状态；返回未知或已连接均取消删除并补刷。清除历史和重连反馈的操作只修改本地数据。[显示模型](../src/BPbar.Core/DisplayModel.cs) · [重连反馈](../src/BPbar.Core/ReconnectFeedback.cs)

## 与前端对接

| 宿主动作 | 调用及结果 |
| --- | --- |
| 创建监控会话 | 在具有 UI 同步上下文的线程上读取 `JsonFiles.ReadSettings()`，创建 `BatteryMonitor(settings, JsonFiles.SaveSettings, JsonFiles.SaveSnapshot)`。先订阅事件，再调用 `Start()`。 |
| 刷新与连接检查 | 面板、菜单和定时器调用 `Refresh()`；另一个定时器调用 `CheckConnections()`。I/O 在线程池执行，返回 UI 线程后才提交并通知视图。刷新期间合并连接变化为一次续读，丢弃跨越连接代次的过期结果。 |
| 更新前端 | `RefreshStarted` 时暂缓常规轮询。`RefreshCompleted(pending)` 后显示 `DisplayModel.VisibleGroups(monitor.Snapshot, monitor.Settings)`，在 `pending == false` 时恢复轮询。每次更新按地址关联卡片和重连按钮。 |
| 提交偏好 | 复制 `Settings`，修改偏好后调用 `ApplySettings(next)`。会话在提交前接回最新设备历史。相同偏好跳过写入，失败时返回可显示的错误信息。登录启动项单独由宿主写入当前用户注册表。 |
| 重连或删除 | 调用 `ReconnectDevice(group)` 或 `RemoveDevice(group, out error)`。音频设备根据 Windows 容器查找音频终结点发起重连；其他设备复用 HID 服务发现路径，其成功与实际设备和 Windows 驱动支持有关。重连成功需要连续在线样本并触发刷新。 |
| 准备首帧及显隐 | 准备面板时用 `GetReconnectDisplayStatus(address, true)` 读取待显示反馈。真正显示后调用 `SetReconnectPanelVisible(true)`；收起时传 `false`。 |
| 退出 | 停止宿主定时器，调用 `Dispose()` 取消设备限次读取及进行中的重连，忽略随后返回的读数。 |

MewUI 的 Win32 消息循环和 WinUI 的 DispatcherQueue 各自提供 UI 同步上下文。后端不持有窗口、控件或绘图对象。音频重连复用便携分支的显式 COM 接口与引用释放代码，适用于 Native AOT。[MewUI 宿主](../src/BPbar.MewUI/DesktopHost.cs) · [WinUI 宿主](../src/BPbar.WinUI/Desktop/TrayApplication.cs) · [重连接口](../src/BPbar.Core/BluetoothReconnect.cs)

## 配置、诊断与并发

`%LOCALAPPDATA%\BPbar\settings.json` 是两种前端共享的用户配置。首次启动查找 EXE 同目录的旧版 `settings.json`，解析成功后复制到用户目录并保留原件。已有用户配置始终优先。两个位置都无配置时创建完整的 `{}`。常驻和诊断使用同一个配置互斥量串行化初始化、恢复和写入。文件损坏时先在同目录备份为 `settings.json.corrupt-*.bak`，再恢复 `{}`。缺省为跟随系统、保留断联、汇总图标、120 秒。显式旧偏好继续生效，旧专用地址可用于选择协议。只有旧地址而无有效读数的设备仍需重新成功读取才能建档。[配置模型](../src/BPbar.Core/Settings.cs) · [位置](../src/BPbar.Core/Files.cs)

`Settings.PanelHotkey` 是字符串偏好，参加 `HasSamePreferences` 比较。缺字段时默认 `F9`，清除写入空字符串，显式 null 也按禁用处理。自定义值例如 `Ctrl+Alt+B`。两个前端保存时均保留该值，只有 MewUI 主版负责校验和注册。写入仍通过 `BatteryMonitor.ApplySettings` 接回最新设备历史，未新增蓝牙操作。

正常写入由单实例常驻会话负责。偏好变更和删除历史保存成功后才确认修改。首次取得有效电量或新的盒电量时，先更新显示，配置写入失败保留待写状态，下次刷新重试。同值刷新不重写配置。JSON 使用源生成元数据及同目录唯一临时文件，完整序列化后替换目标。快照日期保留可兼容旧版的格式。[JSON 读写](../src/BPbar.Core/JsonFiles.cs)

`--devices` 只输出设备枚举。`--snapshot` 在独立的配置副本上单次采样，将读数写入 `latest.json`，不会将副本提交给常驻会话。诊断和常驻的快照文件采用完整替换，最后一次完成写入者提供当前诊断快照。设备地址、日志和原始快照只保留在本机。[MewUI 入口](../src/BPbar.MewUI/Program.cs) · [WinUI 入口](../src/BPbar.WinUI/Desktop/DesktopEntry.cs)

## 验证范围

2026-12-06 在左耳使用中，以约 3.4 秒的受控占用复现 RFCOMM 连接错误 10048。旧发布件立即退避 120 秒，新发布件第三次读到左耳 100%。占用持续约 8.5 秒时，新版三次均失败并使用 Windows 整机值。原反馈只记录倒计时，当时的错误及占用进程未能追溯。[实验和回归记录](mewui-trial/action.md#2026-12-06-单耳通道恢复与卡片排序)

2026-12-05 的核心测试通过 17 项协议断言和 52 项后端断言。新增场景覆盖并发首次创建、旧配置迁移、损坏备份恢复、断联期间迟到结果的丢弃、无有效值时不入列、0% 入列、保存失败后的重试、使用旧设置编辑副本时保留设备历史、离线名称、连接未知时禁止删除、确认离线删除以及重新连接后等待首个有效值再入列。测试使用隔离配置文件和可控设备读数。BLE 专有设备、实际硬件的登录行为与不同驱动下的手动重连仍需对应设备或登录会话复核。桌面试验的实测范围另记在[行动记录](mewui-trial/action.md)。[核心测试](../tests/CoreTests.cs) · [协议测试](../tests/EarbudBatteryProtocolTests.cs) · [历次验收](history/README.md)
