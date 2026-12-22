package com.wiking.stickynotespro.widget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.widget.RemoteViews
import com.wiking.stickynotespro.MainActivity
import com.wiking.stickynotespro.R
import com.wiking.stickynotespro.data.NoteRepository

class StickyNoteWidgetProvider : AppWidgetProvider() {

    override fun onUpdate(
        context: Context,
        appWidgetManager: AppWidgetManager,
        appWidgetIds: IntArray
    ) {
        val repo = NoteRepository(context)
        val notes = repo.loadNotes()
        val topNote = notes.sortedWith(
            compareByDescending<com.wiking.stickynotespro.model.NoteItem> { it.isPinned }
                .thenByDescending { it.updatedAt }
        ).firstOrNull()

        for (appWidgetId in appWidgetIds) {
            val views = RemoteViews(context.packageName, R.layout.widget_sticky_note)
            if (topNote != null) {
                views.setTextViewText(R.id.widget_title, topNote.displayTitle)
                val preview = topNote.content
                    .replace(Regex("!\\[[^\\]]*]\\([^)]+\\)"), "[图片]")
                    .replace(Regex("==([^=]+)=="), "$1")
                    .trim()
                    .ifBlank { "（空便签）" }
                views.setTextViewText(R.id.widget_content, preview)
                val (done, total) = topNote.todoProgress
                val meta = buildString {
                    if (topNote.isPinned) append("置顶 · ")
                    if (total > 0) append("待办 $done/$total · ")
                    if (topNote.group.isNotBlank()) append(topNote.group) else append("点击打开编辑")
                }
                views.setTextViewText(R.id.widget_meta, meta)
            } else {
                views.setTextViewText(R.id.widget_title, "StickyNotes Pro")
                views.setTextViewText(R.id.widget_content, "点击新建第一条便签")
                views.setTextViewText(R.id.widget_meta, "暂无便签")
            }

            val intent = Intent(context, MainActivity::class.java).apply {
                flags = Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP
                if (topNote != null) putExtra(EXTRA_NOTE_ID, topNote.id)
            }
            val pendingIntent = PendingIntent.getActivity(
                context,
                appWidgetId,
                intent,
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            )
            views.setOnClickPendingIntent(R.id.widget_root, pendingIntent)
            appWidgetManager.updateAppWidget(appWidgetId, views)
        }
    }

    companion object {
        const val EXTRA_NOTE_ID = "extra_note_id"

        fun requestRefresh(context: Context) {
            val manager = AppWidgetManager.getInstance(context)
            val ids = manager.getAppWidgetIds(ComponentName(context, StickyNoteWidgetProvider::class.java))
            if (ids.isNotEmpty()) {
                val intent = Intent(context, StickyNoteWidgetProvider::class.java).apply {
                    action = AppWidgetManager.ACTION_APPWIDGET_UPDATE
                    putExtra(AppWidgetManager.EXTRA_APPWIDGET_IDS, ids)
                }
                context.sendBroadcast(intent)
            }
        }
    }
}
