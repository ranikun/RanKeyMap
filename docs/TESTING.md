# 测试记录

测试日期：2026-12-12（本仓库自动化/维护者记录）；2026-12-13 用户实机验收  
测试机器：Windows 11 build 26300，x64  
应用：RanKeyMap 2.1.2（.NET 8 + WebView2 + React/Arco，自包含）
Android：Google APIs x86_64 模拟器，Android 14（API 34），1080×2400  
ADB：37.0.3（platform-tools），协议 41

> **证据边界**：本仓库可复现的 ADB/UI 自动化记录以 Android 14 模拟器为主；没有用模拟数据或伪造的 ADB 输出。  
> **用户实机验收（2026-12-13）**：实体手机 USB 连接/断开重连、Android 无线调试配对及拔线后连接、实体游戏内键盘监听、Arco 主题重启恢复、长时间/快速连续触发压力测试均标记通过；仓库未保存对应的实体设备日志、游戏名称和压力测试原始数据。两者不能互相替代。  
> 实体 V2408A 的 mDNS 发现/TXT 记录见第 14 节；仓库记录中配对码未索取，因此当时未完成 `adb connect`，后续无线连接由用户在实机验收中完成。

## 界面截图

| 设备管理 | 映射管理 |
|---|---|
| ![设备管理](images/app-device.png) | ![映射管理](images/app-mappings.png) |

| 坐标编辑 | 运行与日志 |
|---|---|
| ![坐标编辑](images/app-editor.png) | ![运行与日志](images/app-run.png) |

![设置](images/app-settings.png)

## 1. 单元测试

命令：

```powershell
dotnet test .\tests\KeyMapADB.Core.Tests\KeyMapADB.Core.Tests.csproj
```

结果：

```text
已通过! - 失败:     0，通过:    18，已跳过:     0，总计:    18
```

覆盖：

- `adb devices -l` 的 USB / 未授权 / 无线 / 模拟器解析；
- `no permissions` 状态；
- `wm size` 的 Physical/Override 选择；
- `wlan0` IP 提取（避免取到默认网关）；
- `input tap` 脚本生成与参数校验；
- 键名/可绑定键；
- 配置往返、`activeProfile` 别名不落盘、重复键禁用、导入合并；
- PNG 签名与尺寸读取。

## 2. ADB 连接与截图

```text
$ adb devices -l
List of devices attached
emulator-5554          device product:sdk_gphone64_x86_64 model:sdk_gphone64_x86_64 device:emu64xa transport_id:1
```

设备详情：

```text
model: sdk_gphone64_x86_64
Android: 14
Physical size: 1080x2400
```

截图：

```text
已截取屏幕：1080×2400（84 KB）
```

证据：[verify-screenshot.png](evidence/verify-screenshot.png)

## 3. 坐标取点

在“坐标编辑”页面：

1. 点击“截取当前设备屏幕”；
2. 在截图上点击拨号键盘“1”的中心；
3. 程序得到 `X=194, Y=1442`（原始坐标，非显示缩放坐标）；
4. 在编辑器中可见十字线和坐标标签。

这验证了“显示尺寸 → Android 像素坐标”的换算。

## 4. 单次点击（P0）

配置：

```text
键盘：F2 (VK 113)
坐标：545, 1442（拨号键盘“2”）
次数：1
间隔：0 ms
```

执行：在应用窗口前台按下 F2（通过 Windows `SendKeys` 注入按键，`IgnoreInjectedKeys=false`，钩子路径与物理键盘一致）。

日志：

```text
[信息] 触发 拨号 2（F2）→ (545, 1442) ×1
[成功] 拨号 2 完成，用时 101 ms。
```

设备验证：`uiautomator dump` 读取拨号输入框：

```text
digits=[2]
```

证据：[e2e-single.png](evidence/e2e-single.png)

## 5. 多次点击与间隔（P0）

配置：

```text
键盘：F1 (VK 112)
坐标：194, 1442（拨号键盘“1”）
次数：3
间隔：150 ms
```

日志：

```text
[信息] 触发 拨号 1（F1）→ (194, 1442) ×3，间隔 150 ms
[成功] 拨号 1 完成，用时 548 ms。
```

设备验证：

```text
digits=[111]
```

证据：[e2e-after-f1.png](evidence/e2e-after-f1.png)

说明：3 次点击总耗时约 548ms，包含 Android `input` 进程启动开销；间隔在设备端 `sleep` 执行，不是 Windows 端忙等。

## 6. 长按不重复触发（P0）

模拟按住 F1：连续发送 6 次 keydown（每次间隔 60ms），300ms 后发送一次 keyup。

结果日志只有 **1 条**触发记录，设备输入框：

```text
digits=[111]
```

如果长按重复触发，应该是 6×3=18 次输入。实际只有 3 次，说明 `_keysDown` 去重生效。

证据：[e2e-longpress.xml](evidence/e2e-longpress.xml)

## 7. 窗口最小化/后台（P0）

1. 监听运行中，通过 UI Automation 将主窗口最小化；
2. 发送 F1；
3. 恢复窗口并检查日志/设备。

日志：

```text
[信息] 触发 拨号 1（F1）→ (194, 1442) ×3，间隔 150 ms
[成功] 拨号 1 完成，用时 565 ms。
```

设备：

```text
digits=[111]
```

证据：[e2e-background.xml](evidence/e2e-background.xml)

## 8. 关闭到托盘（P1/P0 后台）

1. 监听运行中点击窗口关闭按钮；
2. 进程仍存活，`MainWindowHandle` 变为 0（窗口隐藏）；
3. 发送 F2；
4. 日志出现触发，设备输入框变为 `2`。

日志：

```text
[信息] 触发 拨号 2（F2）→ (545, 1442) ×1
[成功] 拨号 2 完成，用时 103 ms。
```

证据：[e2e-tray.xml](evidence/e2e-tray.xml)

窗口通过 Win32 `ShowWindow` 重新显示；生产环境使用托盘双击恢复。

## 9. 暂停 / 继续 / 停止（运行控制）

- 点击“暂停”：日志记录 `监听已暂停，不再触发新的点击。`；此时发送 F2，设备输入框保持原值。
- 点击“继续监听”：状态恢复；发送 F2 后日志出现触发，设备输入框变为 `2`。
- 点击“停止”：日志记录 `监听已停止。`；再发送 F2 不再触发。

证据：[final-pause-resume.xml](evidence/final-pause-resume.xml)

## 10. 命令行 ADB 验证器

```powershell
dotnet run --project .\tools\KeyMapADB.Verify -- \
  --adb .\tools\platform-tools\adb.exe \
  --serial emulator-5554 \
  --screenshot .\artifacts\evidence\verify-screenshot.png \
  --x 545 --y 1442 --count 1 --interval 0
```

输出（节选）：

```json
{
  "serial": "emulator-5554",
  "model": "sdk_gphone64_x86_64",
  "android": "14",
  "screen": { "width": 1080, "height": 2400 },
  "screenshot": { "bytes": 85561 }
}
TAP OK (545,1442) ×1 interval=0ms in 103ms
```

## 11. 配置持久化

- 新建方案、重命名方案后，`%APPDATA%\ADBKeyMap\config.json` 立即更新；
- 退出应用后重新启动，方案、映射、设置恢复；
- `config.backup.json` 在每次保存前生成；
- `activeProfile` 计算属性不会重复写入 JSON（单元测试断言）。

**导出/导入 UI 验证**

- 点击“导出配置”，在系统保存对话框中写入 `artifacts\export-test.json`；
- 文件 1352 bytes，包含 2 个方案和 2 条映射；
- 点击“导入配置”选择同一文件，合并结果为 4 个方案：
  `默认方案 / 游戏方案 / 默认方案 (2) / 游戏方案 (2)`，证明重名自动加后缀且映射完整复制。
- 测试后已恢复原配置文件，避免影响交付环境。

证据：[export-test.json](evidence/export-test.json)。

## 12. 未完成的验证（明确）

| 项 | 原因 | 代码状态 |
|---|---|---|
| 实体 Android 手机 USB | 仓库未执行实体 USB 步骤 | 用户验收已通过；待补设备型号、`adb devices` 与断开/重连日志 |
| 真实局域网无线调试 | 仓库仅验证发现/TXT；配对码未保存 | 用户验收已通过配对、拔线后连接；待补无线端点与连接日志 |
| 腾讯游戏前台捕获 | 仓库未安装/未在游戏进程内测试 | 用户验收已通过；待补游戏名称、权限模式与日志 |
| Arco WebView2 UI | 核心路径已联调 | 用户验收主题切换+重启恢复；托盘菜单已改 Arco 风格，待用户复验 |
| 多实体设备同时连接 | 仓库以一台模拟器为主 | 用户验收为单实体；未验证多实体并发 |
| 未授权/离线设备 | 无法在不破坏当前模拟器的前提下构造 | 解析与 UI 状态已实现，单元测试覆盖 parser |
| 高 DPI 缩放 | 测试机 100% | WPF PerMonitorV2 + WebView2；未在 125%/150% 下截图验证 |
| 长时间/快速触发压力测试 | 仓库未记录时长与次数 | 用户验收已通过；待补原始日志 |
| 导入/导出文件对话框 | 自动化工具有限 | ConfigService 导入/导出核心逻辑有单元测试；UI 按钮已接线 |
| `sendevent`/minitouch | P2，未实现 | 明确不在当前版本 |

## 13. 发布包最终冒烟

使用 `dist\ADBKeyMap\ADBKeyMap.exe`（自包含发布版）重新启动，连接模拟器，选择“默认方案”，开始监听并发送 F2：

```text
[成功] 监听已启动，目标设备 emulator-5554。
[信息] 触发 拨号 2（F2）→ (545, 1442) ×1
[成功] 拨号 2 完成，用时 102 ms。
digits=[2]
```

同时验证了最大化/还原按钮、托盘后台逻辑和 ADB 内置路径。

证据：[final-dist-smoke.xml](evidence/final-dist-smoke.xml)

## 14. 局域网 mDNS 发现（Android 16 / V2408A）

测试网络：电脑 `192.168.1.22/24`，手机在 `192.168.1.23`。  
手机：vivo V2408A，Android 16（mDNS TXT `api=37.0`）。

`adb mdns services` 输出：

```text
adb-10AF5A06B400729-oTMWnH  _adb-tls-connect._tcp  192.168.1.23:45671
adb-10AF5A06B400729-oTMWnH  _adb-tls-pairing._tcp  192.168.1.23:34235
```

原始 mDNS TXT/SRV 解析结果：

```text
instance: adb-10AF5A06B400729-oTMWnH
given_name: V2408A
serial:     10AF5A06B400729
api:        37.0
connect:    192.168.1.23:45671
pairing:    192.168.1.23:34235
```

应用“扫描局域网”日志：

```text
[mDNS 发现 2 个无线调试候选设备。]
[局域网发现：adb-10AF5A06B400729-oTMWnH、V2408A]
```

其中 `V2408A` 这一条来自本地 mDNS 测试广播服务（用于验证 TXT 名称展示）；真实手机条目在本次扫描时只显示了实例名，因为手机停止响应新的 mDNS TXT 查询，只保留了 adb 缓存端点。  
截图：[lan-dialog-named.png](evidence/lan-dialog-named.png)

直接连接测试：

```text
adb connect 192.168.1.23:45671
failed to connect to 192.168.1.23:45671
```

原因：本仓库记录中该电脑尚未与手机完成 ADB 配对，`adb connect` 被拒绝；配对码由手机无线调试页面生成，未在仓库自动化流程中索取。应用已提供“配对…”预填 host/连接端口/配对端口，由用户在界面中输入配对码完成配对。  
**仓库结论：发现功能已验证；V2408A 的配对/连接当时未完成。** 用户在 2026-12-13 实机验收中完成了无线配对、拔线后连接与游戏监听，但仓库没有保存该次连接日志；详见顶部的证据边界。

补充验证：

- 18 个单元测试包含 `adb mdns services` 解析，以及用真实 mDNS TXT 结构（V2408A/序列号/API）构造的 DNS 报文解析；
- 本地 mDNS 测试广播服务可以显示为 `V2408A`，验证了 TXT 名称展示路径；
- 设备停止广播后，`adb mdns services` 缓存仍能列出端点，但不会提供 TXT 名称；重新打开手机无线调试页面后恢复。

## 15. 横屏坐标修复

问题：设备进入横屏后，截图是 `3168×1440`（以 V2408A 为例），但启动监听时用的是 `wm size` 的自然方向尺寸 `1440×3168`，导致 `x > 1440` 被错误拒绝，日志出现：

```text
拨号 1 执行失败：X=1600 超出屏幕宽度 1440。
```

修复：

- 启动监听时通过 `dumpsys display` 的 `mCurrentDisplayRect` 读取**当前旋转方向**的显示尺寸；
- 若当前尺寸与编辑截图尺寸不一致，拒绝启动并提示重新截图（防止旧方向坐标误点）；
- 监听过程中每 4 秒检测一次尺寸变化，旋转屏幕后自动暂停；
- 截图尺寸会同步到设备信息，设备页显示当前横屏/竖屏尺寸。

验证（Android 14 模拟器，横屏 2400×1080）：

```text
已保存映射“横屏测试”：F3 → (2179, 598) ×1
开始监听：emulator-5554
触发 横屏测试（F3）→ (2179, 598) ×1
横屏测试 完成，用时 108 ms。
digits=[9]
```

这条映射的 X=2179 > 1440，修复前会被判为越界；修复后成功点击横屏坐标。

运行中旋转屏幕：

```text
检测到屏幕尺寸变化：2400×1080 → 1080×2400，已暂停监听。
```

随后再按 F3 不再触发，证明自动暂停生效。

证据：

- [landscape-test-log.txt](evidence/landscape-test-log.txt)
- [landscape-e2e.xml](evidence/landscape-e2e.xml)
- [landscape-emulator.png](evidence/landscape-emulator.png)

说明：横屏下 Android `input tap` 使用当前的左上角坐标（实测 (2179, 598) 命中数字 9），不是把坐标轴固定在自然方向；问题确实出在越界检查，而不是 tap 坐标轴倒转。

## 16. 游戏兼容：Raw Input 双后端

问题：部分腾讯游戏在前台时 `WH_KEYBOARD_LL` 收不到按键；如果游戏以管理员权限运行，标准权限进程还会被 UIPI 拦截。

实现并验证：

1. **Raw Input 监听**：独立 STA 线程注册 `RIDEV_INPUTSINK` 消息窗口。
   - 验证程序输出：
     ```text
     RAW DOWN vk=114 name=F3 scan=0 repeat=False
     RAW UP   vk=114 name=F3
     ```
2. **Raw Input 兼容模式**：设置 `RawInputOnly=true` 后启动监听，低层钩子不参与触发。
   - 日志：
     ```text
     已启用 Raw Input 兼容模式，低层键盘钩子不参与触发。
     触发 技能1（End）→ (559, 429) ×1
     技能1 完成，用时 137 ms。
     ```
3. **Raw Input 捕获按键**：
   ```text
   等待按键输入…（Esc 取消，钩子：关，Raw Input：开）
   已捕获按键：F4
   ```
4. **双后端去重**：正常模式同时启动低层钩子 + Raw Input，按一次 End 只触发一次，日志无重复点击。
5. **管理员重启**：设置页已显示“标准权限”和“以管理员身份重启”入口；自动化环境无法确认 UAC 弹窗，因此未执行真实提权重启。

**未验证**：没有在真实腾讯游戏进程内测试。Raw Input 能绕过“屏蔽低层钩子”的一部分场景，但不能保证绕过所有反作弊；管理员模式只解决 UIPI/权限问题。需要你实际进入游戏验证。

证据：[raw-input-test.txt](evidence/raw-input-test.txt)  
截图：[settings-game-compat.png](evidence/settings-game-compat.png)

## 17. Arco WebView2 UI 联调

2026-12-13，Windows 11 + Android 14 模拟器 1080×2400。

已验证：

1. `scripts/build.ps1`：`npm run build`（tsc + Vite）→ `npm test`（3 个坐标换算测试）→ .NET 构建 → 18 个 Core 测试 → 自包含发布；`dist/ADBKeyMap/web/` 包含 `index.html` 与 assets。
2. WPF 启动 WebView2，虚拟站点 `https://app.local/index.html` 加载 React/Arco；页面标题、侧栏、设备页、映射表、编辑页、运行页、设置页正常。
3. 设备页检测 `emulator-5554`，显示 Android 14、1080×2400、ADB 1.0.41。
4. 坐标编辑：
   - `screenshot.capture` → 1080×2400 / 82 KB；
   - 截图通过 `https://shot.local/screenshot-{version}.png` 显示；
   - 点击截图像素位置后，X/Y 输入得到 `289 / 1818`（按显示尺寸换算到原始像素）；
   - 捕获 F6 成功；
   - 保存映射：`F6 → (289,1818) ×1，间隔 100 ms`。
5. 运行页：开始监听 → 按 F6 → `映射 5 完成，用时 186 ms`，日志/触发计数同步。
6. 主题：默认“跟随系统”；通过 WebView2 `prefers-color-scheme` 监听 Windows 亮/暗模式。实测将 `AppsUseLightTheme` 从 0 改为 1 并广播 `ImmersiveColorSet` 后，界面从深色自动切到浅色；恢复为 0 后切回深色。设置页提供“跟随系统 / 深色 / 浅色”，选择会持久化。
7. 无线连接 Modal：字段、首次配对开关、配对码输入正常渲染。
8. 托盘：已移除 WinForms `ContextMenuStrip`，改为 Arco token 风格的 WPF 原生托盘菜单（系统通知区不能承载 DOM，因此这是 shell 级适配）；实际右击托盘图标已验证，深色截图见 `docs/images/tray-menu.png`，浅色记录见 `docs/evidence/tray-menu-light.png`。实际点击“开始监听”“停止监听”均成功，且不再出现 `Close while Window is closing` 异常。根因是菜单按钮已调用 `Close()` 后，`Deactivated` 又触发一次关闭；现在用 `_closing` 守卫并捕获关闭期间的 `InvalidOperationException`。
9. 跨页导航与 `mapping.ensureEditor`：直接点“坐标编辑”会生成新的空映射草稿，不再出现空表单。
10. Toast：Arco `Message` 使用自定义内容，图标、文字和关闭按钮同一行；容器圆角 8px。实际触发“ADB 已就绪”后点击关闭按钮，消息立即消失。
11. 图标：窗口/托盘使用 `app.ico`（600×600 宠物图多尺寸）；EXE 文件图标使用 `exe.ico`（精灵图居中透明方图）；侧栏、启动层、托盘菜单品牌图使用精灵图标。
12. 断开确认：实体 USB/模拟器点击“断开”打开 Arco Modal，标题/说明/“重启 ADB”按钮均为 React/Arco；无线设备直接执行 `adb disconnect`。截图：[usb-disconnect.png](images/usb-disconnect.png)。
13. 目录反馈：设置页点击“打开配置目录”后弹出“已打开配置目录。”Toast；日志目录同样处理。
14. 截图复用回归：启动时清除旧的 `%APPDATA%\ADBKeyMap\shots\screenshot-*.png`；每次成功截图使用 `screenshot-{version}-{ticks}.png` 唯一文件名，并强制覆盖写入；重启后截图文件名与内容均变化，不再使用上次会话的旧图。
15. 退出清理：设置页提供“退出时结束 ADB 服务”开关（默认开启，带 info Tooltip）。从托盘菜单点击“退出 RanKeyMap”后，开启时 `ADBKeyMap.exe` 与 `adb.exe` 均为 0；关闭时应用退出但 adb server 保留。实现为退出时先 `adb kill-server`，再按配置的 adb 路径兜底结束残留 server 进程。
16. 全局快捷键：设置页录制 `Ctrl+Alt+P`（开始/暂停）和 `Ctrl+Alt+S`（停止）；实际发送两种修饰键顺序均触发。另支持单键（F8）和普通键组合（A+B），支持窗口隐藏时触发；Win 或含 Win 的组合被拒绝。录制快捷键期间全局匹配暂停，避免边改边触发。
17. 快捷键录制：`A+B` 需要按住 A 再按 B，松开全部按键后提交；`Ctrl+Alt+P` 与 `Alt+Ctrl+P` 规范化保存为同一组合。
18. 快捷键原生通知：快捷键状态反馈改为 Windows 原生 Toast 通知，不再使用页面内 Arco Toast，也不启动独立窗口；通知由 Windows 通知中心承载，不抢焦点。设置页提供“使用 Windows 原生通知”开关（默认开启，配置项 `useNativeHotkeyToast`）；关闭后快捷键反馈回退为窗口内 Arco Toast，不再调用 Windows 通知 API。
19. 键盘事件顺序：Hook 与 Raw Input 不再逐事件投递 ThreadPool，而是写入同一个有界 `OrderedKeyboardEventDispatcher` Channel，由单消费者按提交顺序分发；生产端只使用 `TryWrite`，队列满时丢弃并记录丢弃数量。新增单元测试验证 100 个混合来源事件按顺序到达。
20. 快捷键结果隔离：快捷键动作返回独立的 `HotkeyResult`，不再通过 `SuppressInAppToast`、`ToastMessage` 等全局状态传递结果；MainWindow 用信号量串行化快捷键动作，每个动作只发送自己的通知内容。

未回归：托盘关闭/重开、导入/导出文件选择、扫描局域网 Modal 的真实设备交互、高 DPI 多显示器、真实腾讯游戏。

## 18. 复现测试
```powershell
# 构建
.\scripts\build.ps1

# 单元测试
dotnet test .\tests\KeyMapADB.Core.Tests\KeyMapADB.Core.Tests.csproj

# 真实设备（替换 serial / 坐标）
dotnet run --project .\tools\KeyMapADB.Verify -- \
  --adb .\tools\platform-tools\adb.exe \
  --serial <serial> \
  --x 500 --y 1500 --count 3 --interval 150

# 应用
.\dist\ADBKeyMap\ADBKeyMap.exe
```



