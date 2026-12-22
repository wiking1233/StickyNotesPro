# StickyNotes Pro 桌面优化与 Kotlin 原生安卓版 v1 交付说明

- **仓库地址**：`https://github.com/wiking1233/StickyNotesPro`
- **本地工作目录**：`F:\软件开发\StickyNotesPro`
- **工作分支**：`feat/android-kotlin-v1`（基于 `main` 提交 `c6fa3b9` 新建，未直接修改 `main`，未 `push`、未发布 Release、未覆盖安装桌面版）
- **桌面版版本**：`1.7.0` -> `1.8.0`（仅源码改动，未覆盖安装）
- **安卓版包名 / 版本**：`com.wiking.stickynotespro` / `versionName = 1.0.0` / `versionCode = 1`
- **数据安全声明**：未触碰真实安装目录和现有真实 `data/` 便签库；全部验证均在临时目录完成。

---

## 一、改动文件清单

### 桌面版与仓库配置（修改）
- `.gitignore`：新增忽略 `*.bak.*`、`*.prev`、`*.tmp`、`*.zip`、`TestResults/`、`android/.gradle/`、`android/build/`、`android/app/build/`、`android/local.properties`、`*.apk`、`*.aab`、`*.jks`、`*.keystore`、`signing.properties`。
- `StickyNotesPro.csproj`：版本升至 `1.8.0`，排除 `android/**/*` 与 `tests/**/*`。
- `Services/NoteStorageService.cs`：
  - 支持可注入目录的构造函数，便于隔离测试；
  - 默认数据目录迁移至 `%LocalAppData%\StickyNotesPro\data`（新空旧有复制迁移并保留旧备份；新有以新为准；失败不删旧数据）；
  - 新增 `LoadNotesWithDiagnostics()`，区分合法空列表（`Empty`）与 `notes.json` 损坏（`Corrupted`），损坏时先备份，按「`notes.json.prev` / `notes.json.bak*` -> `markdown/*.md`」顺序尝试恢复，无法恢复则开启只读保护（`IsWriteBlocked = true`）拒绝覆盖；
  - 新增增量 Markdown 同步（内容 SHA-256 指纹缓存），无变更 0 写入、修改 1 条只写 1 条、删除只删对应文件；
  - 新增防抖保存 `ScheduleSave` 与强制落盘 `FlushPendingSave`；`notes.json` 与 `settings.json` 均为 `.tmp` + `Flush(true)` + `File.Move(overwrite: true)` 原子写入，并维护滚动备份 `notes.json.prev`；
  - 新增完整 ZIP 备份导入/导出：`ExportBackupZip`、`InspectBackupZip`、`ImportBackupZip`（含 `manifest.json`、`notes.json`、可选 `settings.json`、`markdown/`、`images/`），导入前自动备份至 `data/backups/before_import_<timestamp>.zip`，校验路径安全（拒绝 `../` Zip Slip），预览数量与 ID 冲突数，支持 `KeepBoth` / `Overwrite` / `Skip` 策略；
  - 修复 `double.NaN`（`NoteItem.Left` / `Top` 默认值）在 `System.Text.Json` 序列化抛异常的问题，启用 `JsonNumberHandling.AllowNamedFloatingPointLiterals`。
- `App.xaml.cs`：接入诊断加载、迁移失败提示、损坏只读保护、编辑防抖保存 + 关键操作/退出同步 flush、ZIP 导出与导入预览交互。
- `Windows/ManagerWindow.xaml` & `Windows/ManagerWindow.xaml.cs`：工具栏新增「导出 ZIP」「导入 ZIP」按钮，底部状态栏显示增量原子保存与数据目录提示。
- `README.md`：更新数据目录、备份导入导出、桌面编译与测试命令、安卓版构建说明。

### 桌面端自动化验证（新增）
- `tests/StickyNotesPro.Tests/StickyNotesPro.Tests.csproj`
- `tests/StickyNotesPro.Tests/Program.cs`

### 安卓版 MVP（新增 `android/`）
- Gradle 配置：`settings.gradle.kts`、`build.gradle.kts`、`gradle.properties`、`gradle/wrapper/gradle-wrapper.properties`、`app/build.gradle.kts`、`app/proguard-rules.pro`
- Manifest 与资源：`app/src/main/AndroidManifest.xml`、`res/values/strings.xml`、`res/values/themes.xml`、`res/drawable/ic_launcher_foreground.xml`、`res/drawable/widget_bg.xml`、`res/layout/widget_sticky_note.xml`、`res/xml/sticky_note_widget_info.xml`
- 源码：
  - `model/NoteModels.kt`：桌面兼容 `NoteItem`、桌面专属字段透传（`extraDesktopFields`）、自动标题总结、待办统计与勾选回写、7 色日/夜间护眼色板。
  - `data/NoteRepository.kt`：私有 JSON 原子写入、`notes.json.prev` 滚动备份、损坏保护、私有 `images/` 存储、桌面兼容 ZIP 导入导出与安全校验。
  - `ui/MarkdownPreview.kt`：Markdown 预览（H1-H3、粗/斜体、删除线、行内代码、代码块、引用、链接、`==高亮==`、本地图片、可点击待办回写）。
  - `widget/StickyNoteWidgetProvider.kt`：桌面小组件（置顶优先/最近更新，点击直达对应便签）。
  - `MainActivity.kt`：单 Activity + Material 3 彩色便签卡片列表页、全彩编辑页与底部工具栏、分组/标签/颜色筛选、全文搜索、夜间模式、分享文本创建便签、ZIP 导入预览与冲突选择、防抖 + `onPause/onStop` 强制保存。
- 单元测试：`app/src/test/java/com/wiking/stickynotespro/NoteModelsTest.kt`

---

## 二、桌面版优化完成情况与测试结果

| 编号 | 项目 | 状态 | 说明 |
|---|---|---|---|
| 1 | 保存优化（增量/防抖/原子写入） | 已完成 | `notes.json` 与 `settings.json` 原子写入；Markdown 按 SHA-256 指纹增量写入与删除；高频编辑防抖，退出/删除/导入导出/分组标签变更同步 flush |
| 2 | 数据安全（损坏备份/恢复/只读保护） | 已完成 | 合法空数组 `[]` 返回 `Empty`；损坏先备份再尝试从 `.prev`/`.bak*`/`markdown/` 恢复；失败则 `IsWriteBlocked = true` 报错并拒绝覆盖 |
| 3 | 数据目录迁移 | 已完成 | 默认 `%LocalAppData%\StickyNotesPro\data`；新空旧有复制迁移并保留旧备份；新有以新为准；失败不删旧数据 |
| 4 | 整包 ZIP 导入/导出 | 已完成 | 管理总览新增入口；含 `notes.json`、`settings.json`、`markdown/`、`images/`、`manifest.json`；预览数量/冲突数、防 Zip Slip、导入前自动备份 |
| 5 | 自动化测试 | 已完成 | `10 passed, 0 failed`（含抓出并修复 `double.NaN` 序列化缺陷） |
| 6 | README & 版本号 | 已完成 | 版本升至 `1.8.0`，未发布 |

### 桌面端验证命令与结果
```powershell
dotnet build StickyNotesPro.csproj -c Release
# 已成功生成。0 个警告 0 个错误

dotnet run --project tests\StickyNotesPro.Tests\StickyNotesPro.Tests.csproj -c Release
# [PASS] 标题总结：去Markdown符号与截断
# [PASS] 待办进度统计
# [PASS] 保存/加载与合法空列表区分
# [PASS] 增量Markdown：只写变化项、只删移除项
# [PASS] 损坏JSON：备份并从notes.json.prev恢复
# [PASS] 损坏JSON：从Markdown目录恢复
# [PASS] 损坏JSON：无法恢复时开启只读保护拒绝覆盖
# [PASS] 数据目录迁移：新空旧有复制保留旧备份，新有以新为准
# [PASS] ZIP整包往返：导出、校验、冲突策略与自动备份
# [PASS] ZIP安全校验：拒绝路径穿越
# Summary: 10 passed, 0 failed.
```

---

## 三、安卓版设计说明、完成度与构建结果

### 技术选型说明
- **minSdk = 26（Android 8.0）**：覆盖主流安卓设备，原生支持 `java.time`、自适应图标与现代 Widget API。
- **compileSdk / targetSdk = 34**：匹配本机已安装的 `platforms/android-34` 与 `build-tools/34.0.0`，未额外下载大型 SDK。
- **本地存储 = JSON + 原子文件 + 私有 `images/`（未选用 Room）**：与桌面 `notes.json` 天然同构，导出/导入零 schema 损失；桌面专属字段（`IsTopmost`、`IsOpen`、`IsPreviewMode`、`IsRolledUp`、`Opacity`、`Left`、`Top`、`Width`、`Height`）通过 `extraDesktopFields` 原样保留并在导出 ZIP 时写回；避免 KSP/kapt 编译复杂度。
- **中文路径兼容**：仓库位于 `F:\软件开发\StickyNotesPro`，已在 `android/gradle.properties` 设置 `android.overridePathCheck=true`。

### MVP 完成清单
- [x] 列表页（置顶优先、更新时间排序、彩色便签卡片、待办进度胶囊、快捷置顶与删除确认）
- [x] 编辑页（自定义标题/自动总结、桌面 7 色主题、日/夜间护眼变体、防抖 + `onPause/onStop` 强制保存）
- [x] 底部工具栏（待办、高亮、相册插图、颜色盘、分组/标签编辑、预览切换）
- [x] 分组/标签/颜色筛选与全文搜索
- [x] Markdown 预览（H1-H3、粗斜体、删除线、行内/块代码、引用、链接、`==高亮==`、本地图片、可点击待办并回写原文）
- [x] 系统分享文本（`ACTION_SEND text/plain`）直接新建便签
- [x] 桌面兼容 ZIP 导出/导入（含预览、冲突策略、导入前自动备份）
- [x] 基础版桌面小组件（置顶优先/最近更新，点击直达对应便签）

### 未完成 / 限制说明
- **桌面小组件限制**：目前为基础版单一尺寸模板（默认展示 1 条置顶优先/最近更新的便签），暂不支持在桌面上直接勾选待办、切换多张便签或按小组件实例独立绑定不同便签。
- **GIF 动图播放**：当前图片预览使用 `BitmapFactory` 解码静态首帧，暂未引入 Coil/ImageDecoder 动图播放库。
- **管理分组/标签独立页**：安卓端支持在编辑页新建/设置分组与标签、列表页按分组/标签筛选，尚未移植桌面端的全局重命名/删除分组标签管理窗。
- **真机 / 模拟器验证**：本机 `adb devices` 当前无已连接设备或运行中的模拟器，**未做真机/模拟器安装冒烟测试**。

### APK 构建命令与产物
- **构建命令**（`GRADLE_USER_HOME=F:\gradle-home`，经临时纯英文 NTFS 联接执行）：
  ```powershell
  gradle testDebugUnitTest assembleDebug --no-daemon --offline --rerun-tasks
  ```
- **构建结果**：`BUILD SUCCESSFUL in 1m 24s`（仅 1 条 Android 平台旧版 `Movie` deprecated 提示，用于 API 26-27 兼容兜底）
- **APK 绝对路径**：`F:\软件开发\StickyNotesPro\android\app\build\outputs\apk\debug\app-debug.apk`
- **APK 大小**：`16,740,901` 字节（约 `15.97 MB`）
- **SHA-256**：`A172C60FCEE4AD08DA2C33E96ADF4821B471DD7489607DD9A5A608B949F09CEF`
- **versionName / versionCode**：`1.0.0` / `1`

### 已知问题与修复记录
1. **已修复：编辑模式内联图片与 GIF 动图播放（第二个 commit）**：
   - 新增共享动图组件 `ui/NoteImageView.kt`：API 28+（一加 Ace 6T 等现代机型）走原生硬件加速 `ImageDecoder.decodeDrawable` + `AnimatedImageDrawable`（无限循环 `start()`）；API 26-27 使用 `android.graphics.Movie` 兜底；静态 JPG/PNG 走 `BitmapFactory`。预览模式与编辑模式共用同一组件。
   - 编辑模式默认切换为「图文混排内联编辑」：文本段用 `BasicTextField` 实时编辑，图片行（`![图片](images/...)`）直接内联渲染为图片/动图卡片，卡片底部保留相对路径、`编辑路径` 与 `移除` 入口；工具栏新增「图文 / 源码」按钮可随时切回原始 Markdown 源码编辑。数据格式完全不变，仍存 `![图片](images/...)` 以兼容桌面。
   - 加固 `NoteRepository.resolveImageFile()`：正确归一化 `./`、反斜杠 `\`、尖括号 `<>` 并拦截 `../` 路径穿越。
   - **GIF 动画真机复测方式**：在一加 Ace 6T 安装新 APK 后，(1) 打开包含 `images/*.gif` 的便签，确认**编辑模式**直接显示动态 GIF 而非 Markdown 原文；(2) 切换到**预览模式**，确认同一 GIF 与其他动态 WebP 持续循环播放动画；(3) 点工具栏「源码」确认原文仍为 `![图片](images/...)`，再切回「图文」恢复内联渲染；(4) 导入桌面 ZIP 备份包，确认其中 JPG/PNG/GIF 均正常解析显示。
2. **安卓单元测试已全部通过（6 passed, 0 failed, 0 skipped）**：
   - 将 `GRADLE_USER_HOME` 指向纯英文路径 `F:\gradle-home`，并通过临时纯英文 NTFS 联接 `F:\snp-android-link -> F:\软件开发\StickyNotesPro\android` 运行 `testDebugUnitTest`（执行后已删除联接）。
   - `TEST-com.wiking.stickynotespro.NoteModelsTest.xml`：
     - `summarizeTitle_stripsMarkdownAndTruncates`：PASS
     - `todoProgressAndToggle_roundTrip`：PASS
     - `desktopJson_preservesDesktopOnlyFieldsAndHandlesNaN`：PASS
     - `zipExportImport_roundTripWithKeepBoth`：PASS
     - `imageMarkdownSplitAndJoin_preservesExactFormat`：PASS
     - `resolveImageFile_handlesRelativeSeparatorsAndTraversal`：PASS
   - 直接在含中文路径（`C:\Users\老者\.gradle` 或 `F:\软件开发\...`）下运行 `testDebugUnitTest` 会触发 `ClassNotFoundException`（`GradleWorkerMain` / `NoteModelsTest`）。
3. **Gradle Wrapper 脚本**：本机未自带 `gradlew` / `gradlew.bat` 模板，当前提供 `gradle/wrapper/gradle-wrapper.properties`，如在 Android Studio 打开会自动补齐/识别。
4. **Android SDK 目录提示**：构建日志出现 `platform-tools-2` 警告与 `overridePathCheck` 实验性提示，不影响 debug APK 生成与安装。
5. **合并 `main` 提醒**：GitHub `main` 已有蓝奏云镜像提交 `c56e393`（`README` 下载区 + `docs` 国内下载按钮），本分支基于更早的 `c6fa3b9`。本次不合并，后续合并时务必保留 `main` 的蓝奏云下载区，不要覆盖。

---

## 四、安装到一加 Ace 6T & 从桌面导入数据

### 1. 安装 Debug APK 到一加 Ace 6T
- **方式 A（文件传输，最简单）**：将 `F:\软件开发\StickyNotesPro\android\app\build\outputs\apk\debug\app-debug.apk` 通过微信文件传输助手/数据线拷贝到手机 -> 在手机文件管理点击安装 -> 如提示「未知来源应用」或 ColorOS 安全提示，允许本次安装即可。
- **方式 B（ADB 有线安装）**：手机开启「开发者选项 -> USB 调试」，连接电脑后执行：
  ```powershell
  & "C:\Users\老者\AppData\Local\Android\Sdk\platform-tools\adb.exe" devices
  & "C:\Users\老者\AppData\Local\Android\Sdk\platform-tools\adb.exe" install -r "F:\软件开发\StickyNotesPro\android\app\build\outputs\apk\debug\app-debug.apk"
  ```

### 2. 从桌面导出 ZIP 并导入安卓端
1. 在桌面版（1.8.0）打开「便签管理总览」，点击顶部「**导出 ZIP**」，保存 `StickyNotesPro_backup_*.zip`。
2. 将该 ZIP 文件发送到手机（微信/QQ/云盘/数据线均可）。
3. 打开手机上的 **StickyNotes Pro**，点击右上角「**导入 ZIP**」图标（向上箭头盒子），选择该 ZIP 文件。
4. 弹窗核对版本、便签数、图片数与 ID 冲突数后，选择「**保留两份**」或「**覆盖冲突**」完成导入（导入前会自动备份当前手机便签库到私有 `backups/` 目录）。

---

## 五、Release 签名方案与待用户确认事项

### 正式 Release 签名与发布产物（已验证，不含任何密码）
- **安卓正式签名 APK**：`StickyNotesPro-Android-v1.0.0.apk`（源路径 `android/app/build/outputs/apk/release/app-release.apk`）
  - `versionName` / `versionCode`：`1.0.0` / `1`
  - 大小：`10,953,108` 字节（约 `10.45 MB`）
  - SHA-256：`23BFA7006A90A408F66271E15196B542E211A6FFC607288F0F8DC73DB904803A`
  - 证书 DN：`CN=wangjiajie, OU=o, O=o, L=o, ST=o, C=n`
  - 证书 SHA-256 指纹：`a6fd770a454e630a42fc851a90ed3981ccf04f6296a3a254b9af8bf292cb8813`
- **桌面发布包**：`StickyNotesPro-win-x64.zip`（v1.8.0，`.NET 9 win-x64` 框架依赖）
  - 大小：`241,335` 字节（约 `235.7 KB`）
  - SHA-256：`A086464FE4146B1368AAE1405823062A42D562EAEB63A2B62FA6D15030E5221D`
- **签名密钥存放**：仓库外 `F:\软件开发\keys\stickynotespro-release.jks` 与 `F:\软件开发\keys\signing.properties`（已被 `.gitignore` 覆盖，未提交仓库）。
- **蓝奏云镜像**：`https://wwaoy.lanzoup.com/i4Pss4khjywh`（提取码 `4fpg`），当前保留 `v1.7.0`，待上传 `v1.8.0` 后更新。
- **提醒**：请务必妥善离线备份 `F:\软件开发\keys\stickynotespro-release.jks` 与密码，丢失后无法覆盖升级已安装的正式签名 APK。
