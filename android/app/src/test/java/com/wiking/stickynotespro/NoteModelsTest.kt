package com.wiking.stickynotespro

import com.wiking.stickynotespro.data.NoteRepository
import com.wiking.stickynotespro.model.AppPrefs
import com.wiking.stickynotespro.model.ConflictStrategy
import com.wiking.stickynotespro.model.NoteItem
import com.wiking.stickynotespro.ui.EditorSegment
import com.wiking.stickynotespro.ui.joinEditorSegments
import com.wiking.stickynotespro.ui.splitContentIntoEditorSegments
import com.wiking.stickynotespro.update.UpdateManager
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.nio.file.Files

class NoteModelsTest {

    @Test
    fun summarizeTitle_stripsMarkdownAndTruncates() {
        assertEquals("新便签", NoteItem.summarizeTitleFromContent(""))
        assertEquals("买牛奶", NoteItem.summarizeTitleFromContent("- [ ] ==买牛奶=="))
        assertEquals("重点事项", NoteItem.summarizeTitleFromContent("# **重点事项**"))
        val longTitle = NoteItem.summarizeTitleFromContent("这是一个非常非常非常非常非常非常非常非常长的标题文本")
        assertTrue(longTitle.endsWith("…"))
        assertEquals(21, longTitle.length)
    }

    @Test
    fun todoProgressAndToggle_roundTrip() {
        val note = NoteItem(content = "- [ ] A\n- [x] B\n- [X] C")
        assertEquals(2 to 3, note.todoProgress)
        assertTrue(note.hasUnfinishedTodos)

        val toggled = NoteItem.toggleTodoAtLine(note.content, 0)
        val after = note.copy(content = toggled)
        assertEquals(3 to 3, after.todoProgress)
        assertFalse(after.hasUnfinishedTodos)
    }

    @Test
    fun desktopJson_preservesDesktopOnlyFieldsAndHandlesNaN() {
        val raw = """
            {
              "Id": "abc123",
              "Title": "桌面便签",
              "IsCustomTitle": true,
              "Content": "正文",
              "ColorKey": "green",
              "Group": "工作",
              "Tags": ["重要"],
              "IsPinned": true,
              "IsTopmost": true,
              "Opacity": 0.85,
              "Left": NaN,
              "Top": NaN,
              "Width": 400,
              "Height": 500,
              "CreatedAt": "2026-12-22T10:00:00",
              "UpdatedAt": "2026-12-22T11:00:00"
            }
        """.trimIndent()

        val json = Json { allowSpecialFloatingPointValues = true; isLenient = true }
        val parsed = NoteItem.fromDesktopJsonObject(json.parseToJsonElement(raw).jsonObject)
        assertEquals("abc123", parsed.id)
        assertEquals("green", parsed.colorKey)
        assertTrue(parsed.isPinned)
        assertTrue(parsed.extraDesktopFields.containsKey("IsTopmost"))
        assertTrue(parsed.extraDesktopFields.containsKey("Width"))

        val out = parsed.toDesktopJsonObject()
        assertEquals("0.85", out["Opacity"].toString())
        assertEquals("400", out["Width"].toString())
    }

    @Test
    fun zipExportImport_roundTripWithKeepBoth() {
        val srcDir = Files.createTempDirectory("snp_android_src").toFile()
        val dstDir = Files.createTempDirectory("snp_android_dst").toFile()
        try {
            val srcRepo = NoteRepository(srcDir)
            val srcNotes = listOf(
                NoteItem(id = "same1", title = "源便签", content = "你好"),
                NoteItem(id = "only2", title = "仅源有", content = "世界")
            )
            val bytesOut = ByteArrayOutputStream()
            srcRepo.exportBackupZip(bytesOut, srcNotes, AppPrefs(customGroups = listOf("导入组")))
            val zipBytes = bytesOut.toByteArray()

            val dstRepo = NoteRepository(dstDir)
            val current = mutableListOf(NoteItem(id = "same1", title = "本地便签", content = "保留"))
            dstRepo.saveNotes(current)

            val preview = dstRepo.inspectBackupZip(ByteArrayInputStream(zipBytes), current)
            assertEquals(2, preview.noteCount)
            assertEquals(1, preview.conflictCount)

            val (nextPrefs, summary) = dstRepo.importBackupZip(
                openZipStream = { ByteArrayInputStream(zipBytes) },
                currentNotes = current,
                currentPrefs = AppPrefs(),
                strategy = ConflictStrategy.KEEP_BOTH
            )
            assertEquals(1, summary.added)
            assertEquals(1, summary.duplicated)
            assertEquals(3, current.size)
            assertTrue(nextPrefs.customGroups.contains("导入组"))
        } finally {
            srcDir.deleteRecursively()
            dstDir.deleteRecursively()
        }
    }

    @Test
    fun imageMarkdownSplitAndJoin_preservesExactFormat() {
        val raw = "第一行\n![图片](images/img_20261222_163331_2a78f7.gif)\n中间文字\n![图2](images/photo.png)"
        val segments = splitContentIntoEditorSegments(raw)
        assertEquals(4, segments.size)
        assertTrue(segments[0] is EditorSegment.TextBlock)
        assertTrue(segments[1] is EditorSegment.ImageBlock)
        assertEquals("images/img_20261222_163331_2a78f7.gif", (segments[1] as EditorSegment.ImageBlock).path)
        assertEquals("images/photo.png", (segments[3] as EditorSegment.ImageBlock).path)
        assertEquals(raw, joinEditorSegments(segments))
    }

    @Test
    fun resolveImageFile_handlesRelativeSeparatorsAndTraversal() {
        val dir = Files.createTempDirectory("snp_img_path").toFile()
        try {
            val repo = NoteRepository(dir)
            val f1 = repo.resolveImageFile("images/a.gif")
            val f2 = repo.resolveImageFile("./images\\a.gif")
            val f3 = repo.resolveImageFile("<images/a.gif>")
            assertEquals(f1.canonicalPath, f2.canonicalPath)
            assertEquals(f1.canonicalPath, f3.canonicalPath)
            assertTrue(f1.canonicalPath.startsWith(repo.imagesDir.canonicalPath))

            val safe = repo.resolveImageFile("../../evil.png")
            assertTrue(safe.canonicalPath.startsWith(repo.imagesDir.canonicalPath))
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test
    fun updateManager_versionCompareThrottleAndSkip() {
        assertTrue(UpdateManager.compareSemVer("1.1.0", "1.0.0") > 0)
        assertEquals(0, UpdateManager.compareSemVer("v1.1.0", "1.1.0"))
        assertTrue(UpdateManager.compareSemVer("1.0.9", "1.1.0") < 0)

        val now = 1_800_000_000_000L
        assertFalse(UpdateManager.shouldAutoCheck(false, 0L, now))
        assertTrue(UpdateManager.shouldAutoCheck(true, 0L, now))
        assertFalse(UpdateManager.shouldAutoCheck(true, now - 60_000L, now))
        assertTrue(UpdateManager.shouldAutoCheck(true, now - 25L * 3600_000L, now))

        val sampleJson = """
            {
              "tag_name": "v1.9.0",
              "html_url": "https://github.com/wiking1233/StickyNotesPro/releases/tag/v1.9.0",
              "body": "桌面 1.9.0\nAndroid: 1.1.0\n新增自动更新",
              "assets": [
                {
                  "name": "StickyNotesPro-win-x64.zip",
                  "browser_download_url": "https://example.com/win.zip",
                  "size": 240000,
                  "digest": "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
                },
                {
                  "name": "StickyNotesPro-Android-v1.1.0.apk",
                  "browser_download_url": "https://example.com/app.apk",
                  "size": 10953108,
                  "digest": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
                }
              ]
            }
        """.trimIndent()
        val info = UpdateManager.parseLatestReleaseJson(sampleJson)
        assertEquals("1.1.0", info.androidVersionString)
        assertEquals("https://example.com/app.apk", info.apkDownloadUrl)
        assertEquals("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", info.expectedSha256)
        assertTrue(UpdateManager.shouldNotifyUpdate("1.0.0", info, ""))
        assertFalse(UpdateManager.shouldNotifyUpdate("1.0.0", info, "1.1.0"))
        assertFalse(UpdateManager.shouldNotifyUpdate("1.1.0", info, ""))
    }

    @Test
    fun updateManager_verifySha256AndAssetVersionFallback() {
        val dir = Files.createTempDirectory("snp_upd_sha").toFile()
        try {
            val file = dir.resolve("test.apk")
            file.writeText("hello-apk")
            val sha = UpdateManager.sha256OfFile(file)
            assertTrue(UpdateManager.verifyFileSha256(file, "sha256:$sha"))
            assertFalse(UpdateManager.verifyFileSha256(file, "sha256:${"0".repeat(64)}"))

            val noBodyVersionJson = """
                {
                  "tag_name": "v2.0.0",
                  "body": "普通更新说明",
                  "assets": [
                    {
                      "name": "StickyNotesPro-Android-v1.2.3.apk",
                      "browser_download_url": "https://example.com/v123.apk",
                      "size": 1234
                    }
                  ]
                }
            """.trimIndent()
            val parsed = UpdateManager.parseLatestReleaseJson(noBodyVersionJson)
            assertEquals("1.2.3", parsed.androidVersionString)
        } finally {
            dir.deleteRecursively()
        }
    }
}
