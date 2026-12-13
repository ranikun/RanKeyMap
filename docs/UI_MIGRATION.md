# RanKeyMap UI 迁移：WPF → WebView2 + React + Arco Design

## 1. 技术路线结论

采用 **WPF + WebView2 + React 18 + Arco Design React**，而不是把 Arco 当作 WPF 控件使用。

```text
RanKeyMap.exe (WPF)
├── WebView2 浏览器容器（唯一 UI 宿主）
├── MainViewModel / 现有 .NET 服务
│   ├── AdbService / mDNS
│   ├── KeyboardHookService + RawKeyboardInputService
│   ├── MappingRunner
│   ├── ConfigService / LogService
│   └── TrayService / ElevationService
└── WebUiBridge（JSON 命令 + 状态快照）
        ↕ postMessage / WebMessageReceived
React 18 + Arco Design（web/）
├── Layout / Menu / 页面
├── 设备管理 / 映射管理 / 坐标编辑 / 运行日志 / 设置
└── 只负责渲染和交互
```

**不引入**：Ant Design、Element Plus、其他组件库、后台权限/用户/统计模块、Arco Pro 的完整后台脚手架。

### 为什么不是“WPF 原生 Arco 控件”

Arco Design 是 Web 组件库，没有官方 WPF 版本。可行路线只有 WebView2（或完全重写为 Web 应用），后者会丢失 WPF 的原生托盘、键盘钩子、ADB 进程管理等能力。因此保留 .NET 业务层，替换 UI 宿主。

### 备选方案与取舍

| 方案 | 结论 |
|---|---|
| WPF 原生控件继续维护 | 放弃，无法获得 Arco 视觉/组件体系 |
| WPF + WebView2 + React + Arco | **采用**；业务层复用，UI 独立发布 |
| 改成纯 Web 应用 + 本地服务 | 可实现但需要额外本地 HTTP/鉴权/托盘方案，发布与安全面更大 |
| Electron/Tauri 重写 | 会重写 ADB、键盘钩子、托盘和配置，不符合“保留技术积累” |

### Arco Pro 参考结论

已查看 [arco-design-pro](https://github.com/arco-design/arco-design-pro) 的 Vite 版本布局（`Layout.Sider`、`Menu`、顶部 Navbar、暗色主题切换、页面内容区组织），并参考其组件使用方式。

**采用**：侧边栏 + 顶部工具栏 + 内容区、Arco 主题变量、页面级组件拆分。

**不采用**：React Router 后台路由、Redux 用户/权限 store、登录/权限/统计页面、Pro 的完整脚手架。RanKeyMap 是单窗口桌面工具，页面切换由 React 本地状态控制，不需要后台业务模块。

## 2. 版本锁定

| 依赖 | 版本 | 说明 |
|---|---|---|
| .NET | 8.0（net8.0-windows） | 现有 Core/服务不升级 |
| Microsoft.Web.WebView2 | 1.0.4370.26 | NuGet；运行时至少 4370 |
| React / ReactDOM | 18.3.1 | Arco 2.66 支持；未使用 React 19 adapter |
| @arco-design/web-react | 2.66.19 | 官方 React 组件库 |
| Vite | 6.0.7 | 生产构建 |
| TypeScript | 5.7.2 | 类型检查 |
| @vitejs/plugin-react | 4.3.4 | Vite React 插件 |

`web/package-lock.json` 记录实际安装树；升级 Arco 前必须重新核对官方 API。

## 3. 前端工程

```text
web/
├── package.json / package-lock.json
├── vite.config.ts
├── index.html
├── src/
│   ├── main.tsx          Arco CSS、ConfigProvider、主题
│   ├── App.tsx           外壳、菜单、页面切换、主题/Toast
│   ├── api/bridge.ts     WebView2 消息协议和 Promise 包装
│   ├── api/types.ts      与 C# 状态快照对应的类型
│   ├── pages/            设备/映射/编辑/运行/设置
│   ├── utils/run.ts      命令错误提示
│   └── styles/global.css 布局与主题变量（最小覆盖）
└── dist/                 生产构建（由 build.ps1 生成，不入库）
```

开发：

```powershell
cd web
npm install
npm run dev
# 另一个终端：
$env:RANKEYMAP_UI_URL='http://127.0.0.1:5173'
dotnet run --project src\KeyMapADB\KeyMapADB.csproj
```

生产：`npm run build`，WPF 通过 `SetVirtualHostNameToFolderMapping("app.local", ...)` 加载 `web/index.html`。

## 4. 前后端协议

所有消息为 JSON。React 发送：

```json
{ "type": "command", "id": "abc", "command": "device.refresh", "payload": {} }
```

WPF 返回：

```json
{ "type": "response", "id": "abc", "ok": true, "data": true }
```

WPF 主动推送完整状态快照：

```json
{ "type": "state", "state": { "devices": [], "profiles": [], "logs": [], "editor": {} } }
```

- `WebUiBridge` 在 UI 线程处理命令，命令可 `await` ADB/截图/监听。
- 状态变化 90ms 防抖；日志最多推送 300 条。
- React 对所有命令使用 45s 超时（按键捕获 30s），错误通过 Arco `Message` 展示。
- 截图不放进每次状态快照；React 通过 `screenshot.get` 单独获取 `data:image/png;base64,...`，避免每次输入都传大图。

### 命令表

| 域 | 命令 |
|---|---|
| 应用 | `app.getState`、`app.restartAdmin`、`app.openConfig` |
| 设备 | `device.refresh`、`device.select`、`device.scanLan`、`device.connectLan`、`device.connectWireless`、`device.enableTcpip`、`device.disconnect`、`device.reconnect` |
| ADB | `adb.restart`、`adb.test`、`adb.browse` |
| 方案 | `profiles.add/select/rename/duplicate/delete/import/export` |
| 映射 | `mapping.beginAdd`、`beginEdit`、`ensureEditor`、`delete`、`setEnabled`、`captureKey`、`save`、`cancel`、`rescale` |
| 截图 | `screenshot.capture`、`screenshot.get`、`screenshot.save` |
| 运行 | `run.start`、`run.pause`、`run.stop` |
| 日志/设置 | `logs.clear`、`logs.open`、`settings.update` |

## 5. 坐标编辑器

- 截图由 .NET 的 `screencap` 获取，保持 Android 原始像素（含状态栏）。
- 截图文件写入 `%APPDATA%\ADBKeyMap\shots\screenshot-{version}-{ticks}.png`，通过 WebView2 虚拟站点 `https://shot.local/...` 加载，避免把大图放进每条状态消息。
- 每次启动清理旧截图文件；每次成功截图使用唯一文件名并强制写入，避免跨重启复用旧图或 WebView2 缓存。
- 退出应用时停止 runner；设置页“退出时结束 ADB 服务”开启时执行 `adb kill-server`，关闭时保留 adb server；窗口关闭与托盘退出一致。
- 全局快捷键由低层键盘钩子按“按键集合”匹配，支持单键、普通键组合（A+B）及 Ctrl/Alt/Shift 组合；顺序无关，支持窗口隐藏时触发，不支持 Win。录制期间通过 `hotkeys.suspend/resume` 暂停匹配。
- 键盘 Hook 与 Raw Input 的映射事件统一进入 `OrderedKeyboardEventDispatcher` 有界 Channel，由单消费者按顺序处理；快捷键动作返回独立 `HotkeyResult`，避免并发操作共享 Toast 状态。
- 快捷键状态反馈使用 Windows 原生 Toast 通知（Microsoft.Toolkit.Uwp.Notifications），由系统通知中心显示，不抢焦点；设置页可关闭原生通知，回退到窗口内 Arco Toast。
- React 只做显示缩放：点击位置按 `clientX / imgRect.width * naturalWidth` 换算，结果与 WPF 版本一致。
- 显示用 `max-width/max-height` 自适应，不修改图片像素。
- 横竖屏：启动监听仍由 .NET `mCurrentDisplayRect` 检查；截图与当前方向不一致时 .NET 拒绝启动，React 显示警告。
- 截图宽度/高度、标记、X/Y 输入均保留原坐标语义，不在前端取整/裁剪。

## 6. 功能对照

| 功能 | 旧 WPF UI | 新 React/Arco UI |
|---|---|---|
| 设备列表/选择/状态 | 已实现 | ✅ Arco 设备卡片 |
| USB/无线/mDNS | 已实现 | ✅ 设备页 + 无线/局域网 Modal |
| 映射 CRUD/启用 | 已实现 | ✅ Arco Table/Switch/Modal |
| 截图取点/按键捕获 | 已实现 | ✅ Arco Form + 图片编辑器 |
| 多方案/导入导出 | 已实现 | ✅ Arco Select/Dropdown + 原生文件对话框 |
| 开始/暂停/停止/日志 | 已实现 | ✅ Arco 运行页/日志 |
| ADB/键盘/权限 | 已实现 | ✅ 业务层原样复用 |
| 托盘 | WinForms ContextMenuStrip | ✅ WPF 原生窗口 + Arco token（系统通知区不能承载 DOM） |
| 亮/暗主题 | WPF 主题 | ✅ 跟随 Windows 应用主题自动切换；可手动覆盖为深/浅 |
| 品牌图标 | 蓝色 R 方块 | ✅ 宠物窗口图标 + 精灵 EXE/界面品牌图 |
| Toast | WPF Toast | ✅ Arco Message + 手动关闭按钮 |
| USB 断开确认 | WPF MessageBox | ✅ Arco Modal + “重启 ADB”确认 |
| 打开目录 | 无反馈 | ✅ 成功后显示 Arco Toast |

## 7. 已知未完成/未验证

- 旧 WPF 页面（Views/*.xaml）已删除；`Dialogs/` 与 `Themes/` 仅作为 legacy 方法与原生文件对话框的兼容实现保留，React 路径不会调用旧无线/配对/确认弹窗。
- **用户实机验收（2026-12-13）**：实体 USB 连接/断开重连、无线配对/拔线后连接、游戏内监听、主题重启恢复、长时间/连续触发压力测试均标记通过；仓库未保存设备日志、游戏名称和压力原始数据。
- 仓库内可复现记录仍以 Android 14 模拟器为主；没有用模拟器结果替代实体设备结论。
- 托盘菜单：系统通知区不能承载 DOM，已改为 **WPF 原生窗口 + Arco token 样式**；实际右击、从托盘开始/停止监听均已验证，深/浅主题使用对应颜色。菜单按钮关闭时增加 `_closing` 守卫，避免 `Deactivated` 二次 `Close()` 导致“窗口关闭期间无法 Close”异常。
- 高 DPI 多显示器、导入/导出文件选择未逐项回归。
- 生产包需要 WebView2 Evergreen Runtime；Windows 10/11 通常已安装，缺失时显示启动错误。
- Arco 全量 CSS 约 579 KB（gzip 66 KB），可接受；未做按需 CSS 拆包。

## 8. 验收命令

```powershell
cd web
npm test
npm run build
cd ..
dotnet test tests\KeyMapADB.Core.Tests\KeyMapADB.Core.Tests.csproj
powershell -ExecutionPolicy Bypass -File scripts\build.ps1
```

发布包必须包含 `web/index.html`、`web/assets/*`、`platform-tools`、`docs`。
