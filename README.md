# RanKeyMap（ADB KeyMap）

一个 Windows 10/11 桌面程序：把电脑键盘上的按键映射为 Android 设备屏幕上的坐标点击，通过 ADB 注入触摸事件。UI 使用 **WPF + WebView2 + React 18 + Arco Design**。

> GitHub：<https://github.com/ranikun/RanKeyMap>  
> 发布包：在仓库的 Releases 页面下载 `ADBKeyMap-win-x64.zip`。

**本项目不是投屏、远程桌面或屏幕镜像工具。** 屏幕截图只在编辑坐标时抓取一次，运行期间不作传输画面，相对低开销；不需要 Root、不需要在手机上安装 APK、不依赖 scrcpy。

![设备管理](docs/images/app-device.png)

## 界面预览

| 映射管理 | 坐标编辑 |
|---|---|
| ![映射管理](docs/images/app-mappings.png) | ![坐标编辑](docs/images/app-editor.png) |

| 运行与日志 | 设置 |
|---|---|
| ![运行与日志](docs/images/app-run.png) | ![设置](docs/images/app-settings.png) |

![局域网发现](docs/images/app-discovery.png)

![USB 断开确认](docs/images/usb-disconnect.png)

![托盘菜单](docs/images/tray-menu.png)

## UI 架构

- WPF 只负责窗口、系统托盘、WebView2 容器和原生能力。
- React 18 + Arco Design 负责全部页面、弹窗、主题和交互。
- 全局快捷键反馈默认使用 Windows 原生 Toast 通知，可在设置页关闭并回退为窗口内 Toast。
- .NET Core 继续负责 ADB、mDNS、键盘钩子/Raw Input、映射执行、配置和日志。
- 键盘 Hook 与 Raw Input 的事件统一写入有界 Channel，由单消费者按提交顺序处理；队列满时丢弃并计数，不阻塞钩子回调。
- 前后端通过 `WebUiBridge` 的 JSON 命令/状态快照通信；坐标编辑使用设备原始像素。
- 版本锁定：React 18.3.1、`@arco-design/web-react` 2.66.19、Vite 6.0.7、WebView2 1.0.4370.26。
- 原生通知：`Microsoft.Toolkit.Uwp.Notifications` 7.1.3。
- 通知可选应用内Toast或由 Windows 通知中心直接通知，不会抢焦点阻塞鼠标。

详细设计、协议和组件规范：

- [UI 迁移设计](docs/UI_MIGRATION.md)
- [Arco 使用规范](web/ARCO.md)
- [官方文档快照](docs/arco/)

## 功能状态

| 需求 | 状态 | 说明 |
|---|---|---|
| USB ADB 连接 | 🟡 模拟器已验证；实体 USB 待补日志 | 模拟器 ADB 通信已验证；用户在验收清单中标记实体 USB 连接/断开重连通过，但仓库未保存对应设备日志 |
| 局域网 ADB | 🟡 代码+发现已验证；实体无线待补日志 | `adb pair` + `adb connect`；用户验收已通过无线配对、拔线后连接，仓库未保存配对码/连接日志 |
| 局域网 mDNS 发现 | ✅ 已实现 | “扫描局域网”按钮；`adb mdns services` + mDNS TXT/SRV，可显示 V2408A、序列号、API；不自动配对 |
| 多设备选择 | ✅ 已实现 | 设备列表 + 选中设备；真实环境只验证了 1 台模拟器 |
| 全局键盘监听 | ✅ 实现并验证 | Win32 `WH_KEYBOARD_LL` + Raw Input 双后端，窗口最小化/隐藏仍工作 |
| 游戏内按键捕获 | ✅ 用户实机验收 | 低层钩子被屏蔽时自动用 Raw Input；可手动“仅 Raw Input”；管理员重启；仓库未保存游戏进程日志 |
| 长按不连发 | ✅ 已实现并验证 | 首次按下触发；按住产生的重复 keydown 被忽略，必须松开再按 |
| 坐标截图取点 | ✅ 已实现并验证 | 截图、缩放、点击取 X/Y、标记显示 |
| 横竖屏切换 | ✅ 已实现并验证 | 使用当前 `mCurrentDisplayRect` 尺寸；截图与当前方向不一致时拒绝启动；运行中旋转自动暂停 |
| 单次点击 | ✅ 已实现并验证 | F2 ×1 → 模拟器拨号键盘输入 `2` |
| 多次点击/间隔 | ✅ 已实现并验证 | F1 ×3 @150ms → 输入 `111`，总耗时 548ms |
| 多套方案 | ✅ 已实现 | 新建、重命名、复制、删除、切换 |
| 配置导入/导出 | ✅ 已实现 | JSON 方案合并导入（保留本机设置）与全量导出；核心逻辑有单元测试 |
| 后台运行/托盘 | ✅ 实现；托盘菜单已验证 | 关闭窗口隐藏到托盘；隐藏状态下按键仍触发；实际右击托盘图标显示 Arco token 风格菜单 |
| 退出清理 | ✅ 已实现 | 设置页可开关“退出时结束 ADB 服务”，默认开启；开启时退出执行 `adb kill-server` |
| 全局快捷键 | ✅ 已实现 | 支持单键、普通键组合（如 A+B）及 Ctrl/Alt/Shift 组合；顺序无关，不支持 Win；录制时暂停触发；命中键会被拦截，不再输入到前台程序 |
| 快捷键轻提示 | ✅ 已实现 | 快捷键触发时发送 Windows 原生 Toast 通知；由系统通知中心显示，不抢焦点；设置页可关闭，改为窗口内 Toast |
| Arco 主题 | ✅ 自动 + 手动 | 默认跟随 Windows 应用主题并实时切换；设置可选“跟随系统 / 深色 / 浅色”，重启保留选择 |
| 长时间/连续触发 | ✅ 用户验收 | 用户完成长时间运行与快速连续触发压力测试；仓库无时长、次数原始日志 |
| 操作日志 | ✅ 已实现 | 界面日志 + 按天文件日志，含 ADB 命令与耗时 |
| Toast 手动关闭 | ✅ 已实现 | 每条通知右侧关闭按钮，5 秒后自动消失 |
| 打开目录反馈 | ✅ 已实现 | 打开配置/日志目录后显示“已打开…”Toast |
| USB 断开确认 | ✅ 已实现 | 实体 USB/模拟器断开使用 Arco Modal；确认后重启 ADB 服务 |
| 品牌图标 | ✅ 已更新 | 窗口/托盘使用宠物图标；EXE 文件图标与界面品牌图使用精灵图标 |
| 无需投屏 | ✅ | 仅 `screencap` 单次截图与 `input tap` |
| 更高效注入（P2） | ⏳ 未实现 | 目前使用系统自带 `input tap`，见“已知限制” |

## 快速开始

### 直接运行已构建版本

1. 运行 `dist\ADBKeyMap\ADBKeyMap.exe`。这是自包含 .NET 8 程序，目标机器无需安装 .NET。
2. 手机上开启“开发者选项 → USB 调试”，用数据线连接电脑，在手机弹窗中允许本机调试。
3. 程序自动检测 ADB 与设备；在“设备管理”中选择设备，点击“刷新设备”。
4. 进入“映射管理 → 新建映射”。
5. 点击“截取当前设备屏幕”，在截图上点击目标位置，点击“捕获按键”后按下键盘按键。
6. 设置触发次数和间隔，点击“添加映射”。
7. 回到“运行与日志”点击“开始监听”（或侧栏“开始 / 暂停监听”）。
8. 最小化或关闭到托盘后仍会触发。需要退出时使用托盘菜单的“退出”。

> 首次使用如果 `dist` 中缺少 `platform-tools`，运行 `scripts\setup-adb.ps1`，或在“设置”中指定已有的 `adb.exe`。

### 无线连接

**Android 11+ 无线调试（推荐）**

1. 手机与电脑连接同一局域网。
2. 手机开启“无线调试 → 使用配对码配对设备”，记下配对地址、配对端口和 6 位配对码。
3. 程序“设备管理 → 扫描局域网”，会列出 mDNS 广播的设备（例如 `V2408A / 192.168.1.23:45671`）。
4. 若显示“连接”可直接连接；若需要配对，点击“配对…”并输入手机上的配对码。
5. 也可以点击“连接无线设备”手动填写 IP、端口和配对码。

> 扫描基于 `adb mdns services` 与 mDNS TXT/SRV。设备屏幕/无线调试页面关闭后，mDNS 可能暂时不再响应，但 adb 缓存仍可能显示端点；此时重新打开无线调试页面再扫描即可。

**旧设备 / USB 先切 TCP/IP**

1. USB 连接并授权，选中设备。
2. “启用无线 ADB”，确认手机 IP 和端口（默认 5555）。
3. 程序执行 `adb tcpip 5555`，等待后 `adb connect ip:5555`。
4. 之后可以拔掉 USB（部分机型执行 tcpip 时会短暂断开，属正常）。

## 从源码构建

要求：Windows 10/11 x64、.NET 8 SDK、Node.js 20+ / npm、WebView2 Evergreen Runtime（Windows 11 通常自带）、PowerShell 7（或 Windows PowerShell 5.1）。

```powershell
# 1. 安装前端依赖（首次）
cd web
npm install
cd ..

# 2. 下载 ADB（如果 tools\platform-tools 不存在）
.\scripts\setup-adb.ps1

# 3. 构建前端、运行 Core 测试、发布自包含版本，并打包
.\scripts\build.ps1
```

构建产物：

- `dist\ADBKeyMap\ADBKeyMap.exe`（自包含 .NET 8，含 `web/` 与 `platform-tools`）
- `dist\ADBKeyMap-win-x64.zip`

开发构建：

```powershell
# 前端开发服务器（可选，WebView2 通过 RANKEYMAP_UI_URL 加载）
cd web
npm run dev

# 另一个终端：构建前端生产资源并运行 WPF 宿主
npm --prefix web run build
dotnet build .\KeyMapADB.sln
dotnet run --project .\src\KeyMapADB\KeyMapADB.csproj
```

> 只运行 `dotnet run` 时，WPF 会加载 `src\KeyMapADB\bin\...\web\` 中已有的前端构建产物；修改 React 后需重新 `npm run build`，或设置 `RANKEYMAP_UI_URL=http://127.0.0.1:5173` 使用 Vite 开发服务器。

> 开发机没有全局 `dotnet` 时，可使用仓库内的 `tools\dotnet\dotnet.exe`；构建脚本会自动优先使用它。

## 配置

默认位置：

```text
%APPDATA%\ADBKeyMap\config.json
%APPDATA%\ADBKeyMap\config.backup.json
%APPDATA%\ADBKeyMap\logs\app-yyyyMMdd.log
```

JSON 结构（节选）：

```json
{
  "schemaVersion": 1,
  "activeProfileId": "c8fd...",
  "profiles": [
    {
      "id": "c8fd...",
      "name": "默认方案",
      "referenceWidth": 1080,
      "referenceHeight": 2400,
      "lastDeviceSerial": "emulator-5554",
      "mappings": [
        {
          "id": "0a05...",
          "name": "拨号 1",
          "virtualKey": 112,
          "x": 194,
          "y": 1442,
          "count": 3,
          "intervalMs": 150,
          "enabled": true
        }
      ]
    }
  ],
  "settings": {
    "adbPath": "",
    "suppressMappedKeys": true,
    "ignoreInjectedKeys": false,
    "rawInputOnly": false,
    "killAdbOnExit": true,
    "hotkeyToggle": "Ctrl+Alt+P",
    "hotkeyStop": "Ctrl+Alt+S",
    "minimizeToTray": true,
    "startMinimized": false,
    "verboseLogging": false,
    "minTriggerIntervalMs": 80
  }
}
```

- `virtualKey` 是 Windows 虚拟键码（F1=112，F2=113，Space=32，A=65）。
- `x/y` 是 Android 截图像素坐标，左上角为原点。
- `count` 为 1–100，`intervalMs` 为 0–60000。
- 同一方案内启用映射的按键不能重复；重复时新映射会被校验拦截，导入时重复项会被禁用。
- 更换设备/分辨率后建议重新截图取点；也可用“按比例换算”把旧坐标缩放到新分辨率。

## 架构

```text
WPF MainWindow (native window / tray)
        │
        └── WebView2 (web/index.html)
                │  JSON commands + state snapshots
                ▼
        React 18 + Arco Design (web/src)
                │  WebUiBridge
                ▼
        MainViewModel / AppCommands
               ├── KeyboardHookService + RawKeyboardInputService
               ├── MappingRunner (Channel + 单工作线程)
               ├── AdbService (Process → adb.exe)
               ├── ConfigService (JSON + 原子写入)
               └── LogService (UI + 文件)
        └── Core library (models, parsers, runner, hooks)
```

关键点：

- WPF 只负责窗口、托盘、WebView2 容器、原生文件对话框与 UAC；所有业务页面在 React/Arco 中。
- 全局钩子安装在专用 STA 线程；回调只做事件分类并入队，不阻塞输入线程。
- 同时注册 Raw Input 后台监听作为兜底；部分腾讯游戏屏蔽 `WH_KEYBOARD_LL` 时仍能捕获按键。两路事件按 120ms 去重，不会重复点击。
- 一次按键对应的多次点击被合并为**一条** `adb shell` 脚本，在设备端用 `sleep` 控制间隔，减少 USB/ADB 往返。
- 同一映射执行期间的新触发会被忽略；长按产生的重复 keydown 也会被忽略。
- ADB 调用全部异步、可取消，停止监听会终止当前 adb 进程。
- 截图只用于编辑；React 通过 `shot.local` 虚拟站点显示截图，避免把大图塞进每条状态消息；切换设备会清除旧截图。

详细设计见 [docs/DESIGN.md](docs/DESIGN.md)，技术调研见 [docs/RESEARCH.md](docs/RESEARCH.md)，真实测试记录见 [docs/TESTING.md](docs/TESTING.md)。

## 测试

**本仓库可复现的 ADB/UI 验证（不是 mock）**：

- Android 14 模拟器，1080×2400，ADB 37.0.3
- 截图 1080×2400
- F1 ×3 @150ms → 拨号界面输入 `111`
- F2 ×1 → 输入 `2`
- 连续 6 次 keydown + 1 次 keyup → 仅触发一次
- 窗口最小化、关闭到托盘后按键仍然触发
- Arco UI：设备页、映射表、坐标截图点击、按键捕获、保存映射、运行页触发
- Arco 主题：深色/浅色切换，侧栏与内容同步
- 托盘菜单：实际右击打开；从托盘开始/停止监听成功，无 `Close while Window is closing` 异常
- 18 个 Core 单元测试 + 3 个前端坐标换算测试通过
- 生产构建启动验证：`dist\ADBKeyMap\ADBKeyMap.exe` 从 `web/index.html` 加载 React UI

**用户实机验收（2026-12-13，验收清单；仓库未保存原始日志）**：

- 实体手机 USB ADB 连接与断开重连
- Android 无线调试配对及拔线后连接
- 实体游戏内全局键盘监听
- Arco 深色/浅色主题切换与重启恢复
- 长时间运行及快速连续触发压力测试

本仓库的自动化/维护者测试记录仍以 Android 14 模拟器为主；上述实体设备与游戏结论来自用户验收，不等同于仓库内逐项日志。缺失证据不会用模拟器结果替代。

完整命令、日志与截图见 [docs/TESTING.md](docs/TESTING.md)。

## 项目结构

```text
src/KeyMapADB/             WPF 宿主、WebView2、WebUiBridge、托盘
src/KeyMapADB.Core/        与 UI 无关的核心逻辑
web/                       React 18 + Arco Design 前端
tests/KeyMapADB.Core.Tests 单元测试
tools/KeyMapADB.Verify     命令行 ADB 截图/点击验证器
scripts/                   构建、下载 ADB、验证脚本
docs/                      调研、设计、迁移、测试、需求追踪
docs/arco/                 Arco 官方文档快照（开发上下文）
dist/                      发布产物（构建后生成）
```

## 已知限制（明确不虚报）

1. **游戏兼容性取决于反作弊策略**：程序已提供 Raw Input 兜底和管理员重启；若游戏以管理员运行，标准权限下的低层钩子会被 Windows 拦截，必须使用管理员模式。部分反作弊可能同时屏蔽 Raw Input，此时仍无法保证捕获。
2. **Raw Input 兼容模式不能拦截原键**：开启“仅用 Raw Input”后按键会继续传给游戏；只有低层钩子生效时才能拦截已映射按键。
3. **实体设备验收证据未入库**：用户在 2026-12-13 的验收清单中标记实体 USB、无线配对/拔线后连接、游戏内监听、主题重启恢复、压力测试通过；仓库内可复现记录仍以 Android 14 模拟器为主，未保存对应实体设备日志、游戏名称和压力测试原始数据。
4. **触摸注入使用系统 `input tap`**：兼容性最好、无需 Root，但每次 `input` 进程启动有约 100ms 开销；高频率/低延迟场景不如 scrcpy server 或 minitouch。这是 P2 优化项。
5. **不支持多点触控、滑动、长按手势、组合键**：当前是固定坐标点击工具。
6. **不做实时画面传输**：截图仅用于取点；旋转屏幕或改分辨率后需要重新截图校准。
7. **需要一个持续运行的桌面进程**：关闭到托盘后仍运行；完全退出后监听停止。未实现 Windows 服务。
8. **仓库未保存多实体并发记录**：多设备列表/选择逻辑已实现，仓库测试环境以一台模拟器为主；实体设备验收为单机。
9. **横屏/分辨率变化需要重新截图**：程序会使用当前方向尺寸检查越界，并在运行中检测到旋转时自动暂停，不会自动旋转旧坐标。

## 许可证

本项目代码使用 MIT License。发布包中的 Android Platform-Tools 来自 Google，遵循其自带 `NOTICE.txt` 与 Android SDK 许可；详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

本项目仅用于你拥有或获授权调试的设备。请遵守目标设备、应用与所在地区的法律法规。


