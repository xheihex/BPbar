# BPbar 开发与验收历史

本目录记录 BPbar 独立建库前的已知迭代，以及从首个提交 `5eda209` 到本次整理基线 `a9bffb1` 的 `main` 历史。表内收录基线可达的全部 15 个提交，包括后来合入 `main` 的分支提交。时间采用 2026 年的 Git 提交者时间（UTC+08:00）。现行行为和实现见[软件需求](../requirements.md)、[前端设计与实现](../frontend-design.md)、[后端设计与实现](../backend-design.md)与[界面设计规范](../ui-design/README.md)。

## 2026-12-05 MewUI 最终版合入主线

用户确认 `codex/mewui-trial` 的现有 BPbar 可作为最终版，主线接纳截至 `5432926` 的 MewUI + Direct2D 实现。默认发布入口为 `app/BPbar.exe`，保留原有 WinUI 构建入口。同步更新 README 和开发规范中的主版本说明，既有验收记录和未验证场景保持原样。

合并前重新运行默认构建和 `tools/Test.ps1`：独立输出发布成功，17 项协议、52 项后端、67 项 MewUI 视图断言及发布件桌面冒烟通过。正常运行的 `app/BPbar.exe` 被进程占用，保留该文件，其 SHA-256 仍为 `C1AC976AB041E821FACEFB1CA2EB8EE68758F606FDE2C6C5924F1B851698809C`，与此前最终版记录一致。本轮未重新进行蓝牙实机、混合 DPI 或 WinUI 回归。

分支整理先推送全部本地分支，为旧开发分支建立 `archive/2026-12-05/<原分支名>` 远程标签，然后删除被最终版本替代的本地与远程分支；保留 `main` 和 `codex/mewui-trial`。本地清理范围为开发中间目录、可重新获取的依赖和旧试验工作树。最终程序、用户配置、`backups/` 与 `evidence/` 保留；旧工作树的发布件、配置和证据先迁回项目。详细执行结果单独写入用户桌面的 `BPbar-cleanup-2026-12-05.txt`，本页说明整理策略，实际结果以该记录为准。

随后按用户追加要求，移除 `panel-settings-flicker-deprecated` 和 `winui3-ui-deprecated` 对应的本地及远程归档标签。两条线独有的 `d7eed3a`、`84ebfdb`、`ce5adb1` 不再保留于提交树；本地通过过期 reflog 和垃圾回收清除不可达对象。共享祖先与其他试验线继续保留。GitHub 服务端不可达对象的物理回收由平台管理。

再次按用户追加要求，移除本地及远程 `archive/2026-12-05/codex/winui-exe-size` 标签，并修剪该试验线独有的 `721fe77` 提交；main 与其他保留引用均未使用该提交。

## 独立建库前的迭代

| 阶段 | 需求、实现与反馈 |
| --- | --- |
| 早期电量界面（1.2.0） | 将多子单元耳机的左耳、右耳和充电盒合并到一张卡，加入两种托盘模式及完整的 0–100 数字，统一设置、面板和菜单主题。通过真实右耳单独使用的报文核对分耳缺失值。[早期电量验证](battery-ui-validation.md) |
| UI 2 重做 | 先确定三界面原型，再用 WPF 和共享 XAML 实现面板、独立设置和右键菜单。验证完整点击区域、文字对齐、主题、缩放与多级 Esc。[UI 2 历史验收](ACCEPTANCE.md) |
| 面板与托盘反馈 | 用户确认使用背板自身描边，去掉软阴影和外加边框，电量数字改用 Segoe UI Bold。保留充电盒读数并删掉说明文字。连接状态区分整台设备与独立耳机分项。托盘图标改用顶边设备色条，去掉角标。 |
| 连接刷新和显示缓存 | 被动识别设备连断并刷新，连接后在有限次数内补读数据。断联卡片可只从 BPbar 显示缓存移除，保留 Windows 配对，重新连接电脑后自动恢复。面板高度变更时保持原工作区边缘锚点。 |

## Git 提交与主线演进

| 时间 | 提交与原始说明 | 归入主线的变化 |
| --- | --- | --- |
| 11-27 16:21 | `5eda209` Organize BPbar source, tests, and project documentation | 将已有 WPF 程序、构建测试、需求、实现说明、验证记录和 UI 2 原型归入独立仓库。[独立构建与迁移验收](wpf-development-validation.md#2026-11-27-独立建库与迁移) |
| 11-27 17:10 | `15eec82` Add manual Bluetooth reconnect and live settings | 为已配对的断联设备加手动重连与卡片反馈。五项设置实时应用，移除保存与取消。提交正文说明同步整理需求、实现和 AI 开发流程。[重连与设置验收](wpf-development-validation.md#2026-11-27-手动重连与实时设置) |
| 11-28 01:22 | `1a1cf89` Remove pointer focus highlights from BPbar controls | 调整鼠标点击和展开下拉时的边框，保留键盘虚线焦点提示。[控件焦点验收](wpf-development-validation.md#2026-11-28-指针焦点样式) |
| 11-28 02:11 | `fe9c759` Separate BPbar core from WPF frontend | 将设备读取、刷新、重连和显示模型拆入 `BPbar.Core`，允许独立运行核心测试。[拆分后的回归和单耳实测](wpf-development-validation.md#2026-11-28-共用层拆分) |
| 11-28 12:24 | `9424fbc` Rebuild the BPbar desktop UI with WinUI 3 | 新建 WinUI 3 前端，复用电量共用层和桌面基础代码，并加入 WinUI 单文件发布入口。随 `078c6ea` 合入。 |
| 11-28 13:47 | `aca611a` Centralize WinUI battery panel dismissal | 将外部点击、前台切换和 Esc 等收起事件交由面板控制器与输入监听器协调。随 `078c6ea` 合入。 |
| 11-28 17:07 | `af3c786` Verify and document the BPbar WinUI 3 interface | 补充 WinUI 回归，修正圆角区域和失焦时序，记录首轮测试与桌面检查。随 `078c6ea` 合入。[WinUI 初版验收](WINUI-ACCEPTANCE.md#自动回归) |
| 11-29 14:03 | `75daf4f` Polish WinUI settings and panel presentation | 提交正文记录共享圆角下拉、数字输入居中、面板渲染后显露、等待期间协调收起、用户验收以及单文件和回归检查。随 `078c6ea` 合入。[控件迭代与首帧验收](WINUI-ACCEPTANCE.md#2026-11-29-设置控件迭代) |
| 12-01 15:37 | `aecbb7d` Show the WinUI battery panel while settings has focus | 设置获得前台时显示同屏面板预览，同时保留设置焦点。随 `487227d` 合入。 |
| 12-01 15:40 | `b73f583` Show each reconnect failure once | 提交正文记录共用层按一次面板打开显示失败，且失败时面板已隐藏则留到下次打开，在核心与 WPF 覆盖两条路径。随 `9a4dda7` 合入。[历史策略与分支验证](wpf-development-validation.md#2026-12-01-重连失败提示试验) |
| 12-01 17:41 | `078c6ea` Merge branch 'codex/winui3-panel-focus' into main | WinUI 3 迁移、收起控制、控件和首帧改进进入主线。当时项目仍可构建 WPF 参考版。 |
| 12-02 05:14 | `487227d` Merge branch 'codex/winui3-redesign' into main | 将设置预览与既有首帧、收起控制器整合并添加回归。原提交附有需求与实现文档、`BatteryWindow.cs`、`NativeWindow.cs` 的合并冲突列表。[设置预览验收](WINUI-ACCEPTANCE.md#2026-12-02-设置窗口预览) |
| 12-02 05:50 | `9a4dda7` Merge branch 'codex/device-reconnect' into main | WinUI 与 WPF 同步使用按打开会话管理的失败状态，WinUI 的预热、取消呈现和设置预览沿用同一规则。原提交附有使用说明、需求与界面规范的合并冲突列表。[重连反馈验收](WINUI-ACCEPTANCE.md#2026-12-02-重连失败提示) |
| 12-02 14:31 | `c55597c` 添加对 /dependency/ 目录的忽略规则 | 将本地依赖目录排除出 Git 跟踪。 |
| 12-02 14:41 | `a9bffb1` Remove the legacy WPF implementation | 移除 WPF 入口、视图与专属测试。将 WinUI 仍依赖的桌面代码、清单和相应测试迁入现行工程，保留独立核心测试，并统一 SDK 检查和构建目录。[移除 WPF 后的验收](WINUI-ACCEPTANCE.md#2026-12-02-移除-wpf-后的验证) |

在仓库内用 `git show <提交>` 查看仍保留提交的完整正文和变更，用 `git log --first-parent a9bffb1` 查看当时的直接主线。旧 UI 2 原型可用 `git show 5eda209:docs/ui-design/prototype.svg` 查看，PNG 也保存在同一提交的 `docs/ui-design/prototype.png`。基线之外的 `721fe77`（单文件压缩）、另一条 WinUI 试验线 `84ebfdb` 和焦点行为调整 `d7eed3a` 已按上述追加要求清除，下段仅作为历史设计说明。

WinUI 试验线中，用户要求读数与不可用文字切换时保持卡片稳定，电量条从上次位置更新，键盘重连期间继续支持失焦收起。用户选择了四边均匀的边框方案 A，并要求采用 Windows 11 设置那样的覆盖式下拉及 BPbar 主题配色。试验提交的边框按一个物理像素绘制，现行 WinUI 原型按 `main` 共享样式的 1 DIP 背板描边绘制。

## 需求记录来源

| 项目对话 | 对应需求与决定 |
| --- | --- |
| 按 plans 开始工作 | 独立可构建程序，电量监控与音频传输分开。 |
| 改进电量显示软件 | 分组、两种托盘模式、完整数字、单耳、三界面重做与主题一致性。 |
| 记录电量显示改进需求 | 连接手机空闲时的断联、移除 BattMon 接管代码、面板布局、托盘色条及 BPbar 命名。 |
| 迭代蓝牙电量软件 | 沿用 UI 2、描边和字体、连接变化自动刷新、缓存删除、面板定位和限次重试。 |
| 整理 bpbar 并验证构建 | 独立 Git 仓库、按用途命名、重新构建与验收，以及需求和设计文档。 |
| 重连、实时设置及控件反馈 | 重连失败留在卡片内。五项设置即时生效，取消对话框内的保存与取消操作，保留标题栏关闭键，设置失焦继续打开。鼠标操作沿用普通边框，键盘操作有虚线焦点提示。 |

- **R02 手机空闲断联。** 早期记录要求确认 BPbar 是否影响耳机连接手机后的空闲保持。电脑侧落实连接检查、断开时取消重试和查询退避。需求状态于 2026-11-27 按用户确认更新为已解决。
- **R11 设置内的仓库链接。** 初始需求将此项留待创建 GitHub 仓库和确定地址后提醒。独立建库后配置了 Git 远端，设置入口仍待处理。见[软件需求](../requirements.md)。

## 验收档案

- [早期电量验证](battery-ui-validation.md)记录 1.2.0 的显示改进、协议样本与桌面观察。
- [UI 2 历史验收](ACCEPTANCE.md)记录 WPF 三界面重做及最初原型。
- [WPF 开发与验收](wpf-development-validation.md)记录独立建库、重连与实时设置、焦点样式、共用层拆分，以及后续失败提示试验。
- [WinUI 3 验收](WINUI-ACCEPTANCE.md)记录初版至移除 WPF 的回归、离屏渲染、桌面操作及蓝牙实机结果。

旧记录中的 `evidence/`、`backups/`、`intermediates/` 与 `app/` 路径按当时仓库根目录记录。原始设备数据、运行产物、备份和中间材料属于当时环境，其中部分文件在本检出不可用。
