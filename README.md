# Honor MagicBook Helper — 荣耀电脑管家的轻量开源替代

[![最新版本](https://img.shields.io/github/v/release/rd-zzzz/Honor-MagicBook-Helper?label=%E4%B8%8B%E8%BD%BD)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest)
[![下载量](https://img.shields.io/github/downloads/rd-zzzz/Honor-MagicBook-Helper/total)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases)
[![平台](https://img.shields.io/badge/%E5%B9%B3%E5%8F%B0-Windows%2010%20%7C%2011%20x64-blue)](#系统要求)

**Honor MagicBook Helper** 直接调用荣耀笔记本 BIOS 的 WMI 接口，在托盘和一个可选的控制面板里管理硬件：充电阈值、键盘背光、性能模式、屏幕刷新率、触控板按压灵敏度、振动与边缘/角落手势、触摸屏开关、麦克风/摄像头功能键，以及荣耀官方目录的驱动更新。**不需要安装或运行荣耀电脑管家**，本身也没有后台服务、没有遥测。

> 最近一次更新：**2.13.5** — 程序自身的更新不再跳到驱动程序窗口：检查结果、下载进度（包括超时）和后续的校验、替换、重启都留在设置页那张「关于」卡片里。完整版本历史见 [`RELEASE_NOTES.md`](RELEASE_NOTES.md)。

- **免安装**：单文件便携版 `HonorMagicBookHelper.exe`，约 49 MB，自包含，不依赖 .NET 运行时。
- **没有常驻服务**：只有托盘图标和一个按需打开的窗口；关闭窗口即销毁，不留后台进程。
- **网络请求降到最低**：唯一的后台联网是检查自身新版本（启动 2 分钟后一次，之后每 6 小时一次）；打开**驱动程序**窗口才会查询荣耀驱动目录。

![Honor MagicBook Helper 控制面板：触控板 / 触控屏页](Assets/Screenshot.png)

## 目录

- [快速上手](#快速上手)
  - [系统要求](#系统要求)
  - [安装与运行](#安装与运行)
- [日常使用](#日常使用)
  - [托盘菜单](#托盘菜单)
  - [控制面板](#控制面板)
  - [功能键](#功能键)
  - [管理员权限是怎么回事](#管理员权限是怎么回事)
  - [驱动程序](#驱动程序)
  - [应用更新](#应用更新)
- [进阶配置](#进阶配置)
  - [数据存放位置](#数据存放位置)
  - [命令行参数](#命令行参数)
- [已知限制](#已知限制)
- [排障与卸载](#排障与卸载)
  - [疑难解答](#疑难解答)
  - [卸载](#卸载)
- [开发者](#开发者)
  - [从源码构建](#从源码构建)
  - [项目结构](#项目结构)
- [开源协议](#开源协议)
- [背景与致谢](#背景与致谢)

## 快速上手

### 系统要求

- Windows 10 或 11，x64
- 提供荣耀 BIOS WMI 接口（`root\WMI` 中的 `OemWMIMethod`）的荣耀笔记本——MagicBook 系列均具备
- 无需安装 .NET 运行时：发布版本为自包含程序
- **无需**安装荣耀电脑管家；若已安装，建议卸载其全部组件（荣耀驱动可保留），避免两边同时接管硬件热键

在荣耀 MagicBook Pro 14 2026（`ZQC-P`，BIOS 1.10，Windows 11 26200）上开发并验证。可用功能取决于机型和 BIOS 版本：触控板按压灵敏度、振动与手势仅存在于压感触控板机型，部分机型能读取的传感器较少。固件不响应的项目不会出现在菜单中。

### 安装与运行

1. 从[最新发布版本](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest)下载 `HonorMagicBookHelper.exe`。
2. 直接运行即可，无需安装，也无需额外依赖。
3. 图标会出现在系统托盘中。左键单击打开控制面板，右键单击打开菜单。

## 日常使用

### 托盘菜单

左键单击托盘图标打开或关闭控制面板，右键单击打开下面的菜单。菜单由程序自绘：深色底、强调色勾选、细线分隔、分组标题为灰色小字；菜单项与悬停提示保持不变。

| 菜单项 | 可选值 | 作用 |
| --- | --- | --- |
| **打开控制面板** | — | 打开可视化控制面板：概览、电池、键盘、触控板/触控屏、显示、性能模式、荣耀服务、驱动与更新 |
| **面板置顶** | 复选框 | 面板是否保持在所有窗口之上，默认开启。与面板状态栏里的**窗口置顶**是同一个设置，下次打开时保持 |
| **充电限制** | 关闭（0–100%）、居家 40–70%、办公 70–90%、出行 95–100% | 将两个阈值写入电源控制器。重启后仍然有效，程序未运行时同样生效 |
| **键盘 → 背光** | 关闭、弱、强 | 设置背光亮度。用键盘所做的更改会反映在菜单中 |
| **键盘 → 熄灭时间** | 常亮、15 秒、30 秒、1 分钟（默认）、5 分钟 | 空闲多久后由固件熄灭背光 |
| **键盘 → 计划** | 开关、开启时间、关闭时间、亮度 | 在整点自动开启和关闭背光。手动更改亮度会让计划暂停到下一个时间点 |
| **触控板 → 按压灵敏度** | 低、高 | 压感触控板的按压力度。荣耀电脑管家只有高低两档；仅在配备该触控板的机型上显示 |
| **触控板 → 振动强度** | 低、中、高 | 压感触控板的振动反馈强度。仅在配备该触控板的机型上显示 |
| **触控板 → 手势** | 亮度（左边缘）、音量（右边缘）、打开面板（右边缘双指左滑）、关闭/最小化（左上/右上角按压） | 启用或禁用对应手势；右边缘双指左滑会像托盘图标 / F10 一样切换本程序面板；左上 / 右上角按压由本程序最小化 / 关闭当前前台窗口，只处理可见、无 owner、带最小化按钮的主窗口（对话框、桌面、小组件和本程序面板不受影响）。角落手势和打开面板都要求荣耀电脑管家的服务未运行，否则它也会响应同一个固件事件 |
| **触摸屏** | 复选框 | 关闭触摸屏控制器（I2C HID 父设备），等同于设备管理器里的禁用。状态跨重启保留；仅在带触摸屏的机型上显示 |
| **高性能模式** | 复选框 | 与 **Fn+P** 等效。需要连接电源且电量不低于 20%；进入睡眠或拔掉电源时自动关闭。开启期间托盘图标为实心。在支持 HUNTER 模式的机型（MagicBook Pro 16 HUNTER）上，HUNTER 开启期间该项不可用：该模式只能在荣耀电脑管家中切换 |
| **刷新率** | 开关、电池供电：60/120 Hz、接通电源：60/120 Hz、全屏时跳过 | 插拔电源时切换屏幕刷新率。默认关闭；仅在连接单个显示器时生效，外接显示器或无线投屏时不会切换。全屏游戏和视频不受影响 |
| **荣耀服务** | 禁用 / 重新启用 | 停止并禁用（或恢复）MBAMainService、GuardService、OSDServer、HnUpdateService 四个服务的自启动，**并结束安装目录下仍在运行的荣耀后台进程**（托盘、通知中心、决策引擎等；按可执行文件所在目录判定，不依赖进程名）。禁用前记录每个服务原来的启动类型和延迟自启动标志，重新启用时通过 SCM 原样恢复，不假设都是“自动”；直接改注册表会让运行中的 SCM 仍把服务当作已禁用（1058）。保留奇安信防护组件、屏幕增强与驱动相关组件，前者由下方单独一项控制。在装有荣耀电脑管家 20.0.0.60 的 MagicBook Pro 14 上验证过 |
| **荣耀安全防护组件** | 禁用 / 重新启用 | 单独禁用（或恢复）电脑管家捆绑的奇安信防护 SDK（QAXDefender.SDK）。与上面的"荣耀服务"分开，避免关闭实时防护只是顺带发生；只处理 `qspublic` 目录下的进程，不会连带停掉电脑管家托盘和其他组件 |
| **驱动程序** | — | 打开驱动与 BIOS 窗口，见[驱动程序](#驱动程序) |
| **开机自启动** | 复选框 | 添加或移除 `HKCU\…\Run` 项 |

将鼠标悬停在托盘图标上会显示实时状态：模式、背光亮度、充电上限、充放电功率（瓦）、CPU 与电池温度、两个风扇的转速（固件提供时还显示目标转速）。模式也会从固件读取，因此在荣耀电脑管家中切换模式后也能看到。传感器只在指针悬停于图标时读取，约每 10 秒一次。

### 控制面板

托盘菜单第一项**打开控制面板**、左键单击托盘图标或 **F10** 都会打开一个紧凑的浮层，按页面查看状态和调整设置：概览、电池、键盘、触控板/触控屏、显示、性能模式、荣耀服务、驱动与更新，以及程序自身的设置（状态栏右侧的齿轮）。再次执行同样的操作（窗口在前台时）会关闭它，**Esc** 同样关闭。面板默认贴着工作区底边、水平居中，像开始菜单一样从任务栏后面滑出来，关闭时原路滑回去——滑动期间面板不置顶，任务栏始终完整可见，落位后才恢复置顶（约 0.2 秒，系统的"显示动画"关掉时直接出现）；设置页的**面板**一行可以改成浮动窗口。菜单仍然保留，日常单项切换还是从菜单最快——面板是给需要一次看多项状态、或不熟悉托盘菜单的场合用的。

居中模式 620 × 690，窗口固定尺寸、贴底居中，不能拖动也不能拉伸：标题栏拖动、Alt+Space 的"移动"和 Aero Snap 都被拦下，窗口始终留在屏幕下缘；浮动窗口第一次打开是 760 × 470、落在屏幕右下角，之后记住上次的位置和大小（把它拉高、拉宽都会保留），两种模式各自的设置互不覆盖。左侧是 60 宽的图标栏（悬停显示页面名称），右侧内容区按卡片堆叠设置项，卡片的标题行右侧带实时状态结论：

```
┌────┬─────────────────────────────────────┐
│ ⌂  │  电池                                │
│ ▤  │  限制充电上限，延长电池循环寿命        │
│ ⌨  │                                      │
│ ▭  │  ( 关闭 ) ( 居家 ) ( 办公 ) ( 出行 )   │
│ ▥  │                                      │
│ ⚡ │  当前：办公 · 充至 90% 停止 · 电池 86% │
│ ⚙  │                                      │
│ ▦  │                                      │
└────┴─────────────────────────────────────┘
```

- 概览顶部是一条传感器读数（CPU 温度、风扇转速、电池温度），下面 2×2 磁贴可点击跳转，数值与托盘 tooltip 取自同一份归一化状态，不会出现两套说法；每块磁贴底部有一条只读刻度，说明当前值落在该设置的哪个位置（充电区间、3 档背光、2 档刷新率、2 档性能模式）。
- 面板里的图标全部由程序自绘（`Controls/PanelIcons.cs`：16 单位网格、1.25 描边、圆头线帽），不依赖 Segoe MDL2 Assets 字体：字体缺失的机器上外观一致，图标也能表达设置本身的含义——背光是带光线的键盘、按压灵敏度是手指按在表面、振动强度是触点加波纹、控制中心是带滑杆的面板、角落关闭是窗口加箭头、触摸屏是手指按在屏幕上、概览是四段状态而不是一栋房子。托盘菜单、驱动窗口和通知卡片仍使用图标字体。
- 开关行读作「图标 + 名称 + 右侧开关」：整行占满卡片宽度，轨道靠右对齐，一列开关因此对得齐；开启时图标跟随强调色。选项按钮的图标在文字左侧、两者作为一组居中，选中时跟随该组的颜色。
- 同一页里的多组设置合在一张卡片里，用细线分开（键盘的背光 / 熄灭时间 / 定时排程，触控板的按压与振动 / 手势 / 触摸屏），省掉重复的边框和标题行。
- 页面内容比窗口高时，内容区自己滚动，窗口不会再被撑大。
- 窗口只有关闭按钮：它是呼出即用的浮层，最小化和最大化之后没有回到原状的操作。居中模式下它同时是固定尺寸、不可移动的（见上）；浮动模式下可以拖动和拉伸。默认置顶，压在别的窗口之上；状态栏右侧的**窗口置顶**图标按钮（名称见 tooltip）和托盘菜单里的**面板置顶**控制同一个设置。从面板打开驱动程序窗口时，驱动窗口也会跟在上面。
- 设置结果不再弹窗：成功、取消 UAC、硬件拒绝、命令槛位被占用都显示为分区内的行内状态；硬件失败时附日志路径。
- 界面为扁平风格（参考 G-Helper），卡片只有 1px 边框、无圆角；窗口跟随系统深浅色：在系统切换主题后重新激活或重新打开时按新主题重建。
- 窗口关闭即销毁，不驻留后台；打开时也不额外触发传感器读取，复用托盘的轮询。
- 状态栏右侧的齿轮打开**设置**页：界面语言、浅色/深色/跟随系统、窗口置顶、开机自启动、通知卡片、版本号与**检查更新**，以及打开日志和重置窗口位置。语言与主题改变后窗口会整体重建——控件在创建时读取文案和颜色，逐个改会漏掉某一处。语言默认跟随 Windows，可以在三种语言之间固定一种；系统语言不属于这三种时回退到英语。
- 设置页里的**检查更新**把结果写在按钮下面：有新版本就多出一个**立即更新**按钮，没有就说明已是最新，连不上 GitHub 就照实说，不会为了报一句话打开别的窗口。点**立即更新**后下载也在这一页进行：按钮下面出现进度条和「正在下载… 45%（12,4 MB / 28,1 MB）」这样的文字，随后依次显示校验、替换并重启，超时或失败的原因同样写在这里，不需要切换到驱动程序窗口。

想了解面板每一页的具体交互规则和可接受的降级状态，见 [`docs/control-panel-design.md`](docs/control-panel-design.md)。

### 功能键

| 按键 | 作用 | 备注 |
| --- | --- | --- |
| **F3** | 关闭或开启触控板 | 开关由固件自己完成，事件里已经带着结果状态，本程序只负责提示；按键上没有指示灯，系统中也没有对应开关 |
| **F7** | 静音/取消静音默认录音设备 | 即 Windows 声音设置中的静音开关，并让按键指示灯与之保持一致。通过音量合成器等其他途径静音同样会反映到指示灯上；启动与唤醒后会重新同步 |
| **F8** | 关闭/开启摄像头 | 弹出提示卡片显示新状态；设备保持连接，视频通话中也能切换，对方只会看到黑屏；状态可跨重启保留；首次按下可能请求一次管理员权限 |
| **F10** | 打开或关闭控制面板 | 装有荣耀电脑管家时这个键打开电脑管家；卸载后由本程序接管。窗口在前台时按下会关闭它，否则把它带到前台 |
| **F12** | 打开屏幕区域截图 | 与 Win+Shift+S 相同。Windows 本身无法为这个键指定功能：它发出的是固件事件和一个没有虚拟键码的扫描码 |
| **Fn+空格** | 在关闭、弱、强之间循环键盘背光 | 切换由固件完成，事件里已经带着结果档位；本程序只负责弹出提示卡片，与麦克风/摄像头键一致 |
| **Fn+R** | 在当前分辨率支持的刷新率间循环切换 | 装有荣耀电脑管家时这一步由它的 OSD 完成；本程序按同样的规则切换 |
| **Fn+P** | 切换高性能模式 | 与托盘菜单中的开关相同，并弹出卡片显示结果 |

界面语言默认跟随 Windows 显示语言：简体中文、英语、俄语；其他语言回退到英语。也可以在控制面板的**设置**页里固定为其中一种。

按键提示（麦克风、摄像头、触控板、键盘背光、刷新率）显示为屏幕下方一张半透明小卡片：系统气泡不会替换上一条消息，而是排队显示，连续按两次时第二条会晚几秒才出现。这张卡片可以在**设置**页里关掉；关掉之后摄像机和麦克风键没有任何反馈，因为它们本身没有指示灯。背光亮度、触控板按压灵敏度、振动强度和手势会在唤醒后（包括新式待机）以及触控板重新连接后重新应用。唤醒后还会检查充电限制：若电源控制器丢失了阈值，本程序会把所选上限写回。刷新率同样会在唤醒后复核：驱动会把固件的默认值带回来。

### 管理员权限是怎么回事

硬件命令通过名为 **Honor MagicBook Helper Privileged Hardware** 的计划任务执行：它以当前用户的最高权限启动同一个 exe，并执行一条待处理命令。该任务通常在首次修改硬件设置时创建，只需确认一次 UAC。此后所有修改（包括读取传感器）都经由该任务完成，不再需要提权。

左边缘的亮度手势还需要对 ACPI-WMI 数据块 `abbc0f5b-8ea1-11d1-a000-c90629100000`（`HKLM\SYSTEM\CurrentControlSet\Control\WMI\Security`）授予一次性权限。首次使用时由上述计划任务为你的账户授权；在此之前，亮度会改用备用方式 `WmiSetBrightness` 调整：每次 3%，但不会显示 Windows 原生 OSD。

### 驱动程序

托盘菜单中的**驱动程序**会打开一个窗口，显示 BIOS 版本以及驱动与软件列表。程序启动约一分钟后会在后台收集设备清单（避免与开机自启动争抢资源），因此打开窗口时列表通常已经填好。

- 通过 BIOS 中的 `DeviceTypeEx`/`CVersion`、主板与产品标识、处理器型号和内存容量，将机型与荣耀驱动目录进行匹配。
- 软件包来自荣耀更新平台（`update.platform.hihonorcloud.com`），并以官方支持目录（`selfservice-ap/eu/cn.honor.com`）作为备选。返回 404/410 的链接会被剔除。
- 绿色表示已安装版本与目录中的版本一致，红色表示有更新，灰色表示无法确定本地版本。只有两个版本号确实可比较时才判定为更新。
- 点击版本即可下载并校验软件包，然后保存到你指定的位置：下载地址（包括所有重定向后的地址）必须属于荣耀官方域名，服务器提供哈希时校验 SHA-256，对每个 `.exe` 校验数字签名是否有效。压缩包解压时带有路径穿越防护。
- **不会自动运行安装程序。** 你得到的是一个已校验的文件，是否运行由你决定。
- **驱动程序的导出与导入。** 列表标题栏中的按钮可将系统中所有第三方驱动程序导出为一个 zip（`pnputil /export-driver`），也可以从该压缩包或单个 `.inf` 文件重新安装（`pnputil /add-driver … /subdirs /install`）。两项操作都在子进程中执行，每次操作通过 UAC 提权一次；导入完成后列表会重新收集，若需要重启会另行提示。

同一窗口还会显示 Honor MagicBook Helper 的版本，并在有新版本时提供更新。

### 应用更新

本程序会在后台检查 GitHub Releases：启动 2 分钟后检查一次，之后每 6 小时一次；打开驱动程序窗口时也会检查。控制面板**设置**页里的**检查更新**可以立即检查一次，结果直接显示在按钮下面。有新版本时，托盘图标右上角会显示红点，菜单中出现**更新到 …**：该菜单项打开设置页并立即开始下载，进度同样显示在那里。

下载完成后会核对文件大小、GitHub 公布的 `SHA-256`、PE 头和版本资源。随后把正在运行的 exe 改名、换上新版本，并以普通用户身份启动；除非 exe 位于 `Program Files` 这类不可写目录，否则不会弹出管理员提示。若任何环节失败，会还原原先的版本。残留文件（被改名的旧 exe、下载目录）在下次启动时清除。

## 进阶配置

### 数据存放位置

| 内容 | 位置 |
| --- | --- |
| 设置与状态缓存 | `HKCU\Software\HonorMagicBookHelper` |
| 开机自启动项 | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `HonorMagicBookHelper` |
| 摄像头状态 | `HKLM\SOFTWARE\HONOR\ASvidDMFT\Settings\CameraStatus` |
| 日志（1 MB，轮转为 `.1`–`.3`） | `%LocalAppData%\HonorMagicBookHelper\HonorMagicBookHelper.log` |
| 下载暂存文件（保存后即删除，残留下次启动时清理） | `%LocalAppData%\HonorMagicBookHelper\DriverUpdates`、`…\AppUpdates` |
| 特权计划任务 | 任务计划程序 → `Honor MagicBook Helper Privileged Hardware` |

充电阈值和背光熄灭时间由固件保存，本程序不保存。

### 命令行参数

不带参数运行时，程序会驻留在系统托盘。以下参数主要供脚本化部署或特权任务内部调用使用，日常使用无需关心。

<details>
<summary>展开查看完整参数列表</summary>

| 参数 | 用途 |
| --- | --- |
| `--set-battery-mode <Disabled\|Home\|Office\|Travel>` | 以管理员权限应用该设置，并注册特权计划任务 |
| `--set-battery-thresholds <下限,上限>` | 以管理员权限写入任意一对充电阈值（如 `40,80`），并注册特权计划任务 |
| `--set-keyboard-backlight <Off\|Low\|High>` | 同上，用于背光亮度 |
| `--set-keyboard-backlight-timeout <秒>` | 同上，用于熄灭时间（0 表示常亮） |
| `--set-power-unlock <true\|false>` | 同上，用于高性能模式 |
| `--set-camera-off <true\|false>` | 同上，用于摄像头开关 |
| `--set-touchscreen-off <true\|false>` | 同上，用于触摸屏开关 |
| `--apply-…` | 用于上述设置，由特权任务静默执行 |
| `--install-privileged-tasks` | 仅创建特权计划任务，不改动任何设置 |
| `--uninstall-privileged-tasks` | 删除该任务（需在管理员命令行中运行） |
| `--export-drivers <存档.zip>` | 将驱动程序存储导出为存档（需要管理员权限） |
| `--import-drivers <存档.zip\|文件夹\|文件.inf>` | 将驱动程序加入存储并安装到设备上 |
| `--restart-after <pid>` | 供自更新使用：等待旧进程退出后启动托盘 |

退出码：`0` 成功，`1` 失败，`2` 参数值无法解析。

</details>

## 已知限制

坦率列出目前还做不到或没有保证的事，比藏着更可信：

- **没有自动化测试套件**。验证手段是 `dotnet build` 编译通过加在真机上手动测试；没有真实荣耀硬件的环境里，硬件相关改动无法完整验证。
- **HUNTER 模式仍需荣耀电脑管家**。在支持 HUNTER 模式的机型（MagicBook Pro 16 HUNTER）上，HUNTER 开启期间高性能模式的切换项会变为只读展示，模式本身只能在官方管家中切换。
- **只在少数机型和 BIOS 版本上验证过**。目前主要开发验证于荣耀 MagicBook Pro 14 2026（`ZQC-P`，BIOS 1.10）。固件不响应的功能会直接从菜单隐藏而不是出现后报错，但这也意味着别的机型上实际可用的功能可能比列表里更少，具体取决于该机型的 BIOS 与硬件配置。
- **开源协议状态尚未明确**，见[开源协议](#开源协议)一节。

## 排障与卸载

### 疑难解答

<details>
<summary><b>需要安装荣耀电脑管家（HONOR PC Manager）吗？</b></summary>
<br>

不需要，而且建议把荣耀电脑管家的组件全部卸载（主程序、后台服务、开机自启以及热键/OSD 模块），只保留荣耀驱动。两边同时运行会争抢同一套硬件控制：此前的 F7 麦克风静音快捷键就出现过冲突，可能导致快捷键失灵或指示灯状态不同步。Honor MagicBook Helper 的定位是轻量替代，减少原版电脑管家的常驻资源占用和部分 bug；卸载后，充电限制、键盘背光、性能模式和刷新率等功能仍然可用，只有 HUNTER 模式切换等少数功能需要它。若暂时不想卸载，托盘菜单的**荣耀服务**子菜单可以先停用它的后台服务试试；但这只是权宜之计，服务名称因机型而异，没有效果时仍建议直接卸载。
</details>

<details>
<summary><b>菜单中缺少部分项目</b></summary>
<br>

说明该机型的 BIOS 或触控板不提供这些功能。
</details>

<details>
<summary><b>设置没有生效</b></summary>
<br>

查看 `%LocalAppData%\HonorMagicBookHelper\HonorMagicBookHelper.log`：每一条被拒绝的 BIOS 命令都会连同错误码一起记录。如果计划任务被删除或 exe 被移动，下一次修改会重新注册它，并弹出一次 UAC 提示。
</details>

<details>
<summary><b>Fn+P 没有反映在菜单中</b></summary>
<br>

本程序监听 `OemWMIEvent` 事件；若订阅未能启动，原因会记录在日志中。
</details>

<details>
<summary><b>F7、F8、F10 或 F12 没有反应</b></summary>
<br>

这些键与 Fn+P 依赖同一个 `OemWMIEvent` 订阅，请先在日志中检查订阅是否正常。MagicBook Pro 14 上的事件代码为 `0x287`（麦克风）、`0x288`（摄像头）与 `0x28E`（截图）；F10 对应 `0x28A`（huawei-wmi 把它映射为 `KEY_CONFIG`）。若你的机型发送其他代码，日志里会以 `Unhandled HONOR WMI event 0x…` 记下，请提交 issue 并附上这些代码。
</details>

<details>
<summary><b>F8 弹出了通知，但摄像头仍在拍摄</b></summary>
<br>

你的机型摄像头不支持通过 `CameraStatus` 的 Device MFT 控制开关。请提交 issue 并附上笔记本型号以及设备管理器中摄像头的设备 ID。
</details>

<details>
<summary><b>左边缘滑动能调亮度，但没有 OSD</b></summary>
<br>

说明尚未授予 ACPI-WMI 权限：先修改任意一项硬件设置以创建特权任务，然后再次滑动。
</details>

<details>
<summary><b>驱动检查没有任何结果</b></summary>
<br>

本程序忽略系统代理，但防火墙仍可能拦截 `hihonorcloud.com` 与 `honor.com`。
</details>

### 卸载

1. 取消勾选**开机自启动**，然后选择**退出**。
2. 在管理员命令行中执行：`HonorMagicBookHelper.exe --uninstall-privileged-tasks`。
3. 删除 `HKCU\Software\HonorMagicBookHelper`、`%LocalAppData%\HonorMagicBookHelper` 以及 exe 文件。

若希望电池恢复充到 100%，请在卸载前将**充电限制**设为**关闭**：阈值保存在电源控制器中，不会随程序一起消失。

## 开发者

### 从源码构建

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)：

```powershell
.\build.ps1
```

产物是单个自包含、已压缩的 `dist\HonorMagicBookHelper.exe`。

### 项目结构

仓库按功能分目录组织（2026-12 由扁平结构重组而来，详见下方说明）：

```
App/            程序入口、托盘生命周期
Hardware/       直接与 BIOS WMI / ACPI / HID / 音频打交道的最底层代码
Privileged/     特权计划任务与命令槛位协议
State/          托盘 tooltip 与控制面板共用的归一化硬件状态
Features/
  Battery/      充电阈值
  Keyboard/     背光与背光计划
  Touchpad/     触控板按压灵敏度、振动、边缘/角落手势、触控屏
  Display/      亮度与刷新率
  Performance/  性能模式、高性能模式解锁
  HonorServices/ 荣耀后台服务的禁用与恢复
  MediaKeys/    摄像头与麦克风静音功能键
  Drivers/      驱动目录匹配、下载与导出导入
  Updates/      程序自更新
  Settings/     程序自身设置（语言、主题、启动、通知、关于）
ControlPanel/   控制面板窗口与概览页
Controls/       扁平风格自绘控件
Infrastructure/ 日志、主题、多语言、启动项
```

| 分类 | 代表文件 | 说明 |
| --- | --- | --- |
| `Hardware/` | `HonorWmi.cs`、`HonorAcpiDirect.cs`、`HonorAcpiBrightness.cs`、`HidDevice.cs`、`NativeMethods.cs`、`CoreAudio.cs`、`TouchpadVendorLink.cs` | 直接与 BIOS WMI / ACPI / HID / 音频打交道的最底层代码 |
| `Privileged/` | `PrivilegedHardware.cs`、`HardwareCommand.cs` | 特权计划任务与命令槛位协议 |
| `State/` | `DeviceStateReader.cs`、`HardwareSensors.cs`、`HardwareSettings.cs`、`DiagnosticsService.cs` | 托盘 tooltip 与控制面板共用的归一化硬件状态 |
| `Features/<X>/*Controller.cs`、`*Service.cs` | 如 `Features/Battery/ProtectionController.cs`、`Features/Touchpad/TouchpadHapticsController.cs` | 每个硬件功能一组控制器/服务，封装读写与轮询逻辑 |
| `Features/<X>/*Menu.cs` | 如 `Features/Battery/ProtectionMenu.cs`、`Features/HonorServices/ServicesMenu.cs` | 对应每个功能在托盘菜单中的呈现 |
| `Features/<X>/*Page.cs`、`ControlPanel/` | 如 `Features/Battery/Page.cs`、`ControlPanel/ControlPanelForm.cs`、`ControlPanel/OverviewPage.cs` | 控制面板窗口及各功能页面 |
| `Features/Drivers/`、`Features/Updates/` | `DriverManagerForm.cs`、`DriverUpdateService.cs`、`DriverTransferService.cs`、`ApplicationUpdateService.cs`、`ApplicationUpdateWatcher.cs` | 驱动目录匹配/下载、程序自更新 |
| `Infrastructure/` | `AppLog.cs`、`AppTheme.cs`、`Localizer.cs`、`StartupManager.cs` | 日志、主题、多语言、启动项 |
| `Controls/` | `FlatCheckBox.cs`、`FlatChoiceButton.cs`、`RangeBar.cs`、`NativePopupMenu.cs`、`NotificationOverlay.cs` | 扁平风格 UI 用到的自绘控件 |
| `App/` | `Program.cs`、`HelperApplicationContext.cs`、`TrayIconFactory.cs` | 程序启动、托盘生命周期管理 |

> **命名空间保持单一、不随文件夹变化**：这次重组只移动了物理文件，所有类型仍在根命名空间 `HonorMagicBookHelper` 下，没有改成 `HonorMagicBookHelper.Features.Battery` 之类的分层命名空间。这是刻意的：所有类型同处一个命名空间，移动文件不会改变任何引用的可见性，这次重组因此保持为零编译风险；换成按文件夹分层的命名空间则要给每个跨目录引用补 `using`，收益只是写法上的整齐。少数文件顺手改了名（如 `BatteryProtectionController.cs` → `Features/Battery/ProtectionController.cs`，`HonorServicesMenu.cs` → `Features/HonorServices/ServicesMenu.cs`），因为 C# 编译器不关心文件名是否匹配类型名，这一步零编译风险；类型名本身未改动。重组后请自行跑一次 `dotnet build` 确认。

两份设计/分析文档值得先读：

- [`docs/control-panel-design.md`](docs/control-panel-design.md) — 控制面板的信息架构、窗口骨架与每页的可接受降级状态，改面板前先看这份。
- [`docs/g-helper-frontend-analysis.md`](docs/g-helper-frontend-analysis.md) — 对 G-Helper 前端实现的拆解，说明哪些设计思路值得借鉴（能力门控、状态回读、写入事务），哪些不照搬（机型硬编码、整套自绘控件库）。

完整的版本历史见 [`RELEASE_NOTES.md`](RELEASE_NOTES.md)。

## 开源协议

本仓库目前**没有声明开源协议**，这不是疏漏，而是如实反映一个尚未解决的问题：硬件控制部分（WMI/ACPI 调用、EC 写入、驱动匹配、后台任务通道）几乎全部来自 [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper)，但那个仓库本身没有附带 LICENSE 文件——也就是说上游代码处于"保留所有权利"的默认状态，原作者并未明确授权他人复制、修改或再分发。

在这个前提没有澄清之前，给本仓库本身贴一个协议（无论是 MIT、GPL 还是别的）都可能造成误导：它会让读者以为硬件层的授权链条是清楚的，但实际并不是。因此目前的做法是：

- 不声明协议，默认适用版权法下的保留所有权利；
- 如实在这里说明情况，而不是回避或假装已经解决；
- 若上游作者补充了明确的协议声明，或本仓库决定采用某个协议，会在此更新。

仓库根目录下的 `g-helper-main/` 是 [G-Helper](https://github.com/seerge/g-helper)（GPL-3.0）的本地参考副本，仅用于对照设计思路、不参与编译、不随发布版本分发，与本仓库自身的协议状态是两件事。

## 背景与致谢

本仓库是独立的产品线，版本号从 `v1.0.0` 重新计数。硬件控制部分（WMI/ACPI 调用、EC 写入、驱动匹配、后台任务通道）几乎全部来自 [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper) 的社区构建（最终发布到 1.15.0），原作者为 Wintego；本仓库在其基础上继续开发维护，主要增量是通知卡片、Fn+R / F3 / Fn+P 提示、荣耀服务的停用与残留进程清理，以及可视化控制面板。2.1.0 起产品名从 Honor PC Helper 改为 **Honor MagicBook Helper**。

界面与交互思路参考了华硕平台同类工具 [G-Helper](https://github.com/seerge/g-helper)：扁平卡片风格、1px 边框、无圆角，以及托盘菜单的深色自绘样式都借鉴了它的设计语言，但没有复制它的代码，也没有沿用它的单窗口平铺布局——本仓库保留了自己原有的侧边栏结构。具体哪些设计思路值得借鉴、哪些没有照搬，见 [`docs/g-helper-frontend-analysis.md`](docs/g-helper-frontend-analysis.md)。

构建好的版本见[最新发布](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest)。如果它让你能卸掉荣耀电脑管家，欢迎通过 Ko-fi 支持上游开发；本仓库不接受捐赠。

[![Support the original author on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/wintego)

---

本项目与荣耀（HONOR）无关，未获其认可或支持。HONOR 与 MagicBook 为各自所有者的商标。
