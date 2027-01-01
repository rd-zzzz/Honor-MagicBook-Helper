# AGENTS.md

给在本仓库工作的 AI 编码代理看。产品说明见 [`README.md`](README.md)。只收两类内容：一直成立的约束，和照常识写会写错的坑（「做什么 —— 为什么」，原因只留一句）。一次性 bug 经过写在提交说明/`RELEASE_NOTES.md`，实现细节写在 `docs/`/注释。

## 速查

| 项 | 值 |
| --- | --- |
| 技术栈 | C# / .NET 10（`net10.0-windows`）+ WinForms；单 `HonorMagicBookHelper.csproj`，无 `.sln` |
| 硬件接口 | 荣耀 BIOS WMI（`root\WMI` `OemWMIMethod`）、ACPI 数据块、EC 寄存器、HID |
| 构建/检查 | `dotnet build`（0 警告 0 错误）；`.\build.ps1` → `dist\HonorMagicBookHelper.exe`（自包含单文件） |
| Shell / 测试 | PowerShell 7（`pwsh`）；零依赖 `.\verify.ps1`（CI [`.github/workflows/build.yml`](.github/workflows/build.yml) 先跑它，再构建、校验 tag 与 `<Version>` 并发布） |
| 结构 | 全部类型在根命名空间 `HonorMagicBookHelper`；无参常驻托盘，带 `--set-*` / `--apply-*` 为一次性调用（见 [App/Program.cs](App/Program.cs)） |
| 忽略目录 | `.verify/`、`.screenshots/`、`verification/` 为本地验证产物，`.gitignore` 已排除，不必读 |
| 定位/上游 | 无安装程序、无常驻服务、无遥测；上游 [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper)（保留版权，从 `v1.0.0` 重新计数） |

## 红线（未获用户明确同意不做）

1. 删除/改写 [LICENSE](LICENSE) 中的 `Wintego` 版权声明，或在未核实前宣称其他协议。
2. 搬入第三方项目或未明确授权的代码/资源。
3. `git push`、打 tag、触发 CI/Release；改写已推送提交。
4. 绕开 `HardwareCommand` 的统一提权入口写需要管理员权限的硬件接口（例外见不变量 1）。
5. 新增常驻服务、遥测，或 README 未写明的网络请求。
6. 无用户主动点击/显式传参时触发 `pnputil`、计划任务注册、安装/卸载、驱动导入导出。
7. 引入仓库没有的测试框架或依赖。
8. 不清楚含义时改动硬件写入路径（命令码、EC 地址、WMI 方法名、ACPI GUID）。

## 架构不变量（违反前先停下问）

1. **交互式硬件提权统一走 `HardwareCommand`**。托盘用 `ApplyAsync`，面板用 `ApplyInlineAsync`。优先交给特权计划任务，仅任务不可用或确认未启动时可回退 UAC。一旦尝试调用 `task.Run`，即使 COM 抛错也不能回退 UAC，调度器可能已启动任务。用户态直写例外：一次性授权后的 `HonorAcpiDirect` 亮度/麦克风灯与 `CameraMuteService`、触控板 HID `0E` 报告 `TouchpadVendorLink`、音频用户态后端 `DtsAudioRpc` / `SenaryPropertyStore`（仅拒绝访问时提权）与 `MicrophoneSceneController` / `SenaryElevocRpc` / `ForteMediaRpc` / `CallNoiseReductionController`、DDC/CI、IGCL LUT、`AmdAdlWhitePoint` 与 Gamma API。
2. **单一命令槽位 `PendingHardwareCommand`**：带 requestId 和时间戳，托盘启动清过期占用（否则崩溃后永久报忙）。
3. **exe 完整路径即任务身份**：`PrivilegedHardware.AreTasksAvailable()` 比对完整路径，挪路径或改名后下次写入会重弹 UAC。
4. **状态唯一来源 `State/DeviceStateReader.cs`**：托盘 tooltip 与面板共用，不在 Menu/Page 各自解析。
5. **传感器只由托盘读**：面板经 `ControlPanelForm.RequestSensorRefresh` / `NotifySensorsFinished` 获取，否则会和托盘抢命令槽位。CPU/内存/磁盘/网络走用户态 API。
6. **不支持的功能不显示**：先用 `IsSupported()` 类检测决定是否创建，不置灰不点击后报错。充电、背光亮度与熄灭时间分别依据 `DeviceState.Controls` 判断，读取异常不代表不支持，保留已启用功能的恢复入口。
7. **「已应用」只来自真实结果**：返回 `Skipped`/`Busy`/`Failed` 时显示对应状态。
8. **自更新唯一入口 `ControlPanelForm.InstallApplicationUpdate`**：下载、SHA-256 校验、替换、重启均在 `ApplicationUpdateService`；驱动窗口只检查并共享更新结果，不负责安装。

## 工作流程

### 1. 动手前先读

`docs/control-panel-design.md` 是本地 `.gitignore` 排除的面板实现记录，存在时先读顶部索引与末尾，按标题定位，勿整文件读入。已归档方案只供溯源，不执行其中的旧步骤。

| 改动范围 | 先读 |
| --- | --- |
| 控制面板任意页面 | `docs/control-panel-design.md`（降级状态、视觉规则 §51） |
| 性能模式/电源计划/功耗 BIOS 命令 | `docs/control-panel-design.md` §48（TurboX 架构复查） |
| 协议相关文字 | README [开源协议](README.md#开源协议与致谢) |

改完控制面板后在 `docs/control-panel-design.md` 末尾追加新节。另读下方对应[按区域规则](#按区域规则)。

### 2. 构建与验证

- 一律用 `pwsh`，不用 Windows PowerShell 5.1（编码、`ConvertFrom-Json` 等行为不同）。例外：`ApplicationUpdateService.ReplaceElevatedAsync` 故意调自带的 `powershell.exe`，勿改。从 PS 5.1 调 `pwsh -Command` 会提前展开 `$变量` 与剥离内层双引号，带变量一律用 `-File` 或单引号。
- 多数硬件命令依赖管理员权限与荣耀真机，改硬件代码须在回复里说明他机或无响应时的降级行为。
- 不依赖 WinForms/WMI 的纯逻辑写成静态纯函数并在 `Tests/` 对应功能目录补测试，注册到 `Tests/VerifyMain.cs` 后用 `.\verify.ps1` 运行；临时运行探针放仓库外（见 `docs/control-panel-design.md` §29.8），跑完即删。离屏验证异步 UI 前先装 `WindowsFormsSynchronizationContext`。
- 离屏渲染测不出真实点击、焦点与其他缩放，未真机验证的须在回复与设计文档注明。
- **异步/并发/生命周期改动**提交前必做 diff 调用链对抗自审（调用线程、`await` 后 `_busy`/代数守卫、外层 `catch` 是否吞取消或错配异常、提前 `return` 漏收尾、`Dispose` 与工作协程先后）。
- **持久化状态与守卫改动**：按「全新安装 / 上个已发布版本旧状态 / 混合或外部改写」列矩阵，在 `Tests/` 用内存读写测多步闭环（如旧版写入 → 升级 → 恢复 → 再禁用 → 再恢复），不能只测单步纯函数。判定不确定时勿顺手删原始备份记录，显式恢复操作须留兜底出口，不能静默死锁。

### 3. 替换本机正在运行的版本

产出新版本后执行，保持 exe 路径不变：
1. 对照 `(Get-Process HonorMagicBookHelper).Path` 与计划任务 `Honor MagicBook Helper Privileged Hardware` 的 `Actions.Execute`；确认无硬件命令/提权实例/任务在跑。
2. 退出运行实例（目标在 `dist\` 下必须在构建前退出，否则被锁），跑 `.\build.ps1`。
3. 目标不在 `dist\` 下时覆盖过去（不可写目录需管理员权限，勿关 UAC）；从目标路径启动并用 `Get-Process` 确认。
4. 核对 `dist\` 与目标文件的 `VersionInfo.FileVersion` 均等于 `.csproj` 的 `<Version>`。若本机无实例则仅构建；用户自挪路径则重跑 `--install-privileged-tasks`。

### 4. 提交（不用问）

满足 `dotnet build` 0/0、`.\verify.ps1` 全过、文档同步与对抗自审完成、临时文件已清理后直接提交当前分支。标题用一句英文祈使句，正文用要点写**为什么**及放弃的方案；一次只做一件事，只改约定/文档的单独提交。

### 5. 推送与发布（必须先问）

- 版本号按「大更新.新功能.提交数」（已发布 tag 不删改）：第 1 位大架构/不兼容变更，第 2 位新功能/新硬件后端（升第 1/2 位时第 3 位归零）；仅修复/小调整发版时第 3 位 = `git rev-list --count --first-parent vX.Y.0..HEAD`（**合并提交算 1 次，改版本号提交本身不算**，在改版本号之前计算；日常提交不改 `<Version>`）。
- `git push`、打 tag、触发 CI/Release 必先获同意；已推送提交不 `--amend`/rebase/force push。
- CI 只发布 `RELEASE_NOTES.md` 第一节 `## ` 并校验其标题含 `<Version>`：顶部一节未发布（`git tag -l v<Version>` 为空）时直接并入或改标题，勿另起新节；同节内自引自修的问题直接改原条。

## 按区域规则

### 硬件写入与特权命令

- 结果等待不能短于最长耗时：普通写入 30s，荣耀服务启停 120s，任务 `ExecutionTimeLimit` 为 `PT5M`。交互式命令在 `task.Run` 返回后等待 15 秒。若任务未取走命令，按 requestId 原子撤槽。撤槽成功提示「命令已取消」，无法确认撤回则提示「设置可能仍在应用中」。两种情况都通过 `HardwareCommandUnconfirmedException` 阻止重复写入。
- 等结果用 `RegNotifyChangeKeyValue`，先注册通知再查结果，勿 sleep 轮询。
- 写入成功后 `RefreshSensorsBestEffort` 回填快照，并保留刚写入的阈值/背光/性能模式（防 EC 滞后回旧值）。
- 触控板自检发现的未知 HID 候选只用于诊断，不能仅凭 VID/PID 关联或报告长度开放写入。
- 固件事件 ≠ 固件动作：触控板 `0E` 只上报手势/按压，窗口动作须自实现（`WindowCornerActions`）；不认识的 `0E` 字节至少记一行日志。
- 需提权的一次性系统工具（如 `powercfg /batteryreport`）加参数交特权任务，勿另开 UAC（特例：`DriverTransferService` 驱动导入导出有意每次弹 UAC）。
- 每次读传感器会起特权进程：托盘悬停等 400 ms，之后 30 s 一次。
- 驱动导入导出、程序更新和卸载清理共用 `MaintenanceGate`，从异步操作开始持有到收尾完成，避免托盘退出或清理中断传输。
- 卸载只删自有项：任务、HKLM 授权、`HKLM\SOFTWARE\HonorMagicBookHelper`、`%ProgramData%\HonorMagicBookHelper` 走一次 `--remove-privileged-task`；Run 值、`HKCU\Software\HonorMagicBookHelper`、`%LocalAppData%\HonorMagicBookHelper` 由托盘在 `Application.Run` 返回后删（运行中删会重建）；不改硬件充电上限。

### 桌面壁纸

- 写 `HKCU` 与 `SystemParametersInfo`，不走特权任务。`SPI_SETDESKWALLPAPER` 耗时 190–235 ms，只在后台线程调用且与 `DesktopWallpaper.Current()` 相同时跳过。
- 跟随深浅色复用托盘已有 `UserPreferenceChanged`，比较 `AppsUseLightTheme` 与上次值（改一次设置会连发多事件）。幻灯片提示仅在实际播放幻灯片时出现。

### 键盘与热键钩子

- `WinKeyLockService`（`WH_KEYBOARD_LL`）与 `SystemKeys` 在托盘 UI 线程运行、受 UIPI 限制（不拦管理员窗口），不走 `HardwareCommand`。
- 物理 `Fn` 键由 EC 处理、不产生 OS 虚拟键（`Fn + Win` 与单按 `Win` 无异），勿尝试用系统钩子识别 `Fn` 组合。
- 回调只做纯内存判定；写设置与弹通知须 `BeginInvoke` 异步投递，禁止带 `if (!InvokeRequired) action()` 短路的分发器（钩子就在 UI 线程，短路会同步执行触发 `LowLevelHooksTimeout`）。
- 注入 `0xE8` 掩码键须带 `OwnExtraInfo` 并在回调开头放行防重入；切模式仅在 `UnhookWindowsHookEx` 时清状态，只吞拦截过 `KeyDown` 的对应 `KeyUp`，并挂 `EVENT_SYSTEM_DESKTOPSWITCH` 防安全桌面丢 `KeyUp` 卡键。

### 状态与读数

- 每秒刷新只给概览页，随 `VisibleChanged` 与 `Owner.IsSliding` 启停。能算下一次时机的用一次性定时器（护眼、定时背光），避免高频唤醒。
- 周期读数不用 `Win32_PerfFormattedData_*`（卡 UI），用 PDH（`PdhAddEnglishCounter`）或 P/Invoke。网络速率只统计默认路由网卡（`GetBestInterface`），防虚拟网卡双计。

### 异步、并发与 WMI 订阅

- 同步查询进 `Task.Run` 前锁住共享静态缓存；`await` 回 UI 线程后除 `IsDisposed` 和代数外，还须检查 `_busy`，防激活回刷覆写正在应用的用户状态。
- 缓存失效时仍须跟踪未结束的底层调用并限制并发，丢弃结果不会取消 COM/RPC 调用。
- 动态控件移除或重建后，读写回调更新界面和缓存前都要核对控件所属代数，避免旧操作污染新控件。
- 支持 `CancellationToken` 的方法禁止外层无条件 `catch (Exception)` 吞掉 `OperationCanceledException`；并行异常退出前先等已取消的兄弟任务。
- 含后台循环的 `IDisposable` 在 `Dispose()` 先置 `_disposed` 并取消令牌，勿在排空退出期间提前释放其正在读取的 `CancellationTokenSource`/`SemaphoreSlim`；等待与排空须完整包在 `try/catch (OperationCanceledException)` 内。
- `ManagementEventWatcher` 统一走 `Hardware/ResilientWmiWatcher.cs`（仅 `Start()` 成功后记引用、连续健康运行后才重置退避）。

### 控制面板 UI

降级展示与完整视觉规则见 `docs/control-panel-design.md`（§51）。

- **颜色与控件**：一角色一颜色（边框 `Separator`；选中/主操作/已应用 `Accent`；失败/确认/有更新 `Danger`）。语义色只画线、图标、文字，不整块填色（开关轨道/进度条/刻度条除外），红色不用于选项。交互控件只用 `FlatChoiceButton`（`Tone`）、`FlatActionButton`（`Secondary`/`Primary`/`Danger`/`Icon`/`Link`）、`FlatSwitch`、`FlatPickerButton`，勿传色或自画边框；每卡最多一个 `Primary`，`Danger` 必先弹确认框；链接用 `Link` 变体。圆角控件先以 `FlatPaint.BackdropColor` 清底再走 `FlatPaint.FillAndDrawBorder` 与整数 `StrokeWidth`。会禁用的标签用 `FlatLabel`。图标只来自 `Controls/PanelIcons.cs`（16 网格、1.25 描边；唯一例外通知卡片 1.05），不依赖 `Segoe MDL2 Assets`。
- **布局**：数值只用 `Infrastructure/Metrics.cs`（两角色同值也分常量，新间距取 4 的倍数）。缩放用 `Metrics.Scale`，窗口系数取 `WindowDpi.ScaleOf(Screen)`；DPI 变化就重建窗口（`Visible` 前忽略，传输中延后）。纵向排版交 `VerticalStack`/`Card`，卡内文字左对齐 `Metrics.CardTextLeft`。同行按钮等宽（`ActionButtonWidth`），选项组铺满整列。占位判断用自有字段而非 `Control.Visible`；可空状态行随文字显隐。每秒刷新的读数用普通 `Label` 而非 `FadingLabel`。尺寸可变自绘控件设 `ResizeRedraw` 或立即 `Invalidate()`。`ButtonBase` 自绘不触发 `Paint`、勿调 `base.OnPaint`（叠装饰需外包 `Panel`）；直继 `Control` 且依赖焦点的须覆写 `OnGotFocus`/`OnLostFocus`/`OnChangeUICues(ChangeFocus)` 调 `Invalidate()`。卡片标题右侧只放控件显示不了的实时值或失效原因。
- **语言、主题与文案**：改 `L.Set` / `AppTheme.SetMode` 后走 `RebuildForAppearanceChange`；勿把 `L.T(...)` 存进 `static readonly`。说明只答「做什么」、不写内部名、限制成立才显示、风险只在确认框写一次；短句直写不用冒号/分号/破折号/括号和「本程序」，三语各自成句。固定叫法：定时、电脑管家、奇安信防护、触摸屏、色彩模式。
- **窗口生命周期**：人触发的关闭走 `Close()`（不调 `Dispose()`）；替换窗口用 `CloseWithoutAnimation()` 并保留 `CloseReason` 过滤。移动**停靠面板**先判 `_docked`（位置尺寸只由 `_dockBounds` 决定），滑动经 `SuspendTopMost`/`ResumeTopMost`，置顶选择读 `TopMostEnabled`。滑动用 `PanelSlideAnimator`（`DwmFlush` + `Motion` 曲线，勿用 WinForms Timer、勿加单帧位移上限），滑动期间不读硬件。`NotificationOverlay` 在 Win11 不用 `Form.Opacity`/`WS_EX_LAYERED` 或 `Region`（丢亚克力），藏后销毁重建（换卡不 `Hide()`，DirectWrite 共享）；Win10 走旧半透明常驻窗；全屏覆盖模式（`IsFullScreenOverlayMode`）改用 `UpdateLayeredWindow`，拦 `WM_PAINT` 时必调 `ValidateRect` 否则饿死 `WM_TIMER`。

### 异常与日志

- 按外部接口真实契约捕异常与错误码（如 WMI 拒绝访问抛 `ManagementException`，未保证 `SetLastError` 的 Win32 API 勿读残留码）。日志保留真实原因，排查见到 `AccessDenied` 先核根因。
- 接齐三处全局入口：`Application.ThreadException`、`AppDomain.UnhandledException`、`TaskScheduler.UnobservedTaskException`（调 `SetObserved()`）。退出前通知同步投递托盘线程并最多等 500 ms；提示 30 s 最多一次，日志每次必写。

### 驱动检查与下载

- 双源互补：荣耀更新平台（无 BIOS）与支持站（含 BIOS），按组件覆盖决定是否跳过支持站。平台文件在 `<目录>/full/update.zip`。
- 域名白名单（`honor.com`/`hihonor.com`/`hihonorcloud.com`/`hihonorcdn.com`）须「等于或 `.域名` 结尾」。驱动与 BIOS 仅将校验后的 HTTPS 链接交给默认浏览器，交接前复核 BIOS 适配标记，不批量探测文件链接。
- 代理分链：GitHub 自更新走 `SystemProxyRoute` 并在不可达时回退直连；荣耀平台与支持站保持 `UseProxy = false` 直连。

### 协议与第三方代码

- 本仓库为 MIT（见 [`LICENSE`](LICENSE)），保留上游 `Wintego` 声明；改相关文字前读 README [开源协议](README.md#开源协议与致谢)。引入第三方代码前先核其原仓库协议。

### 代码风格

- 目录：`App/` 入口与托盘；`Hardware/` 底层接口；`Privileged/` 特权任务与槽位；`State/` 归一化状态；`Features/<功能>/` 各功能；`ControlPanel/` 面板窗口与概览；`Controls/` 自绘控件；`Infrastructure/` 日志/主题/多语言/常量/启动项。
- 后缀：`*Controller.cs` 硬件读写、`*Service.cs` 轮询/事件、`*Menu.cs` 托盘菜单、`*Page.cs` 面板页。根命名空间，默认 `internal sealed`，用新语法与 file-scoped namespace，零可空警告；英语「为什么」注释；类型/方法/属性/常量 PascalCase，私有字段 `_camelCase`。

## 停下来确认

- 不确定寄存器、WMI 方法名、ACPI GUID 含义或后果 → 只读不写。
- 第三方代码协议不清；README、`AGENTS.md`、`docs/` 矛盾。
- 看似需引入新依赖、框架、常驻服务或自动触发的系统命令。
- 改动要违反[架构不变量](#架构不变量违反前先停下问)。

## 完成前检查（文档同步）

| 改动内容 | 同步更新 |
| --- | --- |
| 功能一览、命令行参数、功能键 | `README.md`、`README.en.md`、`README.ru.md` 同步改 |
| 新增网络请求 | 三份 README「联网与隐私」 |
| 控制面板任意改动 | `docs/control-panel-design.md` 末尾追加新节 |
| 用户可感知变化 | `RELEASE_NOTES.md` 顶部一节（英文 Added/Changed/Fixed；仅已发布过才新开节并改 `<Version>`） |
| 反复出现的约束/易错坑 | 本文件对应小节（先过精简标准） |

完成后进入[提交](#4-提交不用问)。
