# AGENTS.md

本文件给在这个仓库里工作的 AI 编码代理（Agent）看，介绍项目结构、构建方式、代码约定和改动这类硬件控制软件时需要特别小心的地方。面向人类的产品说明在 [`README.md`](README.md)。

## 项目是什么

Honor MagicBook Helper 是荣耀电脑管家的轻量开源替代，直接通过 BIOS 的 WMI 接口（`root\WMI` 中的 `OemWMIMethod`）控制荣耀 MagicBook 的硬件。C#/.NET 10（`net10.0-windows`）+ WinForms，发布为单文件自包含便携 `.exe`。没有安装程序、没有常驻服务、没有遥测。

硬件控制部分源自 [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper)；本仓库在其基础上继续开发，版本号从 `v1.0.0` 重新计数。该地址是上游仓库，不要随产品改名一起改。

仓库根目录下的 `g-helper-main/` 是 [seerge/g-helper](https://github.com/seerge/g-helper)（华硕平台同类工具，GPL-3.0）的本地源码checkout，只作参考，不是本项目的一部分：已在 `HonorMagicBookHelper.csproj` 里排除出编译（否则它自己的 `app/Program.cs` 会和本项目的 `App/Program.cs` 冲突），也已加入 `.gitignore`，不会被提交。改 UI/控制面板前可以直接翻它的源码对比交互思路，但不要原样搬它的代码或资源文件进本项目——GPL-3.0 与本仓库的授权方式不同，而且现有的 UI 已经是自绘的扁平风格，不是照抄。已有的拆解结论见 [`docs/g-helper-frontend-analysis.md`](docs/g-helper-frontend-analysis.md)，这份文档本来就基于读它的源码写成，现在可以直接核对细节而不是只依赖文档里的结论。

## 构建与运行

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。仓库是单个 `.csproj`，没有 `.sln`。

```powershell
# 日常开发：编译检查
dotnet build

# 产出便携 exe（自包含、单文件、裁掉多余产物），输出到 dist\HonorMagicBookHelper.exe
.\build.ps1
```

程序不带参数运行时驻留在系统托盘；带 `--set-*`/`--apply-*` 等参数时是一次性命令行调用（见 `Program.cs` 顶部注释和 README 的"命令行参数"一节）。多数命令行分支需要管理员权限或已注册的特权计划任务才能生效，在没有真实荣耀硬件的环境里跑不出预期效果，编译通过是能做到的验证上限。

**没有自动化测试套件。** 验证手段目前就是编译通过 + 在真机上手动测试。如果你新增的是不依赖 WinForms/WMI 的纯逻辑（例如 `BatteryProtectionController.Thresholds` 这类状态映射函数），优先拆成独立的静态方法/纯函数，便于以后补单测，但不要为了"可测试性"引入仓库里没有的测试框架或项目。

## 代码风格约定

这些是从现有代码里观察到的、而不是我们新发明的规则——新代码应该和它们保持一致：

- **按功能分文件夹，命名空间保持单一**：仓库 2026-12 起按 `App/`、`Hardware/`、`Privileged/`、`State/`、`Features/<功能>/`、`ControlPanel/`、`Controls/`、`Infrastructure/` 分目录（见 README 的"项目结构"）；新增功能时在 `Features/` 下建对应子目录，文件仍按 `*Controller.cs` 读写硬件、`*Service.cs` 轮询或订阅事件、`*Menu.cs` 托盘菜单呈现、`*Page.cs` 控制面板页面的命名模式区分。**所有类型仍在根命名空间 `HonorMagicBookHelper` 下，没有按文件夹拆成子命名空间**——这是因为分层命名空间需要给每个跨文件夹引用补 `using`，而这里没有编译器可用来验证有没有漏改，所以分层只停在文件系统层面，不动命名空间。移动或新增文件时沿用这个约定，不要自己引入 `HonorMagicBookHelper.Features.Xxx` 之类的子命名空间。
- **可见性默认 `internal sealed`**：这是单体可执行文件，没有对外的公共 API，不要把类型标成 `public` 除非确有跨程序集的理由。
- **拥抱 C# 新语法**：`switch` 表达式做枚举映射（见 `BatteryProtectionController.Thresholds`/`FromThresholds`），异常类型用主构造函数简写（如 `internal sealed class XxxException(string message) : InvalidOperationException(message);`），file-scoped namespace，`Nullable` 已开启——新代码不要引入可空警告。
- **注释解释"为什么"，不解释"做什么"**：仓库里大量 XML 文档注释和行内注释记录的是设计取舍和踩过的坑（例如 `AppLog.cs` 里为什么保留三份轮转日志、`PrivilegedHardware.cs` 里超时时间为什么是 15 秒）。新增非显而易见的逻辑时照此风格写注释，描述原因而不是复述代码。
- **注释语言**：统一使用英语。硬件层最初来自上游，注释原本是俄语，2.1.0 起已全部翻译为英语；新文件和新增注释也请用英语，保持一致，便于阅读与搜索。
- **命名**：类型、方法、属性 PascalCase；私有字段 `_camelCase`；常量 PascalCase。

## 关键架构模式——改动前要理解

这几条是硬件控制软件特有的、违反了会导致功能看似正常但实际有缺陷的规则：

- **命令槛位协议**（`PrivilegedHardware.cs` + `HardwareCommand.cs`）：硬件写入命令先尝试已注册的特权计划任务（无 UAC），任务不存在或没响应时才回退到弹 UAC 重新以管理员身份启动。新增一个会修改硬件状态的操作时，必须接入这条管线（`HardwareCommand.ApplyAsync`），不要自己另起一套直接用管理员权限跑一次就完事——否则下次这个设置就没有计划任务可用，每次都要弹 UAC。
- **状态只有一份来源**（`DeviceStateReader.cs`）：托盘 tooltip 和控制面板用的都是同一份归一化状态。新增一个会在 UI 上展示的硬件状态时，加到这份归一化读取逻辑里，不要在 Menu 或 Page 里各自重新解析一遍——这正是 v1.1.0 之前出现过"两处都显示 `?`，改一个忘了改另一个"的 bug 根源（见 `RELEASE_NOTES.md` 1.1.0 的 Fixed 条目）。
- **能力门控**：固件/机型不支持的功能（如没有压感触控板的机型）对应菜单项和面板分区直接不出现，而不是出现后禁用或报错。新功能要先判断 `IsSupported()`/等价检测，再决定是否呈现。
- **控制面板的降级状态是设计好的，不是异常**：`docs/control-panel-design.md` 定义了每页在硬件拒绝、UAC 取消、命令槛位占用时应该显示什么。改面板相关代码前先读这份文档，别自己发明新的错误展示方式。

## 安全与硬件注意事项

这个项目直接操作真实笔记本的 BIOS WMI、ACPI 数据块和 EC 寄存器，改错的后果可能是设置失效、需要重启才能恢复，而不只是程序报错：

- 改动硬件写入路径（命令码、EC 寄存器地址、WMI 方法名）之前，确认自己理解了它的含义；拿不准就只读不写，或者先问清楚。
- 不要引入新的常驻后台服务、遥测或额外的网络请求。项目的定位就是比官方管家更轻；README 里已经明确列出了唯一的后台联网行为（自更新检查），任何新增网络请求都要在 README 里同样显式说明，不能是"悄悄多发的请求"。
- 没有真实荣耀硬件时无法完整验证硬件相关改动；至少确保 `dotnet build` 通过，并说明这部分逻辑在不同机型/无响应硬件下的预期降级路径。
- 不要让安装/卸载、驱动导入导出这类涉及 `pnputil`、计划任务注册等系统级操作的代码在未经确认的情况下自动触发——现有实现里这些都挂在用户主动点击的按钮或显式命令行参数后面，保持这个前提。

## 文档同步

某项改动落地后，按涉及范围同步更新对应文档，别只改代码：

| 改动了什么 | 同步更新 |
| --- | --- |
| 托盘菜单项、命令行参数、功能键行为 | `README.md` 对应表格 |
| 控制面板信息架构、页面规则 | `docs/control-panel-design.md` |
| 任何用户能感知到的变化 | `RELEASE_NOTES.md` 顶部新增一条（英文，归到 Added/Fixed/Changed 三类之一），版本号同步改 `HonorMagicBookHelper.csproj` 里的 `<Version>` |

仓库没有 CI，提交前的底线是 `dotnet build` 通过。