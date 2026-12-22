package com.wiking.stickynotespro.update

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.Settings
import androidx.core.content.FileProvider
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.isActive
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import java.io.File
import java.io.FileInputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest
import kotlin.coroutines.coroutineContext

data class SemVer(val major: Int, val minor: Int, val patch: Int) : Comparable<SemVer> {
    override fun compareTo(other: SemVer): Int {
        if (major != other.major) return major.compareTo(other.major)
        if (minor != other.minor) return minor.compareTo(other.minor)
        return patch.compareTo(other.patch)
    }

    override fun toString(): String = "$major.$minor.$patch"
}

data class ReleaseAsset(
    val name: String,
    val downloadUrl: String,
    val size: Long,
    val digest: String?
)

data class AndroidReleaseInfo(
    val releaseTag: String,
    val androidVersion: SemVer,
    val notes: String,
    val htmlUrl: String,
    val apkDownloadUrl: String?,
    val apkSize: Long,
    val expectedSha256: String?
) {
    val androidVersionString: String get() = androidVersion.toString()
}

data class FallbackMirror(
    val version: String,
    val lanzouUrl: String,
    val extractCode: String
)

object UpdateManager {
    const val REPO_SLUG = "wiking1233/StickyNotesPro"
    const val LATEST_RELEASE_API_URL = "https://api.github.com/repos/$REPO_SLUG/releases/latest"
    const val REMOTE_UPDATE_MANIFEST_URL = "https://raw.githubusercontent.com/$REPO_SLUG/main/docs/update.json"
    private const val DAY_MS = 24L * 60L * 60L * 1000L

    // Built-in fallback mirror (used when docs/update.json cannot be reached)
    val builtInAndroidMirror = FallbackMirror(
        version = "1.0.0",
        lanzouUrl = "https://wwaoy.lanzoup.com/iWC2o4khstqf",
        extractCode = "7va7"
    )

    private val json = Json { ignoreUnknownKeys = true; isLenient = true }
    private val bodyVersionRegex = Regex("(?im)^\\s*Android(?:[-_ ]?Version)?\\s*[:：]\\s*v?(\\d+\\.\\d+(?:\\.\\d+)?)")
    private val assetVersionRegex = Regex("(?i)StickyNotesPro-Android-v?(\\d+\\.\\d+(?:\\.\\d+)?)\\.apk$")

    fun parseSemVer(raw: String?): SemVer {
        val clean = (raw ?: "").trim().trimStart('v', 'V').substringBefore('-')
        val parts = clean.split('.').filter { it.isNotBlank() }
        val maj = parts.getOrNull(0)?.toIntOrNull() ?: 0
        val min = parts.getOrNull(1)?.toIntOrNull() ?: 0
        val pat = parts.getOrNull(2)?.toIntOrNull() ?: 0
        return SemVer(maj, min, pat)
    }

    fun compareSemVer(a: String, b: String): Int = parseSemVer(a).compareTo(parseSemVer(b))

    fun shouldAutoCheck(enabled: Boolean, lastCheckEpochMs: Long, nowEpochMs: Long): Boolean {
        if (!enabled) return false
        if (lastCheckEpochMs <= 0L) return true
        return (nowEpochMs - lastCheckEpochMs) >= DAY_MS
    }

    fun shouldNotifyUpdate(currentVersion: String, release: AndroidReleaseInfo, skippedVersion: String): Boolean {
        if (release.androidVersion <= parseSemVer(currentVersion)) return false
        if (skippedVersion.isNotBlank() && parseSemVer(skippedVersion) == release.androidVersion) return false
        return true
    }

    fun parseExpectedSha256(digest: String?): String? {
        if (digest.isNullOrBlank()) return null
        val trimmed = digest.trim().removePrefix("sha256:").removePrefix("SHA256:").trim()
        return if (trimmed.length == 64 && trimmed.all { it.isDigit() || it in 'a'..'f' || it in 'A'..'F' }) {
            trimmed.lowercase()
        } else null
    }

    fun matchAndroidApkAsset(assets: List<ReleaseAsset>): ReleaseAsset? {
        return assets.firstOrNull { assetVersionRegex.containsMatchIn(it.name) }
            ?: assets.firstOrNull { it.name.contains("android", ignoreCase = true) && it.name.endsWith(".apk", ignoreCase = true) }
            ?: assets.firstOrNull { it.name.endsWith(".apk", ignoreCase = true) }
    }

    fun parseAndroidVersionFromRelease(body: String, assets: List<ReleaseAsset>, fallbackTag: String): SemVer {
        // Priority 1: explicit line in Release notes body ("Android: 1.1.0" or "Android-Version: 1.1.0")
        bodyVersionRegex.find(body)?.groupValues?.getOrNull(1)?.let { return parseSemVer(it) }
        // Priority 2: APK asset file name ("StickyNotesPro-Android-v1.1.0.apk")
        val matchedAsset = matchAndroidApkAsset(assets)
        if (matchedAsset != null) {
            assetVersionRegex.find(matchedAsset.name)?.groupValues?.getOrNull(1)?.let { return parseSemVer(it) }
        }
        // Priority 3: Release tag fallback
        return parseSemVer(fallbackTag)
    }

    fun parseLatestReleaseJson(rawJson: String): AndroidReleaseInfo {
        val root = json.parseToJsonElement(rawJson).jsonObject
        val tag = (root["tag_name"] as? JsonPrimitive)?.contentOrNull.orEmpty()
        if (tag.isBlank()) throw IllegalArgumentException("GitHub Release 响应缺少 tag_name")

        val body = (root["body"] as? JsonPrimitive)?.contentOrNull.orEmpty()
        val htmlUrl = (root["html_url"] as? JsonPrimitive)?.contentOrNull
            ?: "https://github.com/$REPO_SLUG/releases"

        val assets = (root["assets"] as? JsonArray)?.mapNotNull { el ->
            val obj = el as? JsonObject ?: return@mapNotNull null
            val name = (obj["name"] as? JsonPrimitive)?.contentOrNull ?: return@mapNotNull null
            val url = (obj["browser_download_url"] as? JsonPrimitive)?.contentOrNull ?: return@mapNotNull null
            val size = (obj["size"] as? JsonPrimitive)?.longOrNull ?: 0L
            val digest = (obj["digest"] as? JsonPrimitive)?.contentOrNull
            ReleaseAsset(name, url, size, digest)
        }.orEmpty()

        val matched = matchAndroidApkAsset(assets)
        val androidVer = parseAndroidVersionFromRelease(body, assets, tag)

        return AndroidReleaseInfo(
            releaseTag = tag,
            androidVersion = androidVer,
            notes = body,
            htmlUrl = htmlUrl,
            apkDownloadUrl = matched?.downloadUrl,
            apkSize = matched?.size ?: 0L,
            expectedSha256 = parseExpectedSha256(matched?.digest)
        )
    }

    fun sha256OfFile(file: File): String {
        val md = MessageDigest.getInstance("SHA-256")
        val buf = ByteArray(64 * 1024)
        FileInputStream(file).use { input ->
            while (true) {
                val n = input.read(buf)
                if (n <= 0) break
                md.update(buf, 0, n)
            }
        }
        return md.digest().joinToString("") { "%02x".format(it) }
    }

    fun verifyFileSha256(file: File, expectedSha256: String?): Boolean {
        val expected = parseExpectedSha256(expectedSha256) ?: return false
        return sha256OfFile(file).equals(expected, ignoreCase = true)
    }

    suspend fun checkLatestRelease(currentVersionName: String): AndroidReleaseInfo = withContext(Dispatchers.IO) {
        val conn = (URL(LATEST_RELEASE_API_URL).openConnection() as HttpURLConnection).apply {
            requestMethod = "GET"
            connectTimeout = 10_000
            readTimeout = 15_000
            setRequestProperty("Accept", "application/vnd.github+json")
            setRequestProperty("User-Agent", "StickyNotesPro-Android/$currentVersionName")
        }
        try {
            val code = conn.responseCode
            if (code !in 200..299) {
                throw IllegalStateException("GitHub API 返回 HTTP $code")
            }
            val text = conn.inputStream.bufferedReader(Charsets.UTF_8).use { it.readText() }
            parseLatestReleaseJson(text)
        } finally {
            conn.disconnect()
        }
    }

    suspend fun fetchFallbackMirror(currentVersionName: String): FallbackMirror = withContext(Dispatchers.IO) {
        runCatching {
            val conn = (URL(REMOTE_UPDATE_MANIFEST_URL).openConnection() as HttpURLConnection).apply {
                requestMethod = "GET"
                connectTimeout = 8_000
                readTimeout = 10_000
                setRequestProperty("User-Agent", "StickyNotesPro-Android/$currentVersionName")
            }
            try {
                if (conn.responseCode in 200..299) {
                    val root = json.parseToJsonElement(
                        conn.inputStream.bufferedReader(Charsets.UTF_8).use { it.readText() }
                    ).jsonObject
                    val androidObj = root["android"]?.jsonObject
                    if (androidObj != null) {
                        val ver = androidObj["version"]?.jsonPrimitive?.contentOrNull ?: builtInAndroidMirror.version
                        val url = androidObj["lanzouUrl"]?.jsonPrimitive?.contentOrNull ?: builtInAndroidMirror.lanzouUrl
                        val code = androidObj["extractCode"]?.jsonPrimitive?.contentOrNull ?: builtInAndroidMirror.extractCode
                        if (url.isNotBlank()) return@withContext FallbackMirror(ver, url, code)
                    }
                }
            } finally {
                conn.disconnect()
            }
        }
        builtInAndroidMirror
    }

    suspend fun downloadAndVerifyApk(
        context: Context,
        release: AndroidReleaseInfo,
        currentVersionName: String,
        onProgress: (downloaded: Long, total: Long) -> Unit
    ): File = withContext(Dispatchers.IO) {
        val url = release.apkDownloadUrl ?: throw IllegalStateException("该 Release 未包含可下载的 APK 文件")
        val updatesDir = File(context.cacheDir, "updates").apply { mkdirs() }
        // Remove stale APKs before downloading
        updatesDir.listFiles()?.forEach { runCatching { it.delete() } }

        val targetApk = File(updatesDir, "StickyNotesPro-Android-v${release.androidVersionString}.apk")
        val conn = (URL(url).openConnection() as HttpURLConnection).apply {
            requestMethod = "GET"
            instanceFollowRedirects = true
            connectTimeout = 12_000
            readTimeout = 25_000
            setRequestProperty("User-Agent", "StickyNotesPro-Android/$currentVersionName")
        }

        try {
            if (conn.responseCode !in 200..299) {
                throw IllegalStateException("下载失败，HTTP ${conn.responseCode}")
            }
            val total = conn.contentLengthLong.takeIf { it > 0L } ?: release.apkSize
            var downloaded = 0L
            conn.inputStream.use { input ->
                targetApk.outputStream().use { output ->
                    val buffer = ByteArray(64 * 1024)
                    while (coroutineContext.isActive) {
                        val n = input.read(buffer)
                        if (n <= 0) break
                        output.write(buffer, 0, n)
                        downloaded += n
                        onProgress(downloaded, total)
                    }
                }
            }

            if (!coroutineContext.isActive) {
                runCatching { targetApk.delete() }
                throw kotlinx.coroutines.CancellationException("用户取消下载")
            }

            if (!release.expectedSha256.isNullOrBlank()) {
                val actual = sha256OfFile(targetApk)
                if (!actual.equals(release.expectedSha256, ignoreCase = true)) {
                    runCatching { targetApk.delete() }
                    throw IllegalStateException("APK SHA-256 校验失败，已自动删除（期望 ${release.expectedSha256.take(12)}…，实际 ${actual.take(12)}…）")
                }
            }

            targetApk
        } catch (t: Throwable) {
            runCatching { if (targetApk.exists()) targetApk.delete() }
            throw t
        } finally {
            conn.disconnect()
        }
    }

    fun canRequestPackageInstalls(context: Context): Boolean {
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            context.packageManager.canRequestPackageInstalls()
        } else true
    }

    fun openUnknownSourcesSettings(context: Context) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val intent = Intent(
                Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                Uri.parse("package:${context.packageName}")
            ).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            context.startActivity(intent)
        }
    }

    fun launchApkInstaller(context: Context, apkFile: File) {
        val uri = FileProvider.getUriForFile(
            context,
            "${context.packageName}.fileprovider",
            apkFile
        )
        val intent = Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(uri, "application/vnd.android.package-archive")
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        }
        context.startActivity(intent)
    }

    fun summarizeNotes(notes: String, maxChars: Int = 500): String {
        val clean = notes.replace("\r\n", "\n").trim()
        if (clean.isEmpty()) return "包含最新功能优化与修复。"
        return if (clean.length > maxChars) clean.take(maxChars).trimEnd() + "…" else clean
    }
}
