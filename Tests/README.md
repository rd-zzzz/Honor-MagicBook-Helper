# 自动化验证

在 Windows 上使用 PowerShell 7 和 .NET 10 SDK，从仓库根目录运行 `.\verify.ps1`。脚本在系统临时目录中创建验证项目，将应用源码和测试编译到同一程序集，执行结束后清理临时目录。正式项目通过 `Compile Remove` 排除 `Tests/**/*.cs`。

## 查找和新增用例

1. 从失败输出的套件名查找 [VerifyMain.cs](VerifyMain.cs) 中的 `Run`，再按方法名定位到功能目录。脚本会在第一处失败时返回非零退出码。
2. 将用例放进所属功能的 `*Tests.cs`。各文件共用 `internal static partial class VerifyMain`，通用断言见 [Assertions.cs](Assertions.cs)。新增独立套件时在相应功能组注册一次。
3. 同一种操作的多组输入可共用检查函数，失败消息需能区分具体输入。旧状态迁移、异步竞态和失败恢复保留完整操作顺序，在关键状态变化后分别断言。
4. 运行完整验证及 `dotnet build`。涉及提权或硬件的测试使用内存执行器，避免启动真实 UAC、注册计划任务或写入硬件。

## 检查测试能否发现回归

在独立的临时源码副本里一次只模拟一个错误。确认对应套件失败，恢复后再运行完整验证。

- [Performance.FirmwareRejection](Performance/CommandsTests.cs) 分别模拟计划任务拒绝和通过 UAC 执行后拒绝。让 UAC 忽略拒绝码时，测试应失败。两条路径不能互相代替解码。
- [Updates.UninstallGuards](Infrastructure/UpdatesTests.cs) 检查驱动下载期间能否阻止卸载和更新。若允许第二个操作同时取得 `MaintenanceGate`，测试应失败。
- [WakeRecovery.CommandResults](Hardware/WakeRecoveryTests.cs) 从实际恢复入口接收命令策略。将该入口的 `Elevation.Recovery` 改回 `Elevation.Never` 时，测试应发现超时被误判为可重试。

自动化验证覆盖命令分发和结果处理。真实固件响应、睡眠唤醒时序、UAC 对话框和不同 DPI 下的交互仍需在目标设备上验证。
