# 灰色麦克风能否单独恢复

2026-12-22 · [五版交互原型](../ui-design/headset-single-row.html) · [横向总览](../ui-design/headset-single-row.png)

## 已采用的交互

提交 `31e9196` 采用 A 版五列布局。点击黄色「麦克风」只设默认输入，点击黄色「音频」只设默认输出。灰色麦克风[仅刷新状态](../../src/BPbar.MewUI/AudioPanelSession.cs)，若刷新后变黄，需再次点击才切换。灰色音频不提供重连。提交 `c9dd92a` 移除了这两个按钮的悬停提示框，保留了[无障碍名称和状态](../../src/BPbar.MewUI/Views/HeadsetAudioView.cs)。

五版原型保留了当时的悬停说明和恢复模拟。没有找到可保证只恢复输入且不影响播放的通用接口，正式程序没有接入麦克风重连。

## 只读核对

在 Windows 11 25H2（26200.10248）用本机蓝牙地址匹配唯一设备容器，枚举该容器所有状态的音频端点。采样时只有一副已识别耳机，蓝牙已连接。输入、输出各有一个活动端点，两者都已是常规、多媒体和通信默认设备。未观察到“输出可用、输入不可用”，没有打开麦克风、试播、切换、重连或检查应用是否在录音。

- [MMDevice 枚举与通知](https://learn.microsoft.com/en-us/windows/win32/api/mmdeviceapi/nn-mmdeviceapi-immdeviceenumerator)可以刷新端点列表、读取各角色的默认设备、监听变化。刷新本身不发起连接。[ACTIVE](https://learn.microsoft.com/en-us/windows/win32/coreaudio/device-state-xxx-constants) 表示端点就绪，无法证明麦克风有声音、应用有权限或正在采集。
- 现有[整机重连](../../src/BPbar.Core/BluetoothReconnect.cs)在蓝牙已连接时直接返回，后续重连路径也只从播放端查找过滤器。不能用它判断麦克风恢复。[默认设备切换](../../src/BPbar.Core/AudioRouting.cs)按用户点击的方向独立处理，并在写入后核对结果。

## 恢复实验的边界

1. 重新查同一耳机的输入和输出，记录两方向默认值。输入若已可用，跳过重连。用户禁用、设备缺失、身份不唯一或查询失败时说明原因并停止。未知状态用问号区分，不能猜测。整机离线时沿用原重连入口。
2. 只有在驱动明确支持单独恢复目标输入时，才考虑发出一次请求。[KSPROPERTY_ONESHOT_RECONNECT](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/ksproperty-oneshot-reconnect) 虽用 GET 形式，仍会触发连接。成功返回仅表示驱动尝试过。[HFP 驱动说明](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/kernel-streaming-considerations)描述的是异步设备连接，没有仅恢复麦克风的保证，因此实验仅模拟这一步。不尝试断开再连、改注册表或[开关蓝牙服务](https://learn.microsoft.com/en-us/windows/win32/api/bluetoothapis/nf-bluetoothapis-bluetoothsetservicestate)。
3. 有限等待并重新枚举。未确认输入 ACTIVE 就留灰，给出失败原因。已可用但尚非默认则黄。只对目标方向设置常规和多媒体角色，保留独立通信角色，再[逐角色读回](https://learn.microsoft.com/en-us/windows/win32/api/mmdeviceapi/nf-mmdeviceapi-immdeviceenumerator-getdefaultaudioendpoint)。两项都符合才绿。现有写入依赖[未公开的 IPolicyConfig](https://github.com/LizardByte/Sunshine/blob/master/src/platform/windows/PolicyConfig.h)，有兼容风险。部分写入失败时只尝试还原本次改过的角色，不覆盖外部新选择，按复查结果反馈。

## 播放风险与后续验证

[微软对经典蓝牙的说明](https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/bluetooth-classic-audio)指出，Windows 11 会在应用打开耳机麦克风或建立通信类播放流时改用 HFP。正在播放的立体声可能变为单声道并重采样。只改默认输入没有主动打开麦克风，但其他应用可能跟随默认设备，[端点状态变化也可能触发系统重选](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/default-audio-endpoint-selection)。不能凭输出 ID 不变推断声音连续。此结论针对经典蓝牙，本次没有确认实际使用的音频协议。

待通话结束且另获实机验证授权后，优先使用备用设备。先对自然出现的故障做只读复查，再分开测试一次重连、仅切输入和应用实际开麦。每步记录输入输出状态、角色默认值及本地音乐的听感。出现输出变化、短暂停顿、音质下降或超时即停止，核对并恢复测试前设置。没有复现故障时保留未验证结论。
