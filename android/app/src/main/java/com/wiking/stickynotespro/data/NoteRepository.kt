package com.wiking.stickynotespro.data

import android.content.Context
import android.net.Uri
import com.wiking.stickynotespro.model.AppPrefs
import com.wiking.stickynotespro.model.BackupPreview
import com.wiking.stickynotespro.model.ConflictStrategy
import com.wiking.stickynotespro.model.ImportSummary
import com.wiking.stickynotespro.model.NoteItem
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.longOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import java.io.File
import java.io.InputStream
import java.io.OutputStream
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.UUID
import java.util.zip.ZipEntry
import java.util.zip.ZipInputStream
import java.util.zip.ZipOutputStream

class NoteRepository(private val dataDir: File) {

    constructor(context: Context) : this(File(context.filesDir, "data"))

    val notesFile: File get() = File(dataDir, "notes.json")
    val prevNotesFile: File get() = File(dataDir, "notes.json.prev")
    val settingsFile: File get() = File(dataDir, "settings.json")
    val imagesDir: File get() = File(dataDir, "images")
    val backupsDir: File get() = File(dataDir, "backups")

    var isWriteBlocked: Boolean = false
        private set

    var lastLoadMessage: String = ""
        private set

    private val json = Json {
        prettyPrint = true
        ignoreUnknownKeys = true
        allowSpecialFloatingPointValues = true
        isLenient = true
    }

    init {
        dataDir.mkdirs()
        imagesDir.mkdirs()
        backupsDir.mkdirs()
    }

    fun loadNotes(): List<NoteItem> {
        isWriteBlocked = false
        if (!notesFile.exists()) {
            val welcome = createWelcomeNotes()
            saveNotes(welcome)
            lastLoadMessage = "首次启动，已创建欢迎便签。"
            return welcome
        }

        return try {
            val raw = notesFile.readText(Charsets.UTF_8)
            if (raw.isBlank()) throw IllegalStateException("notes.json 为空")
            val array = json.parseToJsonElement(raw).jsonArray
            val list = array.mapNotNull { el ->
                (el as? JsonObject)?.let { NoteItem.fromDesktopJsonObject(it) }
            }
            lastLoadMessage = "已加载 ${list.size} 条便签"
            list
        } catch (ex: Exception) {
            val stamp = LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMddHHmmss"))
            val bak = File(dataDir, "notes.json.bak.$stamp")
            runCatching { notesFile.copyTo(bak, overwrite = true) }

            val recovered = tryRecoverFromPrevBackup()
            if (recovered != null) {
                saveNotes(recovered)
                lastLoadMessage = "检测到 notes.json 损坏，已备份并从上一份正常备份恢复 ${recovered.size} 条便签。"
                recovered
            } else {
                isWriteBlocked = true
                lastLoadMessage = "notes.json 已损坏且无法恢复，已开启只读保护（备份：${bak.name}）。"
                emptyList()
            }
        }
    }

    private fun tryRecoverFromPrevBackup(): List<NoteItem>? {
        if (!prevNotesFile.exists()) return null
        return runCatching {
            val array = json.parseToJsonElement(prevNotesFile.readText(Charsets.UTF_8)).jsonArray
            array.mapNotNull { (it as? JsonObject)?.let { obj -> NoteItem.fromDesktopJsonObject(obj) } }
        }.getOrNull()
    }

    @Synchronized
    fun saveNotes(notes: List<NoteItem>) {
        if (isWriteBlocked) return
        dataDir.mkdirs()

        // Keep previous valid backup before overwriting.
        if (notesFile.exists()) {
            runCatching {
                val existing = notesFile.readText(Charsets.UTF_8)
                json.parseToJsonElement(existing)
                atomicWrite(prevNotesFile, existing)
            }
        }

        val payload = JsonArray(notes.map { it.toDesktopJsonObject() })
        atomicWrite(notesFile, json.encodeToString(JsonArray.serializer(), payload))
    }

    fun loadPrefs(): AppPrefs {
        if (!settingsFile.exists()) return AppPrefs()
        return runCatching {
            val obj = json.parseToJsonElement(settingsFile.readText(Charsets.UTF_8)).jsonObject
            val lower = obj.entries.associate { it.key.lowercase() to it.value }
            val dark = (lower["isdarkmode"] as? JsonPrimitive)?.booleanOrNull ?: false
            val groups = (lower["customgroups"] as? JsonArray)
                ?.mapNotNull { it.jsonPrimitive.contentOrNull?.trim() }
                ?.filter { it.isNotEmpty() }
                ?: emptyList()
            val autoCheck = (lower["autocheckupdates"] as? JsonPrimitive)?.booleanOrNull ?: true
            val lastCheck = (lower["lastupdatecheckepochms"] as? JsonPrimitive)?.longOrNull ?: 0L
            val skipped = (lower["skippedupdateversion"] as? JsonPrimitive)?.contentOrNull ?: ""
            AppPrefs(
                isDarkMode = dark,
                customGroups = groups,
                autoCheckUpdates = autoCheck,
                lastUpdateCheckEpochMs = lastCheck,
                skippedUpdateVersion = skipped
            )
        }.getOrDefault(AppPrefs())
    }

    @Synchronized
    fun savePrefs(prefs: AppPrefs) {
        val obj = buildJsonObject {
            put("IsDarkMode", JsonPrimitive(prefs.isDarkMode))
            put("CustomGroups", JsonArray(prefs.customGroups.map { JsonPrimitive(it) }))
            put("AutoCheckUpdates", JsonPrimitive(prefs.autoCheckUpdates))
            put("LastUpdateCheckEpochMs", JsonPrimitive(prefs.lastUpdateCheckEpochMs))
            put("SkippedUpdateVersion", JsonPrimitive(prefs.skippedUpdateVersion))
        }
        atomicWrite(settingsFile, json.encodeToString(JsonObject.serializer(), obj))
    }

    private fun atomicWrite(target: File, text: String) {
        target.parentFile?.mkdirs()
        val tmp = File(target.parentFile, "${target.name}.tmp")
        tmp.writeText(text, Charsets.UTF_8)
        if (!tmp.renameTo(target)) {
            tmp.copyTo(target, overwrite = true)
            tmp.delete()
        }
    }

    fun saveImageFromUri(context: Context, uri: Uri): String? {
        imagesDir.mkdirs()
        val ext = context.contentResolver.getType(uri)?.let { mime ->
            when {
                mime.contains("png") -> ".png"
                mime.contains("gif") -> ".gif"
                mime.contains("webp") -> ".webp"
                else -> ".jpg"
            }
        } ?: ".jpg"
        val stamp = LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMdd_HHmmss"))
        val fileName = "img_${stamp}_${UUID.randomUUID().toString().replace("-", "").take(6)}$ext"
        val target = File(imagesDir, fileName)
        return runCatching {
            context.contentResolver.openInputStream(uri)?.use { input ->
                target.outputStream().use { output -> input.copyTo(output) }
            } ?: return null
            "images/$fileName"
        }.getOrNull()
    }

    fun resolveImageFile(relativePath: String): File {
        var clean = relativePath.trim().trim('<', '>').replace('\\', '/')
        while (clean.startsWith("./")) clean = clean.removePrefix("./")
        clean = clean.trimStart('/')
        if (clean.contains("../")) {
            return File(imagesDir, File(clean).name)
        }
        return File(dataDir, clean)
    }

    fun exportBackupZip(output: OutputStream, notes: List<NoteItem>, prefs: AppPrefs) {
        ZipOutputStream(output).use { zos ->
            // notes.json
            val notesJson = json.encodeToString(
                JsonArray.serializer(),
                JsonArray(notes.map { it.toDesktopJsonObject() })
            )
            writeZipText(zos, "notes.json", notesJson)

            // settings.json
            val settingsJson = json.encodeToString(
                JsonObject.serializer(),
                buildJsonObject {
                    put("IsDarkMode", JsonPrimitive(prefs.isDarkMode))
                    put("CustomGroups", JsonArray(prefs.customGroups.map { JsonPrimitive(it) }))
                }
            )
            writeZipText(zos, "settings.json", settingsJson)

            // markdown/
            for (note in notes) {
                val mdName = buildMarkdownFileName(note)
                writeZipText(zos, "markdown/$mdName", formatMarkdown(note))
            }

            // images/
            var imageCount = 0
            val files = imagesDir.listFiles()?.filter { it.isFile }.orEmpty()
            for (img in files) {
                zos.putNextEntry(ZipEntry("images/${img.name}"))
                img.inputStream().use { it.copyTo(zos) }
                zos.closeEntry()
                imageCount++
            }

            // manifest.json
            val manifest = buildJsonObject {
                put("FormatVersion", JsonPrimitive(1))
                put("AppVersion", JsonPrimitive("1.0.0-android"))
                put("ExportedAt", JsonPrimitive(NoteItem.nowIsoString()))
                put("NoteCount", JsonPrimitive(notes.size))
                put("ImageCount", JsonPrimitive(imageCount))
                put("HasSettings", JsonPrimitive(true))
            }
            writeZipText(zos, "manifest.json", json.encodeToString(JsonObject.serializer(), manifest))
        }
    }

    fun inspectBackupZip(input: InputStream, currentNotes: List<NoteItem>): BackupPreview {
        var notesRaw: String? = null
        var manifestRaw: String? = null
        var imageCount = 0

        ZipInputStream(input).use { zis ->
            while (true) {
                val entry = zis.nextEntry ?: break
                val norm = entry.name.replace('\\', '/')
                if (norm.startsWith("/") || norm.contains("../")) {
                    throw IllegalArgumentException("备份包包含不安全路径：${entry.name}")
                }
                when {
                    norm.equals("notes.json", ignoreCase = true) -> {
                        notesRaw = zis.readBytes().toString(Charsets.UTF_8)
                    }
                    norm.equals("manifest.json", ignoreCase = true) -> {
                        manifestRaw = zis.readBytes().toString(Charsets.UTF_8)
                    }
                    norm.startsWith("images/", ignoreCase = true) && !entry.isDirectory -> {
                        imageCount++
                    }
                }
                zis.closeEntry()
            }
        }

        val incomingNotes = parseNotesArray(notesRaw ?: throw IllegalArgumentException("备份包缺少 notes.json"))
        val existingIds = currentNotes.map { it.id.lowercase() }.toSet()
        val conflictCount = incomingNotes.count { it.id.lowercase() in existingIds }

        val manifestObj = manifestRaw?.let {
            runCatching { json.parseToJsonElement(it).jsonObject }.getOrNull()
        }
        val lower = manifestObj?.entries?.associate { it.key.lowercase() to it.value }.orEmpty()

        return BackupPreview(
            formatVersion = (lower["formatversion"] as? JsonPrimitive)?.intOrNull ?: 1,
            appVersion = (lower["appversion"] as? JsonPrimitive)?.contentOrNull ?: "unknown",
            exportedAt = (lower["exportedat"] as? JsonPrimitive)?.contentOrNull ?: NoteItem.nowIsoString(),
            noteCount = incomingNotes.size,
            imageCount = imageCount,
            conflictCount = conflictCount
        )
    }

    fun importBackupZip(
        openZipStream: () -> InputStream,
        currentNotes: MutableList<NoteItem>,
        currentPrefs: AppPrefs,
        strategy: ConflictStrategy
    ): Pair<AppPrefs, ImportSummary> {
        // Auto-backup before import.
        backupsDir.mkdirs()
        val stamp = LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMdd_HHmmss"))
        val preBackupFile = File(backupsDir, "before_import_$stamp.zip")
        preBackupFile.outputStream().use { exportBackupZip(it, currentNotes, currentPrefs) }

        var notesRaw: String? = null
        var settingsRaw: String? = null
        var imagesImported = 0

        openZipStream().use { rawStream ->
            ZipInputStream(rawStream).use { zis ->
                while (true) {
                    val entry = zis.nextEntry ?: break
                    val norm = entry.name.replace('\\', '/')
                    if (norm.startsWith("/") || norm.contains("../")) {
                        throw IllegalArgumentException("备份包包含不安全路径：${entry.name}")
                    }
                    when {
                        norm.equals("notes.json", ignoreCase = true) -> {
                            notesRaw = zis.readBytes().toString(Charsets.UTF_8)
                        }
                        norm.equals("settings.json", ignoreCase = true) -> {
                            settingsRaw = zis.readBytes().toString(Charsets.UTF_8)
                        }
                        norm.startsWith("images/", ignoreCase = true) && !entry.isDirectory -> {
                            val fileName = File(norm).name
                            if (fileName.isNotBlank()) {
                                val target = File(imagesDir, fileName)
                                if (!target.exists() || strategy == ConflictStrategy.OVERWRITE) {
                                    target.outputStream().use { out -> zis.copyTo(out) }
                                    imagesImported++
                                }
                            }
                        }
                    }
                    zis.closeEntry()
                }
            }
        }

        val incoming = parseNotesArray(notesRaw ?: throw IllegalArgumentException("备份包缺少 notes.json"))
        val idToIndex = mutableMapOf<String, Int>()
        currentNotes.forEachIndexed { idx, n -> idToIndex[n.id.lowercase()] = idx }

        var added = 0
        var updated = 0
        var duplicated = 0
        var skipped = 0

        for (note in incoming) {
            val idx = idToIndex[note.id.lowercase()]
            if (idx == null) {
                currentNotes.add(note)
                idToIndex[note.id.lowercase()] = currentNotes.lastIndex
                added++
                continue
            }

            when (strategy) {
                ConflictStrategy.SKIP -> skipped++
                ConflictStrategy.OVERWRITE -> {
                    currentNotes[idx] = note
                    updated++
                }
                ConflictStrategy.KEEP_BOTH -> {
                    var newId: String
                    do {
                        newId = UUID.randomUUID().toString().replace("-", "").take(10)
                    } while (newId.lowercase() in idToIndex)
                    val copy = note.copy(id = newId)
                    currentNotes.add(copy)
                    idToIndex[newId.lowercase()] = currentNotes.lastIndex
                    duplicated++
                }
            }
        }

        var nextPrefs = currentPrefs
        if (settingsRaw != null) {
            runCatching {
                val obj = json.parseToJsonElement(settingsRaw!!).jsonObject
                val lower = obj.entries.associate { it.key.lowercase() to it.value }
                val incomingGroups = (lower["customgroups"] as? JsonArray)
                    ?.mapNotNull { it.jsonPrimitive.contentOrNull?.trim() }
                    ?.filter { it.isNotEmpty() }
                    .orEmpty()
                val mergedGroups = (currentPrefs.customGroups + incomingGroups)
                    .distinctBy { it.lowercase() }
                nextPrefs = currentPrefs.copy(customGroups = mergedGroups)
                savePrefs(nextPrefs)
            }
        }

        isWriteBlocked = false
        saveNotes(currentNotes)
        return nextPrefs to ImportSummary(
            added = added,
            updated = updated,
            duplicated = duplicated,
            skipped = skipped,
            imagesImported = imagesImported,
            preBackupPath = preBackupFile.absolutePath
        )
    }

    private fun parseNotesArray(raw: String): List<NoteItem> {
        val arr = json.parseToJsonElement(raw).jsonArray
        return arr.mapNotNull { (it as? JsonObject)?.let { obj -> NoteItem.fromDesktopJsonObject(obj) } }
    }

    private fun writeZipText(zos: ZipOutputStream, name: String, content: String) {
        zos.putNextEntry(ZipEntry(name))
        zos.write(content.toByteArray(Charsets.UTF_8))
        zos.closeEntry()
    }

    private fun buildMarkdownFileName(note: NoteItem): String {
        val safe = note.displayTitle.replace(Regex("[\\\\/:*?\"<>|\\r\\n\\t]+"), "_").trim('_', ' ').ifBlank { "note" }
        return "${note.id}_${safe.take(36)}.md"
    }

    private fun formatMarkdown(note: NoteItem): String = buildString {
        appendLine("---")
        appendLine("id: ${note.id}")
        appendLine("title: \"${note.displayTitle.replace("\\", "\\\\").replace("\"", "\\\"")}\"")
        appendLine("isCustomTitle: ${note.isCustomTitle}")
        appendLine("color: ${note.colorKey}")
        appendLine("group: \"${note.group.replace("\\", "\\\\").replace("\"", "\\\"")}\"")
        appendLine("pinned: ${note.isPinned}")
        appendLine("tags: [${note.tags.joinToString(", ") { "\"${it.replace("\\", "\\\\").replace("\"", "\\\"")}\"" }}]")
        appendLine("created: ${note.createdAt}")
        appendLine("updated: ${note.updatedAt}")
        appendLine("---")
        appendLine()
        append(note.content)
    }

    private fun createWelcomeNotes(): List<NoteItem> = listOf(
        NoteItem(
            title = "欢迎使用 StickyNotes Pro 安卓版",
            isCustomTitle = true,
            colorKey = "yellow",
            group = "指南",
            tags = listOf("指南", "互通"),
            isPinned = true,
            content = """
                # 桌面与手机无缝互通

                与 Windows 版完全兼容，支持直接导入导出 ZIP 备份包：

                - [x] 置顶优先与更新排序
                - [x] 7 种桌面同款色板 & 夜间护眼模式
                - [ ] 点击我前面的方框直接勾选待办！
                - [ ] 在右上角菜单试试「导入/导出 ZIP」

                > 文本支持 **粗体**、*斜体*、~~删除线~~、`行内代码` 与 ==荧光高亮==。
            """.trimIndent()
        ),
        NoteItem(
            title = "今日待办",
            isCustomTitle = true,
            colorKey = "green",
            group = "工作",
            tags = listOf("待办"),
            content = """
                ## 今日重点
                - [ ] 从桌面端导出 ZIP 备份包
                - [ ] 在手机上导入并验证图片与待办
                - [x] 把小组件放到手机桌面
            """.trimIndent()
        )
    )
}
