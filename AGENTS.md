# BPbar AI 开发规范

本文件适用于整个 BPbar 仓库。BPbar 是使用 C# 和 .NET 10 的 Windows x64 蓝牙电量监控程序。默认便携版使用 Win32 和 Native AOT，仓库也保留 WinUI 3 入口。电量监控与工作区中的 L2HC 音频研究各自独立。

## 项目结构

| 路径 | 用途 |
| --- | --- |
| `src/BPbar.Core/` | 共用的 C# 源码，包括 Windows 蓝牙枚举、设备读数和重连、电量模型、限次重试及刷新状态。 |
| `src/BPbar.Core/BatteryMonitor.cs` | 协调连接变化、定时或手动刷新、重连和设备缓存，通过回调保存数据并通知前端。 |
| `src/BPbar.Portable/` | 便携版启动、同目录配置、Windows 原生窗口与托盘。运行时只使用系统组件。 |
| `src/BPbar.WinUI/` | WinUI 3 界面和窗口宿主，含主题资源、面板首帧呈现与失焦收起模块、设置窗口和原生菜单。 |
| `src/BPbar.WinUI/Desktop/` | 单实例协调、诊断命令、登录启动和 JSON 持久化，以及托盘、桌面窗口和输入监听。 |
| `src/BPbar.WinUI/Views/`、`src/BPbar.WinUI/Ui/Theme.xaml` | 面板、设置、菜单视图及共享主题模板。 |
| `tests/`、`tools/` | 协议、后端、配置兼容、托盘绘图与 WinUI 界面测试，以及 PowerShell 构建和测试入口。 |
| `docs/`、`README.md` | 软件需求、设计实现、界面规范、历史验收和使用说明。 |
| `app/`、`intermediates/`、`backups/`、`evidence/` | 本机程序与设置、可重建的中间文件、恢复备份及长期验证记录。 |

按模块职责或文件用途命名，耳机和键盘的具体型号用于设备匹配、兼容性说明和测试描述。正式源码、测试和文档放在对应目录，中间文件放在 `intermediates/<任务名>/`。本机设置、生成的 EXE、设备原始记录和恢复备份保留在 Git 忽略目录中。

## 开发功能与修复问题

1. 开始前查看 Git 状态，阅读[需求](docs/requirements.md)、[设计与实现](docs/design-and-implementation.md)及相关代码。保留用户已有修改，对照当前需求明确改动范围和验收条件。
2. 新功能先明确用户可见行为、边界场景和兼容性，再沿现有模块和构建入口实现。修复问题先定位可复现条件、预期行为及根因，修改负责该行为的模块。已有测试覆盖不足且能确定复现条件时，补充针对性的回归测试。
3. 蓝牙改动应维护现有电脑连接检查，保持电量查询的只读范围。区分整台设备的连接状态、分耳状态和电量缺失。涉及连接变化时检查重试上限、断开取消和旧结果处理。涉及设置时验证现有 `settings.json` 可继续读取。
4. 界面改动沿用 `Ui/Theme.xaml` 的共享模板和[界面设计规范](docs/ui-design/README.md)。检查受影响的面板、设置和托盘入口，并按改动范围核对深浅主题、缩放和窗口定位。

## 开发时同步更新文档

**新增功能或修复问题必须在同一批改动中更新相关文档。** 按实际改动选用以下位置，保留已有历史验收记录。

| 改动 | 要更新的内容 |
| --- | --- |
| 新功能或行为变更 | 在 [requirements.md](docs/requirements.md) 写清用户行为、边界和验收条件，在 [design-and-implementation.md](docs/design-and-implementation.md) 同步受影响的模块、流程或持久化约定。 |
| 问题修复 | 在 [design-and-implementation.md](docs/design-and-implementation.md) 记录根因、修复方式和验证结果。若影响需求、验收条件或问题状态，同步更新 [requirements.md](docs/requirements.md)。根因尚未确认时按已知现象记录。 |
| 使用、设置或构建方式变更 | 更新 [README.md](README.md) 的相应说明。 |
| 界面规范或交互变更 | 同步更新 [界面设计规范](docs/ui-design/README.md) 中受影响的规则，必要时更新原型。 |

记录实际完成的验证范围，区分自动测试、离屏渲染、桌面实测、蓝牙实机验证和用户确认。未能验证的场景标明状态和原因。本机设备标识及原始快照保存在 `evidence/`。

## 构建与验收

从 BPbar 仓库根目录构建和验证便携版。

```powershell
.\tools\Build.ps1
.\tools\Test.ps1 -PortableUI
.\tools\Test-PortableRelease.ps1 -Executable .\app\BPbar.exe
```

便携版产物为 `app/BPbar.exe`。便携界面实现及验收记录见[便携版 UI 实现](docs/ui-design/PORTABLE-IMPLEMENTATION.md)。通过 `Build.ps1 -WinUI` 切换至 WinUI 3 构建，产物为 `app/BPbar-WinUI.exe`，用 `Test.ps1 -WinUI` 运行相应回归。可使用 `-OutputPath` 指定校验产物目录，WinUI 3 构建需保留文件名 `BPbar-WinUI.exe`。自动测试日志和离屏渲染保存在 `intermediates/verification/`。

代码交付前检查受影响的正常入口与边界，并根据任务安排运行构建和现有测试。文档改动检查链接和说明是否与当前实现一致。交付说明列出行为变更、更新过的文档及已完成的验证。
