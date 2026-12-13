# AGENTS.md

给在本仓库工作的 AI 编码代理看。面向人的产品说明见 [`README.md`](README.md)。

规则写成「做什么 —— 为什么」，原因只留一句；细节看链接的文档。

## 速查

| 项 | 值 |
| --- | --- |
| 技术栈 | C# / .NET 10（`net10.0-windows`）+ WinForms；只有一个 `HonorMagicBookHelper.csproj`，没有 `.sln` |
| 硬件接口 | 荣耀 BIOS WMI（`root\WMI` 中的 `OemWMIMethod`），另有 ACPI 数据块、EC 寄存器与 HID |
| 编译检查 | `dotnet build`，要求 0 警告 0 错误 |
| 产物 | `.\build.ps1` → `dist\HonorMagicBookHelper.exe`（自包含单文件便携版） |
| Shell | PowerShell 7（`pwsh`） |
| 测试 | 没有自动化测试；CI（[`.github/workflows/build.yml`](.github/workflows/build.yml)）只负责构建、校验 tag 与 `<Version>` 一致、发布 Release |
| 命名空间 | 所有类型都在根命名空间 `HonorMagicBookHelper` |
| 运行形态 | 不带参数 → 常驻托盘；带 `--set-*` / `--apply-*` → 一次性命令行调用（见 `Program.cs` 顶部注释、README「命令行参数」） |
| 产品定位 | 无安装程序、无常驻服务、无遥测 |
| 上游 | [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper)；版本号从 v1.0.0 重新计数；这个地址不随产品改名而改 |

## 红线

下面任何一条，没有用户明确同意都不做：

1. 加 LICENSE 文件，或在文档里宣称任何协议（MIT 也不行）。→ [协议与第三方代码](#协议与第三方代码)
2. 把 `g-helper-main/`、`HonorControl-main/` 的代码或资源搬进本项目，或者直接修改它们。
3. `git push`、打 tag、触发 CI/Release；改写已推送的提交。
4. 绕开 `HardwareCommand.ApplyAsync` 写入硬件。
5. 新增常驻服务、遥测，或 README 没写明的网络请求。
6. 在用户没有主动点击、也没有显式传参的情况下触发 `pnputil`、计划任务注册、安装/卸载、驱动导入导出。
7. 引入仓库里没有的测试框架或依赖。
8. 在不清楚含义时改动硬件写入路径（命令码、EC 寄存器地址、WMI 方法名、ACPI GUID）。

## 工作流程

### 1. 动手前先读

| 要改的地方 | 先读 |
| --- | --- |
| 控制面板任意页面 | `docs/control-panel-design.md`（每页的降级状态在这里定义） |
| 想借鉴 G-Helper | `docs/g-helper-frontend-analysis.md`；要核对细节再翻 `g-helper-main/` |
| 性能模式、电源计划、功耗相关的 BIOS 命令 | `docs/control-panel-design.md` §48（TurboX 调研：命令表、ODV、电脑管家的行为） |
| 想借鉴 Honor Control 的显示/护眼实现 | `HonorControl-main/BackendSource/`（非商业许可，只能读，见[协议与第三方代码](#协议与第三方代码)） |
| 和协议有关的文字 | README [开源协议](README.md#开源协议) |

另外读下方[按区域规则](#按区域规则)里对应的小节。

### 2. 构建与验证

- 命令一律用 `pwsh` 跑，不用 Windows PowerShell 5.1：`Set-Content` 的默认编码（5.1 是 ANSI，7 是 UTF-8）、`ConvertFrom-Json -AsHashtable`、`Join-String` 在两个版本之间行为不同，结果会悄悄出错。
  - 例外：`ApplicationUpdateService.ReplaceElevatedAsync` 故意调用 `powershell.exe`，因为每台 Windows 都自带它，`pwsh` 不是默认安装的。别改这一处。
- 编译通过就是验证的上限：多数命令行分支需要管理员权限或已注册的特权任务，没有真实荣耀硬件跑不出预期效果。改了硬件相关代码，要在回复里说明在其他机型、或硬件没有响应时会怎样降级。
- 新增不依赖 WinForms/WMI 的纯逻辑时（例如 `BatteryProtectionController.Thresholds`），写成静态纯函数，方便以后补单测。
- 需要实际跑一段逻辑时，在仓库外建一个临时项目链接本仓库源码（做法见 `docs/control-panel-design.md` §29.8），跑完就删。探针可以起本地 TCP 服务伪造下载，也可以离屏渲染窗口，但永远不进仓库。
  - 离屏验证异步 UI 前，先装上 `WindowsFormsSynchronizationContext`。否则 `await` 之后的代码会跑到线程池上，读到的控件状态是竞态结果，看起来很像产品 bug。

### 3. 替换本机正在运行的版本

每次产出能运行的新版本后执行。exe 的路径必须保持不变：`PrivilegedHardware.AreTasksAvailable()` 比对的是完整路径，换目录或改名后，下一次硬件写入会重新弹 UAC。

1. 确定目标路径：`(Get-Process HonorMagicBookHelper).Path`，再对照 `(Get-ScheduledTask -TaskName 'Honor MagicBook Helper Privileged Hardware').Actions.Execute`，两者通常相同。
2. 确认没有硬件命令正在应用（界面会提示「另一项设置正在应用」），也没有提权实例或计划任务在执行。
3. 退出实例：托盘菜单「退出」，或 `Stop-Process -Name HonorMagicBookHelper`。目标路径在 `dist\` 下时，必须在构建前退出：运行中的 exe 被系统锁住，`dotnet publish` 会失败。
4. 运行 `.\build.ps1`。
5. 目标路径不在 `dist\` 下时，把 `dist\HonorMagicBookHelper.exe` 覆盖过去。目标在 `Program Files` 这类不可写目录时，复制需要管理员权限；不要为此关闭 UAC 或改目录权限。
6. 从目标路径启动，再用 `Get-Process HonorMagicBookHelper` 确认进程已经起来。
7. 用 `(Get-Item <文件>).VersionInfo.FileVersion` 核对 `dist\` 下的文件和目标路径的文件，两者都应等于 `.csproj` 里的 `<Version>`。

- 本机原本没有实例在跑：只做第 4 步；需要验证时从 `dist\` 启动一次。
- 用户自己挪过 exe：替换后重新注册任务（`--install-privileged-tasks`）。
- 不要为了省事主动换路径。
- `dist\` 已被 `.gitignore` 排除；替换只影响本机，发布走 tag → CI。

### 4. 提交（不用问）

满足下面三条就直接提交到当前分支，不用等用户说「可以提交了」：

- `dotnet build` 0 警告 0 错误；
- 已按[完成前检查](#完成前检查文档同步)补齐文档；
- 临时探针和调试文件已清理。

提交写法：

- 标题：一句英文祈使句，例如 `Install application updates on the settings card`。
- 正文：用要点说明**为什么**这样改、放弃了哪些方案。
- 一次提交只做一件事。代码和它带来的文档改动放在同一个提交里；只改约定或文档的单独提交。

### 5. 推送（必须先问）

`git push`、打 tag、触发 CI/Release 都要等用户明确同意，也不要顺手推到别的分支。已推送的提交不要 `--amend`、rebase 或 force push，要修正就再补一个提交。

Release 说明只发当前版本：`build.yml` 截取 `RELEASE_NOTES.md` 的第一段 `## ` 小节写到 `release-body.md`，并校验这一节的标题里有 `.csproj` 的版本号。贴整份文件会让每个 Release 页面都显示全部历史（2.17.4 时已 63,365 字符，而 release body 上限是 125,000）。

## 按区域规则

### 硬件写入与特权命令

- **写入只走 `HardwareCommand.ApplyAsync`**（`Privileged/PrivilegedHardware.cs` + `HardwareCommand.cs`）：先用已注册的特权计划任务（不弹 UAC），失败才回退到 UAC 提权。如果自己另起一次提权，这个设置就用不上计划任务，以后每次都要弹 UAC。
- **只有一个命令槽位**：命令带 requestId 写入 `PendingHardwareCommand`。槽位必须带时间戳，并在托盘启动时清理。否则进程在「写入」和「启动任务」之间崩溃，会留下一个永远清不掉的占用，之后所有命令都报「另一项设置正在应用」。
- **结果的等待时长不能短于被调用方的最长耗时**：普通写入等 30 秒；荣耀服务的停用/启用等 120 秒（4 个服务各等 10 秒，再加清理进程）；任务自身的 `ExecutionTimeLimit` 要比这个更长。等得太短，会把「还在执行」当成「没有执行」，触发 UAC 回退，同一条命令又跑一遍。
- **等结果用注册表通知，不要 sleep 轮询**：`WaitFor` 用 `RegNotifyChangeKeyValue` 等 `HardwareCommandResult`/`SensorSnapshot` 被写回，比 5–50 ms 的轮询快一个数量级，也不再占着线程；注册通知要在检查结果之前，否则中间那一刻的写入会被漏掉。
- **写完之后顺手回填快照**：特权实例已经在 WMI 里，`RunPendingCommand` 应用成功后读一次传感器（`RefreshSensorsBestEffort`），托盘下一次就不用再起一个进程；回填必须保留快照里刚写入的阈值/背光/性能模式（EC 可能还没反映），否则页面会读回旧值。
- **固件事件不等于固件动作**：`TouchpadVendorLink` 的 `0E <子命令>` 只负责上报手势和按压，窗口动作原本由荣耀电脑管家的 `MagicTouchPadPlugin.dll` 完成。写一个开关不等于功能就实现了（教训：2.10.0 的角落手势只发了 `0E 0A 01`，管家服务被停用时按了没反应；2.10.2 才由 `WindowCornerActions` 补上）。收到不认识的 `0E` 字节，至少记一行日志，不要静默丢弃。
- **能力门控**：机型或固件不支持的功能，对应的菜单项和面板分区直接不显示，而不是显示为禁用或报错。先用 `IsSupported()` 或同类检测判断。
- **一次性的系统工具也走任务管线**：需要管理员权限的独立工具（例如电池报告的 `powercfg /batteryreport`）用一个新的命令参数交给特权任务执行（`--write-battery-report <路径>`），不要为了它另开一次 UAC，也不要让页面自己去提权。
- **卸载清理只删本程序自己的东西**：计划任务需要管理员，走一次 `runas` 子进程（`--remove-privileged-task`）；Run 值、`HKCU\Software\HonorMagicBookHelper` 和 `%LocalAppData%\HonorMagicBookHelper` 都由托盘进程自己删，不要再弹一次 UAC。设置键必须在 `Application.Run` 返回之后删——`HardwareSettings` 会按需重建键，关面板还会写 `ControlPanelBounds`，运行期间删掉等于白删。充电上限在硬件里，清理不替用户改，只在确认框里说清楚。

### 状态与读数

- **硬件状态只有一个来源**：`State/DeviceStateReader.cs`。托盘 tooltip 和控制面板都读它。新增要展示的状态就加在这里，不要在 Menu/Page 里各自再解析一遍（教训：见 `RELEASE_NOTES.md` 2.0.0 的 Fixed，两处都显示 `?`）。
- **系统读数走用户态 API**（`State/SystemStateReader.cs` + `SystemSensors`）：CPU、内存、驱动器、网络都不经过特权任务，也不要为它们新增提权路径。
- 每秒一次的刷新只给概览页用，定时器跟着 `VisibleChanged` 启停；页面看不见或面板收起时必须停掉。
- **面板不自己轮询传感器**：概览页可见且快照过期时调 `ControlPanelForm.RequestSensorRefresh`，由托盘读一次、经 `NotifySensorsFinished` 回传——窗口自己发起读取会和托盘抢同一个命令槽，等待期间页面显示「传感器读取中…」而不是「未刷新」。
- 每次传感器读取都会起一个特权进程：托盘悬停必须等指针停住（400 ms）再读，之后每 30 秒一次——快照本来就只有 30 秒新鲜度，划过图标不值得起一个进程。
- 能算出下一次到时机的就用一次性定时器：护眼按整点/6 小时分块排下一次唤醒，没有计划时不唤醒——固定轮询是每天几千次把 CPU 从空闲里叫醒（教训：2.17.3 之前护眼每 30 秒一次）。
- 每秒读数不要用 `Win32_PerfFormattedData_*`（实测 GPU 引擎类一次约 330 ms，489 个实例；磁盘类约 290 ms，会卡住 UI 线程）。改用 P/Invoke 或 PDH（`PdhAddEnglishCounter` 在中文系统上也能用，实测 0.2–1.9 ms）。
- 网络速率只统计默认路由所在的网卡（`GetBestInterface`），否则 Hyper-V/WSL 的虚拟网卡会把同一份流量算两遍。

### 控制面板 UI

**结果与降级**

- 每页在硬件拒绝、UAC 被取消、命令槽位被占用时显示什么，以 `docs/control-panel-design.md` 为准，不要自己发明错误展示方式。
- 「已应用」必须来自真实结果：服务返回 `Skipped`/`Busy`/`Failed` 时显示对应状态（教训：2.13.4 之前，刷新率切换被去抖吞掉，界面仍显示「已应用」）。
- 驱动窗口的版本列颜色只有一个来源 `RowStateColour`：灰（读不到本地版本）、绿（已更新）、红（有可用更新），图例用同一套。2.13 的「中性色才不会淹没更新行」已被推翻：没有第三档颜色时「已更新」和「无法识别」分不出来（2.18.1 用户反馈）。

**颜色与边框**

- 一个角色一个颜色，不为「以后可能分开」留一个同值的第二个颜色：卡片边框和未选中边框都是 `Separator`，选中、主操作、「已应用」都是 `Accent`，失败、需要确认的动作、驱动窗口的「有可用更新」都是 `Danger`。`CardBorder`、`SelectedBorder` 已删除，`Warning` 已改名。
- 语义色只画在线条、图标和状态文字上；按钮、选项、卡片不做整块填色。指示类控件例外：开关轨道、导航项选中条、进度条、概览磁贴刻度、电池区间条靠填充表达状态。
- 选中态是 `FlatChoiceButton` 的一条 `Accent` 描边加顶部 32α 渐变，不再加内侧第二条细线。描边比相邻细线宽 1 个设备像素；边框宽度按设备像素取整（1 或 2），不写 1.5 这种在非整数缩放下会发虚的值。
- 边框只有一种画法：`FlatPaint.DrawBorder` 的纯色描边，不加顶部提亮。悬停和按下只改底色（`Hover` +4%、`Pressed` +8%），边框和文字不变；唯一保留的渐变是启用且选中的选项按钮顶部那层 32α 语义色。`DrawGradientBorder` 已删除。
- 刻度类按钮组用 `Info` / `Accent` / `Caution` 区分这是哪一类刻度，红色不用于选项。
- 操作按钮只有 `ActionButtonVariant` 五种（Secondary / Primary / Danger / Icon / Link），选项按钮和磁贴刻度用 `Tone`。调用处只选变体或色调，不传颜色、不自己画边框；`TintColor`、`Borderless` 已删除。每张卡片最多一个 Primary；Danger 的动作必须先弹确认框。
- 链接是 `Link` 变体：没有边框和底色，按所在单元格的 `TextAlign` 与 `Padding` 画文字。`Underline` 决定下划线——状态栏这种行内链接用 `Hover`，驱动窗口版本列这种「靠下划线才看得出能点」的地方用 `Always`，不可点击的版本号用 `Never`；`LinkColor` 只有驱动窗口版本列会传（`RowStateColour` 的灰/绿/红），其余用 `Accent`。不要再用 `LinkLabel` 或原生 `Button` 画链接。
- `FlatActionButton.Active` 是图标按钮的状态（状态栏图钉），不是样式，不要并进变体；`Glyph` 保留给驱动窗口的刷新按钮。
- 第六种控件是选择器 `FlatPickerButton`（`Controls/FlatPickerButton.cs`）：一行的值来自一长串选项时用（功能键的动作）。它按 Secondary 操作按钮的画法画边框和底色，文字左对齐、箭头在最右；调用处不改它的颜色和尺寸。选项按钮和开关已经把所有取值摆在卡片上，只有这两种都摆不下时才用选择器，不要给 `ActionButtonVariant` 加新成员。
- 状态行、结论条这类只读控件继续直接用调色板角色（`AppTheme.Danger` 等），不另设色调枚举——它们不是可点击的样式变体。
- 会被禁用的标签用 `FlatLabel`（`Controls/FlatLabel.cs`），不要用 `Label`：系统画的禁用 `Label` 是系统文字色（黑）与底色的混合，在深色卡片上几乎看不见；`FlatLabel` 自己画文字，禁用时用 `Muted`。不会被禁用的标签继续用 `Label`。

**语言与主题**

- 调用 `L.Set` / `AppTheme.SetMode` 之后，走 `ControlPanelForm.RebuildForAppearanceChange`（关闭后重建）。原因是控件在构造时已经把文案和颜色读进自身，没法就地更新。
- 新增设置项时先分类：只影响控件状态的（置顶、自启动、通知）刷新即可；影响文案或配色的必须重建窗口。
- 不要把 `L.T(...)` 的结果存进 `static readonly` 字段：切换语言后它会一直停在启动时的语言，编译器也不会提示。

**文案**

- 说明只回答「这是做什么的」：页面不写副标题；卡片说明一句话或不写；标签已经说清楚的，不加说明。
- 不讲原理，不出现内部名称（服务名、APO、ICC、伽马曲线）；实现细节写进 `docs/` 或日志。
- 限制条件（HDR、需接通电源、未找到屏幕）在条件成立时才显示；风险只在确认框里说一次，写「会发生什么 + 能否撤销」。
- 短句直写，不用冒号、分号、破折号、括号串句，不说「本程序」。三种语言各自照此写，不逐句互译。
- 一件事一个叫法：定时、电脑管家、奇安信防护、触摸屏、色彩模式。托盘 tooltip 与面板共用同一句。
- `MessageBox` 文案换行写 `\n`，不是 `\\n`（教训：2.18.2 之前荣耀服务页的确认框显示字面的 `\n\n`）。

**窗口生命周期**

- 所有由人触发的关闭都经过 `ControlPanelForm.OnFormClosing`。新增关闭入口只调用 `Close()`，不要调用 `Dispose()`，也不要绕开 `FormClosing`。居中模式下，它会先播放下滑动画再销毁窗口。
- 替换窗口（换语言、换主题、换放置方式）时用 `CloseWithoutAnimation()`，否则会出现「刚关掉又滑出来」。
- 保留其中按 `CloseReason` 的过滤：如果退出程序时那次 `ApplicationExitCall` 的关闭也播放动画，退出会被取消，进程留在托盘里。
- 新增会移动居中面板的代码，先判断 `_docked`；这个模式下面板的位置和大小只由 `_dockBounds` 决定。
- 滑动期间面板不能置顶：所有移动 docked 面板的代码都要经过 `SuspendTopMost` / `ResumeTopMost`（教训：2.13.2 之前，滑入、滑出时各遮住任务栏约 0.2 秒）。docked 窗口创建时不置顶，滑到位后才按用户的选择恢复，所以 `Form.TopMost` 不代表用户的选择；读用户选择要用 `TopMostEnabled`（`_topMost`）。
- 面板的滑动不用 `System.Windows.Forms.Timer`：`PanelSlideAnimator` 按合成器帧（`DwmFlush`）投递「已过毫秒」，位置由「时间 → `Motion` 曲线」算出——定时器在 120 Hz 屏幕上每帧要等 2–3 个刷新；迟到帧把时钟往后推，不要再加单帧位移上限（它会把曲线抹成匀速）。
- 滑动期间不读硬件：`OnShown` / `OnActivated` 里的刷新走 `_refreshWhenSettled`，等 `FinishSlide` 再执行；页面自己每秒一次的采样看 `Owner.IsSliding` 停启（教训：2.17.1 之前，首帧之后那几次 `RefreshState` 会独占 UI 线程几十毫秒）。

**布局**

- 图标在前面的行（卡片标题、概览读数、磁贴）只有一条文字左边线 `Metrics.CardTextLeft`，图标在 0；刻度条和分隔线这类「线」通栏画到头。某一类行自己再缩进一次，卡片里就多出一条左边线。
- 布局数值一律用 `Infrastructure/Metrics.cs` 里的常量，调用处不写数字（例如不要写 `Owner.Scale(8)`）。
  - 角色常量（`CardPaddingX`、`SectionGap`、`RowHeight`、`IconInline`、`RailWidth`…）对应版式里的一个具体位置；间距阶梯（`Space2`…`Space18`）是没有独立含义的小间距。
  - 两个角色数值相同时，也保留成两个常量（例如卡片内边距和标题下间距现在都是 12），因为它们不会一直相等。
  - 新代码的间距只用 4 的倍数，需要发丝级内缩时用 `Space2`；`Space3`、`Space6`、`Space10`、`Space14`、`Space18` 不再新增使用——现有的一处用途若要再写一次，说明它其实是角色常量，先提成具名常量。
  - 圆角只有一个 `Radius`（按钮、步进器、导航项共用），卡片是直角，通知卡片另有更大的圆角；键盘焦点框的内缩用 `FocusInset`。
  - 新版式先在这里加常量，再使用。
- 控件缩放用 `Metrics.Scale(control, value)`，不要给控件再加一个私有的 `Scale(int)`。两个窗口各自保留的 `Scale` 是有意的：它们取的是窗口打开时所在显示器的缩放比例，跨显示器时和控件的 `DeviceDpi` 不一样。
- **窗口系数取目标显示器**：`WindowDpi.ScaleOf(Screen)`（`GetDpiForMonitor`），不要用窗口自己的 `CreateGraphics().DpiX`——进程是 PerMonitorV2，句柄由 Windows 摆放，它落在哪块屏不由我们决定；浮动面板还要先看记忆位置属于哪块屏（`RestoreSavedBounds`），没有记忆位置才用指针所在屏。
- **DPI 变化就重建窗口**：每个控件都是用打开时那块屏的系数建的，没有第二套版式。`OnDpiChanged` 里走 `RebuildForAppearanceChange`（面板）或重开回调（驱动窗口）；`Visible` 之前的变化要忽略，那时只是把已经按目标屏算好的窗口摆到那块屏上。重建不能打断正在进行的传输：驱动窗口先记下 `_scaleChangePending`，操作结束的 `finally` 里再重建（教训：WinForms 接到 `WM_DPICHANGED` 会按建议矩形改窗口尺寸，但控件不缩放，内容会溢出）。
- 纵向排版交给 `Controls/VerticalStack.cs` 和 `Controls/Card.cs`：新增页面时往栈里 `Controls.Add` 就行。
  - 不写 `FitChildren`；不用相同值的 `MinimumSize`/`MaximumSize` 固定宽度；不再用 `FlowLayoutPanel` 装卡片。
  - 卡片标题和卡内分组标题是两种样式：卡片标题用 `CreateSection` / `AddSectionHeader`（带图标，可带标题行状态），卡内分组用 `CreateGroupCaption`（9 pt 粗、次要色、无图标）。不要用 `AddSectionHeader` 给卡内分组起标题。
  - 横向排布 `CreateRow` 仍然用 `FlowLayoutPanel`。
  - 定时的时间行用 `ControlPanelPage.CreateScheduleTimeRow`（四列各半的网格），键盘的「排程档位」用 `AddScheduleChoiceRow` 并进同一张网格；不要再用 `CreateRow` 拼时间行，也不要再给这两页各写一份步进器或时间标题的构造方法。
  - 需要新行为时，覆写 `VerticalStack.FitChild`（返回子控件应得的宽度），不要在页面里手动定位。
  - `Card` 已有的例外：描述标签按换行计算高度，开关行占满整行，按钮和数字输入框保持自身尺寸。
- 不要用 `Control.Visible` 判断一个控件该不该占位：它返回的是实际可见性，父控件隐藏时子控件一律返回 false。改用自己的字段，例如 `NotificationOverlay._hasIcon`（教训：通知卡片在隐藏状态下排版，图标没有预留宽度，留在窗口原点，被圆角裁掉一半）。
- 同一行的动作按钮等宽：先用 `ActionButtonWidth(标题…)` 算出这一页的宽度，再用同一个值创建它的所有动作按钮；选项组 `CreateChoiceGroup` 铺满整列，不设宽度上限。按钮各按标题定宽时，同一行的两个按钮差出几十点，两行选项的右边缘也对不齐（用户截图指出过）。
- 每秒刷新的读数用普通 `Label`，不要用 `FadingLabel`：后者每次赋值先把文字画成背景色再淡入，五秒一次是柔和高亮，一秒一次就是闪烁。
- 尺寸随内容变化、又自己绘制边框的 `Form`/`Control`：在构造函数里 `SetStyle(ControlStyles.ResizeRedraw, true)`，或改完尺寸立刻 `Invalidate()`；再用 `Paint` 事件的 `ClipRectangle` 确认重绘的是整个客户区。系统只会重绘新露出来的那一条（教训：通知卡片变宽 17 点后出现了两条右边框）。
- 卡片标题行右侧的状态只放控件显示不出来的信息：实时值（荣耀服务页的服务运行数），或读数失效的原因（概览页的「传感器未刷新」）；开关、选项已经显示的状态不要在标题行再写一遍。
- `FlatActionButton` 这类 `ButtonBase` 派生、自己画满整个表面的控件不触发 `Paint`：调用 `base.OnPaint` 会让 `ButtonBase` 把系统按钮画到自绘内容上面，`InvokePaint` 会递归回 `OnPaint`。宿主要在它上面叠装饰（驱动窗口版本列的行细线）时，用一个包住它的 `Panel` 画，底部留 1 个设备像素给这条线。

**图标**

- 面板图标一律来自 `Controls/PanelIcons.cs`（`PanelIcon` 枚举 + `PanelIcons.Draw`；16 单位网格、1.25 描边、圆头线帽）。新增图标就在 `PanelIcon` 里加一项，按同一网格画。
- `Glyphs` / `AppTheme.IconFont` 只给托盘菜单、驱动窗口和通知卡片用；面板不要改回字体图标，这样面板不依赖图标字体是否安装。
- 单独参与布局的图标用 `Controls/PanelIconView.cs`；和文字一起排版的 `FlatSwitch`、`FlatChoiceButton`、`FlatActionButton` 用它们自己的 `Icon` 属性。

### 异常与日志

- **三处异常入口都接上**：`Application.ThreadException`（UI 线程，记日志、提示、继续运行）、`AppDomain.UnhandledException`（后台线程，记日志，可能终止进程）、`TaskScheduler.UnobservedTaskException`（记日志 + `SetObserved()`）。托盘程序「图标突然没了」是最难排查的一类反馈，日志里必须留一行（教训：2.18.0 之前三处都没有，UI 线程弹英文默认对话框、后台线程静默退出）。
- **终止前的通知要同步等**：处理函数一返回进程就没了，只 `BeginInvoke` 的卡片永远画不出来。`Program.ReportFailure` 由托盘上下文挂上，内部投递到拥有托盘图标的那条线程并等待，最多 500 ms——出错的可能正是这条线程，所以等待必须有上限。
- **提示要限频，日志不限**：UI 线程的异常可能来自画笔，每次一张卡片会刷屏；30 秒一次即可，日志每次照写。

### 程序自更新

- **驱动检查有两个来源，缺一不可**：荣耀更新平台（`update.platform.hihonorcloud.com`，包在 `update.hihonorcdn.com`）给得快但不含 BIOS，备用的支持站覆盖全部组件和 BIOS。跳过支持站的判断要按**组件覆盖**，不能数包的数量——平台上 9 个包对支持站 58 个，数包会让 BIOS 行和十几个版本凭空消失（教训：2.18.1 之前平台的全部包被白名单挡掉，靠「缺包」意外回退到支持站；修好白名单后按包数判断会把 BIOS 弄丢）。
- **平台给的是包目录**：`/TDS/data/files/.../f1/` 直接请求是 403，文件在 `<目录>/full/update.zip`。`GetDownloadUrl` 对 `hihonorcloud.com` 与 `hihonorcdn.com` 都要补这一段。
- 域名白名单只认 `honor.com`、`hihonor.com`、`hihonorcloud.com`、`hihonorcdn.com`，判断用「等于或 `.域名` 结尾」：`EndsWith("honor.com")` 会放行 `notahonor.com`。
- 下载入口只有一个：`ApplicationUpdateService` + `SettingsPage.StartUpdate`。下载、大小与 `SHA-256` 校验、替换 exe、重启都在服务里完成；进度只通过 `ApplicationUpdateProgress` 的阶段和字节数上报，页面只负责画出来。
- 所有入口（托盘菜单的「更新到 …」、面板状态栏的更新链接、设置页「关于」卡片的「立即更新」）都汇到 `ControlPanelForm.InstallApplicationUpdate`，它会先切到设置页再开始。驱动与 BIOS 窗口打开时只顺带检查一次新版本，不提供下载。
- 不要在页面里自己算百分比，不要另开一条下载路径，也不要把入口指回驱动窗口（那是 BIOS 和驱动的位置；2.13.5 之前程序更新会跳到那里，用户抱怨过）。
- 连接和传输分别受 `ConnectTimeout` / `StallTimeout` 限制；超时要显示出来，不能让进度条一直停着不动。

### 协议与第三方代码

- 本仓库刻意不声明协议：上游 Wintego/Honor-PC-Helper 没有 LICENSE，硬件层的授权链条不清楚。不要加 LICENSE，也不要宣称任何协议（MIT 也不行）；改相关文字前先读 README [开源协议](README.md#开源协议)。
- 引入任何第三方代码前，先查来源仓库自己的协议，不要以为「公开的就能随便复制」。
- `g-helper-main/` 是 [seerge/g-helper](https://github.com/seerge/g-helper)（GPL-3.0）的本地参考副本：
  - 已在 `.csproj` 中排除编译（它的 `app/Program.cs` 会和本项目的 `App/Program.cs` 冲突），也已加入 `.gitignore`。
  - 可以读它来对照交互思路，但不要把代码或资源搬进本项目。
  - 只读。需要改动它做验证时，复制到仓库外的临时目录再改：这个目录不被版本控制追踪，在原地改了没人会发现，也没人会清理。
  - 已有的分析结论见 `docs/g-helper-frontend-analysis.md`。
- `HonorControl-main/` 是 [wzk112/HonorControl](https://github.com/wzk112/HonorControl) 的本地参考副本，面向 DRA-XX（MagicBook Pro 16），不是本项目验证过的机型：
  - 协议是 **Honor Control Personal Research License 1.0**：源码可见（source-available），禁止商用，作者自己写明「不属于 OSI 开源许可」。它比 GPL 更严，所以既不能把代码或数据（`.lut`、ICC、TSV 策略表）搬进本项目，也不要在文档或回复里把它称作「开源项目」。
  - 已在 `.csproj` 中排除编译（52 个 `.cs` 里有多份 WinUI 入口和它自己的 `App/`，会和本项目的 `App/Program.cs` 撞车），也已加入 `.gitignore`。
  - 只读。需要改动它做验证时，复制到仓库外的临时目录再改。
  - 值得读的是 `BackendSource/` 里和显示有关的几份：`DisplayEffects.cs`（护眼旁路增益与电子书按时段的 3×3 矩阵）、`HonorStandalone.cs`（IGCL 3D LUT 的 P/Invoke、读回校验）、`WindowsColor.cs`（HDR/ACM 检测与 ICC 关联）、`BrightnessRhythm.cs` / `ColorWatcher.cs`（周期亮度、显示变化与唤醒后重套）。
  - 它 P/Invoke `ControlLib.dll` 时用的结构体偏移是逆向得来的，只对作者测过的驱动版本成立；参考这些偏移时必须在本机重新验证，不能当成通用常量。

### 代码风格

- 目录：`App/` 入口与托盘生命周期；`Hardware/` BIOS WMI / ACPI / HID / 音频底层；`Privileged/` 特权任务与命令槽位；`State/` 归一化状态与读数；`Features/<功能>/` 各功能（Battery、Keyboard、Touchpad、Display、EyeCare、Audio、Performance、HonorServices、MediaKeys、Drivers、Updates、Settings）；`ControlPanel/` 面板窗口与概览；`Controls/` 自绘控件；`Infrastructure/` 日志、主题、多语言、布局常量、启动项。新功能在 `Features/` 下建子目录。
- 文件名后缀表示职责：`*Controller.cs` 读写硬件，`*Service.cs` 轮询或订阅事件，`*Menu.cs` 托盘菜单，`*Page.cs` 控制面板页面。
- 所有类型都留在根命名空间 `HonorMagicBookHelper`，不要引入 `HonorMagicBookHelper.Features.Xxx` 这类子命名空间：只有一个命名空间时，移动文件不会改变任何引用。
- 可见性默认 `internal sealed`；没有跨程序集的需要就不用 `public`。
- 使用新语法：`switch` 表达式做枚举映射（参考 `BatteryProtectionController.Thresholds`/`FromThresholds`），异常类用主构造函数（`internal sealed class XxxException(string message) : InvalidOperationException(message);`），使用 file-scoped namespace。`Nullable` 已开启，不要引入可空警告。
- 注释写「为什么」，不复述代码在做什么（参考 `AppLog.cs` 为什么保留三份轮转日志、`PrivilegedHardware.cs` 为什么超时是 15 秒）。注释一律用英语（上游的俄语注释已在 2.1.0 全部翻译）。
- 命名：类型、方法、属性、常量用 PascalCase，私有字段用 `_camelCase`。

## 停下来确认

遇到下面任何一种情况，先向用户确认或查证，不要靠猜继续改：

- 不确定硬件寄存器、WMI 方法名、ACPI GUID 的含义或改动后果 → 只读不写。
- 第三方代码的协议归属不清楚。
- README、AGENTS.md、`docs/` 对同一件事说法矛盾 → 先指出矛盾，确认哪份是现状。
- 改动似乎需要仓库里没有的依赖、框架、常驻服务，或自动触发的系统命令。

## 完成前检查（文档同步）

| 改动了什么 | 同步更新 |
| --- | --- |
| 托盘菜单项、命令行参数、功能键行为 | `README.md`、`README.en.md`、`README.ru.md` 的对应表格，三份同步改 |
| 新增网络请求 | 在三份 README 的「联网与隐私」里写明 |
| 控制面板信息架构、页面规则 | `docs/control-panel-design.md` |
| 用户能感知到的变化 | 在 `RELEASE_NOTES.md` 顶部新增一条（英文，归入 Added / Fixed / Changed），同时更新 `.csproj` 的 `<Version>` |
| 新的编码约定、踩坑经验、协议或第三方代码的处理规则 | 本文件对应小节 |

完成后进入[提交](#4-提交不用问)。
