package com.wiking.stickynotespro.ui

import android.content.Context
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.ImageDecoder
import android.graphics.Movie
import android.graphics.drawable.AnimatedImageDrawable
import android.os.Build
import android.os.SystemClock
import android.view.View
import android.widget.ImageView
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import com.wiking.stickynotespro.model.NoteThemePalette
import java.io.File

private val INLINE_IMAGE_REGEX = Regex("^!\\[([^\\]]*)]\\(([^)]+)\\)$")

sealed class EditorSegment {
    data class TextBlock(val text: String) : EditorSegment()
    data class ImageBlock(
        val alt: String,
        val path: String,
        val rawMarkdown: String
    ) : EditorSegment()
}

fun splitContentIntoEditorSegments(content: String): List<EditorSegment> {
    val normalized = content.replace("\r\n", "\n")
    val lines = normalized.split('\n')
    val segments = mutableListOf<EditorSegment>()
    val textBuffer = mutableListOf<String>()

    fun flushText() {
        if (textBuffer.isNotEmpty()) {
            segments.add(EditorSegment.TextBlock(textBuffer.joinToString("\n")))
            textBuffer.clear()
        }
    }

    for (line in lines) {
        val trimmed = line.trim()
        val match = INLINE_IMAGE_REGEX.matchEntire(trimmed)
        if (match != null) {
            flushText()
            segments.add(
                EditorSegment.ImageBlock(
                    alt = match.groupValues[1],
                    path = match.groupValues[2].trim(),
                    rawMarkdown = trimmed
                )
            )
        } else {
            textBuffer.add(line)
        }
    }
    flushText()

    if (segments.isEmpty()) {
        segments.add(EditorSegment.TextBlock(""))
    }
    return segments
}

fun joinEditorSegments(segments: List<EditorSegment>): String {
    return segments.joinToString("\n") { seg ->
        when (seg) {
            is EditorSegment.TextBlock -> seg.text
            is EditorSegment.ImageBlock -> seg.rawMarkdown
        }
    }
}

@Composable
fun NoteImageView(
    file: File,
    alt: String,
    theme: NoteThemePalette,
    modifier: Modifier = Modifier
) {
    val exists = remember(file.absolutePath, file.lastModified()) { file.exists() && file.isFile }
    if (!exists) {
        Box(
            modifier = modifier
                .fillMaxWidth()
                .clip(RoundedCornerShape(10.dp))
                .background(theme.surface)
                .border(1.dp, theme.border, RoundedCornerShape(10.dp))
                .padding(12.dp)
        ) {
            Text(
                text = "图片未找到：${file.name}",
                color = theme.mutedForeground,
                fontSize = 12.sp
            )
        }
        return
    }

    val isAnimatedCandidate = remember(file.absolutePath) {
        val ext = file.extension.lowercase()
        ext == "gif" || ext == "webp"
    }

    if (isAnimatedCandidate && Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
        AndroidView(
            modifier = modifier
                .fillMaxWidth()
                .heightIn(min = 120.dp, max = 300.dp)
                .clip(RoundedCornerShape(12.dp))
                .border(1.dp, theme.border, RoundedCornerShape(12.dp)),
            factory = { ctx ->
                ImageView(ctx).apply {
                    adjustViewBounds = true
                    scaleType = ImageView.ScaleType.FIT_CENTER
                    contentDescription = alt.ifBlank { "便签动图" }
                }
            },
            update = { imageView ->
                val currentKey = "${file.absolutePath}:${file.lastModified()}"
                if (imageView.tag == currentKey) {
                    (imageView.drawable as? AnimatedImageDrawable)?.let {
                        if (!it.isRunning) it.start()
                    }
                    return@AndroidView
                }
                imageView.tag = currentKey
                runCatching {
                    val source = ImageDecoder.createSource(file)
                    val drawable = ImageDecoder.decodeDrawable(source)
                    imageView.setImageDrawable(drawable)
                    if (drawable is AnimatedImageDrawable) {
                        drawable.repeatCount = AnimatedImageDrawable.REPEAT_INFINITE
                        drawable.start()
                    }
                }.onFailure {
                    val bmp = BitmapFactory.decodeFile(file.absolutePath)
                    if (bmp != null) imageView.setImageBitmap(bmp)
                }
            }
        )
        return
    }

    if (file.extension.equals("gif", ignoreCase = true)) {
        AndroidView(
            modifier = modifier
                .fillMaxWidth()
                .heightIn(min = 120.dp, max = 280.dp)
                .clip(RoundedCornerShape(12.dp))
                .border(1.dp, theme.border, RoundedCornerShape(12.dp)),
            factory = { ctx -> LegacyGifView(ctx) },
            update = { view -> view.setGifFile(file) }
        )
        return
    }

    val bitmap = remember(file.absolutePath, file.lastModified()) {
        runCatching { BitmapFactory.decodeFile(file.absolutePath)?.asImageBitmap() }.getOrNull()
    }
    if (bitmap != null) {
        Image(
            bitmap = bitmap,
            contentDescription = alt.ifBlank { "便签图片" },
            modifier = modifier
                .fillMaxWidth()
                .heightIn(max = 300.dp)
                .clip(RoundedCornerShape(12.dp))
                .border(1.dp, theme.border, RoundedCornerShape(12.dp)),
            contentScale = ContentScale.FillWidth
        )
    } else {
        Box(
            modifier = modifier
                .fillMaxWidth()
                .clip(RoundedCornerShape(10.dp))
                .background(theme.surface)
                .border(1.dp, theme.border, RoundedCornerShape(10.dp))
                .padding(12.dp)
        ) {
            Text(
                text = "图片解码失败：${file.name}",
                color = theme.mutedForeground,
                fontSize = 12.sp
            )
        }
    }
}

@Suppress("DEPRECATION")
private class LegacyGifView(context: Context) : View(context) {
    private var movie: Movie? = null
    private var startTimeMs: Long = 0L
    private var currentPath: String = ""

    fun setGifFile(file: File) {
        val key = "${file.absolutePath}:${file.lastModified()}"
        if (currentPath == key) return
        currentPath = key
        movie = runCatching { Movie.decodeFile(file.absolutePath) }.getOrNull()
        startTimeMs = SystemClock.uptimeMillis()
        requestLayout()
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val m = movie ?: return
        if (m.width() <= 0 || m.height() <= 0) return

        val now = SystemClock.uptimeMillis()
        val duration = m.duration().let { if (it <= 0) 1000 else it }
        val relTime = ((now - startTimeMs) % duration).toInt()
        m.setTime(relTime)

        val scale = minOf(width.toFloat() / m.width(), height.toFloat() / m.height())
        val dx = (width - m.width() * scale) / 2f
        val dy = (height - m.height() * scale) / 2f
        canvas.save()
        canvas.translate(dx, dy)
        canvas.scale(scale, scale)
        m.draw(canvas, 0f, 0f)
        canvas.restore()
        postInvalidateOnAnimation()
    }
}
