# G-Helper 前端实现拆解

> 分析对象：<https://github.com/seerge/g-helper>
> 版本：v0.295，commit `f4b1435`（2026-11-25）
> 规模：170 个 C# 文件、67,833 行；与界面直接相关的约 13,700 行
> 目的：为 Honor MagicBook Helper 增加 G-Helper 风格页面提供实现依据，而不是复刻外观

---

## 0. 结论

- **G-Helper 没有 Web 前端。** 它是 .NET 10 WinForms 原生桌面程序，发布为单文件 exe，入口不是窗口而是托盘图标。
- 它的“前端”只有四层：托盘图标与右键菜单、一个约 424px 宽的单列面板、若干二级编辑器（风扇/更新/灯效/外设）、一套自绘控件（RButton、Slider、RComboBox、RChart 等）。
- 真正值得借鉴的不是配色，而是三条数据规则：**能力门控**（不支持的硬件整块不显示）、**状态回读**（所有 `Visualise*` 从设备/配置重新渲染）、**写入事务**（模式切换串行、可取消、写完复读）。
- 视觉是“低成本、高信息密度”：固定宽度、纵向卡片、1px 边框、无圆角无阴影、语义色只出现在边框和状态文字上。
- 这套实现是产品定位倒推的：要替代 Armoury Crate，就必须小、快、免安装、无后台服务，于是选择 WinForms + 直接调用 OEM ACPI 驱动，而不是 Web 技术栈。
- 对 Honor MagicBook Helper：保留现有“侧边栏 + 页面 + 卡片”的骨架，吸收它的状态模型、模式分层、能力门控、提交去抖和托盘联动；不要照搬 79 处机型硬编码和整套自绘控件。

---

## 1. 运行形态与技术栈

| 项 | 实现 |
|---|---|
| 框架 | .NET 10（`net10.0-windows`），WinForms |
| 发布 | `PublishSingleFile=true`、`--no-self-contained`，单个 `GHelper.exe`，依赖 .NET Desktop Runtime |
| 权限 | manifest 为 `asInvoker`，默认不提权；需要管理员的操作单独重启进程 |
| 常驻 | 无服务、无驱动安装；托盘 `NotifyIcon` + 消息循环 |
| 依赖 | NvAPIWrapper、HidSharpCore、NAudio、System.Management、WinForms.DataVisualization 等 |
| 入口 | `Application.Run()` 不挂主窗体；`SettingsForm` 只是被托盘唤出的一个窗口 |

启动流程（`app/Program.cs:46`）：

1. 设置 DPI 模式、注册全局异常日志、按配置设置 UI 语言。
2. 先构造 `SettingsForm`、`ModeControl`、`GPUModeControl`、`ToastForm`、`HardwareOverlay`（此时都不显示）。
3. 连接 `AsusACPI`（打开 `\\.\ATKACPI`）；失败则提示并退出。
4. 创建托盘图标，注册电源、会话、显示、主题变化事件。
5. 执行一次 `SetAutoModes(init: true)`：按当前供电来源恢复性能模式、GPU 模式、刷新率、电池限充、灯效。
6. 若从安装目录或带参数启动，直接弹出面板；否则只留在托盘。
7. `Application.Run()` 进入消息循环。

这个顺序说明：**UI 是硬件状态的观察者，不是应用的主体**。程序先恢复设备状态，再决定要不要给人看界面。

---

## 2. 界面骨架

### 2.1 一个窗口，纵向堆卡片

主面板视觉顺序（`app/Settings.Designer.cs:2071` 的 `Controls.Add` 顺序相反，最后加入的在最上面）：

```
SettingsForm  (AutoSize, 固定宽, 无滚动)
├─ panelPerformance   性能模式：Silent / Balanced / Turbo / Fans + Power
├─ panelGPU           GPU 模式：Eco / Standard / Ultimate / Optimized
├─ panelScreen        屏幕：60Hz / 120Hz + OD / Auto / MiniLED / HDR
├─ panelGamma         色彩与亮度（OLED 或支持色彩配置时才出现）
├─ panelMatrix        Anime Matrix
├─ panelAlly          ROG Ally 手柄
├─ panelRearLight     尾灯
├─ panelKeyboard      键盘背光
├─ panelPeripherals   鼠标 / 键盘 / 耳机
├─ panelBattery       电池限充滑杆
├─ panelStartup       开机启动
├─ panelVersion       版本号
└─ panelFooter        Donate / Updates / Quit
```

每块都是 `Panel + Dock=Top + AutoSize`，内部用 `TableLayoutPanel` 排一行按钮，标题行是“32px 图标 + 标题 + 右侧实时状态”。

### 2.2 尺寸：按 1080p 一屏设计

| 属性 | 值 | 含义 |
|---|---|---|
| 设计坐标 | 849 × 2075，`AutoScaleDimensions = 192,192` | 设计稿按 200% DPI 绘制 |
| 96 DPI 实际 | 约 424 × 1037 | 窄条侧栏，高度接近 1080p 工作区（约 1040px） |
| 缩放 | `AutoScaleMode.Dpi`，图片由 `ControlHelper.Resize` 按 `DpiX/192` 再缩放 | 一套设计稿适配 100%–200% |
| 窗口 | 无最大化/最小化，`ShowIcon=false`，`TopMost` 可选 | 像飞出面板，不像主窗口 |
| 位置 | 屏幕工作区右下角，距边 10px（`Program.cs:446`） | 从任务栏旁边滑出 |
| 滚动 | 无 `AutoScroll` | 必须保证所有内容一屏放得下 |

这解释了两个看似奇怪的设计：

1. **为什么大量区块要 `Visible=false`**：不是为了“简洁”，而是物理上放不下。1080p 下总高度只有约 1040px，多一个区块就会顶出屏幕。
2. **为什么高级设置都进二级窗口**：风扇曲线、服务管理、更新、灯效、外设设置都另开 `Fans`、`Extra`、`Updates`、`Matrix`、`AuraKeys` 等窗体，主面板只留高频入口。

### 2.3 二级窗口是“同一个工作区”

`HideAll()`（`app/Settings.cs:1581`）在隐藏主面板时会把所有二级窗口一起关掉，并调用 `MemoryHelper.TrimAfter()` 归还内存。二级窗口通过 `AddOwnedForm` 挂在主窗体下，随主窗体一起置顶/关闭。

这是一个明确的取舍：**不追求多窗口并行**，而是“打开面板 = 进入设置态，关闭 = 全部退出”。对常驻托盘工具来说，内存比多任务更重要。

---

## 3. 视觉系统

### 3.1 设计 token

`app/UI/RForm.cs:9` 定义了五个语义色，整个应用只认这五个：

| Token | 值 | 用途 |
|---|---|---|
| `colorEco` | `#06B48A` | 静音 / 节能 / 已生效 |
| `colorStandard` | `#3AAEEF` | 平衡 / 标准 |
| `colorTurbo` | `#FF2020` | 涡轮 / 高性能 / 危险 |
| `colorCustom` | `#FF8000` | 自定义风扇曲线 |
| `colorGray` | `#A8A8A8` | 中性 / 未启用 |

深色主题（`RForm.InitColors`）：

| 角色 | 值 |
|---|---|
| 窗体背景 | `#1C1C1C` |
| 按钮主面 | `#2E2E2E` |
| 按钮次面 | `#242424` |
| 主边框 | `#373737` |
| 次边框 | `#2A2A2A` |
| 图表背景 / 网格 | `#232323` / `#464646` |

浅色主题直接复用 `SystemColors`，边框 `#DCDCDC` / `#D7D7D7`。

注意：**语义色只做边框、图标和状态文字，不做整块填充**。这是它看起来“不像 90 年代 WinForms”的关键。

### 3.2 自绘控件

WinForms 原生控件不支持圆角、渐变、暗色，所以项目自己维护了一套 `R*` 控件：

| 控件 | 作用 | 关键实现 |
|---|---|---|
| `RForm` | 所有窗体的基类 | DWM 暗色标题栏 + uxtheme 暗色滚动条 + 统一套色 |
| `RButton` | 主按钮 | `Activated` 状态下画 1.5px 语义边框 + 顶部 15% 渐变；hover 按背景亮度自动变亮/变暗 |
| `Slider` | 电池限充滑杆 | 30ms 动画定时器，thumb 有 normal/hover/pressed 三档尺寸，支持 `supportedValues` 吸附 |
| `RComboBox` / `RCheckBox` / `RNumericUpDown` / `RTextBox` | 暗色原生控件包装 | 重写 `OnPaint` 或 `SetWindowTheme("DarkMode_Explorer")` |
| `RChart` | 风扇曲线图 | 包一层 `Chart`，吞掉 GDI+ `ObjectBusy` 异常并复位 `disableInvalidates` |

按钮的激活态不是“填充成蓝色”，而是：

- 边框用语义色；
- 内部叠一层从顶端 32 alpha 到透明的渐变；
- 边框本身也从顶部提亮 15% 渐变到侧面色（`ControlHelper.DrawGradientBorder`）。

这套细节让 `Turbo` 的红边框看起来像“亮着的灯条”，而不是一个红色方块。

### 3.3 主题切换

`RForm.InitTheme()`（`app/UI/RForm.cs:110`）做四件事：

1. 读 `AppsUseLightTheme`，支持 `ui_mode=dark/light/windows` 覆盖；
2. `DwmSetWindowAttribute(hwnd, 20, ...)` 设置暗色标题栏；
3. `SetPreferredAppMode` + `SetWindowTheme("DarkMode_Explorer")` 让滚动条、复选框跟随；
4. `ControlHelper.Adjust()` 遍历整棵控件树统一套色，图标做反色处理。

`Program.cs:263` 监听 `UserPreferenceChanged`，系统切主题时对所有已打开窗体重刷。这一点很多 WinForms 应用不做。

### 3.4 代价

- 每个控件都要自己实现 hover / pressed / disabled / focus / DPI；
- 可访问性要手工补：`Settings.cs:110` 起给每个按钮写 `AccessibleName`，否则读屏软件只能读到“按钮”；
- 设计器里的坐标是按 192 DPI 写死的，换控件尺寸要同时改设计稿和绘制代码。

---

## 4. 交互模型：托盘才是主界面

| 入口 | 行为 | 代码 |
|---|---|---|
| 左键托盘 | 显示/隐藏面板；若面板已显示但没焦点，先聚焦 | `Program.cs:423` |
| 悬停托盘 | 刷新传感器，tooltip 显示 CPU/GPU 温度、风扇、电池 | `Program.cs:470` |
| 右键托盘 | 上下文菜单：性能模式、GPU 模式、屏幕、开机启动、退出 | `Settings.cs:844` |
| 热键 | 低级键盘钩子，Fn 组合键切模式/亮度/音量 | `Input/KeyboardHook.cs` |
| 模式切换 | 屏幕顶部 OSD Toast，2 秒后淡出 | `Helpers/ToastForm.cs` |
| 游戏内 | 透明置顶 Overlay，显示 FPS/温度/功耗 | `Overlay/HardwareOverlay.cs` |
| 关闭面板 | `FormClosing` 取消关闭，改为 `HideAll()` | `Settings.cs:1635` |

面板本身**不会因为失焦自动隐藏**——`Deactivate` 只记录时间戳，用于判断“刚失去焦点”的点击。这个设计比“鼠标移开就消失”更稳，用户可以从面板拖到别的窗口再回来。

右键菜单不是简单的快捷方式，而是主面板的镜像：当前模式打勾、GPU 模式带勾选、图标样式可切换。这样用户不打开面板也能完成 80% 的操作。

---

## 5. 数据与状态流（核心）

### 5.1 分层

```
┌─────────────────────────────────────────────┐
│ UI 层                                        │
│ SettingsForm / Fans / Extra / Overlay        │
│ 只负责：显示状态、收集输入、调用控制器        │
├─────────────────────────────────────────────┤
│ 功能控制器                                   │
│ ModeControl / GPUModeControl / ScreenControl │
│ BatteryControl / InputDispatcher / Aura ...  │
│ 只负责：业务规则、顺序、失败处理              │
├─────────────────────────────────────────────┤
│ 硬件抽象                                     │
│ AsusACPI（IOCTL/WMI）/ NVAPI / ADL / HID     │
│ 只负责：读写寄存器、返回原始值                │
├─────────────────────────────────────────────┤
│ 配置                                         │
│ AppConfig（config.json，扁平 KV）             │
└─────────────────────────────────────────────┘
```

UI 不直接碰 `AsusACPI`。所有写入都经过控制器，控制器决定“先做什么、等多久、失败了怎么办”。

### 5.2 读：按需采样，隐藏就停

`SettingsForm.RefreshSensors()`（`app/Settings.cs:1672`）：

1. 2 秒节流（窗口隐藏且开启 `sensors_always` 时 6 秒）；
2. `await Task.Run(() => HardwareControl.ReadSensors())` 在后台线程读 ACPI / NVAPI / 电池；
3. 通过 `BeginInvoke` 回到 UI 线程，更新标签和托盘 tooltip；
4. `sensorTimer.Enabled = Visible || sensorsAlways`（`Settings.cs:714`），窗口不可见就停表。

效果：**不打开面板时几乎零轮询**，只有托盘悬停或 `sensors_always` 才读。对笔记本续航友好。

### 5.3 渲染：`Visualise*` 是唯一入口

所有状态变化最终都落到一组 `Visualise*` 函数：

```csharp
// 伪代码，真实实现见 Settings.cs:1783 / 1943
void VisualiseMode(int mode) {
    buttonSilent.Activated = false;
    buttonBalanced.Activated = false;
    buttonTurbo.Activated = false;

    switch (mode) {
        case Silent:  buttonSilent.Activated = true;  break;
        case Turbo:   buttonTurbo.Activated = true;   break;
        default:      buttonBalanced.Activated = true; break;
    }
    VisualiseIcon();   // 托盘图标也跟着变
}
```

关键点：

- 函数是**幂等**的：重复调用不会累积状态；
- 每次从 `AppConfig` / `ACPI` 重新读，而不是“点了按钮就把按钮设成选中”；
- 同一份状态同时驱动面板、右键菜单勾选、托盘图标（`VisualiseIcon` 用 GPU 模式选 ico）；
- 模式可能被 Fn 键、BIOS、Armoury Crate 改掉，回读能保证 UI 不撒谎。

### 5.4 写：事务化，不是“点一下写一下”

`ModeControl.SetPerformanceMode()`（`app/Mode/ModeControl.cs:120`）是一个典型事务：

1. 取消上一个还没跑完的切换（`CancellationTokenSource`）；
2. 写 ACPI 性能模式；
3. 应用 GPU 时钟限制；
4. 等 100ms，写风扇曲线；
5. 等 1000ms，写 PPT/功耗限制；
6. 执行用户自定义命令；
7. 每一步都可能失败，失败只记日志，不回滚已生效的部分。

为什么要这么复杂：EC 写入不是原子的，风扇和功耗必须按顺序下发，中间要给硬件稳定时间；用户快速连点三个模式时，旧任务必须取消，否则最后生效的可能是中间那个。

### 5.5 提交去抖

| 场景 | 策略 | 代码 |
|---|---|---|
| 电池滑杆 | 拖动只更新标题，`MouseUp` / `KeyUp` 后 200ms 才写 EC | `Settings.cs:245` |
| 配置写盘 | 内存立即更新，2 秒防抖后原子写文件 | `AppConfig.cs:85` |
| 风扇曲线 | 编辑只改图表，点 `Apply Fan Curve` 才下发 | `Fans.cs` |
| GPU 模式 | 先弹确认框（Ultimate 会重启），确认后才写 MUX | `GPUModeControl.cs:97` |

这是“连续值”与“离散命令”的区别：滑杆是连续值，必须等用户停手；按钮是离散命令，点了就执行。

---

## 6. 配置模型：扁平 KV + 命名空间

`AppConfig` 把一切存进一个 `Dictionary<string, object>`，序列化为 `%AppData%\GHelper\config.json`：

- 写入 2 秒防抖；
- 先写 `.tmp`、`Flush(true)`、`File.Replace`，保留 `.bak`；
- 启动时依次尝试主文件、正则抢救、`.bak`、`ProgramData` 回退；
- 没有 schema、没有版本号，缺省值写在代码里（`Get(name, empty)`）。

键名承担了“命名空间”的职责：

| 键 | 含义 |
|---|---|
| `performance_0` / `_1` / `_2` | 电池 / 交流 / USB-C 下自动使用的性能模式 |
| `limit_total_1` | 模式 1 的总功耗限制 |
| `fan_profile_cpu_1` | 模式 1 的 CPU 风扇曲线 |
| `charge_limit` | 电池限充 |
| `gpu_mode` / `gpu_auto` | GPU 模式与自动策略 |
| `hide_visual` / `topmost` / `sensors_always` | 功能开关，同时充当“高级设置” |

优点：加一个设置项不需要改 schema；旧配置文件永远能读；机型差异可以用一个键覆盖。

缺点：字符串拼错不会报错，只会静默取默认值；所有值都是 `object`，UI 必须自己 clamp；没有迁移机制，键改名要写兼容代码。

---

## 7. 能力门控：一个 UI 适配几百个 SKU

G-Helper 只有一份二进制，却要覆盖 ROG、TUF、Strix、ProArt、Vivobook、Zenbook、ROG Ally 等大量机型。做法是三层探测：

1. **机型字符串**：WMI `Win32_ComputerSystem.Model` + BIOS 版本，`AppConfig` 里有 98 个 `Is*()` 布尔判断、108 处 `ContainsModel()`，其中 79 处在 `AppConfig.cs`。
2. **ACPI 返回值**：`DeviceGet(GPUEco)` / `DeviceGet(GPUMux)` 返回负数表示不支持；风扇数量、XG Mobile 连接状态同理。
3. **注册表/服务**：OLED Care、Armoury Crate 是否安装、ASUS 服务是否运行。

UI 的响应不是“置灰”，而是三种更彻底的做法：

| 情况 | UI 行为 | 代码 |
|---|---|---|
| 没有独显 / 没有 MUX | 整个 `panelGPU` 隐藏 | `Settings.cs:1910` |
| 支持 Eco 但不支持 Ultimate | 隐藏 Ultimate 按钮，`ColumnCount` 从 4 改 3 | `Settings.cs:1884` |
| 没有色彩配置 | `InitVisual()` 直接 return，整块不出现 | `Settings.cs:382` |
| 没有 Anime Matrix | `panelMatrix.Visible = false` | `Settings.cs:1369` |
| XG Mobile 未连接 | 按钮 `Visible = Enabled = false` | `Settings.cs:1855` |

为什么用“隐藏”而不是“置灰”：置灰仍然占纵向空间，而面板只有一屏高；同时置灰会让用户反复追问“为什么不能用”。隐藏 + 在支持时才出现，是更省空间的做法。代价是功能发现性差，用户不知道自己的机器“本来就没有”还是“被藏了”。

---

## 8. 为什么是这套实现

| 约束 | 决策 | 代价 |
|---|---|---|
| 替代 Armoury Crate，必须小、快、免安装 | WinForms + 单文件 + 无服务 | 自绘控件、没有现代 UI 框架 |
| 要覆盖大量机型，只发一个 exe | 机型字符串 + ACPI 探测 + 能力门控 | 大量特判，回归风险高 |
| 硬件调用慢、可能失败、可能被外部改 | 异步 + 取消 + 超时 + 写完复读 | 控制器代码复杂 |
| 用户 90% 时间在托盘 | 单面板 + 悬停传感器 + 右键菜单 | 面板信息密度极高 |
| 1080p 必须一屏放下 | 固定宽、无滚动、隐藏不支持块 | 高级功能必须进二级窗口 |
| 没有设计团队/设计系统 | 五个语义色 + 自绘 | 可访问性和 DPI 要手工补 |
| 不能装内核驱动 | 直接 IOCTL `\\.\ATKACPI`，WMI 兜底 | 依赖 OEM 驱动，接口不公开 |

一句话：**它不是“想做一个小工具”，而是“必须做一个小工具”**。所有 UI 决策都是这个前提的连锁反应。

---

## 9. 对 Honor MagicBook Helper 的落地建议

### 9.1 你已经有的是对的

对照当前代码：

- `ControlPanelPage.CreateSection / CreateChoice / SetStatus` 已经是同一套“卡片 + 选择 + 状态行”语言；
- `RefreshState()` + `DeviceState.Read()` 的单一状态源，和 G-Helper 的 `Visualise*` 思路一致；
- `AutoScaleMode.None` + 显式 `Scale()` 比 G-Helper 的 192 DPI 设计坐标更可控；
- `ApplyInlineAsync` + `HardwareApplyOutcome` 比 G-Helper 的静默 ACPI 返回值更规范；
- `AppTheme` 的 token 命名（Background / Surface / Card / Accent / Warning）已经比 G-Helper 的“五个语义色”更完整。

不需要为了“像 G-Helper”推翻这些。G-Helper 的骨架是“一屏一列”，你的骨架是“侧边栏 + 多页”，后者更适合 8 个分类；要借的是页面内部的构件和行为。

### 9.2 建议吸收的七个模式

1. **标题行右侧放实时状态。**
   G-Helper 每个卡片标题右边都有 `CPU: 48°C · Fan: 30%`。你的 `CreateSection(title, description)` 目前只有标题和说明，可以加一个可选的 `status` 参数，在标题行右侧放 8.25pt 的 `Muted` 文本。性能页显示 `CPU 52°C · 风扇 2800 RPM`，电池页显示 `86% · 充至 90% 停止`，显示页显示 `当前 120Hz`。

2. **把“模式”当成配置命名空间，而不是 UI 文案。**
   G-Helper 的 `limit_total_1`、`fan_profile_cpu_1` 是“模式 1 的参数”。如果你的硬件支持多档性能模式（或未来会支持风扇策略），建议现在就把 `HardwareSettings` 的键设计成 `<参数>_<mode>`，而不是给每个模式写一个字段。这样加模式不用改存储层。

3. **激活态用“语义边框 + 轻微渐变”，不用整块填充。**
   你的 `SelectedBorder + Surface` 已经是这个方向。可以再加一层 `LinearGradientBrush`（顶部 32 alpha → 透明），让选中的“高性能”按钮有一点“亮着”的感觉，但不刺眼。G-Helper 的 `RButton.OnPaint` 就是 20 行代码。

4. **能力不支持时隐藏整块，而不是置灰。**
   你的触控屏块已经按 `IsSupported()` 决定可见性。建议把这种判断集中到页面构造函数，一次决定 `Visible`，不要在 `RefreshState()` 里反复设置——后者会让布局抖动，也会让“为什么突然出现”变得不可预测。

5. **连续值提交去抖。**
   如果后续加亮度、风扇转速、充电阈值滑杆，拖动过程只更新数值标签，`MouseUp` 后 150–250ms 再写 EC。G-Helper 的电池滑杆用 200ms 定时器，风扇曲线则完全手动 `Apply`——连续值越“重”，越应该晚提交。

6. **托盘、概览、页面读同一个快照。**
   你的 `NotifySensorsRefreshed()` 已经是这个模式。保持“只有一个 `DeviceState.Read()`”，不要让页面自己再读一遍注册表/EC；否则托盘显示 86%、页面显示 84% 时，用户只会认为程序坏了。

7. **主题跟随系统。**
   `AppTheme.IsDark` 现在是 `static readonly`，运行中切主题不会变。G-Helper 监听 `UserPreferenceChanged` 并重刷所有窗口。WinForms 里可以在 `ControlPanelForm.Activated` 时重新检测，或者订阅 `SystemEvents.UserPreferenceChanged`，重算 token 并遍历控件套色。优先级不高，但属于“做了会显得专业”的细节。

### 9.3 不建议照搬

| 不要搬 | 原因 |
|---|---|
| 79 处 `ContainsModel("...")` 机型硬编码 | 你的产品线窄，用 EC/WMI 能力探测 + 少量例外表就够；硬编码会把代码变成机型字典 |
| 192 DPI 设计坐标 + 运行时缩放 | 你已经用显式 `Scale()`，更可预测；G-Helper 的做法依赖 WinForms 自动缩放，遇到 225% 容易出裁剪 |
| 整套 `R*` 自绘控件 | 成本高、可访问性要手工补；你已有原生 `RadioButton`/`CheckBox` + `FlatCheckBox`，只需再补一个“强调边框按钮”和一个“带刻度滑杆” |
| 扁平无 schema 的 KV | 你已有 `HardwareSettings`/注册表封装，强类型更安全；G-Helper 这么做是为了兼容十几年机型 |
| 全局键盘钩子、游戏内 Overlay | 除非产品明确要，否则是额外的稳定性和审核成本 |
| 单列一屏、无滚动 | 你的侧边栏 + 页面结构更适合 8 个分类；强行压成一列会牺牲可发现性 |

### 9.4 页面级蓝图

如果目标是“让新页面看起来像 G-Helper”，每个页面按这个结构排：

```
┌─ 卡片 ─────────────────────────────────────────────┐
│ [16px 图标] 性能模式              CPU 52°C · 风扇 30% │  ← 标题行，右侧状态
│                                                     │
│  ┌────────┐ ┌────────┐ ┌────────┐                  │
│  │  静音  │ │  平衡  │ │ 高性能 │                  │  ← 2–4 个等宽选择按钮，高 48–52
│  └────────┘ └────────┘ └────────┘                  │
│                                                     │
│  插电且电量高于 20% 时可用。                         │  ← 一行说明，解释禁用原因
│  已应用 · 风扇曲线跟随模式                          │  ← 状态行，空时隐藏
└─────────────────────────────────────────────────────┘
```

具体到已有页面：

- **PerformancePage**：现在是一个 `CheckBox`。如果硬件只有“高性能开/关”，保持开关没问题；如果后续能读多档，改成 2–3 个 `CreateChoice`，选中态用 `Accent` 边框。标题右侧加当前 CPU 温度和风扇转速。
- **BatteryPage**：四档预设比连续滑杆更适合“区间型”阈值（Home 40–70 等），不要为了像 G-Helper 改成滑杆。可以在预设按钮下方加一条 `40% ——●—— 70%` 的只读刻度条，让用户一眼看到区间。
- **DisplayPage**：G-Helper 的 `Auto / 60Hz / 120Hz + OD` 三按钮是很好的模板；你已有“总开关 + 两组刷新率”，可以把“当前 Hz”放到标题右侧，把“全屏跳过”放到说明行。
- **OverviewPage**：四段状态条已经很像 G-Helper 的头部；补一个 hover 背景和手型光标，让“可点击跳转”更明显。

### 9.5 如果你说的是 Web 页面

G-Helper 没有任何 HTML/CSS/JS 前端（`docs/index.html` 只是官网跳转页）。如果 Honor MagicBook Helper 要做 Web 页面，只有两条路：

1. **WebView2 嵌 HTML**：C# 通过 `postMessage` / `AddHostObjectToScript` 暴露硬件 API。优点是 UI 自由；代价是内存 +100–200MB、启动 +1s、需要 WebView2 Runtime，和“轻量托盘工具”的定位冲突。
2. **本地 HTTP 服务 + 浏览器**：C# 起 `HttpListener`，页面用 `fetch` 调。要处理端口占用、鉴权、防火墙提示，体验更像“设备管理页”，不像“笔记本工具”。

如果这个组件仍然以“常驻托盘、快速打开”为主，建议继续 WinForms 自绘；如果它其实是一个独立的“设置中心”，WebView2 可以接受，但要把“轻量”从产品卖点里去掉。

---

## 10. 代码索引

以 `f4b1435` 为准，行号可能随版本漂移。

| 主题 | 位置 |
|---|---|
| 程序入口 / 托盘 / 启动流程 | `app/Program.cs:46`、`:120`、`:226`、`:423` |
| 自动模式恢复 | `app/Program.cs:298` |
| 主面板构造与事件绑定 | `app/Settings.cs:64` |
| 主面板布局与尺寸 | `app/Settings.Designer.cs:2065` |
| 传感器刷新与节流 | `app/Settings.cs:1672` |
| 模式渲染 | `app/Settings.cs:1783` |
| GPU 模式渲染 / 门控 | `app/Settings.cs:1884`、`:1943` |
| 隐藏全部窗口 | `app/Settings.cs:1581` |
| 右键菜单 | `app/Settings.cs:844` |
| 性能模式事务 | `app/Mode/ModeControl.cs:120` |
| 风扇曲线自动应用 | `app/Mode/ModeControl.cs:231` |
| 配置读写 / 原子写 | `app/AppConfig.cs:27`、`:85` |
| 模式命名空间 | `app/AppConfig.cs:352` |
| ACPI 连接与 DEVS/DSTS | `app/AsusACPI.cs:290`、`:442`、`:491` |
| WMI 兜底 | `app/AsusACPI.cs:474` |
| 主题 token / 初始化 | `app/UI/RForm.cs:9`、`:52`、`:110` |
| 控件套色 / DPI 缩放 | `app/UI/ControlHelper.cs:33`、`:59` |
| 按钮自绘 | `app/UI/RButton.cs:106` |
| 滑杆动画 | `app/UI/Slider.cs:22` |
| GPU 模式切换 / 重启 | `app/Gpu/GPUModeControl.cs:31`、`:97` |
| 电池限充 | `app/Battery/BatteryControl.cs:65` |
| OSD Toast | `app/Helpers/ToastForm.cs:60` |
| 游戏内 Overlay | `app/Overlay/HardwareOverlay.cs:11` |

---

## 11. 参考

- 主面板与风扇窗口截图：`https://raw.githubusercontent.com/seerge/g-helper/main/docs/screenshot.png`
- 产品定位与功能列表：`https://github.com/seerge/g-helper/blob/main/docs/README.md`
- 单文件发布参数：`.github/workflows/release.yml:32`
- 项目清单与依赖：`app/GHelper.csproj:5`、`:40`

---

## 附：一句话总结

G-Helper 的前端不是“设计出来的”，而是被“单文件、无服务、一屏、几百个机型”这四个约束挤出来的：**用原生控件保证轻，用自绘保证不丑，用能力门控保证能跑，用状态回读保证不撒谎，用事务保证硬件不乱。** 这五条比它的配色更值得抄。
