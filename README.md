# BPbar

Windows 后台电量程序，直接读取 HUAWEI FreeClip 和 Logitech K380，不依赖 BattMon。

## 使用

构建后运行 `app/BPbar-WinUI.exe`。也可将这个单文件复制到 Windows x64 的可写目录运行。保留现有配置时，一并复制 EXE 同目录的 `settings.json`。切换版本前先从右键菜单退出当前 BPbar。

点击通知区域的电量图标打开面板。面板在首帧完成后显示已有电量，后台刷新随后更新读数。点击面板外或按 Esc 收起。面板右键菜单打开时，先按 Esc 关闭菜单。右键托盘图标可以刷新、打开设置或退出。重复运行程序会唤出已有实例。

主面板左下角提供设置入口，刷新时间位于“立即刷新”上方。“BPbar · 设置”中的每项修改会自动应用和保存，右上角可以关闭窗口，切换到其他窗口时设置仍保持打开。

WinUI 3 版在设置窗口获得焦点时同时显示电量面板，可以直接预览主题和断联设备显示的变化。切换到其他应用、最小化或关闭设置时，预览收起。回到设置时，面板再次显示。

FreeClip 的左耳、右耳和充电盒合并在一张设备卡片，K380 单独显示。设置窗口可调整：

- 登录 Windows 后在后台启动。启动应用列表中的名称为 `BPbar`，启动项指向当前 EXE 路径。移动 EXE 后，在新位置运行程序并重新启用该项。
- 浅色、深色或跟随 Windows 应用主题。系统主题变化后自动更新。
- 断联设备保留变灰或隐藏。
- 一个图标显示所有已连接设备的最低电量，或每台设备一个图标。
- 刷新间隔，15–3600 秒。

用加减按钮调整间隔会立即生效。键入秒数后短暂停顿、按 Enter 或离开输入框也会应用有效数值。输入超出范围时，程序继续使用上一个有效间隔。

主题、断联设备和托盘图标用设置行右侧的下拉框选择。当前选项用左侧短色条标出。键盘可用方向键移动焦点、Enter 应用、Esc 关闭候选列表。

FreeClip 或 K380 连接电脑后，BPbar 每台设备最多尝试读取 3 次（首次读取后，分别等 2 秒和 4 秒再试）。读到电量、设备明确报告电量不可用，或设备断开，都会停止重试。程序每两秒被动查看 Windows 已知的连接状态，断开会刷新显示，状态不变时按设置的间隔读取电量。

保留断联设备显示时，可以在已配对设备的卡片上点「重新连接」。卡片显示「连接中…」，失败后可以再次点击。每次失败只提示一次。面板开着就立即显示「连接失败」，已收起则在下次打开时显示。看过提示并收起面板后，再打开时仍断联就显示「未连接」。连上后自动刷新电量。K380 需开机并切到这台电脑对应的 Easy-Switch 通道，休眠时可按键唤醒。

点「删除」可把断联设备从面板及托盘显示中移除，重启后仍保持移除，重新连接电脑时恢复显示。Windows 配对会保留。

托盘显示完整的 0–100 整数。FreeClip 的托盘数字取在线且有有效电量的耳机中的最低值。每设备模式下，顶边蓝色标记 FreeClip，紫色标记键盘。数字主体背景为绿色（41–100%）、琥珀色（21–40%）、红色（0–20%），未知或断联为灰色。全部设备断联并隐藏时仍保留一个面板入口。

充电盒显示耳机最近报告的数值，K380 上报的是电量档位。首次读取结束后，主面板的不可用读数统一显示“未连接”。

耳机电量读取以 Windows 已确认的电脑连接为前提。常规查询失败后依次等待 2、4、8、10 分钟再查，手动刷新遵守同一退避时间。检测到断开后清除退避。

左右耳分别判定连接状态。单耳使用时，设备卡片显示“已连接”，断开的一侧显示“未连接”，在线的一侧照常显示实际百分比并参与托盘最低电量。缺少分耳状态时，旧值不参与计算。面板、设置内容、下拉和菜单共用深浅主题。设置窗口使用 Windows 普通标题栏，活动标题栏可采用系统强调色。

## 构建与验证

BPbar 使用 WinUI 3、[global.json](global.json) 指定的 .NET SDK 10.0.404 和锁定的 NuGet 依赖。Release 构建生成 Windows x64 自包含单文件 `app/BPbar-WinUI.exe`。

```powershell
.\tools\Build.ps1
.\tools\Test.ps1
```

如果 SDK 未加入 PATH，可在上述命令中加 `-DotNetPath` 并传入 `dotnet.exe` 的完整路径。使用 `Build.ps1 -OutputPath` 可输出到另一个目录，文件名须为 `BPbar-WinUI.exe`，供 WinUI 加载内嵌资源。

`Test.ps1` 运行协议、后端、配置兼容、托盘绘图及 WinUI 界面回归。已有的 `-WinUI` 构建和测试命令仍可使用。日志与离屏预览位于 `intermediates/verification/`。

蓝牙读取、重连、刷新状态和电量计算的共用源码位于 [BPbar.Core](src/BPbar.Core)。改动这些代码时，可以运行 `.\tools\Test.ps1 -CoreOnly` 单独验证协议及后端。

可选启动参数

```powershell
.\app\BPbar-WinUI.exe --background  # 只在后台启动
.\app\BPbar-WinUI.exe --settings    # 打开正常设置窗口
.\app\BPbar-WinUI.exe --snapshot    # 读取一次，写入运行快照后退出
.\app\BPbar-WinUI.exe --devices     # 导出已配对设备列表
```

设置保存在 EXE 同目录的 `settings.json`。运行日志和最近一次快照位于应用目录上一级的 `intermediates/runtime/`。本机设置、生成产物、设备验证原始记录及恢复备份由 Git 忽略。

### WinUI 3 Native AOT 实验包（Windows x64）

单文件版只需复制 `app/BPbar-WinUI-NativeAOT.exe` 到可写目录，双击即可运行。切换版本前先从托盘退出当前实例。要保留设备和显示偏好，把原有 `settings.json` 放在新 EXE 旁边。

每次启动时，EXE 都会在当前用户的临时目录展开约 80 MiB 的 WinUI 程序和资源。启动器等待主程序退出后清理该目录。原有的 `--background`、`--settings`、`--devices` 和 `--snapshot` 参数可直接传给这个 EXE。登录启动和“打开程序文件夹”均指向外层 EXE 的位置。

构建机需要 [global.json](global.json) 锁定的 .NET SDK、MSVC x64 链接工具和 Windows SDK。从仓库根目录构建单文件版，也可用 `-OutputPath` 指定 EXE 路径。

```powershell
.\tools\Build.ps1 -NativeAotSingleFile
```

使用 ZIP 版时，完整解压 `app/BPbar-WinUI-NativeAOT-win-x64.zip` 并运行其中的 `BPbar-WinUI.exe`。以下命令从空目录生成 ZIP，以免收入上次运行产生的设置或设备记录。

```powershell
$publishDir = Join-Path 'intermediates/winui-native-aot' ([guid]::NewGuid().ToString('N'))
dotnet publish src/BPbar.WinUI/BPbar.WinUI.csproj -c Release -r win-x64 -p:Platform=x64 -p:PublishAot=true -p:RestoreLockedMode=true -o $publishDir
if ($LASTEXITCODE -ne 0) { throw 'Native AOT publish failed.' }
New-Item -ItemType Directory -Force app | Out-Null
Compress-Archive -Path "$publishDir/*" -DestinationPath app/BPbar-WinUI-NativeAOT-win-x64.zip -Force
```

这个配置保留现有的 WinForms 托盘图标，针对 AOT 发布放行 SDK 的 `NETSDK1175` 裁剪检查。耳机手动重连仍依赖内置 COM 互操作，在此包中受限。[本分支实测范围](docs/design-and-implementation.md#winui-3-native-aot-实验)

## 项目文档

- [AI 开发规范](AGENTS.md) 说明目录结构、新功能与问题修复流程，以及开发时的文档更新要求。
- [软件需求](docs/requirements.md) 记录功能、交互和验收条件。
- [设计与实现](docs/design-and-implementation.md) 说明模块、连接状态、界面及验证。
- [界面设计规范](docs/ui-design/README.md) · [WinUI 3 验收](docs/ui-design/WINUI-ACCEPTANCE.md) · [WPF 界面历史验收](docs/ui-design/ACCEPTANCE.md) · [早期电量验证](docs/battery-ui-validation.md)
