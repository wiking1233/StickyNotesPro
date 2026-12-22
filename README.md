# StickyNotes Pro

一款轻量、高颜值的 Windows 原生桌面便签工具（基于 .NET 9 WPF，零外部依赖），旨在替代体验不佳的系统自带便签。

## 下载

- **GitHub（最新版）**：[StickyNotesPro-win-x64.zip](https://github.com/wiking1233/StickyNotesPro/releases/latest/download/StickyNotesPro-win-x64.zip)
- **国内镜像（蓝奏云，桌面 v1.8.0）**：[https://wwaoy.lanzoup.com/i7baj4khsn4h](https://wwaoy.lanzoup.com/i7baj4khsn4h)，提取码 `2uw7`。GitHub 下载不了时用这个，解压即用。
- **安卓版（v1.0.0）**：GitHub [StickyNotesPro-Android-v1.0.0.apk](https://github.com/wiking1233/StickyNotesPro/releases/latest/download/StickyNotesPro-Android-v1.0.0.apk)；国内镜像（蓝奏云）：[https://wwaoy.lanzoup.com/iWC2o4khstqf](https://wwaoy.lanzoup.com/iWC2o4khstqf)，提取码 `7va7`。

## 核心特性

- **防误触标题栏 & 自动总结标题**：顶部标题栏默认纯拖动区，拖拽/双击折叠零误触；输入正文自动智能总结标题，点击 `✎` 可手动锁定自定义标题。
- **Markdown 渲染 & 可点击待办清单**：支持标题、粗体、斜体、删除线、行内代码、代码块、引用、可点击链接，以及交互式复选框（`- [ ]`），勾选直接同步改写原文；编辑时回车自动续写待办/列表。
- **粘贴与拖拽图片**：支持截图或复制图片后直接 `Ctrl + V` 粘贴进便签、拖拽图片文件放入或点底部 `🖼` 按钮选图，自动保存到本地 `data/images/`，预览模式下点击可查看大图。
- **文本荧光高亮**：支持 `==高亮文字==` 语法，编辑器底部提供 `🖍 高亮` 按钮及 `Ctrl + H` 快捷键。
- **全局夜间护眼模式**：管理总览与所有便签一键切换低亮度暗夜护眼配色，同时保留每张便签原本的颜色分类辨识度。
- **窗口置顶 & 透明度调节**：支持任意便签 `📌` 置顶、35%~100% 透明度滑块、双击标题栏折叠为细条、拖到屏幕边缘自动吸附。
- **系统托盘 & 全局快捷键**：
  - `Ctrl + Alt + N`：快速新建便签
  - `Ctrl + Alt + S`：一键隐藏 / 显示全部便签
  - `Ctrl + Alt + M`：打开便签管理总览
  - 便签内 `Ctrl + E`：切换编辑 / 预览模式
  - 便签内 `Ctrl + H`：高亮选中文本
- **本地双格式存储与数据安全（v1.8.0）**：
  - 默认数据目录迁移至 `%LocalAppData%\StickyNotesPro\data`（程序目录若存在旧 `data/` 且新目录为空时自动复制迁移并保留旧备份；新目录已有数据则以新目录为准；失败不删旧数据）。
  - 采用增量 Markdown 同步 + 防抖保存 + 原子写入（`.tmp` -> `notes.json`，并维护滚动备份 `notes.json.prev`）。
  - 区分合法空列表与 `notes.json` 损坏；损坏时先备份并尝试从备份或 `markdown/` 恢复，无法恢复则报错并开启只读保护，避免空库覆盖。
- **整包 ZIP 备份导入/导出**：管理总览提供「导出 ZIP / 导入 ZIP」，包含 `notes.json`、`settings.json`（可选）、`markdown/`、`images/` 与 `manifest.json`；导入前自动备份、校验结构与路径安全、预览数量与冲突数，并支持「保留两份 / 覆盖冲突」策略。
- **一键同步 GitHub 更新**：管理总览与系统托盘内置「检查 GitHub 更新」，可自动检测最新 Release、安全热更新程序并保留全部本地便签与图片。

## 本地编译与测试

环境要求：Windows 10/11 + [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)

```powershell
# 编译桌面版
dotnet build StickyNotesPro.csproj -c Release

# 运行核心存储/备份/恢复自动化测试（全部在临时目录执行，不触碰真实便签）
dotnet run --project tests\StickyNotesPro.Tests\StickyNotesPro.Tests.csproj -c Release
```

编译产物位于 `bin/Release/net9.0-windows/StickyNotesPro.exe`。

## 安卓版（Kotlin + Jetpack Compose）

仓库新增 `android/` 目录，提供与桌面版数据格式（`notes.json` + `images/` + ZIP 备份包）兼容的原生安卓端：

```powershell
cd android
.\gradlew.bat testDebugUnitTest assembleDebug
```

Debug APK 产物位于 `android/app/build/outputs/apk/debug/app-debug.apk`。详情见 [DELIVERY-ANDROID-V1.md](DELIVERY-ANDROID-V1.md)。

## 项目结构

```text
StickyNotesPro/
├── Assets/app.ico                 # 多分辨率应用图标
├── Controls/MarkdownRenderer.cs   # 原生 WPF Markdown + 交互式待办与高亮渲染器
├── Models/NoteItem.cs             # 便签数据模型、自动标题总结、日/夜间主题色板
├── Services/
│   ├── GlobalHotkeyService.cs     # Win32 全局快捷键服务
│   ├── NoteStorageService.cs      # 增量/原子持久化、目录迁移、损坏恢复与 ZIP 导入导出
│   └── TrayIconService.cs         # 系统托盘图标与右键菜单
├── Windows/
│   ├── StickyNoteWindow.xaml(.cs) # 独立便签窗口
│   └── ManagerWindow.xaml(.cs)    # 便签管理总览面板
├── tests/StickyNotesPro.Tests/    # 桌面核心逻辑自动化验证程序
├── android/                       # Kotlin + Jetpack Compose 原生安卓端
└── App.xaml(.cs)                  # 单实例唤醒、生命周期与全局控制
```
