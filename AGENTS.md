# AGENTS.md

给在本仓库工作的 AI 编码代理看。面向人的产品说明见 [`README.md`](README.md)。

本文件只收两类内容：一直成立的约束，和照常识写会写错的坑。每条写成「做什么 —— 为什么」，原因只留一句。一次性 bug 的经过写在提交说明和 `RELEASE_NOTES.md` 里，实现细节写在 `docs/` 和代码注释里，这里都不记。新增一条之前先问：删掉它，下一个代理会不会写错？

## 速查

| 项 | 值 |
| --- | --- |
| 技术栈 | C# / .NET 10（`net10.0-windows`）+ WinForms；只有一个 `HonorMagicBookHelper.csproj`，没有 `.sln` |
| 硬件接口 | 荣耀 BIOS WMI（`root\WMI` 中的 `OemWMIMethod`），另有 ACPI 数据块、EC 寄存器与 HID |
| 编译检查 | `dotnet build`，要求 0 警告 0 错误 |
| 产物 | `.\build.ps1` → `dist\HonorMagicBookHelper.exe`（自包含单文件便携版） |
| Shell | PowerShell 7（`pwsh`） |
| 测试 | 零依赖回归脚本 `.\verify.ps1`；CI（[`.github/workflows/build.yml`](.github/workflows/build.yml)）在构建前执行 `verify.ps1`，随后构建、校验 tag 与 `<Version>` 一致并发布 Release |
| 命名空间 | 所有类型都在根命名空间 `HonorMagicBookHelper` |
| 运行形态 | 不带参数 → 常驻托盘；带 `--set-*` / `--apply-*` → 一次性命令行调用（见 `Program.cs` 顶部注释、README「命令行参数」） |
| 仓库里的隐藏目录 | `.verify/`、`.screenshots/`、`verification/` 是本地验证产物（截图、探针、证据），`.gitignore` 已排除，不提交、不是源码，不需要读 |
| 产品定位 | 无安装程序、无常驻服务、无遥测 |
| 上游 | [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper)；版本号从 v1.0.0 重新计数；这个地址不随产品改名而改 |

## 红线

下面任何一条，没有用户明确同意都不做：

1. 删除或改写 [LICENSE](LICENSE) 中的上游版权声明（`Wintego`），或在未核实协议前宣称其他协议。→ [协议与第三方代码](#协议与第三方代码)
2. 把第三方项目或未明确授权的代码、资源搬进本项目。
3. `git push`、打 tag、触发 CI/Release；改写已推送的提交。
4. 绕开 `HardwareCommand.ApplyAsync` 写入需要管理员权限的硬件接口（见下方架构不变量 1 列出的用户态直写例外）。
5. 新增常驻服务、遥测，或 README 没写明的网络请求。
6. 在用户没有主动点击、也没有显式传参的情况下触发 `pnputil`、计划任务注册、安装/卸载、驱动导入导出。
7. 引入仓库里没有的测试框架或依赖。
8. 在不清楚含义时改动硬件写入路径（命令码、EC 寄存器地址、WMI 方法名、ACPI GUID）。

## 架构不变量

整个程序靠这几条成立。改动要违反其中任何一条，先停下来问。

1. **需要提权的硬件写入只走 `HardwareCommand.ApplyAsync`**：先交给已注册的特权计划任务（不弹 UAC），失败才回退到 UAC 提权。自己另起一次提权，这个设置以后每次都会弹 UAC。（已知用户态直写例外：一次性授权后的 `HonorAcpiDirect` 亮度/麦克风灯与 `CameraMuteService`、触控板 HID `0E` 报告 `TouchpadVendorLink`，以及显示器 DDC/CI、IGCL LUT 与 Gamma 用户态 API。）
2. **只有一个命令槽位** `PendingHardwareCommand`：命令带 requestId 和时间戳，托盘启动时清理过期占用。没有时间戳的占用在崩溃后永远清不掉，之后每条命令都报「另一项设置正在应用」。
3. **exe 的完整路径就是特权任务的身份**：`PrivilegedHardware.AreTasksAvailable()` 比对完整路径，换目录或改名后下一次写入会重新弹 UAC。
4. **硬件状态只有一个来源** `State/DeviceStateReader.cs`：托盘 tooltip 和面板都读它，新增状态加在这里，不在 Menu/Page 里各自解析。
5. **传感器只由托盘读**：面板通过 `ControlPanelForm.RequestSensorRefresh` 请求，经 `NotifySensorsFinished` 拿结果。窗口自己读会和托盘抢同一个命令槽位。系统读数（CPU、内存、磁盘、网络）走用户态 API，不经过特权任务。
6. **不支持的功能不显示**：菜单项和面板分区先用 `IsSupported()` 或同类检测决定要不要创建，不显示成禁用，也不等用户点了再报错。充电上限、键盘背光、高性能模式目前还没有探测，这是已知缺口，新功能不要照它们写。
7. **「已应用」只来自真实结果**：服务返回 `Skipped` / `Busy` / `Failed` 时显示对应状态，不能因为命令发出去了就显示成功。
8. **程序自更新只有一个入口**：托盘、顶栏（更新链接）、设置页的入口都汇到 `ControlPanelForm.InstallApplicationUpdate`；下载、大小与 SHA-256 校验、替换、重启都在 `ApplicationUpdateService` 里完成，页面只画进度。驱动窗口只管 BIOS 和驱动，不提供程序更新。

## 工作流程

### 1. 动手前先读

`docs/control-panel-design.md` 不是人工写好的规范，是之前每一轮改动后由 AI 代理自己追加的实现记录（数据来源、显示规则、踩过的坑、为什么这么改），相当于给下一轮自己（或接手的另一个代理）用的外置记忆。改控制面板前先按下表定位该读的章节，改完之后把这轮的发现新开一节追加进去——这一步和改代码同等重要，不是可做可不做的收尾。`docs/control-panel-design.md` 与 `RELEASE_NOTES.md` 体积较大，读取时按标题搜索或只读首尾相关行，不要整文件读入上下文。

| 要改的地方 | 先读 |
| --- | --- |
| 控制面板任意页面 | `docs/control-panel-design.md`（每页的降级状态、视觉规则 §51 在这里） |
| 性能模式、电源计划、功耗相关的 BIOS 命令 | `docs/control-panel-design.md` §48（TurboX 架构复查：固件/IPF 底层与电脑管家软件侧组件） |
| 和协议有关的文字 | README [开源协议](README.md#开源协议) |

另外读下方[按区域规则](#按区域规则)里对应的小节。

`docs/control-panel-design.md` 里的 `§51`、`§48` 这类章节号会随文档继续增长而漂移（新发现追加在已有小节里，也会插入新编号的小节）。号码对不上时以标题文字去定位，不要假设数字永远准确。

### 2. 构建与验证

- 命令一律用 `pwsh`，不用 Windows PowerShell 5.1：`Set-Content` 的默认编码、`ConvertFrom-Json -AsHashtable`、`Join-String` 在两个版本之间行为不同，会悄悄出错。
  - 例外：`ApplicationUpdateService.ReplaceElevatedAsync` 故意调用 `powershell.exe`，因为每台 Windows 都自带它。别改这一处。
  - 从 Windows PowerShell 5.1 调用 `pwsh -Command "..."` 时，`$变量` 与内层双引号会被外层 PS 5.1 提前展开或剥离；包含变量的脚本一律改用 `-File` 或单引号传参。
- 编译通过就是验证的上限：多数命令行分支需要管理员权限或已注册的特权任务，没有真实荣耀硬件跑不出预期效果。改了硬件相关代码，要在回复里说明在其他机型上、或硬件没有响应时会怎样降级。
- 不依赖 WinForms/WMI 的纯逻辑写成静态纯函数（例如 `BatteryProtectionController.Thresholds`），并纳入零依赖的 `.\verify.ps1`（临时目录构建后即删）校验回归。
- 需要实际跑一段逻辑时，在仓库外建临时项目链接本仓库源码（做法见 `docs/control-panel-design.md` §29.8），跑完就删，永远不进仓库。
  - 离屏验证异步 UI 前先装上 `WindowsFormsSynchronizationContext`，否则 `await` 之后的代码跑在线程池上，读到的控件状态是竞态结果，看起来像产品 bug。
- 离屏渲染测不出真实点击、键盘焦点和其他缩放比例。没在真机上看过的，在回复和 `docs/control-panel-design.md` 对应小节的验证记录里写明。
- 涉及异步化、并发取消、锁/事件订阅、`Dispose()`、键盘钩子或焦点重绘的改动，提交前必须对照 diff 做一次调用链对抗自审（核对调用线程、`await` 后 `_busy`/代数守卫、外层 `catch` 是否吞取消或错配异常类型、提前 `return` 是否跳过收尾、`Dispose` 与工作协程谁先结束）——`dotnet build` 0 警告拦不住竞态、生命周期与错误契约缺陷。

### 3. 替换本机正在运行的版本

每次产出能运行的新版本后执行，exe 路径保持不变（见不变量 3）。

1. 确定目标路径：`(Get-Process HonorMagicBookHelper).Path`，对照 `(Get-ScheduledTask -TaskName 'Honor MagicBook Helper Privileged Hardware').Actions.Execute`。
2. 确认没有硬件命令、提权实例或计划任务正在执行。
3. 退出实例（托盘菜单「退出」或 `Stop-Process -Name HonorMagicBookHelper`）。目标在 `dist\` 下时必须在构建前退出，运行中的 exe 被锁住，`dotnet publish` 会失败。
4. 运行 `.\build.ps1`。
5. 目标不在 `dist\` 下时，把 `dist\HonorMagicBookHelper.exe` 覆盖过去。目标在不可写目录时，复制需要管理员权限，不要为此关 UAC 或改目录权限。
6. 从目标路径启动，用 `Get-Process` 确认进程起来了。
7. 用 `(Get-Item <文件>).VersionInfo.FileVersion` 核对 `dist\` 和目标路径的文件，都应等于 `.csproj` 的 `<Version>`。

- 本机原本没有实例在跑：只做第 4 步，需要验证时从 `dist\` 启动一次。
- 用户自己挪过 exe：替换后重新注册任务（`--install-privileged-tasks`）。不要为了省事主动换路径。

### 4. 提交（不用问）

满足下面三条就直接提交到当前分支：

- `dotnet build` 0 警告 0 错误，且 `.\verify.ps1` 全部通过；
- 已按[完成前检查](#完成前检查文档同步)补齐文档（含并发/生命周期改动的对抗自审）；
- 临时探针和调试文件已清理。

提交写法：

- 标题：一句英文祈使句，例如 `Install application updates on the settings card`。
- 正文：用要点说明**为什么**这样改、放弃了哪些方案。
- 一次提交只做一件事。代码和它带来的文档改动放在同一个提交里；只改约定或文档的单独提交。

### 5. 推送与发布（必须先问）

- 版本号按语义化版本递增（已发布的 tag 不删改，避免影响自更新）：新功能 / 新硬件后端升第 2 位（如 `2.24.0`），纯修复 / 小调整升第 3 位（如 `2.24.1`），大架构重构或不兼容变更升第 1 位（如 `3.0.0`）。
- `git push`、打 tag、触发 CI/Release 都要等用户明确同意，也不要顺手推到别的分支。已推送的提交不 `--amend`、rebase 或 force push，要修正就再补一个提交。
- CI 只把 `RELEASE_NOTES.md` 的第一节 `## ` 发成 Release 说明，并校验它的标题里有 `.csproj` 的版本号。所以：
  - 顶部一节还没发布（`git tag -l v<Version>` 为空）时，新改动并进这一节；要升版本号就改这一节的标题和 `<Version>`，不另起一节。另起一节的话，下面那几节不会出现在任何 Release 页面上。
  - 同一节里自己引入又自己修掉的问题，直接改原来那一条，不记成 Fixed：用户从没见过它。

## 按区域规则

### 硬件写入与特权命令

- 等结果的时长不能短于被调用方的最长耗时：普通写入 30 秒，荣耀服务启停 120 秒，任务自身的 `ExecutionTimeLimit`（`PT5M`）还要更长。超时不等于「没有执行」：槽位空了说明任务已经取走命令，这时抛 `HardwareCommandUnconfirmedException`，界面说「可能还在应用」，不退回去提权——同一条命令跑两遍会写两次寄存器。只有任务根本没取走时才走 UAC 回退。
- 等结果用 `RegNotifyChangeKeyValue`，不 sleep 轮询；先注册通知再检查结果，否则中间那一刻的写入会被漏掉。
- 写入成功后在特权实例里顺带读一次传感器回填快照（`RefreshSensorsBestEffort`），并保留快照里刚写入的阈值、背光、性能模式：EC 可能还没反映，页面会读回旧值。
- 固件事件不等于固件动作：触控板 `0E` 报告只上报手势和按压，窗口最小化、关闭这类动作要自己实现（`WindowCornerActions`）。只写一个开关不等于功能实现了。收到不认识的 `0E` 字节至少记一行日志。
- 需要管理员的一次性系统工具（例如 `powercfg /batteryreport`）加一个命令参数交给特权任务执行，不另开一次 UAC，页面也不自己提权。（特例：驱动导出/导入 `DriverTransferService` 有意每次单独确认 UAC，见 README。）
- 每次传感器读取都会起一个特权进程：托盘悬停先等指针停住 400 ms，之后 30 秒一次，不要更频繁。
- 卸载清理只删本程序自己的东西：计划任务、授予当前用户的 HKLM 权限（`HonorAcpiDirect` 与 `CameraMuteController`）、`HKLM\SOFTWARE\HonorMagicBookHelper`（触摸屏父控制器记录）及 `%ProgramData%\HonorMagicBookHelper` 走一次 `runas`（`--remove-privileged-task`），Run 值、`HKCU\Software\HonorMagicBookHelper` 和 `%LocalAppData%\HonorMagicBookHelper` 由托盘进程自己删。设置键要在 `Application.Run` 返回之后删，运行期间删会被重建。充电上限在硬件里，清理不替用户改。

### 桌面壁纸

- 壁纸写 `HKCU` 和 `SystemParametersInfo`，不需要管理员权限，也不经特权任务。它和硬件写入是两条平行的路，不要把壁纸命令塞进 `HardwareCommand`。
- `SPI_SETDESKWALLPAPER` 一次 190–235 ms，只在后台线程调用；设之前先比 `DesktopWallpaper.Current()`，已经是要设的那张就跳过。
- 跟随深浅色用托盘已有的 `UserPreferenceChanged` 订阅，不新增订阅也不轮询。判断值取 `AppsUseLightTheme`，并和上一次的值比较：改一次设置会连着发好几个事件。
- 设一张图会结束幻灯片和 Windows 聚焦，这是系统行为；提示只在真的在放幻灯片时出现，不当成功能规则。

### 键盘与热键钩子

- `WinKeyLockService`（`WH_KEYBOARD_LL`）与 `SystemKeys` 不写硬件、不经 `HardwareCommand.ApplyAsync`，在托盘 UI 线程运行并受 Windows UIPI 限制（不拦截管理员权限前台窗口）。
- 荣耀笔记本的物理 `Fn` 键由键盘 EC 固件内部处理，不产生 OS 虚拟键（实测 `Fn + Win` 在 Hook、RawInput、HID 与 `OemWMIEvent` 中均与单按 `Win` 无异）；不要尝试用系统层钩子识别 `Fn` 组合。
- `WH_KEYBOARD_LL` 回调只做纯内存状态判定，写 `HardwareSettings` 与弹出通知必须经 `BeginInvoke` 异步投递（如 `PostOnUiThread`）——不得经过带 `if (!InvokeRequired) action()` 短路的分发器，因为低级钩子本身就跑在 UI 线程上，短路会退化成同步执行并触发 `LowLevelHooksTimeout`。
- 注入 `0xE8` 掩码键压制开始菜单时必须写入 `OwnExtraInfo` 并在回调开头按该标记放行，防止重入死循环；切模式时只在真正 `UnhookWindowsHookEx` 时清状态，仅吞掉自己拦截过 `KeyDown` 的对应 `KeyUp`，并挂接 `EVENT_SYSTEM_DESKTOPSWITCH` 在切入 UAC / `Ctrl+Alt+Del` 安全桌面时重置过滤状态，避免丢 `KeyUp` 卡键。

### 状态与读数

- 每秒一次的刷新只给概览页，定时器跟着 `VisibleChanged` 和 `Owner.IsSliding` 启停；页面看不见、面板收起或正在滑动时都要停。
- 能算出下一次时机的用一次性定时器（护眼、定时背光），没有计划就不唤醒；固定间隔轮询一天会把 CPU 从空闲里叫醒几千次。
- 每秒读数不用 `Win32_PerfFormattedData_*`（一次几百毫秒，会卡 UI 线程），改用 PDH（`PdhAddEnglishCounter` 在中文系统上也能用）或 P/Invoke。
- 网络速率只统计默认路由所在的网卡（`GetBestInterface`），否则 Hyper-V/WSL 的虚拟网卡会把同一份流量算两遍。

### 异步、并发与 WMI 订阅

- 同步查询移进 `Task.Run` 前，先给共享静态缓存加锁；`await` 回到 UI 线程后除 `IsDisposed` 与代数外，还需检查 `_busy` 等操作锁，否则窗口激活回刷会把正在应用的用户状态覆写回旧值。
- 支持联动 `CancellationToken` 的方法禁止在最外层用无条件 `catch (Exception)` 吞掉 `OperationCanceledException`，并行任务异常退出前需先等待已取消的兄弟任务，避免误报错误日志或触发 `UnobservedTaskException`。
- 含后台工作循环的 `IDisposable` 服务在 `Dispose()` 中先置 `_disposed` 并取消令牌，不要在工作循环仍在排空退出时提前释放它正在读取的 `CancellationTokenSource` 或 `SemaphoreSlim`（未访问 WaitHandle 时无内核句柄泄漏），且等待与排空必须完整位于 `try/catch (OperationCanceledException)` 内。
- `ManagementEventWatcher` 订阅与重连统一使用 `Hardware/ResilientWmiWatcher.cs`——`Start()` 可能同步成功随后异步触发 `Stopped`，只有在 `Start()` 成功后才记录引用且仅在连续健康运行后才重置退避，防止泄漏 watcher 或陷入 2 秒无限重连风暴。

### 控制面板 UI

每页在硬件拒绝、UAC 被取消、命令槽位被占用时显示什么，以 `docs/control-panel-design.md` 为准，不要自己发明错误展示方式。视觉规则的完整说明在该文档 §51，下面只列容易写错的。

**颜色与控件**

- 一个角色一个颜色：边框是 `Separator`；选中、主操作、「已应用」是 `Accent`；失败、需要确认的动作、有可用更新是 `Danger`。不为「以后可能分开」新增一个同值的颜色。
- 语义色只画在线条、图标和文字上，按钮、选项、卡片不整块填色；开关轨道、进度条、刻度条这类指示控件例外。红色不用于选项。
- 可点击的样式是固定的几种：选项按钮 `FlatChoiceButton`（选 `Tone`）、操作按钮 `FlatActionButton`（选 `ActionButtonVariant`：Secondary / Primary / Danger / Icon / Link）、开关 `FlatSwitch`、选择器 `FlatPickerButton`。调用处只选变体或色调，不传颜色、不自己画边框。觉得需要新外观时先问，不要随手给枚举加成员。
- 每张卡片最多一个 Primary；Danger 的动作必须先弹确认框。
- 链接用 `Link` 变体，不用 `LinkLabel` 或原生 `Button`。
- 圆角控件先用 `FlatPaint.BackdropColor` 清父底色，再走 `FlatPaint.FillAndDrawBorder`（内部已切 `PixelOffsetMode.HighQuality`）与 `FlatPaint.StrokeWidth` 取整数物理像素，不直接 `Clear(surface)` 露方角，也不写 1.5 这类小数线宽。
- 会被禁用的标签用 `FlatLabel`：系统画的禁用 `Label` 在深色卡片上几乎看不见。
- 界面与通知图标只来自 `Controls/PanelIcons.cs`（16 单位网格、1.25 描边、圆头线帽），新图标加进 `PanelIcon` 枚举；控制面板、驱动窗口与通知卡片统一使用该矢量图标库，整个应用不依赖 `Segoe MDL2 Assets` 图标字体。唯一的例外是通知卡片用 1.05 描边（`NotificationOverlay.IconStrokeWidth`），贴近 Windows 11 原生硬件指示条的线条；其他调用处不传描边宽度。

**布局**

- 布局数值只用 `Infrastructure/Metrics.cs` 的常量，调用处不写数字。新版式先在那里加常量；两个角色数值相同也分成两个常量；新间距只用 4 的倍数。
- 控件缩放用 `Metrics.Scale(control, value)`。窗口系数取目标显示器 `WindowDpi.ScaleOf(Screen)`，不用窗口自己的 `CreateGraphics().DpiX`：进程是 PerMonitorV2，窗口落在哪块屏不由我们决定。
- DPI 变化就重建窗口（面板走 `RebuildForAppearanceChange`，驱动窗口重开）：WinForms 收到 `WM_DPICHANGED` 只改窗口尺寸、不缩放控件。`Visible` 之前的变化忽略；正在传输时先记下，操作结束后再重建。
- 纵向排版交给 `VerticalStack` / `Card`，不在页面里手动定位；需要新行为时覆写 `VerticalStack.FitChild`。卡片标题用 `CreateSection` / `AddSectionHeader`，卡内分组标题用 `CreateGroupCaption`。卡内文字只有一条左边线 `Metrics.CardTextLeft`。
- 同一行的操作按钮等宽（先用 `ActionButtonWidth` 算一次），选项组铺满整列。
- 判断一个控件该不该占位不用 `Control.Visible`：父控件隐藏时它一律返回 false。用自己的字段。
- 文字可能为空的状态行跟着文字设 `Visible`，空着时不占一行。
- 每秒刷新的读数用普通 `Label`，不用 `FadingLabel`：后者每次赋值都重新淡入，一秒一次就是闪烁。
- 尺寸会变、又自己画边框的控件，构造时设 `ResizeRedraw` 或改完尺寸立刻 `Invalidate()`：系统只重绘新露出的那一条。
- `ButtonBase` 派生的自绘控件不触发 `Paint`，调 `base.OnPaint` 会把系统按钮画到上面。要在它上面叠装饰，就用一个包住它的 `Panel` 画。
- 直接继承 `Control`（非 `ButtonBase`）且依赖 `Focused` / `ShowFocusCues` 的自绘控件，必须覆写 `OnGotFocus`、`OnLostFocus` 和 `OnChangeUICues(ChangeFocus)` 调用 `Invalidate()`——`Control` 基类不会在焦点变化时自动重绘。
- 卡片标题行右侧的状态只放控件本身显示不出来的信息（实时值、读数失效的原因）。

**语言、主题与文案**

- 调用 `L.Set` / `AppTheme.SetMode` 之后走 `RebuildForAppearanceChange`：控件在构造时就把文案和颜色读进去了。新设置项影响文案或配色就重建窗口，只影响控件状态就刷新。
- 不要把 `L.T(...)` 的结果存进 `static readonly` 字段：切换语言后它停在启动时的语言，编译器不会提示。
- 文案规则：
  - 说明只回答「这是做什么的」：页面不写副标题，卡片说明一句话或不写。
  - 不讲原理，不出现内部名称（服务名、APO、ICC、伽马曲线）。
  - 限制条件（HDR、需接通电源）在成立时才显示；风险只在确认框里说一次，写「会发生什么 + 能否撤销」。
  - 短句直写，不用冒号、分号、破折号、括号串句，不说「本程序」。三种语言各自照此写，不逐句互译。
  - 一件事一个叫法：定时、电脑管家、奇安信防护、触摸屏、色彩模式。托盘 tooltip 与面板共用同一句。

**窗口生命周期**

- 由人触发的关闭都调用 `Close()`，经过 `ControlPanelForm.OnFormClosing`，不调用 `Dispose()`。替换窗口（换语言、主题、放置方式）用 `CloseWithoutAnimation()`。保留其中按 `CloseReason` 的过滤，否则退出程序那次关闭也会播动画，退出被取消，进程留在托盘里。
- 移动居中面板的代码先判断 `_docked`，这个模式下位置和大小只由 `_dockBounds` 决定；移动时经过 `SuspendTopMost` / `ResumeTopMost`，滑动期间不置顶。用户的置顶选择读 `TopMostEnabled`，不读 `Form.TopMost`。
- 面板滑动用 `PanelSlideAnimator`（按合成器帧 `DwmFlush` 推进，位置由时间和 `Motion` 曲线算出），不用 `System.Windows.Forms.Timer`：它在 120 Hz 屏幕上每帧要等 2–3 次刷新。不要加单帧位移上限，它会把曲线抹成匀速。
- 滑动期间不读硬件：`OnShown` / `OnActivated` 里的刷新等 `FinishSlide` 之后再执行。
- 通知卡片（`NotificationOverlay`）在 Windows 11 上不用 `Form.Opacity`：`WS_EX_LAYERED` 会让 DWM 丢掉亚克力。卡片也不淡入淡出，照 Windows 原生音量浮层从任务栏后面升起、退回（`Motion.Rise` / `Motion.Drop`），换一条通知时先完全退场再升起下一条。露在屏幕外的部分靠缩短窗口藏起来，不要用 `Region` 或 `SetWindowRgn`：它裁不掉 DWM 画的亚克力底，重绘后还会变色。卡片隐藏后要销毁窗口、下一条通知重建，否则再次弹出是黑底，所以换卡的过程里不能 `Hide()`；DirectWrite 渲染器按字号在进程内共享，不随窗口销毁。Windows 10 走旧的半透明卡片（12 dp 滑动加淡入淡出），窗口常驻。唯一的例外是独占全屏或临时切换了分辨率的游戏（`IsFullScreenOverlayMode`）：亚克力窗口会让游戏最小化，这时改用 `UpdateLayeredWindow` 的点击穿透弹窗，原地淡入淡出。这种窗口自己拦下 `WM_PAINT`，拦下时必须 `ValidateRect`：更新区域不清掉，消息循环就被它占满，排在后面的 `WM_TIMER` 永远轮不到，卡片不会消失。

### 异常与日志

- 按外部接口的实际契约捕获异常与错误码，不凭 CLR 常识猜（如 WMI 拒绝访问抛 `ManagementException`，未保证 `SetLastError` 的 Win32 API 读到的错误码是残留值）——写错分支会让编译和单测照常通过，但授权或回退路径永远不触发。
- 静默降级也要在日志里保留真实原因，不把权限拒绝、硬件不支持和临时故障混写成 `unavailable`；排查时见到 `拒绝访问` / `AccessDenied` 等 `[ERROR]` 先核实根因，不当作良性噪音跳过。
- 三处异常入口都要接：`Application.ThreadException`（记日志、提示、继续运行）、`AppDomain.UnhandledException`（记日志）、`TaskScheduler.UnobservedTaskException`（记日志并 `SetObserved()`）。托盘程序「图标突然没了」只能靠日志查。
- 进程终止前的通知要同步投递到托盘线程并等待，最多 500 ms：出错的可能正是那条线程。
- 错误提示 30 秒最多一次，日志每次都写。

### 驱动检查与下载

- 驱动检查有两个来源，缺一不可：荣耀更新平台快，但不含 BIOS；支持站覆盖全部组件和 BIOS。要不要跳过支持站，按组件覆盖判断，不按包的数量。
- 平台返回的是包目录，直接请求是 403，文件在 `<目录>/full/update.zip`。
- 域名白名单（`honor.com`、`hihonor.com`、`hihonorcloud.com`、`hihonorcdn.com`）用「等于或以 `.域名` 结尾」判断：`EndsWith("honor.com")` 会放行 `notahonor.com`。
- 连接和传输分别受 `ConnectTimeout` / `StallTimeout` 限制，超时要显示出来，不能让进度条停着不动。
- 代理策略两条链路分开：GitHub 程序自更新经 `SystemProxyRoute` 优先走系统代理并在不可达时回退直连；荣耀更新平台与支持站保持 `UseProxy = false` 直连，不要混用。

### 协议与第三方代码

- 本仓库采用 MIT 协议（见根目录 [`LICENSE`](LICENSE)）。上游 [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper) 已在仓库根目录提交正式的 [MIT `LICENSE`](https://github.com/Wintego/Honor-PC-Helper?tab=MIT-1-ov-file)；保留 `Wintego` 版权与许可声明即可。改相关文字前先读 README [开源协议](README.md#开源协议)。
- 引入任何第三方代码前，先查来源仓库自己的协议。公开不等于能复制。

### 代码风格

- 目录：`App/` 入口与托盘生命周期；`Hardware/` BIOS WMI / ACPI / HID / 音频底层；`Privileged/` 特权任务与命令槽位；`State/` 归一化状态与读数；`Features/<功能>/` 各功能；`ControlPanel/` 面板窗口与概览；`Controls/` 自绘控件；`Infrastructure/` 日志、主题、多语言、布局常量、启动项。新功能在 `Features/` 下建子目录。
- 文件名后缀表示职责：`*Controller.cs` 读写硬件，`*Service.cs` 轮询或订阅事件，`*Menu.cs` 托盘菜单，`*Page.cs` 控制面板页面。
- 所有类型留在根命名空间 `HonorMagicBookHelper`，不引入子命名空间：移动文件就不会改变任何引用。
- 可见性默认 `internal sealed`，没有跨程序集的需要就不用 `public`。
- 使用新语法：`switch` 表达式做枚举映射，异常类用主构造函数，file-scoped namespace。`Nullable` 已开启，不引入可空警告。
- 注释写「为什么」，不复述代码在做什么，一律用英语。
- 命名：类型、方法、属性、常量用 PascalCase，私有字段用 `_camelCase`。

## 停下来确认

遇到下面任何一种情况，先向用户确认或查证，不要靠猜继续改：

- 不确定硬件寄存器、WMI 方法名、ACPI GUID 的含义或改动后果 → 只读不写。
- 第三方代码的协议归属不清楚。
- README、AGENTS.md、`docs/` 对同一件事说法矛盾 → 先指出矛盾，确认哪份是现状。
- 改动似乎需要仓库里没有的依赖、框架、常驻服务，或自动触发的系统命令。
- 改动要违反[架构不变量](#架构不变量)中的一条。

## 完成前检查（文档同步）

| 改动了什么 | 同步更新 |
| --- | --- |
| 功能一览、命令行参数、功能键行为 | `README.md`、`README.en.md`、`README.ru.md` 的对应表格，三份同步改 |
| 新增网络请求 | 在三份 README 的「联网与隐私」里写明 |
| 控制面板任何改动（信息架构、页面规则、视觉规则、数据来源） | 在 `docs/control-panel-design.md` 里新开一节追加这轮的记录，不要回头整体改写旧章节 |
| 用户能感知到的变化 | 写进 `RELEASE_NOTES.md` 顶部一节（英文，归入 Added / Changed / Fixed）；顶部一节已经发布过才新开一节并更新 `<Version>`，见[推送与发布](#5-推送与发布必须先问) |
| 会反复出现的约束、照常识会写错的坑 | 本文件对应小节，先按开头的收录标准判断 |

完成后进入[提交](#4-提交不用问)。
