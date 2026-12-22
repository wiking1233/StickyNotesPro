package com.wiking.stickynotespro.model

import androidx.compose.ui.graphics.Color
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonPrimitive
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.UUID

data class NoteItem(
    val id: String = UUID.randomUUID().toString().replace("-", "").take(10),
    val title: String = "",
    val isCustomTitle: Boolean = false,
    val content: String = "",
    val colorKey: String = "yellow",
    val group: String = "",
    val tags: List<String> = emptyList(),
    val isPinned: Boolean = false,
    val createdAt: String = nowIsoString(),
    val updatedAt: String = nowIsoString(),
    // Preserve desktop-only fields (IsTopmost, IsOpen, IsPreviewMode, IsRolledUp, Opacity, Left, Top, Width, Height, etc.)
    val extraDesktopFields: Map<String, JsonElement> = emptyMap()
) {
    val displayTitle: String
        get() = if (title.isNotBlank()) title.trim() else summarizeTitleFromContent(content)

    val todoProgress: Pair<Int, Int>
        get() {
            if (content.isEmpty()) return 0 to 0
            var done = 0
            var total = 0
            for (raw in content.replace("\r\n", "\n").split('\n')) {
                val line = raw.trimStart()
                when {
                    TODO_DONE_REGEX.containsMatchIn(line) -> {
                        done++
                        total++
                    }
                    TODO_OPEN_REGEX.containsMatchIn(line) -> {
                        total++
                    }
                }
            }
            return done to total
        }

    val hasUnfinishedTodos: Boolean
        get() {
            val (done, total) = todoProgress
            return total > 0 && done < total
        }

    fun toDesktopJsonObject(): JsonObject = buildJsonObject {
        put("Id", JsonPrimitive(id))
        put("Title", JsonPrimitive(title))
        put("IsCustomTitle", JsonPrimitive(isCustomTitle))
        put("Content", JsonPrimitive(content))
        put("ColorKey", JsonPrimitive(colorKey))
        put("Group", JsonPrimitive(group))
        put("Tags", JsonArray(tags.map { JsonPrimitive(it) }))
        put("IsPinned", JsonPrimitive(isPinned))

        val defaults = mapOf(
            "IsTopmost" to JsonPrimitive(false),
            "IsOpen" to JsonPrimitive(true),
            "IsPreviewMode" to JsonPrimitive(false),
            "IsRolledUp" to JsonPrimitive(false),
            "Opacity" to JsonPrimitive(0.96),
            "Left" to JsonPrimitive(160.0),
            "Top" to JsonPrimitive(140.0),
            "Width" to JsonPrimitive(330.0),
            "Height" to JsonPrimitive(360.0)
        )
        for ((k, v) in defaults) {
            put(k, extraDesktopFields[k] ?: v)
        }
        for ((k, v) in extraDesktopFields) {
            if (k !in CORE_KEYS_LOWER_MAPPED && k !in defaults.keys) {
                put(k, v)
            }
        }
        put("CreatedAt", JsonPrimitive(createdAt))
        put("UpdatedAt", JsonPrimitive(updatedAt))
    }

    companion object {
        private val TODO_DONE_REGEX = Regex("^[-*]\\s+\\[[xX]]\\s?")
        private val TODO_OPEN_REGEX = Regex("^[-*]\\s+\\[\\s]\\s?")
        private val ISO_FORMATTER = DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm:ss")

        private val CORE_KEYS_LOWER = setOf(
            "id", "title", "iscustomtitle", "content", "colorkey",
            "group", "tags", "ispinned", "createdat", "updatedat"
        )
        private val CORE_KEYS_LOWER_MAPPED = setOf(
            "Id", "Title", "IsCustomTitle", "Content", "ColorKey",
            "Group", "Tags", "IsPinned", "CreatedAt", "UpdatedAt"
        )

        fun nowIsoString(): String = LocalDateTime.now().format(ISO_FORMATTER)

        fun fromDesktopJsonObject(obj: JsonObject): NoteItem {
            val lowerMap = obj.entries.associate { it.key.lowercase() to it.value }
            fun str(key: String, default: String = ""): String =
                (lowerMap[key] as? JsonPrimitive)?.contentOrNull ?: default

            fun bool(key: String, default: Boolean = false): Boolean =
                (lowerMap[key] as? JsonPrimitive)?.booleanOrNull ?: default

            val tags = try {
                (lowerMap["tags"] as? JsonArray)
                    ?.mapNotNull { it.jsonPrimitive.contentOrNull?.trim() }
                    ?.filter { it.isNotEmpty() }
                    ?: emptyList()
            } catch (_: Exception) {
                emptyList()
            }

            val extras = obj.entries
                .filter { it.key.lowercase() !in CORE_KEYS_LOWER && it.value !is JsonNull }
                .associate { it.key to it.value }

            val rawId = str("id").trim()
            return NoteItem(
                id = rawId.ifEmpty { UUID.randomUUID().toString().replace("-", "").take(10) },
                title = str("title"),
                isCustomTitle = bool("iscustomtitle", false),
                content = str("content"),
                colorKey = str("colorkey", "yellow").ifBlank { "yellow" },
                group = str("group"),
                tags = tags,
                isPinned = bool("ispinned", false),
                createdAt = str("createdat", nowIsoString()).ifBlank { nowIsoString() },
                updatedAt = str("updatedat", nowIsoString()).ifBlank { nowIsoString() },
                extraDesktopFields = extras
            )
        }

        fun summarizeTitleFromContent(content: String?): String {
            if (content.isNullOrBlank()) return "新便签"
            for (raw in content.replace("\r\n", "\n").split('\n')) {
                var line = raw.trim()
                if (line.isBlank()) continue
                if (line.startsWith("```") || Regex("^[-*_]{3,}$").matches(line)) continue
                if (Regex("^!\\[[^\\]]*]\\([^)]+\\)$").matches(line)) continue

                line = line.replace(Regex("!\\[[^\\]]*]\\([^)]+\\)"), "")
                line = line.replace(Regex("^#{1,6}\\s*"), "")
                line = line.replace(Regex("^[-*+]\\s+\\[[ xX]]\\s*"), "")
                line = line.replace(Regex("^[-*+]\\s+"), "")
                line = line.replace(Regex("^\\d+\\.\\s+"), "")
                line = line.replace(Regex("^>+\\s*"), "")
                line = line.replace(Regex("==([^=]+)=="), "$1")
                line = line.replace(Regex("\\*\\*([^*]+)\\*\\*"), "$1")
                line = line.replace(Regex("~~([^~]+)~~"), "$1")
                line = line.replace(Regex("`([^`]+)`"), "$1")
                line = line.replace(Regex("\\[([^\\]]+)]\\([^)]+\\)"), "$1")
                line = line.trim(' ', '：', ':', '-', '—', '·', '【', '】')

                if (line.isBlank()) continue
                return if (line.length > 20) line.take(20) + "…" else line
            }
            return "新便签"
        }

        fun toggleTodoAtLine(content: String, lineIndex: Int): String {
            val normalized = content.replace("\r\n", "\n")
            val lines = normalized.split('\n').toMutableList()
            if (lineIndex !in lines.indices) return content

            val line = lines[lineIndex]
            lines[lineIndex] = when {
                Regex("^(\\s*[-*]\\s+)\\[[xX]](\\s?.*)").matches(line) ->
                    line.replaceFirst(Regex("\\[[xX]]"), "[ ]")
                Regex("^(\\s*[-*]\\s+)\\[\\s](\\s?.*)").matches(line) ->
                    line.replaceFirst(Regex("\\[\\s]"), "[x]")
                else -> line
            }
            return lines.joinToString("\n")
        }
    }
}

data class NoteThemePalette(
    val key: String,
    val name: String,
    val background: Color,
    val header: Color,
    val border: Color,
    val accent: Color,
    val foreground: Color,
    val mutedForeground: Color,
    val surface: Color,
    val highlightBg: Color,
    val highlightFg: Color,
    val isDark: Boolean = false
)

object NoteThemes {
    val lightThemes = listOf(
        NoteThemePalette("yellow", "暖阳黄", Color(0xFFFDF2D6), Color(0xFFF8E6B8), Color(0xFFE6CF94), Color(0xFFD99B26), Color(0xFF2E291F), Color(0xFF7A6F58), Color(0xFFF7EBD0), Color(0xCCFFE066), Color(0xFF2B2308)),
        NoteThemePalette("green",  "薄荷绿", Color(0xFFEAF7EE), Color(0xFFD6EEDF), Color(0xFFB6D9C4), Color(0xFF2E9E63), Color(0xFF1E2D24), Color(0xFF5B7565), Color(0xFFDCF0E3), Color(0xCCFFE066), Color(0xFF1D291F)),
        NoteThemePalette("blue",   "晴空蓝", Color(0xFFEBF4FD), Color(0xFFD7E9FB), Color(0xFFB4D2F0), Color(0xFF2B7CD3), Color(0xFF1D2936), Color(0xFF5A6E82), Color(0xFFDCEBFA), Color(0xCCFFE066), Color(0xFF1A2530)),
        NoteThemePalette("pink",   "樱花粉", Color(0xFFFCEFF4), Color(0xFFF7DCE7), Color(0xFFE6BBD0), Color(0xFFD45588), Color(0xFF332029), Color(0xFF7D5D6C), Color(0xFFF6E1EA), Color(0xCCFFE066), Color(0xFF2E1A22)),
        NoteThemePalette("purple", "薰衣紫", Color(0xFFF3EEFC), Color(0xFFE5DAF8), Color(0xFFCAB7EB), Color(0xFF7B52C7), Color(0xFF261F33), Color(0xFF6B5F80), Color(0xFFE9E0F7), Color(0xCCFFE066), Color(0xFF241B30)),
        NoteThemePalette("white",  "极简白", Color(0xFFFAFAFC), Color(0xFFF0F1F5), Color(0xFFD8DCE6), Color(0xFF4A63E7), Color(0xFF1F2329), Color(0xFF6B7280), Color(0xFFF1F2F6), Color(0xCCFFE066), Color(0xFF1F2329)),
        NoteThemePalette("dark",   "深空夜", Color(0xFF1F232A), Color(0xFF282D37), Color(0xFF3B4252), Color(0xFF61AFEF), Color(0xFFE6E9EF), Color(0xFF9AA4B2), Color(0xFF2B313C), Color(0x88D9A62E), Color(0xFFFFF6D6), isDark = true)
    )

    val darkThemes = listOf(
        NoteThemePalette("yellow", "暖阳黄", Color(0xFF27241B), Color(0xFF332E21), Color(0xFF4A422D), Color(0xFFE0A83A), Color(0xFFEDE7D5), Color(0xFFA89F86), Color(0xFF312D21), Color(0x88C9961E), Color(0xFFFFF7D6), isDark = true),
        NoteThemePalette("green",  "薄荷绿", Color(0xFF1B2720), Color(0xFF223329), Color(0xFF324C3D), Color(0xFF47B87A), Color(0xFFE0EFE6), Color(0xFF8FA999), Color(0xFF233229), Color(0x88C9961E), Color(0xFFFFF7D6), isDark = true),
        NoteThemePalette("blue",   "晴空蓝", Color(0xFF1A222C), Color(0xFF222D3B), Color(0xFF324359), Color(0xFF5AA0F2), Color(0xFFE2ECF7), Color(0xFF8FA2B8), Color(0xFF232E3C), Color(0x88C9961E), Color(0xFFFFF7D6), isDark = true),
        NoteThemePalette("pink",   "樱花粉", Color(0xFF2A1E24), Color(0xFF382730), Color(0xFF523846), Color(0xFFE578A6), Color(0xFFF2E4EA), Color(0xFFB093A0), Color(0xFF35252D), Color(0x88C9961E), Color(0xFFFFF7D6), isDark = true),
        NoteThemePalette("purple", "薰衣紫", Color(0xFF221E2C), Color(0xFF2D273B), Color(0xFF443B59), Color(0xFF9D7AE8), Color(0xFFE9E4F5), Color(0xFF9F96B5), Color(0xFF2C2639), Color(0x88C9961E), Color(0xFFFFF7D6), isDark = true),
        NoteThemePalette("white",  "极简白", Color(0xFF202329), Color(0xFF2A2E36), Color(0xFF3E4451), Color(0xFF6C85F5), Color(0xFFE5E8EE), Color(0xFF959DA8), Color(0xFF2B2F38), Color(0x88C9961E), Color(0xFFFFF7D6), isDark = true),
        NoteThemePalette("dark",   "深空夜", Color(0xFF181B20), Color(0xFF21252C), Color(0xFF343A46), Color(0xFF61AFEF), Color(0xFFE6E9EF), Color(0xFF909AA8), Color(0xFF232830), Color(0x88C9961E), Color(0xFFFFF7D6), isDark = true)
    )

    fun get(key: String?, globalDarkMode: Boolean): NoteThemePalette {
        val list = if (globalDarkMode) darkThemes else lightThemes
        return list.firstOrNull { it.key.equals(key, ignoreCase = true) } ?: list.first()
    }
}

enum class ConflictStrategy {
    KEEP_BOTH,
    OVERWRITE,
    SKIP
}

data class BackupPreview(
    val formatVersion: Int,
    val appVersion: String,
    val exportedAt: String,
    val noteCount: Int,
    val imageCount: Int,
    val conflictCount: Int
)

data class ImportSummary(
    val added: Int,
    val updated: Int,
    val duplicated: Int,
    val skipped: Int,
    val imagesImported: Int,
    val preBackupPath: String
)

data class AppPrefs(
    val isDarkMode: Boolean = false,
    val customGroups: List<String> = emptyList(),
    val autoCheckUpdates: Boolean = true,
    val lastUpdateCheckEpochMs: Long = 0L,
    val skippedUpdateVersion: String = ""
)
