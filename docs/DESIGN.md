# 方案设计

## 1. 设计目标

在不引入 Root、手机端 APK、投屏和重型框架的前提下，提供一个可靠的 Windows 桌面键盘 → Android 固定坐标点击工具，并保证：

- 全局监听在窗口最小化/隐藏后仍工作；
- 映射编辑有截图坐标取点；
- 单次/多次点击、间隔可配；
- 多方案、导入导出、日志、多设备选择；
- 故障可解释、可停止、可恢复。

## 2. 总体架构

当前架构是 **WPF 宿主 + WebView2 + React/Arco**。WPF 不再包含 `DevicePage`、`MappingsPage`、`EditorPage` 等 WPF Page；所有业务页面、弹窗、主题和交互都由 WebView2 内的 React 渲染。

```text
┌────────────────────────────────────────────────────────────────────┐
│ Windows 桌面进程  ADBKeyMap.exe                                    │
│                                                                    │
│  WPF Host                                                          │
│  ├─ MainWindow：原生窗口 / DWM 标题栏 / 启动加载层                  │
│  ├─ TrayService：托盘图标 + WPF 原生托盘菜单                       │
│  ├─ WebView2：本地 app.local 页面容器                              │
│  └─ WebUiBridge：JSON 命令 / 状态快照 / 事件                       │
│                         │ postMessage                              │
│                         ▼                                          │
│  React 18 + Arco Design（web/dist）                                │
│  设备管理 / 映射管理 / 坐标编辑 / 运行与日志 / 设置 / 弹窗          │
│                         │ invoke(command)                          │
│                         ▼                                          │
│  MainViewModel / AppCommands                                       │
│  ├─ OrderedKeyboardEventDispatcher                                  │
│  │    ← KeyboardHookService（WH_KEYBOARD_LL）                       │
│  │    ← RawKeyboardInputService（RIDEV_INPUTSINK）                  │
│  ├─ MappingRunner：有界 Channel + 单 worker                         │
│  ├─ AdbService / ConfigService / LogService                         │
│  └─ WindowsToastService：全局快捷键原生通知                         │
│              │                         │                           │
│         user32.dll                 adb.exe / adb server            │
│                                                                    │
│  KeyMapADB.Core.dll：不依赖 WPF 的模型、ADB、配置、输入和触发执行   │
└────────────────────────────────────────────────────────────────────┘
```

`KeyMapADB.Core` 不依赖 WPF，负责模型、ADB 解析/调用、配置、键盘输入、触发队列；WPF 层只做窗口/托盘/WebView2 宿主、状态编排和原生能力，业务页面全部属于 React 应用。

## 3. 线程模型

| 线程/机制 | 职责 | 关键约束 |
|---|---|---|
| WPF/WebView2 宿主线程 | 原生窗口、托盘、WebView2 容器、命令桥、原生文件对话框 | 不做 ADB 同步等待 |
| React renderer | Arco 页面、表单、主题、截图显示 | 通过 JSON 桥调用 .NET，不直接访问 ADB/钩子 |
| KeyboardHook 专用 STA 线程 | `SetWindowsHookEx(WH_KEYBOARD_LL)` + 消息循环 | 回调只读取结构、判断、入队；不访问 UI |
| Raw Input 专用 STA 线程 | `RIDEV_INPUTSINK` 消息窗口 + `WM_INPUT` | 后台接收键盘；不能拦截，只作为兜底 |
| Ordered input consumer | 从统一有界 Channel 顺序取出 Hook/Raw Input 事件并分发 | 单消费者保证提交顺序；生产端只 `TryWrite`，队列满时丢弃并计数，不阻塞钩子 |
| MappingRunner worker | 顺序执行触发请求 | 单工作线程，保证多键触发的点击顺序稳定 |
| ADB 进程 | 每次 `adb -s ... shell ...` 独立进程 | 有超时、可取消、可杀进程树 |

### 长按/重复策略

- 钩子维护 `HashSet<int> _keysDown`；
- 第一次 keydown 触发；同一 VK 在 keyup 前的重复 keydown 标记为 repeat，不派发；
- keyup 从集合移除；
- `MappingRunner` 另外维护每个映射的“执行中”集合与最小触发间隔（默认 80ms），同一映射执行期间的新触发直接忽略。
- 这是明确的“单键单次触发”策略：按住只触发一次，必须松开再按。

### 按键拦截

- 设置项 `SuppressMappedKeys`（默认开）：只在“监听中 + 该键有启用映射”时从钩子返回 1，前台 Windows 程序收不到该键；
- 按键捕获模式优先，捕获期间所有按键被钩子吞掉，避免触发其他程序；
- 不拦截未映射按键。

### 游戏兼容（腾讯游戏）

部分游戏/反作弊会屏蔽 `WH_KEYBOARD_LL`，或游戏本身以管理员权限运行，导致中完整性进程收不到按键。处理顺序：

1. **双后端**：同时安装低层钩子和 Raw Input（`RIDEV_INPUTSINK`，消息窗口）。正常桌面下两路都能收到事件，按 VK + 120ms 去重，只触发一次。
2. **自动兜底**：钩子安装失败时仍启动 Raw Input；按键可以触发映射，但 Raw Input 无法拦截原键。
3. **手动兼容模式**：设置 `RawInputOnly` 后只使用 Raw Input，适合确认低层钩子被游戏屏蔽的场景；代价是原键仍传给游戏。
4. **管理员重启**：游戏以管理员权限运行时，Windows 会阻止标准权限的钩子接收其按键；设置页提供“以管理员身份重启”（UAC），新进程通过 `--elevated-restart` 与单实例互斥量交接。
5. **捕获**：按键捕获由两路事件共同完成；任意一路收到可绑定键即可完成，不依赖某一路钩子。

边界：Raw Input 不是驱动级输入拦截，无法保证绕过所有反作弊；被完全屏蔽时仍可能失败。管理员模式也不能绕过内核级反作弊。

## 4. ADB 层

### 4.1 定位

按顺序：

1. 设置中的 `AdbPath`；
2. `程序目录\platform-tools\adb.exe`（发布包内置）；
3. `程序目录\adb.exe`；
4. `%LOCALAPPDATA%\Android\Sdk\platform-tools\adb.exe`；
5. `ANDROID_HOME` / `ANDROID_SDK_ROOT`；
6. `PATH`。

设置路径失效时不会阻断自动探测。启动后执行 `adb version` 验证。

### 4.2 设备发现

- 每 4 秒后台执行 `adb devices -l`；
- 解析 `device / unauthorized / offline / no permissions`；
- 对在线设备读取 `getprop` 与 `wm size; wm density`（异步，避免阻塞列表）；
- 保留选中设备；设备丢失时暂停监听并提示；
- USB、`ip:port` 无线、`emulator-*` 分别标记。

### 4.3 截图

- 优先 `adb -s <serial> exec-out screencap -p`，二进制安全读取；
- 校验 PNG 签名与 IHDR 尺寸；
- 失败时回退 `shell screencap -p /sdcard/...` + `pull`，最后删除设备临时文件；
- 只由“截取屏幕”按钮触发，不持续采集。

### 4.4 点击

```text
input tap X Y; sleep 0.15; input tap X Y; ...
```

- 一条 `adb shell` 脚本，间隔在设备端执行；
- 坐标先按 `wm size` 校验（若已知）；
- 命令参数通过 `ProcessStartInfo.ArgumentList` 传递，不经过 cmd.exe 字符串拼接；
- 超时预算按 `count × (interval + 1.5s) + 8s` 计算；
- 停止监听会取消 token 并杀 adb 进程树。

### 4.5 无线

- Android 11+：`adb pair host:pairPort code` → `adb connect host:port`；
- 传统：USB 下 `adb tcpip port`，读取 `wlan0` IP，再 `adb connect ip:port`；
- 配对码只在内存/参数中短暂存在，日志显示 `******`；
- 无线设备断开用 `adb disconnect serial`；USB 不能软件拔线，界面提示拔线或重启 ADB。

### 4.6 局域网 mDNS 发现

“扫描局域网”同时使用两条路径，互为兜底：

1. `adb mdns services`：从 adb 的 mDNS 缓存列出 `_adb-tls-connect._tcp`、`_adb-tls-pairing._tcp` 端点；
2. 内置最小 mDNS 探测：绑定 5353、加入 `224.0.0.251`，查询两个服务类型，解析 PTR/SRV/TXT/A；
   - TXT 中提取 `given_name` / `name`、`serial`、`api`，例如：`V2408A`、`10AF5A06B400729`、`37.0`；
   - 将连接端口与配对端口按实例合并为 `LanDeviceCandidate`。

发现结果只代表“设备在广播无线调试”，**不代表已配对/已授权**。UI 提供：

- “连接”：对已配对设备直接 `adb connect`；
- “配对…”：用 mDNS 提供的 host/连接端口/配对端口预填 `WirelessDialog`，用户输入手机显示的配对码；
- 连接失败时明确提示未配对或网络错误。

mDNS 是可选增强：如果设备停止广播或防火墙拦截 5353，仍可通过 `adb mdns services` 或手动 IP 连接。

## 5. 配置模型

```text
AppConfig
 ├─ SchemaVersion
 ├─ ActiveProfileId
 ├─ Profiles: ObservableCollection<MappingProfile>
 │   ├─ Id / Name
 │   ├─ ReferenceWidth / ReferenceHeight
 │   ├─ LastDeviceSerial
 │   └─ Mappings: ObservableCollection<MappingItem>
 │       ├─ Id / Name
 │       ├─ VirtualKey
 │       ├─ X / Y
 │       ├─ Count / IntervalMs
 │       └─ Enabled
 └─ Settings
     ├─ AdbPath
     ├─ SuppressMappedKeys / IgnoreInjectedKeys / RawInputOnly
     ├─ MinimizeToTray / StartMinimized / KillAdbOnExit
     ├─ HotkeyToggle / HotkeyStop
     ├─ UseNativeHotkeyToast
     ├─ VerboseLogging
     ├─ MinTriggerIntervalMs
     └─ LastDeviceSerial
```

- 保存采用临时文件 + `File.Move(overwrite)`，并保留 `config.backup.json`；
- 配置损坏时备份为 `config.corrupt-时间戳.json`，尝试恢复备份，最后回退默认方案；
- 所有修改 450ms 防抖自动保存；退出/切换前强制保存；
- 导入将方案合并到当前配置，重名自动加后缀；导出为完整 JSON；
- `AppConfig.Normalize()` 修复空 ID/名称、越界次数/间隔、重复启用按键，保证 UI 不会读到非法状态。

## 6. 坐标与校准

- 截图尺寸就是 Android 当前显示像素尺寸（包含状态栏/导航栏），`input tap` 使用同一坐标系；
- 编辑器按“显示尺寸 / 截图尺寸”转换鼠标点击；
- 方案记录参考分辨率；当当前截图/设备分辨率不同，界面显示警告，并提供“按比例换算”；
- 切换设备会清除旧截图，避免误用；
- **横竖屏**：启动时读取 `dumpsys display` 的 `mCurrentDisplayRect`，使用当前方向的实际尺寸做边界检查；如果编辑截图与当前方向不一致，拒绝启动并提示重新截图；监听过程中每 4 秒检查一次，旋转后自动暂停；
- Android `input tap` 使用当前旋转方向的左上角坐标（实测横屏 `(2179, 598)` 命中目标），所以不需要手动交换 X/Y；此前的错误来自用 `wm size` 的自然方向宽度做越界检查。

旋转屏幕后应重新截图；程序不会自动旋转已保存的坐标。

## 7. UI 结构（React + Arco）

| React 页面/组件 | 作用 |
|---|---|
| 设备管理 | 设备列表、状态、详情、USB/无线连接、ADB 路径、扫描局域网 |
| 映射管理 | 方案选择/新建/重命名/复制/删除；映射行启用开关、编辑、删除；导入导出 |
| 坐标编辑 | 截图适应窗口/缩放、点击取点、十字线/标记、按键捕获、次数/间隔、保存 |
| 运行与日志 | 启动/暂停/停止、状态、触发统计、实时日志、日志目录 |
| 设置 | ADB 路径、钩子行为、最小间隔、详细日志、托盘/启动行为 |
| 局域网发现弹窗 | mDNS 候选、设备名/序列号/API、连接、配对 |

上表描述的是 WebView2 内的 React 页面/组件，**不是 WPF Page 类**。WPF 侧没有对应的 `DevicePage.xaml`、`MappingsPage.xaml`、`EditorPage.xaml`、`RunPage.xaml`、`SettingsPage.xaml`；不要再按这些旧类维护导航或页面状态。

UI 宿主：WPF `MainWindow` 只包含原生窗口、托盘和 `WebView2`；页面由 React 18 + Arco Design 渲染。`WebUiBridge` 通过 JSON 命令和状态快照连接两端；截图通过 `shot.local` 虚拟站点加载，不进入状态消息。主题由 `body[arco-theme]` + Arco CSS 变量切换，并同步 DWM 标题栏明暗。

## 8. 错误与可恢复性

| 场景 | 行为 |
|---|---|
| 未安装 adb | 设备页提示，设置页可指定路径；不崩溃 |
| 未授权/离线 | 设备列表状态、授权提示、重启 ADB 按钮 |
| 截图失败 | 回退路径；日志含 adb stderr；Toast 提示 |
| 点击失败 | 运行日志记录失败原因，继续监听 |
| 设备断开 | 自动暂停，提示，保留映射 |
| 钩子安装失败 | 自动使用 Raw Input；两者都失败才停止启动并提示 |
| 配置损坏 | 备份、恢复 backup、默认方案 |
| 端口/地址错误 | 无线对话框校验；`adb` 错误原样显示 |
| 应用退出 | 停止 runner/钩子，保存配置，释放托盘 |

## 9. 安全与隐私

- 无自建网络服务，不上传截图/按键/设备信息；
- WebView2 只加载本地 `app.local` 生产资源或显式 `RANKEYMAP_UI_URL` 开发地址；截图通过本地 `shot.local` 虚拟站点读取；
- 默认标准权限运行，需要时由用户主动选择“以管理员身份重启”；不 Root，不安装 APK；
- 配对码不写日志；
- 日志保存在本机 `%APPDATA%`；
- 只接受用户主动配置的 ADB 设备；请仅在授权设备上使用。

## 10. 已知设计取舍

1. 不使用 scrcpy：满足“无投屏依赖”，代价是无法获得其低延迟控制通道。
2. 不使用 minitouch/`sendevent`：避免额外二进制、Root 或设备适配成本；P2 可加。
3. 使用单工作线程：保证多键触发顺序稳定，代价是极端并发下吞吐有限（通常不是本工具瓶颈）。
4. 一次触发一条 shell：减少往返，但无法在中途精确暂停某一次点击；停止会取消整个命令。
5. 映射触发键只支持单键；全局“开始/暂停/停止”快捷键支持单键或键集合组合。长按手势、滑动、多点触控不在 P0/P1 范围。
6. mDNS 只做发现，不做自动配对；配对码必须由用户在手机上看取并输入。设备停止广播时，`adb mdns services` 缓存与手动 IP 连接仍是兜底。

## 11. 后续路线

- P2：可选的持久 `adb shell` 命令通道 / minitouch 探测；
- 多点触控、滑动、长按手势；
- 按应用/横竖屏自动切换方案；
- 每个映射独立的冷却时间/触发策略；
- Windows 开机自启（计划任务/启动项）；
- 更完整的 UI 自动化与无设备 CI。
