# Honor MagicBook Helper — 荣耀电脑管家的轻量开源替代

[![最新版本](https://img.shields.io/github/v/release/rd-zzzz/Honor-MagicBook-Helper?label=%E4%B8%8B%E8%BD%BD)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest)
[![下载量](https://img.shields.io/github/downloads/rd-zzzz/Honor-MagicBook-Helper/total)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases)
[![构建状态](https://github.com/rd-zzzz/Honor-MagicBook-Helper/actions/workflows/build.yml/badge.svg)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/actions/workflows/build.yml)
[![平台](https://img.shields.io/badge/%E5%B9%B3%E5%8F%B0-Windows%2010%20%7C%2011%20x64-blue)](#系统要求)
[![协议](https://img.shields.io/badge/%E5%8D%8F%E8%AE%AE-MIT-green)](LICENSE)

**简体中文** | [English](README.en.md) | [Русский](README.ru.md)

**Honor MagicBook Helper** 直接调用笔记本 BIOS 接口来管理荣耀 MagicBook 的日常硬件设置（充电上限、键盘背光、性能模式、刷新率、护眼与色彩、触控板、音频及驱动更新），**不需要安装荣耀电脑管家**（不包含 HUNTER 独占模式与电脑管家软件级调度）。本项目基于 [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper) 开发，在其硬件接口与托盘框架基础上持续演进。

- **免安装**：单个约 48 MB 的 `HonorMagicBookHelper.exe`，不依赖 .NET 运行时，下载即用。
- **轻量**：只有一个托盘图标和一个按需打开的控制面板，没有常驻后台服务。
- **不收集数据**：无遥测，只在检查更新和查询驱动时联网，详见[联网与隐私](#联网与隐私)。

![Honor MagicBook Helper 控制面板](Assets/Screenshot.png)

> [!NOTE]
> **适用范围与提示**：本程序为非官方开源工具，与荣耀（HONOR）无关。目前仅在 **荣耀 MagicBook Pro 14 2026（`ZQC-P`，BIOS 1.12）** 上完整测试过；硬件设置由主板 BIOS/EC 执行，其他机型的可用项取决于各自 BIOS，请按需评估使用。欢迎在控制面板「设置」页导出脱敏硬件自检报告并通过 [Issues](https://github.com/rd-zzzz/Honor-MagicBook-Helper/issues) 反馈机型兼容性。

## 独立分支：Honor Control

[Honor Control](https://github.com/nanji0710/Honor-Control) 是 [nanji0710](https://github.com/nanji0710) 基于本项目的独立分支，使用 Rust 与原生 Win32/GDI+ 重写，面向荣耀 WIN H7 等游戏本，增加了智能、高能、狂战三档性能模式，显卡模式切换，HNSDK 风扇档位、GPU 超频、CPU 功耗与温度限制及 2026 款触控板手势等功能。作者目前主要在荣耀 WIN H7（NWB2-G，BIOS 3.06）上验证。它与本项目相互独立，不是本程序的新版本；代码、验证机型、功能和更新渠道均由该分支自行维护，相关说明与已知限制以该仓库的 README 为准。

## 目录

- [独立分支：Honor Control](#独立分支honor-control)
- [功能一览](#功能一览)
- [快速上手](#快速上手)
- [功能键](#功能键)
- [驱动与 BIOS](#驱动与-bios)
- [联网与隐私](#联网与隐私)
- [常见问题](#常见问题)
- [卸载](#卸载)
- [已知限制](#已知限制)
- [进阶](#进阶)
- [开发者与反馈](#开发者与反馈)
- [开源协议与致谢](#开源协议与致谢)

## 功能一览

| 模块 | 主要功能 | 入口 |
| --- | --- | --- |
| 电池与性能 | 充电上限四档（关闭 / 居家 40–70% / 办公 70–90% / 出行 95–100%）、临时充满一次、电池健康度/循环次数与原生报告导出、开盖开机；高性能模式、Windows 电源模式与插拔自动切换；低电量、充电器功率不足与接口供电异常提醒 | 面板、托盘、Fn+P |
| 键盘 | 背光三档、熄灭时间与定时开关；F1–F12 快捷键模式；Windows 键禁用（正常 / 仅禁单按 / 完全禁用）；F7 / F8 / F10 / F12 / Fn+R / YOYO（荣耀智慧助手键）支持从 23 项动作中自定义 | 面板、托盘、Fn+空格、Ctrl+Win |
| 显示与色彩 | 动态枚举屏幕刷新率（随电源自动切换、全屏跳过或手动切换）；保持亮屏（防休眠与定时关闭）；外接显示器 DDC/CI 亮度调节与同步；13 种校准色彩模式并联动 Windows 色彩配置 | 面板、托盘、Fn+R |
| 屏幕与护眼 | 护眼模式与色温三档、电子书 / 舒视显示、类自然光护眼、按小时定时开关；自动检测 HDR 状态；缺失出厂校色文件时支持从 BIOS 恢复 | 面板、托盘 |
| 触控 | 按压灵敏度、振动强度、边缘滑动调亮度/音量、双指左滑开面板、角落按压最小化/关闭窗口（在 Edge、Chrome 等浏览器里只关闭当前标签页）；独立触摸屏开关 | 面板、托盘、F3 |
| 音频与隐私键 | 扬声器五档音效（动态 / 标准 / 自动随后端显示，另有电影 / 音乐 / 游戏 / 通话）、麦克风三档拾音（单人 / 多人 / 环境音）、通话降噪；一键开关麦克风与摄像头 | 面板、托盘、F7 / F8 |
| 系统状态 | CPU 温度/负载/功耗、风扇转速、电池温度与充放电功率、内存、C 盘空间、网速，以及概览页可自定义的「快捷入口」磁贴 | 面板概览页、托盘悬停 |
| 荣耀服务 | 一键停用或恢复荣耀电脑管家后台服务与奇安信防护（危险操作需确认） | 面板、托盘 |
| 驱动与 BIOS | 按机型查询荣耀官方目录的 BIOS/驱动更新，通过默认浏览器下载；支持在设置页或驱动窗口将第三方驱动备份为 `.zip` 或文件夹，并从 `.zip` / `.inf` / 文件夹恢复 | 设置页、驱动与 BIOS 窗口 |
| 磁吸摄像头 | 在可识别磁吸事件的机型上提示连接、朝向、摄像头被隐私设置关闭和收纳状态。不会打开摄像头或修改隐私设置 | 通知卡片 |
| 内置屏色彩 | 缺少原厂校准表和 ICC 时，可使用通过校验的内置屏 EDID 估算色彩，界面会标明近似值 | 显示页 |
| 硬件自检 | 报告显示充电和背光各项能力、控件显示依据、缓存时效与 ICC 目录来源。未知触控板仅列为只读候选，不发送控制指令 | 设置页 |
| 离线音效诊断 | 自检报告区分音效组件、注册表配置、服务状态和实际接口探测结果 | 设置页 |
| 实用工具与设置 | 硬件兼容性自检、系统深浅色与随主题切壁纸、三语界面、通知卡片、窗口置顶、更新与关于、卸载清理 | 面板设置页、托盘 |

某项功能仅在机型支持时显示（例如无压感触控板的机型会隐藏振动设置）；**充电上限、背光亮度和熄灭时间**分别检测。固件明确拒绝且没有有效支持记录时隐藏对应控件。暂时无法读取时保留入口，也可取消临时充满和已开启的定时背光。**高性能模式**（BIOS `0x0F04`）默认在所有荣耀机型上显示；若当前固件明确拒绝 `0x0E04` 读取或 `0x0F04` 写入，则自动隐藏，不影响 Windows 电源模式独立调节。自动开启前会刷新过期读数。拔电、低电量或休眠时，自动退出高性能模式可使用上次有效的能力记录。读取暂时失败时，可点击高性能开关重试。

**打开面板**　左键单击托盘图标或按 **F10** 开关控制面板。面板可从屏幕底部居中或靠左滑出，也可作为浮动窗口拖动和调整大小。点击右上角图钉切换置顶。卡片会显示操作结果。按 **Esc** 退出磁贴编辑，非编辑状态下按 **Esc** 关闭面板。

右键单击托盘图标可快速切换设置，悬停可查看实时硬件读数。界面支持简体中文、英语和俄语，默认跟随系统语言。

概览页的「快捷入口」默认显示电池保护、性能模式、刷新率、护眼模式、键盘背光和 Windows 深浅色六张磁贴。点击磁贴主体可直接切换或循环档位，点击右上角箭头跳转到对应设置页。点击右上角「编辑」后可拖动磁贴调整顺序，或点击磁贴打开菜单进行移动、替换和移除，按 `Esc` 退出编辑；也可添加新磁贴（可选磁贴按本机硬件支持显示，最多 8 张）、清理暂不可用但占名额的隐藏磁贴或一键恢复默认。刷新率磁贴点击为即时切档，不修改随电源自动切换保存的插电/用电池档位规则，下次插拔电仍按自动规则恢复。

## 快速上手

### 系统要求

- Windows 10 或 11（x64）
- 荣耀 MagicBook 系列笔记本
- **不需要**荣耀电脑管家。若已安装，建议卸载主程序（荣耀驱动可保留），否则两者会同时响应功能键。

### 安装与运行

1. 从[最新发布版本](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest)下载 `HonorMagicBookHelper.exe`。
2. 双击运行，系统托盘会出现图标。
3. 左键打开控制面板，右键打开托盘菜单。首次启动会默认开启**开机自启动**，可在菜单或设置页随时关闭。

### SmartScreen 与文件校验

发布页的 `.exe` 由 [GitHub Actions](.github/workflows/build.yml) 直接从公开源码构建，未购买商业代码签名证书，因此首次运行可能触发 Windows SmartScreen 或杀毒软件提示。你可以在 PowerShell 中核对下载文件的 SHA-256 是否与 GitHub Releases 页面显示的摘要一致，或按[开发者与反馈](#开发者与反馈)一节自行从源码编译：

```powershell
Get-FileHash .\HonorMagicBookHelper.exe -Algorithm SHA256
```

### 关于管理员权限

- **日常操作**　调整刷新率、触控板手势或通话降噪等用户态设置，无需管理员权限。
- **需要提权的操作**　首次设置充电上限等功能时，Windows 可能弹出 UAC 确认。授权后，程序会尝试注册 **Honor MagicBook Helper Privileged Hardware** 计划任务。后续操作优先使用该任务。任务不可用或未能启动时，可能再次请求授权。驱动导入和导出各自单独请求提权。
- **亮度手势**　触控板左边缘调亮度需要一次性授权。授权前仍可调节，每次变化 3%，不显示系统亮度条。

计划任务绑定可执行文件的完整路径。请将程序放在固定目录，确保只有你或管理员可以修改文件。移动或改名后，下次需要提权时可能要求重新绑定。

看到「命令已取消」时可以重试。看到「设置可能仍在应用中」时，请等几秒再检查实际状态，避免重复写入。

## 功能键

| 按键 | 默认作用 |
| --- | --- |
| **F3** | 关闭或开启触控板 |
| **F7** | 麦克风静音或取消静音，支持的机型会同步按键指示灯 |
| **F8** | 关闭或开启摄像头（通话中可即时切换，重启后保持） |
| **F10** | 打开或关闭控制面板（卸载荣耀电脑管家后由本程序接管） |
| **YOYO** | 打开或关闭控制面板（荣耀智慧助手键） |
| **F12** | 区域截图，与 Win+Shift+S 相同 |
| **Fn+空格** | 循环切换键盘背光（关闭 / 弱 / 强） |
| **Fn+R** | 切换屏幕刷新率 |
| **Fn+P** | 开启或关闭高性能模式（需接通电源且电量 ≥ 20%） |
| **Ctrl+Win** | 切换 Windows 键禁用状态（松开时触发，按第三键如切虚拟桌面时不生效；可在键盘页关闭） |

按下功能键后，屏幕下方会弹出状态通知卡片。独占全屏游戏中会自动切换为轻量半透明样式。可在设置页关闭卡片。若机型没有指示灯或固件不支持同步，建议保留卡片，以便确认麦克风和摄像头状态。

在「键盘」页，可将 **F7、F8、F10、F12、Fn+R 和 YOYO 键**分别设为 23 种动作之一或「无动作」。亮度、音量、背光与触控板键由固件直接处理，无法改写，但可将它们的动作分配给上述按键。电脑从睡眠唤醒后，程序会自动恢复背光、触控板、充电上限与刷新率设置。

## 驱动与 BIOS

从托盘菜单点击**驱动程序**，或在控制面板「设置 → 驱动与 BIOS」打开，可查看本机 BIOS 版本与驱动列表：

- 按机型从荣耀官方目录查询更新：绿色为最新，红色有更新，灰色表示无法确定本机版本。
- 窗口标题显示匹配到的荣耀目录机型。只有核实具体主板型号或命中已验证的机型映射时才提供 BIOS 下载。若提示已跳过 BIOS，仍可查看普通驱动。
- 可在「备份」左侧点「精确匹配驱动更新」，输入验证码并确认。荣耀中国官网按序列号查询产品系列，随后在本机核对具体配置。无法确认时保留原列表。读不到有效序列号时不显示此按钮。状态栏分别显示匹配方式、检出的更新数量和未确认的项目。
- 点击版本号后，软件将荣耀官方 HTTPS 链接交给默认浏览器，下载 BIOS 前需再次确认。重定向、保存位置和进度由浏览器管理。软件无法校验浏览器下载的文件，请在安装前核对机型、数字签名和官网提供的 SHA-256。
- **不会自动安装任何驱动或 BIOS**，下载后由你自行决定是否运行。
- 可在**设置 → 驱动与 BIOS**或驱动更新窗口中点击**备份 / 恢复**，将系统中的第三方驱动备份为 `.zip` 压缩包（快速压缩）或新建备份子文件夹，或从 `.zip`、单个 `.inf` 或驱动文件夹恢复安装（备份与恢复各需确认一次 UAC，备份过程中会显示实时进度；关闭窗口不会中断已开始的传输）。
- 本程序自身的更新在「设置 → 关于」中完成，驱动窗口仅顺带检查一次是否有新版本。

## 联网与隐私

本程序无遥测。普通检查和刷新不上传序列号。以下为联网的全部情况（访问荣耀服务器不使用系统代理；GitHub 程序更新在配置了系统代理时优先走代理，不可达时回退直连）：

| 时机 | 连接到 | 用途 |
| --- | --- | --- |
| 启动 2 分钟后、之后每 6 小时；手动点击「检查更新」或打开驱动窗口时 | GitHub Releases | 检查本程序新版本与下载更新包；系统配置了代理时经代理请求，代理连不上时回退直连 |
| 打开驱动窗口时 | 荣耀更新平台 `update.platform.hihonorcloud.com`、`update.hihonorcdn.com` 与支持站 `selfservice-{ap,eu,cn}.honor.com` | 发送机型、区域定制码、已装驱动/BIOS 版本清单、语言和系统版本以查询更新 |
| 点击精确匹配及确认发送时 | `selfservice-cn.honor.com`、`selfservice-cn.hihonor.com` | 先获取验证码。仅在点击「仅发送一次」后向 `selfservice-cn.honor.com` 提交一次序列号、验证码和会话编号。不保存授权，不自动重发。后续目录查询不带序列号 |
| 点击驱动或 BIOS 版本号时 | 荣耀官方 HTTPS 地址 | 默认浏览器下载文件。软件自身更新仍由应用内处理 |

**程序自身更新**：发现新版本时，托盘图标右上角出现红点，菜单与面板顶栏出现**更新到 …**。下载完成后会校验文件大小、SHA-256 与版本信息，通过后再替换重启；任一步失败均还原旧版本。

## 常见问题

<details>
<summary><b>需要保留荣耀电脑管家吗？</b></summary>
<br>

不需要。建议卸载主程序和后台服务、只保留荣耀驱动；两者同时运行会争抢同一套硬件控制，可能导致功能键失灵或指示灯状态错乱。卸载后只有 **HUNTER 模式**（MagicBook Pro 16 HUNTER 专属性能档）仍需电脑管家切换。

如果暂时不想卸载，可以先在托盘菜单用**荣耀服务 → 禁用荣耀服务**停用其后台服务试用。停用或卸载前建议先在电脑管家里切回普通模式，原因见下一条。
</details>

<details>
<summary><b>停用电脑管家后，用电池时更耗电怎么办？</b></summary>
<br>

常见原因有两个：

1. **残留了高性能电源计划**：电脑管家会把性能模式绑定到它创建的「Honor Performance」电源计划；停用或卸载后，系统会停留在它最后选中的计划上。在控制面板「电池与性能」页可一键切回「平衡」，或在命令行执行：
   ```powershell
   powercfg /setactive 381b4222-f694-41f0-9685-ff5bb260df2e
   ```
2. **TurboX 软件侧调度停止**：荣耀 **TurboX**（荣耀的系统级性能与功耗调度框架）分两层——底层的 BIOS/EC 温控功耗基线与 Intel IPF/DTT 动态调优在停用电脑管家后仍正常运行，但上层由电脑管家拉起的场景级动态功耗、后台进程限速/挂起、会议摄像头降帧与浏览器省电策略会停止（相关驱动保持加载但处于空转）。具体续航差异取决于后台负载，未做跨场景量化实测。
</details>

<details>
<summary><b>为什么菜单里少了某些项目？</b></summary>
<br>

说明你的机型不支持或尚未验证这些功能，本程序会自动隐藏。充电上限和键盘背光除外，它们在所有机型上都会显示，不支持时操作会失败并将原因记入日志。BIOS 高性能模式默认向所有荣耀机型开放，当前固件明确拒绝读取或写入后才隐藏。如果选择 Windows 电源模式时固件拒绝切换，且供电等条件仍满足，则只应用 Windows 电源模式。
</details>

<details>
<summary><b>为什么某项设置没有生效？</b></summary>
<br>

在「设置」页打开日志（`%LocalAppData%\HonorMagicBookHelper\HonorMagicBookHelper.log`），被硬件拒绝的操作会附带错误码记录在其中。若移动过 exe 文件位置，下次修改设置时重新弹出一次 UAC 属正常现象。
</details>

<details>
<summary><b>导出电池报告时提示「诊断策略服务被禁用」怎么办？</b></summary>
<br>

Windows 电池报告依赖**诊断策略服务**（Diagnostic Policy Service），部分系统优化工具会将其禁用。点击电池页导出按钮下方的**启用诊断策略服务并重试**，确认后本程序仅启用这一项服务并重新导出；也可以在 `services.msc` 中手动将其启动类型设为「自动」并启动。
</details>

<details>
<summary><b>某个功能键没有反应怎么办？</b></summary>
<br>

先确认已卸载荣耀电脑管家或停用其服务。若仍无效，日志中会出现 `Unhandled HONOR WMI event 0x…`，请[提交 issue](https://github.com/rd-zzzz/Honor-MagicBook-Helper/issues) 并附上该行日志与笔记本型号。
</details>

<details>
<summary><b>按 F8 显示摄像头已关闭，但摄像头仍在工作怎么办？</b></summary>
<br>

你的机型摄像头可能不支持该关闭方式。请提交 issue，附上笔记本型号与设备管理器中摄像头的设备 ID。
</details>

<details>
<summary><b>角落按压或双指打开面板没有反应怎么办？</b></summary>
<br>

这两项触控板手势要求荣耀电脑管家的后台服务未运行，否则两者会冲突。请卸载电脑管家，或在托盘菜单中停用荣耀服务。
</details>

<details>
<summary><b>驱动列表是空的怎么办？</b></summary>
<br>

检查防火墙是否拦截了 `hihonorcloud.com`、`hihonorcdn.com`、`hihonor.com` 和 `honor.com`。注意，驱动查询不使用系统代理。
</details>

## 卸载

1. 如需电池恢复充至 100%，先将**充电限制**设为**关闭**（该设置保存在硬件中，不会随删除程序恢复）。
2. 在控制面板的**设置 → 卸载**中点击**清理并退出**。确认后，程序会执行下述管理员清理，再移除开机自启、本地设置与缓存并退出。
3. 删除 `HonorMagicBookHelper.exe`。

**管理员清理**也可从管理员终端单独运行 `HonorMagicBookHelper.exe --uninstall-privileged-tasks`。它会删除特权计划任务，撤销当前用户的 ACPI-WMI 和摄像头注册表权限，清理驱动传输临时文件。若程序记录的触摸屏控制器已禁用，清理时会尝试重新启用，再移除控制器记录。单独运行此命令会保留开机自启与用户设置。两种清理方式都保留 BIOS/EC 中的充电上限。

## 已知限制

- **已测试机型有限**：目前仅在荣耀 MagicBook Pro 14 2026（`ZQC-P`，BIOS 1.12）上完整验证，其他机型的支持度取决于 BIOS。
- **HUNTER 模式**：MagicBook Pro 16 HUNTER 的 HUNTER 性能模式只能在荣耀电脑管家里切换；HUNTER 开启期间本程序的高性能模式开关不可用。
- **TurboX 软件侧调度**：停用或卸载电脑管家后，底层 BIOS/EC 与 Intel IPF/DTT 仍正常运行，但上层软件级场景省电策略会停止，详见[常见问题](#常见问题)。
- **护眼与 HDR**：开启 HDR 或 Windows 自动色彩管理时护眼模式不生效，页面会提示当前实际状态。AMD 显卡下护眼模式会优先尝试驱动白点调节（待 AMD 锐龙真机验证），不支持时回退常规色温曲线。
- **电子书、舒视显示与色彩模式**：需要 Intel 显卡；电子书与舒视显示互斥。色彩模式优先读取荣耀出厂校准文件，缺失时按屏幕 ICC 配置文件近似计算，两者皆无则隐藏（支持在「屏幕与护眼」页尝试从 BIOS 恢复出厂校色文件）；在 Windows 设置里切色彩配置不会改变画面，请在「显示与色彩」页操作。
- **不包含「好屏养护」与「AI 离焦护眼」**：前者在测试机型上电脑管家本身亦未提供，后者需常驻全屏进程，不符合本程序无常驻后台的定位。
- **音频限制**：扬声器音效支持 Nahimic、HONOR Histen（联动 Awinic）、独立 Awinic 与 DTS:X Ultra（`DtsApo4Service` 本地 RPC，待真机验证；Histen / Awinic 下「动态」显示为「标准」，DTS 下显示为「自动」），对部分正在播放的音频需重新开始播放才生效；麦克风拾音支持 Realtek、Senary（Elevoc 本地 RPC / 原生 `IPropertyStore`）与 ForteMedia（`FMAPOService` 本地 RPC），通话降噪（下行播放端）支持 Realtek COM 与 Senary Elevoc 本地 RPC（后者待真机验证），不支持的机型自动隐藏。
- **Windows 键禁用边界**：低级键盘钩子运行在普通权限托盘进程中（无内核驱动、无常驻提权服务），因此前台为任务管理器等管理员窗口时不拦截；另外固件层面 `Fn + Win` 不发独立事件，故内置切换键采用 `Ctrl + Win`。

## 进阶

<details>
<summary><b>数据存放位置（注册表、日志与本地缓存）</b></summary>
<br>

| 内容 | 位置 |
| --- | --- |
| 设置与偏好 | `HKCU\Software\HonorMagicBookHelper` |
| 开机自启动 | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `HonorMagicBookHelper` |
| 摄像头开关状态与权限授予 | `HKLM\SOFTWARE\HONOR\ASvidDMFT\Settings`（含 `CameraStatus`） |
| 快捷键直连 WMI 权限授予 | `HKLM\SYSTEM\CurrentControlSet\Control\WMI\Security\abbc0f5b-8ea1-11d1-a000-c90629100000` |
| 触摸屏父控制器记录 | `HKLM\SOFTWARE\HonorMagicBookHelper`（`TouchscreenControllerId`） |
| 日志（最大 1 MB，保留 3 份旧日志） | `%LocalAppData%\HonorMagicBookHelper\HonorMagicBookHelper.log` |
| 电池报告（每次覆盖） | `%LocalAppData%\HonorMagicBookHelper\battery-report.html` |
| 硬件兼容性自检报告（脱敏纯文本） | `%LocalAppData%\HonorMagicBookHelper\hardware-self-test.txt` |
| 色彩管道恢复标记与备份 | `%LocalAppData%\HonorMagicBookHelper\`（`pixel-transformation.bin`、`onedlut-active.flag`、`icc-profile.txt`、`amd-adl-whitepoint.bin`） |
| 驱动传输结果、进度与锁文件 | `%ProgramData%\HonorMagicBookHelper\` 下的 `driver-transfer-{runId}.json`、`driver-transfer-progress-{runId}.json`、`driver-transfer.json` 和 `driver-transfer.lock` |
| 驱动暂存目录 | `%ProgramData%\HonorMagicBookHelper\Staging\`。清理时也会移除旧目录 `%Temp%\HonorMagicBookHelper\` |
| 电脑管家通话降噪状态 | `HKCU\SOFTWARE\HONOR\PCManager\SmartAudio\CallNoiseStatus`，仅在已有该子键且手动设置成功时同步 |
| 下载临时文件（自动清理） | `%LocalAppData%\HonorMagicBookHelper\AppUpdates` |
| 计划任务 | 任务计划程序 → `Honor MagicBook Helper Privileged Hardware` |

充电上限、背光熄灭时间和 F1–F12 快捷键模式生效于硬件中；本程序同时在 `HKCU\Software\HonorMagicBookHelper` 记录偏好，以便在睡眠唤醒被固件重置时自动恢复。

</details>

<details>
<summary><b>命令行参数（脚本部署与内部调用）</b></summary>
<br>

日常使用无需这些参数。请在管理员终端中运行下表命令。`--set-*` 命令还会尝试注册计划任务，即使硬件拒绝了设置。

| 参数 | 用途 |
| --- | --- |
| `--set-battery-mode <Disabled\|Home\|Office\|Travel>` | 设置充电限制档位 |
| `--set-battery-thresholds <下限,上限>` | 设置充电区间，如 `40,80`。两值均为 0–100 的整数，下限不能大于上限，禁止 `0,0` |
| `--set-keyboard-backlight <Off\|Low\|High>` | 设置背光亮度 |
| `--set-keyboard-backlight-timeout <秒>` | 接受 0–65535 的整数秒数。`0` 表示常亮，超过 300 秒按 300 秒处理 |
| `--set-fn-lock <Multimedia\|FunctionKeys>` | 切换 F1–F12 快捷键模式 |
| `--set-power-unlock <true\|false>` | 开关高性能模式并保存手动偏好 |
| `--set-lid-open-power-on <true\|false>` | 开关开盖开机 |
| `--set-camera-off <true\|false>` | `true` 关闭摄像头，`false` 开启 |
| `--set-touchscreen-off <true\|false>` | `true` 禁用触摸屏，`false` 启用 |
| `--install-privileged-tasks` | 为当前程序路径注册特权计划任务 |
| `--uninstall-privileged-tasks` | 执行[管理员清理](#卸载)，包括尝试重新启用已记录且被禁用的触摸屏 |
| `--export-drivers <存档.zip\|文件夹>` | 导出第三方驱动 |
| `--import-drivers <存档.zip\|文件夹\|文件.inf>` | 导入并安装驱动 |

上表命令返回 `0` 表示成功，`1` 表示执行失败，`2` 表示参数无效或清理未全部完成。

以下参数供程序内部使用。定时背光通过 `--apply-scheduled-backlight-elevated` 提权时只调整亮度，保留手动偏好。

`--set-honor-services`, `--set-honor-security-sdk`, `--set-audio-profile`, `--set-microphone-scene`, `--set-bios-color-profile`, `--apply-*`, `--grant-*`, `--read-sensors`, `--write-battery-report`, `--enable-diagnostic-policy`, `--remove-privileged-task`, `--run-pending-hardware-command`, `--restart-after`

</details>

## 开发者与反馈

在 Windows 上安装 PowerShell 7 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。在仓库根目录用 PowerShell 7 运行以下命令。

```powershell
.\verify.ps1 && .\build.ps1
```

验证通过后再构建。输出文件为 `dist\HonorMagicBookHelper.exe`。测试代码不会打包进应用。详见[自动化验证说明](Tests/README.md)。

- **反馈机型兼容性 / 提 Issue**：欢迎提交 [Issue](https://github.com/rd-zzzz/Honor-MagicBook-Helper/issues) 或 Pull Request。反馈新机型支持情况时，建议在面板「设置」页运行一次**硬件兼容性自检**并附上脱敏报告。
- 代码约定、架构规则与提交流程见 [`AGENTS.md`](AGENTS.md)。
- 版本历史见 [`RELEASE_NOTES.md`](RELEASE_NOTES.md)。

## 开源协议与致谢

本仓库采用 [MIT 协议](LICENSE)开源。本项目基于同样采用 [MIT 协议](https://github.com/Wintego/Honor-PC-Helper?tab=MIT-1-ov-file)的 [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper) 开发，上游的版权和许可声明保留在 [LICENSE](LICENSE) 中。

感谢 Wintego 开源的 [Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper)，本项目的硬件接口与托盘框架来自上游，在此基础上继续迭代，陆续加入了控制面板以及更多显示、音频和快捷键功能。

本仓库不接受捐赠。如果这个工具让你可以卸载荣耀电脑管家，欢迎捐赠支持原作者：

[![Support the original author on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/wintego)

---

本项目与荣耀（HONOR）无关，未获其认可或支持。HONOR 与 MagicBook 为其各自所有者的商标。
