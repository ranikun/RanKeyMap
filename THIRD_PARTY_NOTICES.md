# 第三方组件说明

## Android SDK Platform-Tools

发布目录中的 `platform-tools/`（包括 `adb.exe`、`AdbWinApi.dll`、`AdbWinUsbApi.dll` 等）来自 Google 的 Android SDK Platform-Tools。

- 来源：https://developer.android.com/tools/releases/platform-tools
- 下载：https://dl.google.com/android/repository/platform-tools-latest-windows.zip
- 许可证：Android SDK 许可与 Platform-Tools 包内 `NOTICE.txt`；发布时保留该文件。
- 本项目不修改这些二进制文件，仅调用 `adb` 命令行。

如你重新分发本项目的发布包，请一并保留 `platform-tools/NOTICE.txt` 并遵守 Android SDK 条款。

## 本项目

`src/`、`tests/`、`tools/KeyMapADB.Verify/`、`scripts/`、`docs/` 下的原创代码与文档使用 MIT License，见根目录 `LICENSE`。

本项目未包含 scrcpy、pynput、uiautomator2 或其他第三方运行时代码。