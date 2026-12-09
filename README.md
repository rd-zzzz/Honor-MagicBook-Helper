# Honor MagicBook Helper — 荣耀电脑管家的轻量开源替代

[![最新版本](https://img.shields.io/github/v/release/rd-zzzz/Honor-MagicBook-Helper?label=%E4%B8%8B%E8%BD%BD)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest)
[![下载量](https://img.shields.io/github/downloads/rd-zzzz/Honor-MagicBook-Helper/total)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases)
[![平台](https://img.shields.io/badge/%E5%B9%B3%E5%8F%B0-Windows%2010%20%7C%2011%20x64-blue)](#系统要求)

**Honor MagicBook Helper** 用来管理荣耀 MagicBook 的硬件：充电上限、键盘背光、性能模式、屏幕刷新率、触控板，以及驱动更新。它直接调用笔记本 BIOS 的接口，**不需要安装荣耀电脑管家**。

- **免安装**：一个约 48 MB 的 `HonorMagicBookHelper.exe`，不依赖 .NET 运行时，下载即用。
- **轻量**：只有一个托盘图标和一个按需打开的面板，没有常驻服务。
- **不收集数据**：没有遥测，只在检查更新和查询驱动时联网，详见[联网与隐私](#联网与隐私)。

![Honor MagicBook Helper 控制面板](Assets/Screenshot.png)

## 目录

- [功能一览](#功能一览)
- [快速上手](#快速上手)
- [控制面板](#控制面板)
- [托盘菜单](#托盘菜单)
- [功能键](#功能键)
- [驱动与 BIOS](#驱动与-bios)
- [联网与隐私](#联网与隐私)
- [常见问题](#常见问题)
- [卸载](#卸载)
- [已知限制](#已知限制)
- [进阶](#进阶)
- [开发者](#开发者)
- [开源协议](#开源协议)
- [致谢](#致谢)

## 功能一览

| 功能 | 能做什么 | 在哪里 |
| --- | --- | --- |
| 电池 | 充电上限四档（关闭 / 居家 40–70% / 办公 70–90% / 出行 95–100%），查看电池健康度并导出 Windows 原生电池报告 | 面板、托盘菜单 |
| 键盘 | 背光三档、自动熄灭时间、按时间段自动开关背光 | 面板、托盘菜单、Fn+空格 |
| 性能 | 高性能模式开关 | 面板、托盘菜单、Fn+P |
| 显示 | 插拔电源时自动切换 60 / 120 Hz，或手动切换刷新率 | 面板、托盘菜单、Fn+R |
| 屏幕护眼 | 可调色温的护眼模式（降低蓝光），可按时间段自动开关 | 面板、托盘菜单 |
| 触控板 | 按压灵敏度、振动强度、边缘调亮度和音量、角落按压最小化或关闭窗口 | 面板、托盘菜单、F3 |
| 触摸屏 | 关闭或开启触摸屏 | 面板、托盘菜单 |
| 麦克风 / 摄像头 | 一键静音麦克风、关闭摄像头 | F7、F8 |
| 系统状态 | 处理器温度和负载、风扇转速、内存、C盘可用空间、网速 | 面板概览页、托盘图标悬停 |
| 荣耀服务 | 停用或恢复荣耀电脑管家的后台服务 | 面板、托盘菜单 |
| 驱动 | 按机型从荣耀官方目录查找 BIOS、驱动更新，下载并校验 | 驱动与 BIOS 窗口 |

某项功能只在机型支持时显示，例如没有压感触控板的机型不会出现触控板振动的设置。

## 快速上手

### 系统要求

- Windows 10 或 11（x64）
- 荣耀 MagicBook 系列笔记本
- **不需要**荣耀电脑管家。如果已经装了，建议卸载（荣耀驱动可以保留），否则两者会同时响应功能键。

### 安装与运行

1. 从[最新发布版本](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest)下载 `HonorMagicBookHelper.exe`。
2. 双击运行，系统托盘里会出现图标。
3. 左键单击图标打开控制面板，右键单击打开菜单。想开机自动运行，在菜单里勾选**开机自启动**。

### 关于管理员权限

第一次修改硬件设置时，Windows 会弹出一次 UAC 确认。程序会借此创建一个名为 **Honor MagicBook Helper Privileged Hardware** 的计划任务，之后的所有修改都通过它完成，不会再次弹窗。

触控板左边缘调亮度的手势第一次使用时也需要一次授权，同样由这个任务完成。授权之前亮度仍然可调，但每次固定变化 3%，屏幕上也不显示 Windows 的亮度提示。

## 控制面板

左键单击托盘图标、按 **F10**，或选择托盘菜单第一项，都可以打开控制面板。再执行一次同样的操作或按 **Esc** 即可关闭。

面板默认从任务栏上方居中弹出；也可以在设置页改成浮动窗口，浮动窗口可以拖动、调整大小，并记住上次的位置。设置的结果（成功、已取消、失败原因）会直接显示在对应的卡片里，不弹对话框。

| 页面 | 内容 |
| --- | --- |
| 概览 | 处理器温度与负载、风扇转速、电池温度、内存、C盘可用空间、网速；电池、背光、刷新率、性能四块状态磁贴，点击跳到对应页面 |
| 电池 | 充电上限四档；电池健康度（当前满充容量与设计容量之比）；导出 Windows 原生电池报告的按钮，诊断策略服务被禁用时可一键启用并重试 |
| 键盘 | 背光档位、熄灭时间、定时开关背光 |
| 触控板 / 触控屏 | 按压灵敏度、振动强度、各项手势开关、触摸屏开关 |
| 显示 | 插拔电源时自动切换刷新率，以及全屏时是否跳过切换 |
| 屏幕与护眼 | 护眼模式开关、色温三档（冷 / 标准 / 暖）、按小时的自动开关 |
| 性能模式 | 高性能模式开关 |
| 荣耀服务 | 停用或恢复荣耀电脑管家的后台服务和安全防护组件 |
| 驱动与更新 | 打开驱动与 BIOS 窗口；本程序有新版本时可直接更新 |
| 设置（导航栏最后的设置图标） | 界面语言、浅色 / 深色 / 跟随系统、窗口置顶、开机自启动、按键提示卡片、检查更新、打开日志、重置窗口位置 |

界面支持简体中文、英语和俄语，默认跟随 Windows 显示语言（其他语言会显示为英语），也可以在设置页固定为其中一种。

## 托盘菜单

托盘菜单适合快速切换单项设置。

| 菜单项 | 说明 |
| --- | --- |
| **打开控制面板** | 见[控制面板](#控制面板) |
| **面板置顶** | 让面板保持在其他窗口之上，默认开启 |
| **充电限制** | 设置充电上限。设置保存在电源控制器里：重启后仍然有效，程序没有运行时也生效 |
| **键盘** | 背光（关闭 / 弱 / 强）、熄灭时间（常亮到 5 分钟，默认 1 分钟）、按整点自动开关背光 |
| **触控板** | 按压灵敏度（低 / 高）、振动强度（低 / 中 / 高）、手势：左边缘上下滑动调亮度，右边缘调音量，右边缘双指左滑打开面板，按压左上角最小化、右上角关闭当前窗口 |
| **触摸屏** | 关闭或开启触摸屏，重启后保持 |
| **高性能模式** | 与 Fn+P 相同。需要接通电源且电量不低于 20%；睡眠或拔掉电源时自动关闭。开启期间托盘图标为实心 |
| **刷新率** | 插拔电源时自动切换刷新率，默认关闭。只在使用笔记本自带屏幕时生效，接外接显示器时不切换 |
| **屏幕与护眼** | 护眼模式开关与色温档位。通过显示驱动的伽马曲线实现，不需要管理员权限；开启 HDR 或 Windows 自动色彩管理时不生效 |
| **荣耀服务** | 停用荣耀电脑管家的后台服务并结束它残留的进程；重新启用时恢复原来的启动方式 |
| **荣耀安全防护组件** | 单独停用或恢复电脑管家附带的奇安信防护组件 |
| **驱动程序** | 打开驱动与 BIOS 窗口 |
| **开机自启动** | 开机后自动运行本程序 |

鼠标悬停在托盘图标上，会显示当前模式、背光、充电上限、充放电功率、CPU 与电池温度和风扇转速。

## 功能键

| 按键 | 作用 |
| --- | --- |
| **F3** | 关闭或开启触控板 |
| **F7** | 麦克风静音 / 取消静音，按键指示灯同步 |
| **F8** | 关闭或开启摄像头。通话中也可以切换，对方会看到黑屏；状态在重启后保留 |
| **F10** | 打开或关闭控制面板（卸载荣耀电脑管家后才由本程序接管） |
| **F12** | 区域截图，与 Win+Shift+S 相同 |
| **Fn+空格** | 在关闭、弱、强之间切换键盘背光 |
| **Fn+R** | 切换屏幕刷新率 |
| **Fn+P** | 开启或关闭高性能模式 |

按下这些键后，屏幕下方会出现一张小卡片显示新状态。卡片可以在设置页关掉，但麦克风和摄像头键本身没有指示灯，关掉后按下时就没有任何反馈。

电脑从睡眠中唤醒后，程序会自动恢复背光、触控板、充电上限和刷新率的设置。

## 驱动与 BIOS

在托盘菜单选择**驱动程序**，或在面板的「驱动与更新」页打开，可以看到本机的 BIOS 版本和驱动列表。

- 程序会根据你的机型，到荣耀官方驱动目录查找对应的 BIOS、驱动和软件。绿色表示已是最新，红色表示有更新，灰色表示无法确定本机安装的版本。
- 点击版本号即可下载。程序只接受荣耀官方域名的下载地址；服务器提供哈希值时会校验 SHA-256，下载的 `.exe` 都会检查数字签名。
- **程序不会自动安装任何东西**，下载完成后是否运行由你决定。
- 可以把系统中的第三方驱动导出为一个 zip 备份，之后再从 zip 或单个 `.inf` 文件重新安装。导出和导入各需要确认一次 UAC。
- 列表里也有本程序自己的一行，有新版本时可以在这里直接更新。

## 联网与隐私

程序不收集、不上传任何数据。下面是它联网的全部情况：

| 时机 | 连接到 | 用途 |
| --- | --- | --- |
| 启动 2 分钟后，之后每 6 小时；在设置页点「检查更新」或打开驱动窗口时 | GitHub Releases | 检查本程序是否有新版本 |
| 打开驱动窗口时 | 荣耀更新平台 `update.platform.hihonorcloud.com`，以及备用的荣耀官方支持站 | 查询本机型的驱动与 BIOS |
| 你点击下载或更新时 | 上述地址 | 下载文件 |

**程序自身的更新**：有新版本时，托盘图标右上角会出现红点，菜单里多出**更新到 …**。点击后在设置页下载并显示进度，下载完成后程序会校验文件（大小、SHA-256、版本信息），然后自动替换并重启；任何一步失败都会还原旧版本。

## 常见问题

<details>
<summary><b>需要保留荣耀电脑管家吗？</b></summary>
<br>

不需要，建议卸载它的主程序和后台服务，只保留荣耀驱动。两者同时运行会争抢同一套硬件控制，可能导致功能键失灵或指示灯状态不对。卸载后只有 HUNTER 模式的切换需要电脑管家。

如果暂时不想卸载，可以先用托盘菜单里的**荣耀服务 → 禁用**停用它的后台服务试试。
</details>

<details>
<summary><b>菜单里少了某些项目</b></summary>
<br>

说明你的机型不支持这些功能，程序会自动隐藏它们。
</details>

<details>
<summary><b>设置没有生效</b></summary>
<br>

查看日志 `%LocalAppData%\HonorMagicBookHelper\HonorMagicBookHelper.log`（也可以在设置页直接打开），被硬件拒绝的操作会连同错误码一起记在这里。如果你移动过 exe 文件，下次修改设置时会重新弹出一次 UAC，这是正常的。
</details>

<details>
<summary><b>导出电池报告时提示「诊断策略服务（DPS）被禁用」或 <code>powercfg</code> 报 0x422</b></summary>
<br>

Windows 原生的电池报告由 `powercfg /batteryreport` 生成，它需要**诊断策略服务（Diagnostic Policy Service）**正在运行，并且需要管理员权限——两步本程序都会处理（管理员权限走已注册的特权任务，不弹 UAC）。但 DPS 若被「优化/精简」工具设成**禁用**，`powercfg` 会直接返回 0x422（“无法启动服务”），这不是本程序的错误。

修法：2.13.8 起电池页会在导出按钮下给出**启用诊断策略服务并重试**按钮。点它，在确认框里选「是」，程序会把 DPS 的启动类型改为「自动」、启动服务，然后自动重试导出——只改这一项，且必须由你确认。也可以手动改：`Win+R` → `services.msc` → 双击**诊断策略服务** → 启动类型「自动」→ 启动（注意服务管理器要以管理员身份打开，否则所有操作都是灰的）。
</details>

<details>
<summary><b>某个功能键没有反应</b></summary>
<br>

先确认已经卸载荣耀电脑管家或停用了它的服务。如果仍然无效，日志里会有一行 `Unhandled HONOR WMI event 0x…`，请[提交 issue](https://github.com/rd-zzzz/Honor-MagicBook-Helper/issues) 并附上这行内容和你的笔记本型号。
</details>

<details>
<summary><b>按 F8 显示摄像头已关闭，但摄像头仍在工作</b></summary>
<br>

你的机型的摄像头可能不支持这种关闭方式。请提交 issue，附上笔记本型号和设备管理器中摄像头的设备 ID。
</details>

<details>
<summary><b>角落按压或双指打开面板没有反应</b></summary>
<br>

这两项手势要求荣耀电脑管家的服务没有运行，否则它会同时响应。请卸载电脑管家，或在托盘菜单中停用荣耀服务。
</details>

<details>
<summary><b>驱动列表是空的</b></summary>
<br>

检查防火墙是否拦截了 `hihonorcloud.com` 和 `honor.com`。注意，程序不使用系统代理。
</details>

## 卸载

1. 如果希望电池恢复充到 100%，先把**充电限制**设为**关闭**。这个设置保存在硬件里，不会随程序删除而恢复。
2. 取消勾选**开机自启动**，然后选择**退出**。
3. 在管理员命令行中运行：`HonorMagicBookHelper.exe --uninstall-privileged-tasks`。
4. 删除 exe 文件、`%LocalAppData%\HonorMagicBookHelper` 文件夹，以及注册表项 `HKCU\Software\HonorMagicBookHelper`。

## 已知限制

- **测试过的机型很少**。目前只在荣耀 MagicBook Pro 14 2026（`ZQC-P`，BIOS 1.10）上完整测试过。其他机型能用哪些功能取决于 BIOS，不支持的项目会自动隐藏。
- **HUNTER 模式只能在荣耀电脑管家里切换**。在 MagicBook Pro 16 HUNTER 上，HUNTER 开启期间本程序的高性能模式开关不可用。
- **角落按压和双指打开面板**需要荣耀电脑管家的服务没有运行。
- **护眼模式**在开启 HDR 或 Windows 自动色彩管理时不生效：这两种模式下颜色由系统合成，驱动会忽略伽马曲线。页面会显示读取结果，不会假装已经生效。

## 进阶

### 数据存放位置

| 内容 | 位置 |
| --- | --- |
| 设置 | `HKCU\Software\HonorMagicBookHelper` |
| 开机自启动 | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `HonorMagicBookHelper` |
| 摄像头开关状态 | `HKLM\SOFTWARE\HONOR\ASvidDMFT\Settings\CameraStatus` |
| 日志（最大 1 MB，保留 3 份旧日志） | `%LocalAppData%\HonorMagicBookHelper\HonorMagicBookHelper.log` |
| 电池报告（电池页「导出报告」生成的 Windows 原生报告，每次覆盖） | `%LocalAppData%\HonorMagicBookHelper\battery-report.html` |
| 下载的临时文件（自动清理） | `%LocalAppData%\HonorMagicBookHelper\DriverUpdates`、`…\AppUpdates` |
| 计划任务 | 任务计划程序 → `Honor MagicBook Helper Privileged Hardware` |

充电上限和背光熄灭时间保存在笔记本硬件里，程序本身不保存。

### 命令行参数

日常使用不需要这些参数，它们主要供脚本部署和程序内部调用。

<details>
<summary>展开查看</summary>

| 参数 | 用途 |
| --- | --- |
| `--set-battery-mode <Disabled\|Home\|Office\|Travel>` | 设置充电限制档位 |
| `--set-battery-thresholds <下限,上限>` | 设置任意充电区间，如 `40,80` |
| `--set-keyboard-backlight <Off\|Low\|High>` | 设置背光亮度 |
| `--set-keyboard-backlight-timeout <秒>` | 设置背光熄灭时间（0 表示常亮） |
| `--set-power-unlock <true\|false>` | 开关高性能模式 |
| `--set-camera-off <true\|false>` | 开关摄像头 |
| `--set-touchscreen-off <true\|false>` | 开关触摸屏 |
| `--install-privileged-tasks` | 只创建计划任务，不改动设置 |
| `--uninstall-privileged-tasks` | 删除计划任务（需管理员权限） |
| `--export-drivers <存档.zip>` | 导出第三方驱动（需管理员权限） |
| `--import-drivers <存档.zip\|文件夹\|文件.inf>` | 导入并安装驱动 |

`--set-*` 参数需要管理员权限，执行时会顺带创建计划任务。`--apply-…`、`--restart-after` 供程序内部使用。

退出码：`0` 成功，`1` 失败，`2` 参数无法解析。

</details>

## 开发者

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。在仓库根目录运行：

```powershell
.\build.ps1
```

产物是 `dist\HonorMagicBookHelper.exe`。

- 代码约定、架构规则和提交流程见 [`AGENTS.md`](AGENTS.md)。
- 控制面板的设计说明见 [`docs/control-panel-design.md`](docs/control-panel-design.md)。
- 版本历史见 [`RELEASE_NOTES.md`](RELEASE_NOTES.md)。

## 开源协议

本仓库目前没有声明开源协议。硬件控制部分大多来自 [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper)，而那个仓库本身没有附带协议，在上游授权明确之前，本仓库不单独声明协议。

## 致谢

硬件控制部分大多来自 Wintego 的 [Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper)，本项目在此基础上继续开发。界面风格参考了华硕笔记本的同类工具 [G-Helper](https://github.com/seerge/g-helper)。

本仓库不接受捐赠。如果这个工具让你可以卸载荣耀电脑管家，欢迎支持原作者：

[![Support the original author on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/wintego)

---

本项目与荣耀（HONOR）无关，未获其认可或支持。HONOR 与 MagicBook 为其各自所有者的商标。
