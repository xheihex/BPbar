# BPbar MewUI 首版行动记录

2026-12-05，分支 `codex/mewui-trial`，起点 `c654e95`。

| 步骤 | 操作和观察 |
| --- | --- |
| 基线 | 工作区已经位于目标分支。开始时存在一份未跟踪的 `roadmap.md`，其中的用户需求和候选验收场景已纳入新的[路线图](roadmap.md)。 |
| 源码确认 | 将此前获取的上游 Git 工作副本复制到项目的 `dependency/MewUI`，核对远端、干净状态及 HEAD `84dd74c88e752b26177da6c402baeb55a668c575`。版本文件为 0.22.1。 |
| 框架调查 | 核对固定版本的安装与工程引用、ApplicationLifecycle、TrayIcon、BuildSwitches、焦点文档及项目文件。Windows 托盘已能提供主题菜单和键盘入口；源码引用需要手动导入 Core 构建开关。具体映射见[设计](../ui-design/mewui-design.md)。 |
| 设备与配置 | 接通真实 Core。Windows 名称、0% 入列、保存失败重试、断联取消、移除历史、再次入列和迁入旧配置均有隔离回归。两种前端使用当前用户的同一份配置文件。[后端设计](../backend-design.md) |
| 窗口和控件 | 实现通知区、单实例唤出、两类卡片、读数动画、离线操作、设置预览和五项设置。原框架下拉会在按方向键时提交，改为移动候选焦点后由 Enter 或点击提交。实际桌面发现面板有多余内边距，移除重复的滚动容器和窗口内边距后，底部卡片与操作区完整显示。 |
| 焦点复验 | Windows 有时会发送激活消息，同时让外部窗口保有前台。面板改为核验实际前台句柄后再切换归属。测试启动器原先通过 SW_HIDE 隐藏了设置，导致可见性断言超时；改用普通图形进程启动并记录阶段日志，最终发布件通过。 |

## 如何复验

正常配有 x64 C++ 桌面构建工具的机器，按[使用说明](../../README.md)运行 `tools/Build.ps1` 和 `tools/Test.ps1`。这台机器使用仓库现有 .NET SDK 10.0.404，另行在本次任务目录准备微软 x64 链接器及库。下面的路径用于在本机重跑。

```powershell
. .\intermediates\mewui-trial\toolchain\Enter-Linker.ps1
$sdk = '.\intermediates\winui-exe-size\dotnet\dotnet.exe'
.\tools\Build.ps1 -DotNetPath $sdk
.\tools\Test.ps1 -DotNetPath $sdk
.\tools\Test.ps1 -WinUI -DotNetPath $sdk
.\app\BPbar.exe --demo --settings
```

链接器版本为 14.44.35230，Windows SDK x64 导入库来自 `Microsoft.Windows.SDK.CPP.x64 10.0.26100.7463`，Native AOT 编译器为 10.0.15。实收 Visual Studio 通道目录文件的字节摘要与通道声明有差异；本次单独校验了四个 VSIX 的 SHA-256、link.exe 的微软签名和 SDK NuGet 包的签名。中间文件位于 `intermediates/mewui-trial/`，构建未修改系统工具链。

## 交付与验证结果

| 验证对象 | 本轮结果 |
| --- | --- |
| 单文件 | `app/BPbar.exe` 为 7,070,720 字节（6.74 MiB），SHA-256 为 `015CFF47849589EE7B88BF9FB356ADD66581D1DC48020C7AB0F92ECAB9A8F2CF`。正式测试使用的 EXE 哈希相同；只复制该 EXE 到独立目录即可运行设备诊断。PDB 和框架 XML 留在发布中间目录。 |
| 依赖 | 应用的 MewUI 运行时工程引用为 Core、Platform.Win32、Backend.Direct2D，均为 0.22.1；已检查还原图与 PE 静态导入。未做进程级 DNS 或联网追踪。 |
| 自动回归 | 17 项协议、52 项后端、23 项 MewUI 视图断言通过。视图测试使用 Direct2D 离屏渲染和虚拟时钟，覆盖下拉取消与提交、无效输入、边界值、等高、颜色、升降动画和淡出。原有 WinUI 单独运行，115/115 通过。 |
| 发布件桌面 | 自动冒烟退出码 0。独立桌面检查观察到设置持有系统前台时预览可见，Esc 先收起主题下拉，方向键与 Enter 切换主题，下一次 Esc 收起设置和预览。向应用托盘窗口投递合成 NIN_SELECT 后，面板解除遮盖并可见。[发布件界面截图](../ui-design/mewui-design.md) |
| 实机诊断 | 用交付 EXE 执行 `--devices` 与 `--snapshot`，均返回 0。Windows 报告两台已连接设备，本次读到两组、四项有效电量。 |
| 正式常驻及持久化 | 在没有既有实例时以 `--background` 启动，确认面板隐藏且被 DWM 遮盖。正常运行第二次 `--settings` 返回 0，原进程出现可见的设置窗口。常驻采样时一台设备返回一项有效电量，历史由零条增为一条；重启后地址和 Windows 名称均与已保存记录一致。进程正常退出并释放单实例互斥量。 |

桌面记录和原始设备证据保存在本机的 `evidence/mewui-trial/`，不纳入 Git。可重建的测试日志与五张离屏图片在 `intermediates/verification/mewui/`。本文及设计页中的发布件图片来自演示数据。

**待验收**　从实体托盘点击到全部内容上屏是否每次 ≤200 ms、混合 DPI、高对比度实机、讲述人完整播报、实际重新登录和真实设备从离线到重连，都需要各自对应的环境。当前 Windows 枚举覆盖经典蓝牙；BLE-only 外设的连接身份映射与读取仍待实现及实测。MewUI、GDI、WinUI 的最终取舍留到同机试用后决定。
