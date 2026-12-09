# AGENTS.md

本文件给在这个仓库里工作的 AI 编码代理（Agent）看，介绍项目结构、构建方式、代码约定和改动这类硬件控制软件时需要特别小心的地方。面向人类的产品说明在 [`README.md`](README.md)。

## 目录

- [项目是什么](#项目是什么)
- [协议状态](#协议状态)
- [第三方参考代码（g-helper-main）](#第三方参考代码g-helper-main)
- [构建与运行](#构建与运行)
  - [构建后替换本机正在运行的版本](#构建后替换本机正在运行的版本)
  - [提交与推送](#提交与推送)
- [代码风格约定](#代码风格约定)
- [改动硬件相关代码——规则与风险](#改动硬件相关代码规则与风险)
- [拿不准时怎么办](#拿不准时怎么办)
- [文档同步](#文档同步)

## 项目是什么

Honor MagicBook Helper 是荣耀电脑管家的轻量开源替代，直接通过 BIOS 的 WMI 接口（`root\WMI` 中的 `OemWMIMethod`）控制荣耀 MagicBook 的硬件。C#/.NET 10（`net10.0-windows`）+ WinForms，发布为单文件自包含便携 `.exe`。没有安装程序、没有常驻服务、没有遥测。

硬件控制部分源自 [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper)；本仓库在其基础上继续开发，版本号从 `v1.0.0` 重新计数。该地址是上游仓库，不要随产品改名一起改。

## 协议状态

本仓库目前不声明开源协议，这是刻意的，不是遗漏——上游 Wintego/Honor-PC-Helper 本身没有 LICENSE 文件，硬件层的授权链条并不清楚，在这一点澄清之前不要擅自给仓库加一个 LICENSE 文件或在文档里宣称某个协议（包括看起来"更安全"的 MIT）。README 的[开源协议](README.md#开源协议)一节记录了现状，改动这部分前先读那一节。

这条规则同样适用于任何新引入的第三方代码：先确认来源仓库自身的协议状态，再决定能不能挪用、怎么标注，不要假设"公开仓库 = 可自由复制"。

## 第三方参考代码（g-helper-main）

仓库根目录下的 `g-helper-main/` 是 [seerge/g-helper](https://github.com/seerge/g-helper)（华硕平台同类工具，GPL-3.0）的本地参考副本，只作参考，不是本项目的一部分：

- 已在 `HonorMagicBookHelper.csproj` 里排除出编译（否则它自己的 `app/Program.cs` 会和本项目的 `App/Program.cs` 冲突），也已加入 `.gitignore`，不会被提交。
- 改 UI/控制面板前可以直接翻它的源码对比交互思路，但不要原样搬它的代码或资源文件进本项目——GPL-3.0 与本仓库的授权方式不同，而且现有的 UI 已经是自绘的扁平风格，不是照抄。
- **把它当只读参考，不要在原地修改或调试它的文件。** 如果确实需要改动它的代码去验证什么（例如跑一遍它的某个方法确认行为），复制到仓库外的临时目录再改，不要就地编辑——`g-helper-main/` 下的改动不会被追踪，混进去的调试痕迹不会被任何人发现，也没有人会记得清理。

已有的拆解结论见 [`docs/g-helper-frontend-analysis.md`](docs/g-helper-frontend-analysis.md)，这份文档本来就基于读它的源码写成，现在可以直接核对细节而不是只依赖文档里的结论。

## 构建与运行

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。仓库是单个 `.csproj`，没有 `.sln`。

```powershell
# 日常开发：编译检查
dotnet build

# 产出便携 exe（自包含、单文件、裁掉多余产物），输出到 dist\HonorMagicBookHelper.exe
.\build.ps1
```

**命令一律用 PowerShell 7（`pwsh`）跑，不要用 Windows PowerShell 5.1（`powershell.exe`）。** 仓库里的脚本和文档命令都按 7 写：默认编码（`Set-Content` 在 5.1 是 ANSI、在 7 是 UTF-8）、`ConvertFrom-Json -AsHashtable`、`Join-String` 这类东西在 5.1 上要么没有、要么行为不同，同一个命令在一个 shell 里成立、在另一个里静默走样。唯一的例外在产品代码里：`ApplicationUpdateService.ReplaceElevatedAsync` 有意调用 `powershell.exe`，因为每台 Windows 都保证有它，而 `pwsh` 不是默认安装的——不要把那一处"升级"成 `pwsh`。

程序不带参数运行时驻留在系统托盘；带 `--set-*`/`--apply-*` 等参数时是一次性命令行调用（见 `Program.cs` 顶部注释和 README 的"命令行参数"一节）。多数命令行分支需要管理员权限或已注册的特权计划任务才能生效，在没有真实荣耀硬件的环境里跑不出预期效果，编译通过是能做到的验证上限。

**没有自动化测试套件。** 验证手段目前就是编译通过 + 在真机上手动测试。如果你新增的是不依赖 WinForms/WMI 的纯逻辑（例如 `BatteryProtectionController.Thresholds` 这类状态映射函数），优先拆成独立的静态方法/纯函数，便于以后补单测，但不要为了"可测试性"引入仓库里没有的测试框架或项目。

需要把某段真实逻辑跑一遍时，用仓库外的临时项目把本仓库源码链接进去（做法和结论见 `docs/control-panel-design.md` §29.8），跑完删掉——临时探针可以起本地 TCP 服务器伪造一次下载、可以离屏渲染窗口，但只要它进了仓库就会变成没人维护的第二套验证。离屏验证异步 UI 要先装 `WindowsFormsSynchronizationContext`：没有消息循环时 `await` 的续体落到线程池，读到的控件状态是竞态，看起来很像产品 bug。

### 构建后替换本机正在运行的版本

本机用于验证的副本可能就在 `dist\HonorMagicBookHelper.exe`，也可能放在别处——以 `Get-Process HonorMagicBookHelper` 报告的 `Path` 为准，特权计划任务的动作路径一般也指向同一个文件（用 `(Get-ScheduledTask -TaskName 'Honor MagicBook Helper Privileged Hardware').Actions.Execute` 确认），而 `PrivilegedHardware.AreTasksAvailable()` 会比对完整路径。每次产出可运行的新版本后，都要把本机正在运行的那个 exe **原地**换掉，并从同一路径重新启动。换目录或改名会让任务失效，下一次硬件写入又要重新弹一次 UAC 注册。

顺序不能反：

1. 先退出正在运行的实例（托盘菜单「退出」，或 `Stop-Process -Name HonorMagicBookHelper`）。
2. 再执行 `.\build.ps1`——脚本会先清理 `dist`，但运行中的 exe 被系统锁住，删除会被跳过、随后的 `dotnet publish` 因文件占用失败；先构建后关程序不会得到可用的新 exe。
3. 构建成功后从原路径启动新版本，用 `Get-Process HonorMagicBookHelper` 确认进程已起来。
4. 本机本来没有实例在跑时跳过第 1、3 步；需要验证时构建后启动一次即可。

替换前确认没有硬件命令正在应用（面板或菜单会提示「另一项设置正在应用」），也不要在提权实例或计划任务正在执行时替换。如果 `Get-Process` 报告的 `Path` 不在 `dist\` 下（本机的副本就放在仓库外的另一个目录，任务动作也指向那里），构建不会被那个文件锁影响，但流程要多一步：`.\build.ps1` 之后把 `dist\HonorMagicBookHelper.exe` **覆盖到那个路径**，再从那里启动，任务动作路径保持不变。真要把 exe 挪到别处（例如用户自己移动了它），替换完必须重新注册任务，否则下一次硬件写入会认为任务不存在而再弹一次 UAC——所以不要为了省事换路径。exe 位于 `Program Files` 这类不可写目录时，复制需要管理员权限；不要为了绕过它去关闭 UAC 或改目录权限。构建后核对 `(Get-Item dist\HonorMagicBookHelper.exe).VersionInfo.FileVersion` 与被换上去的那个文件的版本，两者都应等于 `HonorMagicBookHelper.csproj` 的 `<Version>`。`dist\` 已被 `.gitignore` 排除，替换只影响本机，发布仍走 tag → CI。

### 提交与推送

**改动做完就提交，不用先问。** 一次改动验证通过（`dotnet build` 0 警告 0 错误、按[文档同步](#文档同步)补齐文档、临时探针和调试文件已清掉）后，直接提交到当前分支，不要在对话里等一句"可以提交了"——本地提交不影响远端，攒着只会让历史和工作区都变脏。

**推送必须先得到用户同意。** `git push`、打 tag、触发 CI/Release 都会改动远端，必须等用户明确点头；也不要为了"顺手"把提交推到别的分支。已经推送过的提交不要改写（`--amend`、rebase、force push）——需要修正就再补一个提交。

提交本身沿用这条历史里的写法：标题一句英文祈使句说清做了什么（如 `Install application updates on the settings card`），正文用要点说明**为什么**这么改、放弃了什么；一次提交只说一件事，代码与它带来的文档改动可以同一条提交，纯约定/文档的改动单独一条。

## 代码风格约定

这些是从现有代码里观察到的、而不是我们新发明的规则——新代码应该和它们保持一致：

- **按功能分文件夹，命名空间保持单一**：仓库 2026-12 起按 `App/`、`Hardware/`、`Privileged/`、`State/`、`Features/<功能>/`、`ControlPanel/`、`Controls/`、`Infrastructure/` 分目录（见 README 的"项目结构"）；新增功能时在 `Features/` 下建对应子目录，文件仍按 `*Controller.cs` 读写硬件、`*Service.cs` 轮询或订阅事件、`*Menu.cs` 托盘菜单呈现、`*Page.cs` 控制面板页面的命名模式区分。**所有类型仍在根命名空间 `HonorMagicBookHelper` 下，没有按文件夹拆成子命名空间**——这是刻意的：分层命名空间需要给每个跨文件夹引用补 `using`，而所有类型同处一个命名空间时移动文件不会改变任何引用，重组因此保持零编译风险。分层只停在文件系统层面，不动命名空间。移动或新增文件时沿用这个约定，不要自己引入 `HonorMagicBookHelper.Features.Xxx` 之类的子命名空间。
- **可见性默认 `internal sealed`**：这是单体可执行文件，没有对外的公共 API，不要把类型标成 `public` 除非确有跨程序集的理由。
- **拥抱 C# 新语法**：`switch` 表达式做枚举映射（见 `BatteryProtectionController.Thresholds`/`FromThresholds`），异常类型用主构造函数简写（如 `internal sealed class XxxException(string message) : InvalidOperationException(message);`），file-scoped namespace，`Nullable` 已开启——新代码不要引入可空警告。
- **注释解释"为什么"，不解释"做什么"**：仓库里大量 XML 文档注释和行内注释记录的是设计取舍和踩过的坑（例如 `AppLog.cs` 里为什么保留三份轮转日志、`PrivilegedHardware.cs` 里超时时间为什么是 15 秒）。新增非显而易见的逻辑时照此风格写注释，描述原因而不是复述代码。
- **注释语言**：统一使用英语。硬件层最初来自上游，注释原本是俄语，2.1.0 起已全部翻译为英语；新文件和新增注释也请用英语，保持一致，便于阅读与搜索。
- **命名**：类型、方法、属性 PascalCase；私有字段 `_camelCase`；常量 PascalCase。
- **布局常量走 `Infrastructure/Metrics.cs`，不要在调用点写数字**：`Owner.Scale(8)` 这类调用里的字面量已经全部换成 `Metrics` 里的常量。分两类——**角色常量**（`CardPaddingX` / `SectionGap` / `RowHeight` / `IconInline` / `RailWidth`…）对应版式里的一个位置，改设计时只改这里；**间距阶梯**（`Space2`…`Space18`）是没有独立含义的微距离。数值相同的两个角色也故意分成两个常量（卡片内边距和标题下间距现在都是 12），因为它们不会一直相等。新增版式时先在这里加常量，不要就地写数字。控件里的缩放用 `Metrics.Scale(control, value)`，不要再给控件加一份私有的 `Scale(int)`——那两个窗口各自保留的 `Scale` 是有意的：它们取的是窗口打开时所在显示器的缩放，和控件自己的 `DeviceDpi` 在跨显示器时不是一回事。
- **排版交给 `VerticalStack` / `Card`，不要自己钉宽度**：页面栈和卡片都是 `Controls/VerticalStack.cs` 的子类（`Controls/Card.cs` 再加卡片特有的例外：描述标签按换行算高度、开关行占满、按钮与数字框保持自身尺寸）。新增页面时往栈里 `Controls.Add` 即可，宽度、高度和纵向间距由控件算；**不要再写 `FitChildren`、不要用 `MinimumSize`/`MaximumSize` 同值钉宽度、不要再开一个 `FlowLayoutPanel` 装卡片**。横向排布（`CreateRow`）仍是 `FlowLayoutPanel`，没有改。需要新行为时覆写 `VerticalStack.FitChild`（返回该子控件应得的宽度），不要在页面里手写定位。
- **`Control.Visible` 返回的是"有效可见性"，不要在排版里用它判断一个控件该不该占位**：getter 会一路问到父级，父窗口隐藏时它对自己的子控件一律返回 false——哪怕该子控件自己的 `Visible` 已经被设成 true。通知卡片的图标就是这么错的：卡片在**隐藏状态下**先排版、再 `Show()`，图标因此始终被判定为"不显示"，既没预留宽度也没被定位，留在窗口原点，被圆角裁掉一半；文字换行时还被压在文字下面。要判断"这条消息带不带图标"，用自己的字段（`NotificationOverlay._hasIcon`），不要回读 `Visible`。
- **改变窗口尺寸后必须整窗重绘，不能只依赖系统给的那块失效区**：Windows 只把"新暴露出来的那一条"标为失效，其余部分沿用上一帧的像素；如果自绘的边框是按当前尺寸画的，旧边框就留在新尺寸里面。通知卡片因此出现过"两个右边界"——上一条消息短一个字，卡片变宽 17 点，旧右边框停在新卡片内部。自定义 `Form`/`Control` 只要尺寸会随内容变化且会自绘边界，就在构造函数里 `SetStyle(ControlStyles.ResizeRedraw, true)`（或改完尺寸立刻 `Invalidate()`），并用 `Paint` 事件的 `ClipRectangle` 确认拿到的是整个客户区。
- **面板图标是自绘矢量，不是字体码位**：控制面板里的图标一律来自 `Controls/PanelIcons.cs`（`PanelIcon` 枚举 + `PanelIcons.Draw`，16 单位网格、1.25 描边、圆头线帽）。新增面板图标时在 `PanelIcon` 里加一项、按同一网格画图元，不要改回 `Glyphs` / `AppTheme.IconFont`——那两者只留给托盘菜单、驱动窗口和通知卡片（面板不再依赖图标字体是否安装）。只需要一个图标参与布局的位置（分区标题、概览状态条、时间标签）用 `Controls/PanelIconView.cs`；要和文字一起排版的控件（`FlatSwitch`、`FlatChoiceButton`、`FlatCheckBox`、`FlatActionButton`）用它们自己的 `Icon` 属性。

## 改动硬件相关代码——规则与风险

这一节合并了两类互相关联的内容：改架构模式时要遵守的约定，以及改真实硬件时要避免的后果。两者经常同时出现在一次改动里，分开读容易漏看一半。

**架构模式——违反了会导致功能看似正常但实际有缺陷：**

- **命令槛位协议**（`PrivilegedHardware.cs` + `HardwareCommand.cs`）：硬件写入命令先尝试已注册的特权计划任务（无 UAC），任务不存在或没响应时才回退到弹 UAC 重新以管理员身份启动。新增一个会修改硬件状态的操作时，必须接入这条管线（`HardwareCommand.ApplyAsync`），不要自己另起一套直接用管理员权限跑一次就完事——否则下次这个设置就没有计划任务可用，每次都要弹 UAC。这条管线是**单槽位**：命令带 requestId 写入 `PendingHardwareCommand`，槽位要有时间戳并在托盘启动时清理，否则进程在写入与启动任务之间异常退出会留下一个永远删不掉的占用，此后所有命令都报「另一项设置正在应用」。**结果等待预算必须不小于被调方的最坏耗时**：普通写入 30 秒够用，荣耀服务的停用/启用是分钟级（4 个服务各等 10 秒，再清扫进程），单独给 120 秒，任务自身的 `ExecutionTimeLimit` 要高于它——预算短了会把「还在执行」误判成「没有执行」，同一个命令会被 UAC 回退再跑一遍。
- **状态只有一份来源**（`DeviceStateReader.cs`）：托盘 tooltip 和控制面板用的都是同一份归一化状态。新增一个会在 UI 上展示的硬件状态时，加到这份归一化读取逻辑里，不要在 Menu 或 Page 里各自重新解析一遍——这正是 v1.1.0 之前出现过"两处都显示 `?`，改一个忘了改另一个"的 bug 根源（见 `RELEASE_NOTES.md` 2.0.0 的 Fixed 条目）。
- **语言和主题是运行时状态，改完必须重建窗口**（`L.Set` / `AppTheme.SetMode` → `ControlPanelForm.RebuildForAppearanceChange`）：每个控件在构造时就把 `L.T(...)` 的文案和 `AppTheme` 的颜色读进了自己，没有第二份副本可以就地更新，所以这两项改动都走「关闭 → 重建」这条路，和系统主题变化是同一条。新增设置项时先判断它属于哪一种：只影响控件状态的（置顶、自启动、通知）refresh 即可，影响文案或配色的必须重建。**不要把 `L.T(...)` 的结果存进 `static readonly` 字段**——切换语言后它会永远停在启动时的语言，而且没有任何编译期提示。
- **能力门控**：固件/机型不支持的功能（如没有压感触控板的机型）对应菜单项和面板分区直接不出现，而不是出现后禁用或报错。新功能要先判断 `IsSupported()`/等价检测，再决定是否呈现。
- **控制面板的降级状态是设计好的，不是异常**：`docs/control-panel-design.md` 定义了每页在硬件拒绝、UAC 取消、命令槛位占用时应该显示什么。改面板相关代码前先读这份文档，别自己发明新的错误展示方式。**「已应用」必须来自真实结果**：服务返回 `Skipped`/`Busy`/`Failed` 时要显示对应状态，不能因为按钮点过就显示成功——刷新率页在 2.13.4 之前就是这样，切换被去抖吞掉后界面仍说已应用，用户看到的和屏幕上的不是一回事。
- **程序自身的更新只有一个下载入口**（`ApplicationUpdateService` + `SettingsPage.StartUpdate`）：下载、大小与 `SHA-256` 校验、替换 exe、重启都在服务里，进度只通过 `ApplicationUpdateProgress` 的阶段和字节数上报，页面只负责把它画出来。托盘菜单、状态栏更新链接、驱动与更新页和设置页的「立即更新」全部汇到 `ControlPanelForm.InstallApplicationUpdate`（切到设置页再开始）。不要在页面里自己算百分比、另开一条下载路径，也不要把入口指回驱动窗口：那是 BIOS 和驱动的地方，2.13.5 之前为程序自更新打开它，正是被抱怨的那次跳转。连接与传输各有自己的超时（`ConnectTimeout` / `StallTimeout`），超时要显示出来而不是让进度条停在同一格。
- **系统级读数走用户态 API，并且只在看得见的时候采**（`State/SystemStateReader.cs` + `SystemSensors`）：CPU 负载、内存、驱动器、网络速率都不经过特权任务，也不该为了它们新增提权路径。1 秒的刷新只属于概览页：定时器随 `VisibleChanged` 启停，页面不可见、面板收起时必须停掉——一个托盘程序不该为没人看的数字常年跑一秒一跳的循环。**不要用 `Win32_PerfFormattedData_*` 这类 WMI 性能类做每秒读数**：实测 GPU 引擎类单次约 330 ms（489 个实例）、磁盘类约 290 ms，会把 UI 线程钉住；需要每秒数据就用 P/Invoke 或 PDH（`PdhAddEnglishCounter` 在中文系统上同样可用，实测 0.2–1.9 ms）。网络速率只算默认路由所在的适配器（`GetBestInterface`），否则 Hyper-V / WSL 的虚拟网卡会把同一份流量算两遍。
- **面板的关闭只有一个漏斗**（`ControlPanelForm.OnFormClosing`）：居中模式下，任何由人触发的关闭都要先播下滑动画、再销毁窗体。新增关闭入口只需调 `Close()`，不要自己 `Dispose()` 或绕开 `FormClosing`；替换窗口（换语言/主题/放置方式）必须用 `CloseWithoutAnimation()`，否则会变成「关掉又滑出来」。里面按 `CloseReason` 过滤不是多余判断：退出程序时那次 `ApplicationExitCall` 的关闭如果被改成动画，退出会被取消、进程挂在托盘里。同理，新增会移动居中面板的路径要先过 `_docked` 判断——那个模式下面板的矩形由 `_dockBounds` 唯一决定。
- **滑动期间面板不能是 topmost**（`ControlPanelForm.SuspendTopMost` / `ResumeTopMost`）：任务栏本身也是 topmost 窗口，面板在动画中每一帧与任务栏条带重叠的部分都会画在任务栏上面——2.13.2 之前滑出和收回各遮住任务栏约 0.2 秒。docked 窗口构造时就以非 topmost 建立，滑入落位后按用户选择恢复；`Form.TopMost` 因此不等于用户的置顶选择，状态栏、设置页和驱动窗口读 `TopMostEnabled`（`_topMost` 字段）。新增任何移动 docked 面板的路径都要经过这两个方法。

**硬件安全——这个项目直接操作真实笔记本的 BIOS WMI、ACPI 数据块和 EC 寄存器，改错的后果可能是设置失效、需要重启才能恢复，而不只是程序报错：**

- **固件事件 ≠ 固件动作**：触控板（`TouchpadVendorLink` 的 `0E <子命令>`）只负责上报手势和按压，窗口层面的动作（最小化/关闭、切换面板）都在荣耀电脑管家的用户态插件 `MagicTouchPadPlugin.dll` 里完成。写一个开关不等于功能就实现了——2.10.0 的角落手势就是这样只发了 `0E 0A 01` 便宣称「固件执行动作」，在管家服务被禁用（本程序推荐的常态）的机器上按压毫无反应，2.10.2 才由 `WindowCornerActions` 补上动作。同理，任何接收 `0E` 报告的地方都不要静默丢弃不认识的字节，至少要记一行日志，否则协议变化和「设备根本没上报」无法区分。
- 改动硬件写入路径（命令码、EC 寄存器地址、WMI 方法名）之前，确认自己理解了它的含义；拿不准就只读不写，或者先问清楚（见[拿不准时怎么办](#拿不准时怎么办)）。
- 不要引入新的常驻后台服务、遥测或额外的网络请求。项目的定位就是比官方管家更轻；README 里已经明确列出了唯一的后台联网行为（自更新检查），任何新增网络请求都要在 README 里同样显式说明，不能是"悄悄多发的请求"。
- 没有真实荣耀硬件时无法完整验证硬件相关改动；至少确保 `dotnet build` 通过，并说明这部分逻辑在不同机型/无响应硬件下的预期降级路径。
- 不要让安装/卸载、驱动导入导出这类涉及 `pnputil`、计划任务注册等系统级操作的代码在未经确认的情况下自动触发——现有实现里这些都挂在用户主动点击的按钮或显式命令行参数后面，保持这个前提。

## 拿不准时怎么办

遇到下面任何一种情况，先停下来问清楚或查证，不要凭猜测继续改：

- **涉及真实硬件寄存器、WMI 方法名、ACPI 数据块 GUID**，且不确定它的实际含义或改动后果——按[硬件安全](#改动硬件相关代码规则与风险)一节，只读不写，或向用户确认。
- **要挪用或参考的第三方代码的协议归属不清楚**——按[协议状态](#协议状态)一节的原则处理，不要自行选一个协议贴上去。
- **多份文档（README / AGENTS.md / `docs/` 下的设计文档）对同一件事的描述互相矛盾**——不要凭感觉选一份相信，先指出矛盾，确认哪份是现状、哪份是过时的，再继续。
- **一个改动看起来需要引入仓库里没有的依赖、框架或系统级自动化**（测试框架、新的常驻服务、新的自动触发的系统命令）——先确认这是不是真的必要，而不是默认引入。

## 文档同步

某项改动落地后，按涉及范围同步更新对应文档，别只改代码：

| 改动了什么 | 同步更新 |
| --- | --- |
| 托盘菜单项、命令行参数、功能键行为 | `README.md` 对应表格 |
| 控制面板信息架构、页面规则 | `docs/control-panel-design.md` |
| 任何用户能感知到的变化 | `RELEASE_NOTES.md` 顶部新增一条（英文，归到 Added/Fixed/Changed 三类之一），版本号同步改 `HonorMagicBookHelper.csproj` 里的 `<Version>` |
| 发现新的编码约定、踩坑经验、或协议/第三方代码的处置规则 | 本文件（`AGENTS.md`）对应小节——这份文档描述的是约定本身，约定变了就要改这里，不要只心里记住、留给下一个人重新踩一遍 |

仓库的 CI（[`.github/workflows/build.yml`](.github/workflows/build.yml)）只做构建、校验 tag 与 `<Version>` 一致并发布 Release，**不跑测试**；提交前的底线仍是 `dotnet build` 通过。
