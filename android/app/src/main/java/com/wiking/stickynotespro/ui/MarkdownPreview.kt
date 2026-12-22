package com.wiking.stickynotespro.ui

import android.content.Intent
import android.graphics.BitmapFactory
import android.net.Uri
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.ClickableText
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CheckBox
import androidx.compose.material.icons.filled.CheckBoxOutlineBlank
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.wiking.stickynotespro.model.NoteThemePalette
import java.io.File

private val IMAGE_LINE_REGEX = Regex("^!\\[([^\\]]*)]\\(([^)]+)\\)$")
private val TODO_DONE_LINE = Regex("^\\s*[-*]\\s+\\[[xX]]\\s?(.*)$")
private val TODO_OPEN_LINE = Regex("^\\s*[-*]\\s+\\[\\s]\\s?(.*)$")
private val HEADING_LINE = Regex("^(#{1,3})\\s+(.*)$")
private val BULLET_LINE = Regex("^\\s*[-*+]\\s+(.*)$")
private val QUOTE_LINE = Regex("^>+\\s?(.*)$")
private val INLINE_TOKEN_REGEX = Regex(
    "(==[^=]+==)|(\\*\\*[^*]+\\*\\*)|(\\*[^*]+\\*)|(~~[^~]+~~)|(`[^`]+`)|(\\[[^\\]]+]\\([^)]+\\))"
)

@Composable
fun MarkdownPreview(
    content: String,
    theme: NoteThemePalette,
    resolveImageFile: (String) -> File,
    onToggleTodoLine: (Int) -> Unit,
    modifier: Modifier = Modifier
) {
    val context = LocalContext.current
    val lines = remember(content) { content.replace("\r\n", "\n").split('\n') }

    Column(
        modifier = modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(6.dp)
    ) {
        var inCodeBlock = false
        val codeBuffer = mutableListOf<String>()

        var i = 0
        while (i < lines.size) {
            val raw = lines[i]
            val trimmed = raw.trim()

            if (trimmed.startsWith("```")) {
                if (!inCodeBlock) {
                    inCodeBlock = true
                    codeBuffer.clear()
                } else {
                    inCodeBlock = false
                    CodeBlockCard(codeBuffer.joinToString("\n"), theme)
                }
                i++
                continue
            }

            if (inCodeBlock) {
                codeBuffer.add(raw)
                i++
                continue
            }

            if (trimmed.isEmpty()) {
                Spacer(Modifier.height(4.dp))
                i++
                continue
            }

            if (Regex("^[-*_]{3,}$").matches(trimmed)) {
                HorizontalDivider(
                    modifier = Modifier.padding(vertical = 4.dp),
                    thickness = 1.dp,
                    color = theme.border
                )
                i++
                continue
            }

            val imageMatch = IMAGE_LINE_REGEX.matchEntire(trimmed)
            if (imageMatch != null) {
                val path = imageMatch.groupValues[2].trim()
                val file = remember(path) { resolveImageFile(path) }
                InlineImageBlock(file = file, alt = imageMatch.groupValues[1], theme = theme)
                i++
                continue
            }

            val todoDone = TODO_DONE_LINE.matchEntire(raw)
            val todoOpen = TODO_OPEN_LINE.matchEntire(raw)
            if (todoDone != null || todoOpen != null) {
                val isDone = todoDone != null
                val body = if (isDone) todoDone!!.groupValues[1] else todoOpen!!.groupValues[1]
                val lineIndex = i
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(8.dp))
                        .clickable { onToggleTodoLine(lineIndex) }
                        .padding(vertical = 2.dp, horizontal = 2.dp),
                    verticalAlignment = Alignment.Top
                ) {
                    Icon(
                        imageVector = if (isDone) Icons.Filled.CheckBox else Icons.Filled.CheckBoxOutlineBlank,
                        contentDescription = if (isDone) "已完成" else "未完成",
                        tint = if (isDone) theme.accent else theme.mutedForeground,
                        modifier = Modifier
                            .padding(top = 1.dp)
                            .size(20.dp)
                    )
                    Spacer(Modifier.width(8.dp))
                    InlineRichText(
                        text = body,
                        theme = theme,
                        baseStyle = TextStyle(
                            color = if (isDone) theme.mutedForeground else theme.foreground,
                            fontSize = 15.sp,
                            lineHeight = 22.sp,
                            textDecoration = if (isDone) TextDecoration.LineThrough else TextDecoration.None
                        ),
                        onOpenLink = { url -> openExternalLink(context, url) }
                    )
                }
                i++
                continue
            }

            val headingMatch = HEADING_LINE.matchEntire(trimmed)
            if (headingMatch != null) {
                val level = headingMatch.groupValues[1].length
                val fontSize = when (level) {
                    1 -> 21.sp
                    2 -> 18.sp
                    else -> 16.sp
                }
                InlineRichText(
                    text = headingMatch.groupValues[2],
                    theme = theme,
                    baseStyle = TextStyle(
                        color = theme.foreground,
                        fontSize = fontSize,
                        fontWeight = FontWeight.Bold,
                        lineHeight = (fontSize.value + 7).sp
                    ),
                    onOpenLink = { url -> openExternalLink(context, url) }
                )
                i++
                continue
            }

            val quoteMatch = QUOTE_LINE.matchEntire(trimmed)
            if (quoteMatch != null) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(8.dp))
                        .background(theme.surface)
                        .padding(end = 10.dp, top = 6.dp, bottom = 6.dp)
                ) {
                    Box(
                        modifier = Modifier
                            .width(4.dp)
                            .heightIn(min = 20.dp)
                            .background(theme.accent)
                    )
                    Spacer(Modifier.width(10.dp))
                    InlineRichText(
                        text = quoteMatch.groupValues[1],
                        theme = theme,
                        baseStyle = TextStyle(
                            color = theme.mutedForeground,
                            fontSize = 14.sp,
                            fontStyle = FontStyle.Italic,
                            lineHeight = 21.sp
                        ),
                        onOpenLink = { url -> openExternalLink(context, url) }
                    )
                }
                i++
                continue
            }

            val bulletMatch = BULLET_LINE.matchEntire(raw)
            if (bulletMatch != null) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(start = 6.dp),
                    verticalAlignment = Alignment.Top
                ) {
                    Text("•", color = theme.accent, fontSize = 16.sp, modifier = Modifier.padding(end = 8.dp))
                    InlineRichText(
                        text = bulletMatch.groupValues[1],
                        theme = theme,
                        baseStyle = TextStyle(color = theme.foreground, fontSize = 15.sp, lineHeight = 22.sp),
                        onOpenLink = { url -> openExternalLink(context, url) }
                    )
                }
                i++
                continue
            }

            InlineRichText(
                text = raw,
                theme = theme,
                baseStyle = TextStyle(color = theme.foreground, fontSize = 15.sp, lineHeight = 23.sp),
                onOpenLink = { url -> openExternalLink(context, url) }
            )
            i++
        }

        if (inCodeBlock && codeBuffer.isNotEmpty()) {
            CodeBlockCard(codeBuffer.joinToString("\n"), theme)
        }
    }
}

@Composable
private fun CodeBlockCard(code: String, theme: NoteThemePalette) {
    Box(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(10.dp))
            .background(theme.surface)
            .border(1.dp, theme.border, RoundedCornerShape(10.dp))
            .padding(10.dp)
    ) {
        Text(
            text = code,
            color = theme.foreground,
            fontFamily = FontFamily.Monospace,
            fontSize = 13.sp,
            lineHeight = 19.sp
        )
    }
}

@Composable
private fun InlineImageBlock(file: File, alt: String, theme: NoteThemePalette) {
    val bitmap = remember(file.absolutePath, file.lastModified()) {
        if (file.exists() && file.isFile) {
            runCatching { BitmapFactory.decodeFile(file.absolutePath)?.asImageBitmap() }.getOrNull()
        } else null
    }
    if (bitmap != null) {
        Image(
            bitmap = bitmap,
            contentDescription = alt.ifBlank { "便签图片" },
            modifier = Modifier
                .fillMaxWidth()
                .heightIn(max = 260.dp)
                .clip(RoundedCornerShape(12.dp))
                .border(1.dp, theme.border, RoundedCornerShape(12.dp)),
            contentScale = ContentScale.Crop
        )
    } else {
        Box(
            modifier = Modifier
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
    }
}

@Suppress("DEPRECATION")
@Composable
private fun InlineRichText(
    text: String,
    theme: NoteThemePalette,
    baseStyle: TextStyle,
    onOpenLink: (String) -> Unit
) {
    val annotated = remember(text, theme) { buildInlineAnnotatedString(text, theme) }
    ClickableText(
        text = annotated,
        style = baseStyle,
        onClick = { offset ->
            annotated.getStringAnnotations(tag = "URL", start = offset, end = offset)
                .firstOrNull()?.let { onOpenLink(it.item) }
        }
    )
}

private fun buildInlineAnnotatedString(text: String, theme: NoteThemePalette): AnnotatedString =
    buildAnnotatedString {
        var cursor = 0
        for (match in INLINE_TOKEN_REGEX.findAll(text)) {
            if (match.range.first > cursor) {
                append(text.substring(cursor, match.range.first))
            }
            val token = match.value
            when {
                token.startsWith("==") && token.endsWith("==") -> {
                    pushStyle(SpanStyle(background = theme.highlightBg, color = theme.highlightFg))
                    append(token.substring(2, token.length - 2))
                    pop()
                }
                token.startsWith("**") && token.endsWith("**") -> {
                    pushStyle(SpanStyle(fontWeight = FontWeight.Bold))
                    append(token.substring(2, token.length - 2))
                    pop()
                }
                token.startsWith("*") && token.endsWith("*") -> {
                    pushStyle(SpanStyle(fontStyle = FontStyle.Italic))
                    append(token.substring(1, token.length - 1))
                    pop()
                }
                token.startsWith("~~") && token.endsWith("~~") -> {
                    pushStyle(SpanStyle(textDecoration = TextDecoration.LineThrough, color = theme.mutedForeground))
                    append(token.substring(2, token.length - 2))
                    pop()
                }
                token.startsWith("`") && token.endsWith("`") -> {
                    pushStyle(
                        SpanStyle(
                            fontFamily = FontFamily.Monospace,
                            background = theme.surface,
                            color = theme.accent
                        )
                    )
                    append(token.substring(1, token.length - 1))
                    pop()
                }
                token.startsWith("[") && token.contains("](") && token.endsWith(")") -> {
                    val split = token.indexOf("](")
                    val label = token.substring(1, split)
                    val url = token.substring(split + 2, token.length - 1)
                    pushStringAnnotation(tag = "URL", annotation = url)
                    pushStyle(SpanStyle(color = theme.accent, textDecoration = TextDecoration.Underline))
                    append(label)
                    pop()
                    pop()
                }
                else -> append(token)
            }
            cursor = match.range.last + 1
        }
        if (cursor < text.length) {
            append(text.substring(cursor))
        }
    }

private fun openExternalLink(context: android.content.Context, rawUrl: String) {
    runCatching {
        val url = if (rawUrl.startsWith("http://") || rawUrl.startsWith("https://")) rawUrl else "https://$rawUrl"
        context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
    }
}
