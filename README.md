# StickyNotes Pro

一款轻量、高颜值的 Windows 原生桌面便签工具（基于 .NET 9 WPF，零外部依赖），旨在替代体验不佳的系统自带便签。

## 下载

- **GitHub（最新版）**：[StickyNotesPro-win-x64.zip](https://github.com/wiking1233/StickyNotesPro/releases/latest/download/StickyNotesPro-win-x64.zip)
- **国内镜像（蓝奏云，v1.7.0）**：[https://wwaoy.lanzoup.com/i4Pss4khjywh](https://wwaoy.lanzoup.com/i4Pss4khjywh)，提取码 `4fpg`。GitHub 下载不了时用这个，文件与 GitHub 正式包一致，解压即用。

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
- **本地双格式存储**：自动同步保存为 `data/notes.json` 及 `data/markdown/*.md`（带 YAML Front-Matter），支持全文搜索、分类/标签/颜色筛选与一键批量导出。
- **一键同步 GitHub 更新**：管理总览与系统托盘内置「检查 GitHub 更新」，可自动检测最新 Release、安全热更新程序并保留全部本地便签与图片。

## 本地编译与运行

环境要求：Windows 10/11 + [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)

```powershell
dotnet build -c Release
```

编译产物位于 `bin/Release/net9.0-windows/StickyNotesPro.exe`。

## 项目结构

```text
StickyNotesPro/
├── Assets/app.ico                 # 多分辨率应用图标
├── Controls/MarkdownRenderer.cs   # 原生 WPF Markdown + 交互式待办与高亮渲染器
├── Models/NoteItem.cs             # 便签数据模型、自动标题总结、日/夜间主题色板
├── Services/
│   ├── GlobalHotkeyService.cs     # Win32 全局快捷键服务
│   ├── NoteStorageService.cs      # JSON + Markdown 双格式本地持久化与导出
│   └── TrayIconService.cs         # 系统托盘图标与右键菜单
├── Windows/
│   ├── StickyNoteWindow.xaml(.cs) # 独立便签窗口
│   └── ManagerWindow.xaml(.cs)    # 便签管理总览面板
└── App.xaml(.cs)                  # 单实例唤醒、生命周期与全局控制
```
