# StickyNotes Pro 自动检查更新与下载（桌面 v1.9.0 + 安卓 v1.1.0）交付报告

- **工作目录**：`F:\软件开发\StickyNotesPro`
- **工作分支**：`feat/auto-update`（基于最新 `main` 提交 `a63c7a2` 新建）
- **边界遵守**：未合并 `main`、未发布 Release、未覆盖安装桌面现用版、未触碰真实便签 `data/`、未读取/输出/提交任何密码或 keystore。

---

## 一、改动文件清单

### 共享清单（新增）
- `docs/update.json`：远程可修改的蓝奏云国内镜像兜底清单（桌面 v1.8.0 + 安卓 v1.0.0）。

### 桌面版（v1.8.0 -> v1.9.0）
- `StickyNotesPro.csproj`：版本号升至 `1.9.0`。
- `Models/NoteItem.cs`：`AppSettings` 新增 `AutoCheckUpdates`（默认 `true`）、`LastUpdateCheckUtc`、`SkippedUpdateVersion`（向后兼容旧 `settings.json`）。
- `Services/UpdateService.cs`：
  - 改走 `https://api.github.com/repos/wiking1233/StickyNotesPro/releases/latest`（设超时 20s 与 `User-Agent`，不带任何 token）。
  - 纯函数语义化版本解析与比较、资产匹配（优先 `StickyNotesPro-win-x64.zip`）、每天最多一次自动检查节流、跳过版本判定。
  - 下载支持实时进度回调与 `CancellationToken` 取消；强制校验 GitHub API 返回的 `asset.digest`（`sha256:...`），校验失败立即删除文件并报错。
  - 更新脚本 `apply_update.bat` 仅备份与覆盖程序文件（`StickyNotesPro.exe`、`*.dll`、`*.deps.json`、`*.runtimeconfig.json`），任一步失败自动回滚旧版并重启；**绝不触碰 `%LocalAppData%\StickyNotesPro\data` 或 `appDir\data`**。
  - 网络失败兜底拉取 `docs/update.json`，拉取失败回退内置常量。
- `Windows/UpdateDialogWindow.cs`（新增）：发现新版本弹窗（「立即下载」/「跳过此版本」/「稍后」）与下载进度条/取消弹窗。
- `App.xaml.cs`：启动后异步自动检查（失败静默不打扰）；手动检查失败弹出蓝奏云国内镜像链接与提取码并支持一键打开浏览器。
- `tests/StickyNotesPro.Tests/Program.cs`：新增 3 组更新逻辑自动化测试。

### 安卓版（v1.0.0 / code 1 -> v1.1.0 / code 2）
- `android/app/build.gradle.kts`：升至 `versionCode = 2`、`versionName = "1.1.0"`。
- `android/app/src/main/AndroidManifest.xml`：新增 `INTERNET`、`REQUEST_INSTALL_PACKAGES` 权限与 `FileProvider`。
- `android/app/src/main/res/xml/file_paths.xml`（新增）：声明 `cache/updates/` 路径供系统安装器安全读取。
- `android/app/src/main/java/com/wiking/stickynotespro/model/NoteModels.kt` & `data/NoteRepository.kt`：`AppPrefs` 新增并持久化 `autoCheckUpdates`、`lastUpdateCheckEpochMs`、`skippedUpdateVersion`。
- `android/app/src/main/java/com/wiking/stickynotespro/update/UpdateManager.kt`（新增）：
  - 语义化版本解析与比较、安卓版本判定（优先 Release body 固定行 `Android: X.Y.Z` -> 其次资产名 `StickyNotesPro-Android-vX.Y.Z.apk` -> 最后 tag 兜底）。
  - `HttpURLConnection` 无 token 请求（超时 + `User-Agent`）；下载至 `cacheDir/updates/`，支持进度回调与取消；强制校验 `asset.digest` SHA-256，失败删除并报错。
  - `FileProvider` 拉起系统安装器（不静默安装），Android 8.0+ 检测并引导「安装未知应用」权限。
  - 网络失败兜底拉取 `docs/update.json`，拉取失败回退内置常量。
- `android/app/src/main/java/com/wiking/stickynotespro/MainActivity.kt`：顶栏新增更新下拉菜单（手动「检查更新」与「启动自动检查」开关）、启动每天最多一次自动检查（失败静默）、新版弹窗、下载进度/取消弹窗、未知来源权限引导、蓝奏云镜像兜底弹窗。
- `android/app/src/test/java/com/wiking/stickynotespro/NoteModelsTest.kt`：新增 2 组安卓更新单测。

---

## 二、测试结果与真实 GitHub API 联调

### 单元测试（全部通过）
- **桌面端** `dotnet run --project tests\StickyNotesPro.Tests\StickyNotesPro.Tests.csproj -c Release`：**13 passed, 0 failed**（含版本比较、24 小时节流、跳过版本、JSON 解析/资产匹配、SHA-256 校验、更新脚本备份/回滚且不碰用户 data 目录）。
- **安卓端** `testDebugUnitTest`（`GRADLE_USER_HOME=F:\gradle-home`，纯英文联接）：**8 passed, 0 failed, 0 skipped**（`BUILD SUCCESSFUL`）。

### 真实线上 `v1.8.0` Release 联调
- 匿名 `Invoke-RestMethod` 请求 `https://api.github.com/repos/wiking1233/StickyNotesPro/releases/latest` 返回 `403`（当前共享出口触发 GitHub 匿名 60/hr 限流），这也实际验证了自动检查静默失败与手动检查蓝奏云兜底的必要性。
- 通过 `gh api repos/wiking1233/StickyNotesPro/releases/latest` 只读核对真实响应结构，字段与我们解析器完全匹配：
  - `tag_name`: `v1.8.0`
  - `StickyNotesPro-Android-v1.0.0.apk`: `size = 10953108`, `digest = sha256:23bfa7006a90a408f66271e15196b542e211a6ffc607288f0f8dc73db904803a`
  - `StickyNotesPro-win-x64.zip`: `size = 241335`, `digest = sha256:a086464fe4146b1368aae1405823062a42d562eaeb63a2b62fa6d15030e5221d`

---

## 三、构建产物信息

- **桌面发布包**（v1.9.0，`.NET 9 win-x64` 框架依赖）：
  - 路径：`F:\软件开发\release-staging\v1.9.0\StickyNotesPro-win-x64.zip`
  - 大小：`251,233` 字节（约 `245.3 KB`）
  - SHA-256：`1E7828AD41F68E1BED26BD5CA481B0BF9E5105B76A5EA160CCEA7E8757965CA9`
- **安卓正式签名 APK**（`v1.1.0` / `versionCode = 2`）：
  - 路径：`F:\软件开发\StickyNotesPro\android\app\build\outputs\apk\release\app-release.apk`
  - 大小：`10,970,028` 字节（约 `10.46 MB`）
  - SHA-256：`17E3C24560F03B5CDD7EAC5DEA64E53B83A80085127C10ADE94539A6173ED020`
  - 签名证书 DN：`CN=wangjiajie, OU=o, O=o, L=o, ST=o, C=n`
  - 签名证书 SHA-256 指纹：`a6fd770a454e630a42fc851a90ed3981ccf04f6296a3a254b9af8bf292cb8813`（与 v1.0.0 正式版一致，可覆盖升级）

---

## 四、后续发版规范与蓝奏云链接更新方法

### 以后发 Release 必须遵守的格式
1. **Release Tag**：使用桌面版本号，如 `v1.9.0`。
2. **Release 说明（body）固定行**（强烈推荐）：单独一行写明安卓版本号：
   ```text
   Android: 1.1.0
   ```
3. **资产文件名**：
   - 桌面包：`StickyNotesPro-win-x64.zip`
   - 安卓包：`StickyNotesPro-Android-v1.1.0.apk`（必须含 `vX.Y.Z` 语义化版本号，便于 body 缺失时自动回退解析）

### 以后更新蓝奏云链接改哪里
- **首选远程清单（无需发新版即可生效）**：直接修改仓库 `main` 分支的 `docs/update.json` 中的 `desktop` / `android` -> `version`、`lanzouUrl`、`extractCode`。
- **内置兜底常量**（仅当连 `raw.githubusercontent.com` 也无法访问时使用）：
  - 桌面：`Services/UpdateService.cs` 中的 `BuiltInDesktopMirror`
  - 安卓：`android/app/src/main/java/com/wiking/stickynotespro/update/UpdateManager.kt` 中的 `builtInAndroidMirror`
- **备注**：本次需求消息中安卓蓝奏云链接有一处字符疑为输入法误打（`iW指挥端o4khstqf`），已以最新 `main`（`a63c7a2`）`README.md` 中的有效链接 `https://wwaoy.lanzoup.com/iWC2o4khstqf`（提取码 `7va7`）为准写入 `docs/update.json` 与内置常量，请 Wiking 复核确认。

---

## 五、限制与未验证项
- 本机无已连接安卓设备，**未在真机上实际触发下载 APK、未知来源权限跳转与 `FileProvider` 拉起系统安装器流程**。
- 桌面端未用真实旧版安装目录执行一次 `apply_update.bat` 覆盖与回滚实测（仅做单元测试断言脚本备份/回滚分支与不触碰 `data` 目录）。
- GitHub 匿名 API 限流（60/hr per IP）可能在国内共享出口出现 `403`，此时会自动静默、手动引导到蓝奏云兜底镜像。
- 安卓 `assembleRelease` 因离线环境未缓存 `lint-gradle:31.6.1`，使用 `-x lintVitalRelease -x lintVitalAnalyzeRelease` 完成构建。
