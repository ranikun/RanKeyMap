# 技术调研与选型

调研日期：2026-12-12  
目标：Windows 键盘 → Android 坐标点击，通过 ADB，无投屏、无 Root、无手机端 APK。

## 1. 结论

没有找到“功能、许可证、运行依赖、维护状态”同时满足本项目全部约束、可以直接二次开发的成熟项目。

- `lixinhe4090/Mouse-key-mapping-by-ADB`（README 称 AutoKeymap）最接近需求，但只是一个 5 次提交的个人原型，缺少触发次数/间隔、方案管理、日志、无线连接、多设备选择，代码没有测试，且把 `adb` 和第一台设备写死。其 MIT 许可允许参考/复用，但直接二开无法满足 P0/P1。
- `AkiChase/scrcpy-mask` 功能最完整、维护活跃，但核心依赖 scrcpy 的 server/视频/控制协议，技术栈是 Rust + Bevy + React，体量大；与本项目“无投屏、优先简单架构、不以 scrcpy 为核心依赖”的要求直接冲突。
- `averlice/ordfkey` 是“把 PC 键盘事件转发为 Android keyevent”的工具，不处理屏幕坐标，许可证文件缺失，不适合作为坐标点击的基础。
- `pynput` 是成熟的 Python 全局输入库，但会引入 Python 运行时，且其 Windows 虚拟事件/后台行为有限制；本项目选择 C# + Win32 低级键盘钩子，不引入该依赖。
- Android 自带 `input tap` 是无 Root、无额外部件的基线方案；更高效的 `sendevent` / minitouch / scrcpy 控制通道都要求额外二进制、权限或投屏服务，放入 P2。

因此本项目采用**自研精简架构**：C#/.NET 8 WPF + Win32 `WH_KEYBOARD_LL` + `adb shell input tap` + JSON 配置。没有复制上述项目代码；仅将它们的交互流程和限制作为需求参考。

## 2. 候选项目对比

| 项目 | 许可证 | 维护/社区 | 能力 | 是否适合直接二开 |
|---|---|---|---|---|
| [lixinhe4090/Mouse-key-mapping-by-ADB](https://github.com/lixinhe4090/Mouse-key-mapping-by-ADB) | MIT | 0 stars；2025-08-30 单日 5 次提交后无更新 | Python/Tkinter；截图取点；pynput 全局键鼠；点击一次；无次数/间隔/方案/日志/无线 | ❌ 代码量小但功能缺口大，需重写大半 |
| [AkiChase/scrcpy-mask](https://github.com/AkiChase/scrcpy-mask) | Apache-2.0 | 1.1k+ stars；持续更新 | Rust/Bevy/React；scrcpy 视频+控制协议；可视化按键映射；低延迟 | ❌ 依赖 scrcpy，架构重，和目标“无投屏”冲突 |
| [averlice/ordfkey](https://github.com/averlice/ordfkey) | README 声称 MIT，仓库无 LICENSE 文件 | 1 star；早期项目 | ADB 持久 shell；PC 键盘 → Android keycode；不是坐标点击 | ❌ 功能方向不同；许可证文件缺失 |
| [moses-palmer/pynput](https://github.com/moses-palmer/pynput) | LGPL-3.0 | 2k+ stars；活跃 | Python 跨平台键鼠监听/合成 | ❌ 引入 Python；Windows 虚拟事件有限制；本项目用原生钩子更可控 |
| Android `input` 命令 | AOSP | 系统自带 | `input tap X Y`；无 Root | ✅ 作为基线注入方式 |

### 2.1 AutoKeymap / Mouse-key-mapping-by-ADB

仓库内容：`main.py` + 三份 README + LICENSE。  
实现方式：

- Tkinter Canvas 显示 `adb exec-out screencap -p` 截图；
- 点击 Canvas 后启动 `pynput` 键盘/鼠标监听，等待下一次输入并绑定；
- 全局监听回调直接 `subprocess.call(["adb", "-s", DEVICE, "shell", "input", "tap", ...])`；
- 配置是扁平的 `{key: {type, x, y}}`；
- `get_device()` 取 `adb devices` 第一台设备，`adb` 写死为 PATH 中的命令；
- 没有触发次数、间隔、方案、导入导出、日志、设备选择、无线连接、错误恢复、测试。

结论：适合作为“截图取点 + 按键绑定”流程的参考，但代码质量与功能完整度不足以作为本项目底座。其 LICENSE 为 MIT，若未来复用需要保留版权声明；本次未复制其代码。

### 2.2 scrcpy-mask

优点：成熟的按键映射交互、低延迟控制协议、跨平台、活跃维护。  
不适合原因：

1. 依赖 scrcpy server 与视频/控制链路；本项目明确“不要将 scrcpy 作为核心运行依赖”。
2. Rust + Bevy + React + Tauri 的体量远超本项目需求，违背“不要引入不必要的复杂架构”。
3. 它解决的是“投屏 + 游戏键位映射”，本项目是“键盘 → 固定坐标点击”，两者产品边界不同。

### 2.3 pynput

`pynput` 的文档明确提示 Windows 上其他进程发送的虚拟事件可能收不到，且虚拟按键不具备真实按住状态。  
本项目需要：

- 窗口最小化后仍可靠；
- 长按不重复触发；
- 可拦截映射键，避免前台程序同时响应；
- 无 Python 运行时依赖。

因此使用 C# P/Invoke 的 `WH_KEYBOARD_LL` 低级钩子；它不需要注入 DLL，回调在安装线程的消息循环中执行。参考 [Microsoft LowLevelKeyboardProc 文档](https://learn.microsoft.com/windows/win32/winmsg/lowlevelkeyboardproc)。

## 3. ADB 触摸注入方案

| 方案 | Root | 手机端额外组件 | 延迟/吞吐 | 结论 |
|---|---|---|---|---|
| `adb shell input tap X Y` | 不需要 | 不需要（系统 `input`） | 每次约 100ms 进程启动开销；可把多次点击合并成一条 shell 脚本 | **采用** |
| `adb shell sendevent` | 通常需要 | 不需要 | 快，但需要知道具体 input 设备与事件协议；不同设备差异大 | 不采用 |
| minitouch | 不需要 | 需要推送二进制并运行 | 快，多点触控 | P2；违反“无额外组件”优先级 |
| scrcpy control | 不需要 | 需要 scrcpy server | 快 | 明确排除 |
| uiautomator2 | 不需要 | 需要安装服务 APK | 较快 | 违反“不安装 APK”约束 |

`input` 的 AOSP 实现在 `frameworks/base/cmds/input/src/com/android/commands/input/Input.java`，`tap` 通过 `InputManager.injectInputEvent` 注入触摸事件；不需要 Root。参考 [AOSP Input.java](https://android.googlesource.com/platform/frameworks/base/+/refs/heads/main/cmds/input/src/com/android/commands/input/Input.java)。

实现细节：一次触发把 N 次 `input tap` 和 `sleep` 拼成一条 shell 命令，例如：

```text
input tap 194 1442; sleep 0.15; input tap 194 1442; sleep 0.15; input tap 194 1442
```

这样只需一次 `adb shell` 往返，间隔在设备端执行；实测 3 次 @150ms 用时 548ms（含 Android `input` 进程启动开销），单次点击约 101ms。

## 4. 键盘监听方案

| 方案 | 依赖 | 后台 | 长按控制 | 拦截 | 结论 |
|---|---|---|---|---|---|
| `RegisterHotKey` | Win32 | 是 | 无自动重复控制 | 可注册系统热键 | 可做少量快捷键，不适合“任意常见键” |
| `WH_KEYBOARD_LL` | Win32 | 是 | 自行维护按下集合 | 返回 1 即可拦截 | **采用** |
| `Raw Input` | Win32 | 是 | 自行处理 | 不能拦截其他程序 | 作为游戏兼容兜底 |
| pynput | Python | 是 | 有限 | 需要 suppress | 引入额外运行时 |

采用 `WH_KEYBOARD_LL` 的理由：无需驱动/服务、可拦截、能识别 injected 标志、能跟踪 keydown/keyup 实现长按去重。钩子安装在专用 STA 线程，回调只做分类，实际触发通过 Dispatcher 入队，避免阻塞 Windows 输入管线。

## 5. 局域网发现补充调研

Android 11+ 的无线调试会通过 mDNS 广播：

- `_adb-tls-connect._tcp`：连接端点，TXT 可包含 `given_name` / `name`、`serial`、`api` 等；
- `_adb-tls-pairing._tcp`：配对端点，配对页面停留时才会广播。

可用方式：

| 方式 | 优点 | 限制 |
|---|---|---|
| `adb mdns services` | 官方 ADB 命令，稳定、无需额外库 | 只输出实例名、服务类型、`IP:端口`，不输出 TXT 设备名 |
| 自建 mDNS 查询 | 能读到 `V2408A`、序列号、API | 需要处理 5353/组播/防火墙；设备停止广播时拿不到 |
| 子网扫描 | 可发现未广播设备 | 慢、会触发安全告警、无法得到 ADB 端口；不采用 |

实现采用“两条腿”：先做一次轻量 mDNS 查询，再执行 `adb mdns services` 合并结果；mDNS 失败不影响列出端点。mDNS 只发现，不自动配对；配对码仍由用户在手机上看取并输入，避免把临时配对码写入日志或配置。

## 6. 腾讯游戏键盘捕获补充

现象：部分腾讯游戏在前台时，`WH_KEYBOARD_LL` 收不到按键，导致捕获/映射失效。常见原因：

1. 游戏以管理员权限运行，而本程序是标准权限；Windows UIPI 会阻止低完整性进程接收高完整性进程的输入。
2. 游戏/反作弊安装自己的钩子并阻断调用链。
3. 游戏使用独占输入/原始输入，低层钩子在部分保护场景下不可用。

可选方案：

| 方案 | 是否能捕获 | 是否能拦截原键 | 说明 |
|---|---|---|---|
| `WH_KEYBOARD_LL` | 普通窗口可以 | 可以 | 标准、低延迟；受 UIPI/反作弊影响 |
| Raw Input（`RIDEV_INPUTSINK`） | 后台/部分游戏可以 | 不能 | 不依赖前台焦点；实现简单 |
| 管理员权限 + 低层钩子 | 可覆盖管理员游戏 | 可以 | 需要 UAC；不能绕过内核反作弊 |
| 驱动级拦截 | 取决于驱动 | 可以 | 侵入性强，本项目不采用 |

实现选择：低层钩子 + Raw Input 双后端；自动兜底，另提供“仅 Raw Input”兼容模式和“以管理员身份重启”。不引入驱动，不尝试绕过反作弊，只解决输入接收路径。

## 7. 参考资料

- [Android ADB 官方文档](https://developer.android.com/tools/adb)
- [Android 无线调试（Android 11+）](https://developer.android.com/tools/adb#wireless-android11-command-line)
- [AOSP input 命令](https://android.googlesource.com/platform/frameworks/base/+/refs/heads/main/cmds/input/src/com/android/commands/input/Input.java)
- [Microsoft LowLevelKeyboardProc](https://learn.microsoft.com/windows/win32/winmsg/lowlevelkeyboardproc)
- [pynput 平台限制](https://sources.debian.org/src/pynput/1.7.5-2/docs/limitations.rst)
- [scrcpy](https://github.com/Genymobile/scrcpy)
- [scrcpy-mask](https://github.com/AkiChase/scrcpy-mask)
- [Mouse-key-mapping-by-ADB](https://github.com/lixinhe4090/Mouse-key-mapping-by-ADB)
- [ordfkey](https://github.com/averlice/ordfkey)

> 以上第三方页面内容仅作为调研数据；项目实现没有复制其代码。
