package com.wiking.stickynotespro

import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.Label
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Archive
import androidx.compose.material.icons.filled.CheckBox
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.DarkMode
import androidx.compose.material.icons.filled.DeleteOutline
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material.icons.filled.Image
import androidx.compose.material.icons.filled.Label
import androidx.compose.material.icons.filled.LightMode
import androidx.compose.material.icons.filled.Palette
import androidx.compose.material.icons.filled.PushPin
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.SystemUpdate
import androidx.compose.material.icons.filled.Unarchive
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material.icons.outlined.PushPin
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FloatingActionButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.wiking.stickynotespro.data.NoteRepository
import com.wiking.stickynotespro.model.AppPrefs
import com.wiking.stickynotespro.model.BackupPreview
import com.wiking.stickynotespro.model.ConflictStrategy
import com.wiking.stickynotespro.model.NoteItem
import com.wiking.stickynotespro.model.NoteThemes
import com.wiking.stickynotespro.ui.EditorSegment
import com.wiking.stickynotespro.ui.MarkdownPreview
import com.wiking.stickynotespro.ui.NoteImageView
import com.wiking.stickynotespro.ui.joinEditorSegments
import com.wiking.stickynotespro.ui.splitContentIntoEditorSegments
import com.wiking.stickynotespro.update.AndroidReleaseInfo
import com.wiking.stickynotespro.update.FallbackMirror
import com.wiking.stickynotespro.update.UpdateManager
import com.wiking.stickynotespro.widget.StickyNoteWidgetProvider
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter

class MainActivity : ComponentActivity() {

    private lateinit var repository: NoteRepository
    private val notesState = mutableStateListOf<NoteItem>()
    private var prefsState by mutableStateOf(AppPrefs())
    private var activeNoteIdState by mutableStateOf<String?>(null)
    private var initialPreviewState by mutableStateOf(false)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        repository = NoteRepository(this)
        prefsState = repository.loadPrefs()
        notesState.clear()
        notesState.addAll(repository.loadNotes())

        handleIncomingIntent(intent)

        setContent {
            StickyNotesApp(
                repository = repository,
                notes = notesState,
                prefs = prefsState,
                activeNoteId = activeNoteIdState,
                initialPreview = initialPreviewState,
                onUpdatePrefs = { next ->
                    prefsState = next
                    repository.savePrefs(next)
                },
                onSelectNote = { id, preview ->
                    activeNoteIdState = id
                    initialPreviewState = preview
                },
                onFlushSave = {
                    persistNow()
                },
                onRefreshWidget = {
                    StickyNoteWidgetProvider.requestRefresh(this)
                }
            )
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleIncomingIntent(intent)
    }

    override fun onPause() {
        super.onPause()
        persistNow()
    }

    override fun onStop() {
        super.onStop()
        persistNow()
    }

    private fun persistNow() {
        if (!repository.isWriteBlocked) {
            repository.saveNotes(notesState.toList())
            StickyNoteWidgetProvider.requestRefresh(this)
        }
    }

    private fun handleIncomingIntent(intent: Intent?) {
        if (intent == null) return

        val widgetNoteId = intent.getStringExtra(StickyNoteWidgetProvider.EXTRA_NOTE_ID)
        if (!widgetNoteId.isNullOrBlank() && notesState.any { it.id == widgetNoteId }) {
            activeNoteIdState = widgetNoteId
            initialPreviewState = true
            intent.removeExtra(StickyNoteWidgetProvider.EXTRA_NOTE_ID)
            return
        }

        if (intent.action == Intent.ACTION_SEND && intent.type == "text/plain") {
            val sharedText = intent.getStringExtra(Intent.EXTRA_TEXT)?.trim().orEmpty()
            if (sharedText.isNotEmpty()) {
                val created = NoteItem(
                    content = sharedText,
                    colorKey = "blue",
                    tags = listOf("分享")
                )
                notesState.add(0, created)
                persistNow()
                activeNoteIdState = created.id
                initialPreviewState = false
                Toast.makeText(this, "已从分享创建新便签", Toast.LENGTH_SHORT).show()
                intent.action = null
            }
        }
    }
}

@Composable
private fun StickyNotesApp(
    repository: NoteRepository,
    notes: MutableList<NoteItem>,
    prefs: AppPrefs,
    activeNoteId: String?,
    initialPreview: Boolean,
    onUpdatePrefs: (AppPrefs) -> Unit,
    onSelectNote: (String?, Boolean) -> Unit,
    onFlushSave: () -> Unit,
    onRefreshWidget: () -> Unit
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var saveJob by remember { mutableStateOf<Job?>(null) }

    fun scheduleDebouncedSave() {
        saveJob?.cancel()
        saveJob = scope.launch {
            delay(350)
            onFlushSave()
        }
    }

    val isDark = prefs.isDarkMode
    val colorScheme = if (isDark) {
        darkColorScheme(
            background = Color(0xFF14171D),
            surface = Color(0xFF1D222B),
            primary = Color(0xFF6B8BFF),
            onBackground = Color(0xFFE8ECF4),
            onSurface = Color(0xFFE8ECF4)
        )
    } else {
        lightColorScheme(
            background = Color(0xFFF3F5F9),
            surface = Color.White,
            primary = Color(0xFF3B66F5),
            onBackground = Color(0xFF1E293B),
            onSurface = Color(0xFF1E293B)
        )
    }

    MaterialTheme(colorScheme = colorScheme) {
        val activeNote = activeNoteId?.let { id -> notes.firstOrNull { it.id == id } }

        if (activeNote != null) {
            BackHandler {
                saveJob?.cancel()
                onFlushSave()
                onSelectNote(null, false)
            }
            NoteEditorScreen(
                note = activeNote,
                globalDarkMode = isDark,
                allGroups = (prefs.customGroups + notes.map { it.group })
                    .map { it.trim() }
                    .filter { it.isNotEmpty() }
                    .distinctBy { it.lowercase() },
                startInPreview = initialPreview,
                resolveImageFile = { repository.resolveImageFile(it) },
                onPickImage = { uri -> repository.saveImageFromUri(context, uri) },
                onUpdateNote = { updated ->
                    val idx = notes.indexOfFirst { it.id == updated.id }
                    if (idx >= 0) {
                        notes[idx] = updated.copy(updatedAt = NoteItem.nowIsoString())
                        scheduleDebouncedSave()
                    }
                },
                onAddGroup = { g ->
                    val clean = g.trim()
                    if (clean.isNotEmpty() && prefs.customGroups.none { it.equals(clean, ignoreCase = true) }) {
                        onUpdatePrefs(prefs.copy(customGroups = prefs.customGroups + clean))
                    }
                },
                onDelete = {
                    notes.removeAll { it.id == activeNote.id }
                    saveJob?.cancel()
                    onFlushSave()
                    onSelectNote(null, false)
                },
                onBack = {
                    saveJob?.cancel()
                    onFlushSave()
                    onSelectNote(null, false)
                }
            )
        } else {
            NotesListScreen(
                notes = notes,
                prefs = prefs,
                repository = repository,
                isWriteBlocked = repository.isWriteBlocked,
                statusBanner = if (repository.isWriteBlocked) repository.lastLoadMessage else null,
                onToggleDarkMode = { onUpdatePrefs(prefs.copy(isDarkMode = !isDark)) },
                onNewNote = {
                    val paletteOrder = listOf("yellow", "green", "blue", "pink", "purple", "white")
                    val created = NoteItem(colorKey = paletteOrder[notes.size % paletteOrder.size])
                    notes.add(0, created)
                    onFlushSave()
                    onSelectNote(created.id, false)
                },
                onOpenNote = { note -> onSelectNote(note.id, false) },
                onTogglePin = { note ->
                    val idx = notes.indexOfFirst { it.id == note.id }
                    if (idx >= 0) {
                        notes[idx] = note.copy(isPinned = !note.isPinned, updatedAt = NoteItem.nowIsoString())
                        onFlushSave()
                    }
                },
                onDeleteNote = { note ->
                    notes.removeAll { it.id == note.id }
                    onFlushSave()
                },
                onImported = { nextPrefs ->
                    onUpdatePrefs(nextPrefs)
                    onFlushSave()
                    onRefreshWidget()
                },
                onUpdatePrefs = onUpdatePrefs
            )
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun NotesListScreen(
    notes: MutableList<NoteItem>,
    prefs: AppPrefs,
    repository: NoteRepository,
    isWriteBlocked: Boolean,
    statusBanner: String?,
    onToggleDarkMode: () -> Unit,
    onNewNote: () -> Unit,
    onOpenNote: (NoteItem) -> Unit,
    onTogglePin: (NoteItem) -> Unit,
    onDeleteNote: (NoteItem) -> Unit,
    onImported: (AppPrefs) -> Unit,
    onUpdatePrefs: (AppPrefs) -> Unit
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val isDark = prefs.isDarkMode
    var query by remember { mutableStateOf("") }
    var activeGroup by remember { mutableStateOf("ALL") }
    var activeTag by remember { mutableStateOf<String?>(null) }
    var activeColor by remember { mutableStateOf<String?>(null) }
    var pendingDelete by remember { mutableStateOf<NoteItem?>(null) }

    var pendingImportUri by remember { mutableStateOf<Uri?>(null) }
    var importPreview by remember { mutableStateOf<BackupPreview?>(null) }

    // Auto-update states
    var showUpdateMenu by remember { mutableStateOf(false) }
    var checkingUpdate by remember { mutableStateOf(false) }
    var availableRelease by remember { mutableStateOf<AndroidReleaseInfo?>(null) }
    var downloadJob by remember { mutableStateOf<Job?>(null) }
    var downloadProgress by remember { mutableStateOf<Pair<Long, Long>?>(null) }
    var pendingInstallApk by remember { mutableStateOf<java.io.File?>(null) }
    var showUnknownSourceDialog by remember { mutableStateOf(false) }
    var fallbackMirrorDialog by remember { mutableStateOf<Pair<String, FallbackMirror>?>(null) }

    fun runUpdateCheck(isAutomatic: Boolean) {
        if (checkingUpdate) return
        checkingUpdate = true
        scope.launch {
            runCatching {
                UpdateManager.checkLatestRelease(BuildConfig.VERSION_NAME)
            }.onSuccess { release ->
                checkingUpdate = false
                onUpdatePrefs(prefs.copy(lastUpdateCheckEpochMs = System.currentTimeMillis()))
                val cmp = UpdateManager.compareSemVer(release.androidVersionString, BuildConfig.VERSION_NAME)
                if (cmp <= 0) {
                    if (!isAutomatic) {
                        Toast.makeText(
                            context,
                            "当前已是最新版本（v${BuildConfig.VERSION_NAME}）",
                            Toast.LENGTH_SHORT
                        ).show()
                    }
                } else if (!isAutomatic || UpdateManager.shouldNotifyUpdate(
                        BuildConfig.VERSION_NAME,
                        release,
                        prefs.skippedUpdateVersion
                    )
                ) {
                    availableRelease = release
                }
            }.onFailure { ex ->
                checkingUpdate = false
                if (!isAutomatic) {
                    val mirror = UpdateManager.fetchFallbackMirror(BuildConfig.VERSION_NAME)
                    fallbackMirrorDialog = (ex.message ?: "网络连接失败") to mirror
                }
            }
        }
    }

    LaunchedEffect(Unit) {
        if (UpdateManager.shouldAutoCheck(
                enabled = prefs.autoCheckUpdates,
                lastCheckEpochMs = prefs.lastUpdateCheckEpochMs,
                nowEpochMs = System.currentTimeMillis()
            )
        ) {
            runUpdateCheck(isAutomatic = true)
        }
    }

    val exportLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.CreateDocument("application/zip")
    ) { uri ->
        if (uri != null) {
            runCatching {
                context.contentResolver.openOutputStream(uri)?.use { out ->
                    repository.exportBackupZip(out, notes.toList(), prefs)
                }
            }.onSuccess {
                Toast.makeText(context, "已导出 ZIP 备份包（${notes.size} 条便签）", Toast.LENGTH_SHORT).show()
            }.onFailure { ex ->
                Toast.makeText(context, "导出失败：${ex.message}", Toast.LENGTH_LONG).show()
            }
        }
    }

    val importLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.OpenDocument()
    ) { uri ->
        if (uri != null) {
            runCatching {
                context.contentResolver.openInputStream(uri)?.use { input ->
                    repository.inspectBackupZip(input, notes.toList())
                } ?: throw IllegalStateException("无法读取所选文件")
            }.onSuccess { preview ->
                pendingImportUri = uri
                importPreview = preview
            }.onFailure { ex ->
                Toast.makeText(context, "备份包校验失败：${ex.message}", Toast.LENGTH_LONG).show()
            }
        }
    }

    val allGroups = remember(notes.toList(), prefs.customGroups) {
        (prefs.customGroups + notes.map { it.group })
            .map { it.trim() }
            .filter { it.isNotEmpty() }
            .distinctBy { it.lowercase() }
    }

    val allTags = remember(notes.toList()) {
        notes.flatMap { it.tags }
            .map { it.trim() }
            .filter { it.isNotEmpty() }
            .distinctBy { it.lowercase() }
            .sorted()
    }

    val filteredNotes = remember(notes.toList(), query, activeGroup, activeTag, activeColor) {
        val q = query.trim().lowercase()
        notes.filter { note ->
            val groupMatch = when {
                activeGroup == "ALL" -> true
                activeGroup == "PINNED" -> note.isPinned
                activeGroup == "TODO" -> note.hasUnfinishedTodos
                activeGroup == "UNGROUPED" -> note.group.isBlank()
                activeGroup.startsWith("GROUP:") -> note.group.equals(activeGroup.removePrefix("GROUP:"), ignoreCase = true)
                else -> true
            }
            val tagMatch = activeTag == null || note.tags.any { it.equals(activeTag, ignoreCase = true) }
            val colorMatch = activeColor == null || note.colorKey.equals(activeColor, ignoreCase = true)
            val queryMatch = q.isEmpty() ||
                note.displayTitle.lowercase().contains(q) ||
                note.content.lowercase().contains(q) ||
                note.group.lowercase().contains(q) ||
                note.tags.any { it.lowercase().contains(q) }
            groupMatch && tagMatch && colorMatch && queryMatch
        }.sortedWith(
            compareByDescending<NoteItem> { it.isPinned }
                .thenByDescending { it.updatedAt }
        )
    }

    Scaffold(
        modifier = Modifier
            .fillMaxSize()
            .statusBarsPadding()
            .navigationBarsPadding(),
        containerColor = MaterialTheme.colorScheme.background,
        floatingActionButton = {
            FloatingActionButton(
                onClick = onNewNote,
                containerColor = MaterialTheme.colorScheme.primary,
                contentColor = Color.White,
                shape = RoundedCornerShape(18.dp)
            ) {
                Icon(Icons.Filled.Add, contentDescription = "新建便签")
            }
        }
    ) { padding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(padding)
        ) {
            // Header
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(start = 18.dp, end = 10.dp, top = 12.dp, bottom = 6.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = "StickyNotes Pro",
                        fontSize = 22.sp,
                        fontWeight = FontWeight.ExtraBold,
                        color = MaterialTheme.colorScheme.onBackground
                    )
                    Text(
                        text = "共 ${notes.size} 条便签 · 置顶 ${notes.count { it.isPinned }} · 待办未完 ${notes.count { it.hasUnfinishedTodos }}",
                        fontSize = 12.sp,
                        color = if (isDark) Color(0xFF94A3B8) else Color(0xFF64748B)
                    )
                }

                Box {
                    IconButton(onClick = { showUpdateMenu = true }) {
                        Icon(Icons.Filled.SystemUpdate, contentDescription = "检查更新")
                    }
                    DropdownMenu(
                        expanded = showUpdateMenu,
                        onDismissRequest = { showUpdateMenu = false }
                    ) {
                        DropdownMenuItem(
                            text = { Text(if (checkingUpdate) "正在检查更新…" else "检查更新（v${BuildConfig.VERSION_NAME}）") },
                            onClick = {
                                showUpdateMenu = false
                                runUpdateCheck(isAutomatic = false)
                            }
                        )
                        DropdownMenuItem(
                            text = { Text("启动自动检查：${if (prefs.autoCheckUpdates) "开" else "关"}") },
                            onClick = {
                                showUpdateMenu = false
                                onUpdatePrefs(prefs.copy(autoCheckUpdates = !prefs.autoCheckUpdates))
                                Toast.makeText(
                                    context,
                                    "已${if (!prefs.autoCheckUpdates) "开启" else "关闭"}自动检查更新",
                                    Toast.LENGTH_SHORT
                                ).show()
                            }
                        )
                    }
                }
                IconButton(onClick = {
                    val stamp = LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMdd_HHmmss"))
                    exportLauncher.launch("StickyNotesPro_backup_$stamp.zip")
                }) {
                    Icon(Icons.Filled.Archive, contentDescription = "导出 ZIP")
                }
                IconButton(onClick = {
                    importLauncher.launch(arrayOf("application/zip", "application/octet-stream", "*/*"))
                }) {
                    Icon(Icons.Filled.Unarchive, contentDescription = "导入 ZIP")
                }
                IconButton(onClick = onToggleDarkMode) {
                    Icon(
                        if (isDark) Icons.Filled.LightMode else Icons.Filled.DarkMode,
                        contentDescription = "切换日夜模式"
                    )
                }
            }

            if (isWriteBlocked && !statusBanner.isNullOrBlank()) {
                Surface(
                    color = Color(0xFFFEF2F2),
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 16.dp, vertical = 4.dp)
                ) {
                    Text(
                        text = statusBanner,
                        color = Color(0xFFB91C1C),
                        fontSize = 12.sp,
                        modifier = Modifier.padding(12.dp)
                    )
                }
            }

            // Search bar
            Surface(
                shape = RoundedCornerShape(14.dp),
                color = MaterialTheme.colorScheme.surface,
                shadowElevation = 1.dp,
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 6.dp)
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 12.dp, vertical = 10.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Icon(
                        Icons.Filled.Search,
                        contentDescription = null,
                        tint = if (isDark) Color(0xFF94A3B8) else Color(0xFF64748B),
                        modifier = Modifier.size(18.dp)
                    )
                    Spacer(Modifier.width(8.dp))
                    Box(modifier = Modifier.weight(1f)) {
                        if (query.isEmpty()) {
                            Text(
                                "搜索标题、内容、分组或标签…",
                                color = if (isDark) Color(0xFF64748B) else Color(0xFF94A3B8),
                                fontSize = 14.sp
                            )
                        }
                        BasicTextField(
                            value = query,
                            onValueChange = { query = it },
                            singleLine = true,
                            textStyle = TextStyle(
                                color = MaterialTheme.colorScheme.onSurface,
                                fontSize = 14.sp
                            ),
                            cursorBrush = SolidColor(MaterialTheme.colorScheme.primary),
                            modifier = Modifier.fillMaxWidth()
                        )
                    }
                    if (query.isNotEmpty()) {
                        Icon(
                            Icons.Filled.Close,
                            contentDescription = "清除搜索",
                            modifier = Modifier
                                .size(18.dp)
                                .clickable { query = "" }
                        )
                    }
                }
            }

            // Group chips
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState())
                    .padding(horizontal = 16.dp, vertical = 2.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                FilterChip(
                    selected = activeGroup == "ALL",
                    onClick = { activeGroup = "ALL" },
                    label = { Text("全部") }
                )
                FilterChip(
                    selected = activeGroup == "PINNED",
                    onClick = { activeGroup = "PINNED" },
                    label = { Text("置顶") }
                )
                FilterChip(
                    selected = activeGroup == "TODO",
                    onClick = { activeGroup = "TODO" },
                    label = { Text("待办未完") }
                )
                if (allGroups.isNotEmpty()) {
                    FilterChip(
                        selected = activeGroup == "UNGROUPED",
                        onClick = { activeGroup = "UNGROUPED" },
                        label = { Text("未分组") }
                    )
                }
                for (g in allGroups) {
                    FilterChip(
                        selected = activeGroup == "GROUP:$g",
                        onClick = { activeGroup = "GROUP:$g" },
                        label = { Text(g) }
                    )
                }
            }

            // Color dots + tags row
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState())
                    .padding(horizontal = 16.dp, vertical = 4.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                val allThemes = if (isDark) NoteThemes.darkThemes else NoteThemes.lightThemes
                Box(
                    modifier = Modifier
                        .size(22.dp)
                        .clip(CircleShape)
                        .background(if (activeColor == null) MaterialTheme.colorScheme.primary else Color.Gray.copy(alpha = 0.25f))
                        .clickable { activeColor = null },
                    contentAlignment = Alignment.Center
                ) {
                    Text("全", fontSize = 10.sp, color = Color.White, fontWeight = FontWeight.Bold)
                }
                for (t in allThemes) {
                    Box(
                        modifier = Modifier
                            .size(22.dp)
                            .clip(CircleShape)
                            .background(t.accent)
                            .border(
                                width = if (activeColor == t.key) 2.5.dp else 0.dp,
                                color = if (activeColor == t.key) MaterialTheme.colorScheme.onBackground else Color.Transparent,
                                shape = CircleShape
                            )
                            .clickable { activeColor = if (activeColor == t.key) null else t.key }
                    )
                }
                for (tag in allTags) {
                    FilterChip(
                        selected = activeTag.equals(tag, ignoreCase = true),
                        onClick = { activeTag = if (activeTag.equals(tag, ignoreCase = true)) null else tag },
                        label = { Text("#$tag", fontSize = 12.sp) }
                    )
                }
            }

            if (filteredNotes.isEmpty()) {
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .weight(1f),
                    contentAlignment = Alignment.Center
                ) {
                    Text(
                        text = "没有匹配的便签，点右下角 + 新建一张",
                        color = if (isDark) Color(0xFF94A3B8) else Color(0xFF64748B),
                        fontSize = 14.sp
                    )
                }
            } else {
                LazyColumn(
                    modifier = Modifier
                        .fillMaxWidth()
                        .weight(1f),
                    contentPadding = PaddingValues(horizontal = 16.dp, vertical = 8.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp)
                ) {
                    items(filteredNotes, key = { it.id }) { note ->
                        StickyNoteCard(
                            note = note,
                            globalDarkMode = isDark,
                            onClick = { onOpenNote(note) },
                            onTogglePin = { onTogglePin(note) },
                            onDelete = { pendingDelete = note }
                        )
                    }
                    item { Spacer(Modifier.height(72.dp)) }
                }
            }
        }
    }

    pendingDelete?.let { target ->
        AlertDialog(
            onDismissRequest = { pendingDelete = null },
            title = { Text("删除便签") },
            text = { Text("确定删除「${target.displayTitle}」吗？此操作无法撤销。") },
            confirmButton = {
                TextButton(onClick = {
                    onDeleteNote(target)
                    pendingDelete = null
                }) { Text("删除", color = Color(0xFFDC2626)) }
            },
            dismissButton = {
                TextButton(onClick = { pendingDelete = null }) { Text("取消") }
            }
        )
    }

    val preview = importPreview
    val importUri = pendingImportUri
    if (preview != null && importUri != null) {
        AlertDialog(
            onDismissRequest = {
                importPreview = null
                pendingImportUri = null
            },
            title = { Text("导入 ZIP 备份预览") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text("格式版本：v${preview.formatVersion}（${preview.appVersion}）")
                    Text("导出时间：${preview.exportedAt}")
                    Text("便签数量：${preview.noteCount}")
                    Text("图片数量：${preview.imageCount}")
                    Text("ID 冲突数：${preview.conflictCount}")
                    Spacer(Modifier.height(6.dp))
                    Text("导入前会自动备份当前便签库到私有 backups/ 目录。", fontSize = 12.sp)
                }
            },
            confirmButton = {
                Button(onClick = {
                    executeImport(context, repository, importUri, notes, prefs, ConflictStrategy.KEEP_BOTH, onImported)
                    importPreview = null
                    pendingImportUri = null
                }) { Text("保留两份") }
            },
            dismissButton = {
                Row {
                    TextButton(onClick = {
                        executeImport(context, repository, importUri, notes, prefs, ConflictStrategy.OVERWRITE, onImported)
                        importPreview = null
                        pendingImportUri = null
                    }) { Text("覆盖冲突") }
                    TextButton(onClick = {
                        importPreview = null
                        pendingImportUri = null
                    }) { Text("取消") }
                }
            }
        )
    }

    availableRelease?.let { release ->
        AlertDialog(
            onDismissRequest = { availableRelease = null },
            title = { Text("发现新版本 v${release.androidVersionString}") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text("当前版本：v${BuildConfig.VERSION_NAME} → 最新版本：v${release.androidVersionString}")
                    Text(
                        UpdateManager.summarizeNotes(release.notes, 420),
                        fontSize = 12.5.sp
                    )
                    Text(
                        if (release.expectedSha256 != null) "下载后将自动校验 SHA-256，校验失败会删除并阻止安装。"
                        else "下载后将拉起系统安装器完成更新。",
                        fontSize = 11.5.sp,
                        color = if (isDark) Color(0xFF94A3B8) else Color(0xFF64748B)
                    )
                }
            },
            confirmButton = {
                Button(onClick = {
                    availableRelease = null
                    downloadProgress = 0L to release.apkSize
                    downloadJob = scope.launch {
                        runCatching {
                            UpdateManager.downloadAndVerifyApk(
                                context = context,
                                release = release,
                                currentVersionName = BuildConfig.VERSION_NAME,
                                onProgress = { done, total -> downloadProgress = done to total }
                            )
                        }.onSuccess { apkFile ->
                            downloadProgress = null
                            downloadJob = null
                            if (UpdateManager.canRequestPackageInstalls(context)) {
                                UpdateManager.launchApkInstaller(context, apkFile)
                            } else {
                                pendingInstallApk = apkFile
                                showUnknownSourceDialog = true
                            }
                        }.onFailure { ex ->
                            downloadProgress = null
                            downloadJob = null
                            if (ex !is kotlinx.coroutines.CancellationException) {
                                val mirror = UpdateManager.fetchFallbackMirror(BuildConfig.VERSION_NAME)
                                fallbackMirrorDialog = (ex.message ?: "下载失败") to mirror
                            }
                        }
                    }
                }) { Text("立即下载") }
            },
            dismissButton = {
                Row {
                    TextButton(onClick = {
                        onUpdatePrefs(prefs.copy(skippedUpdateVersion = release.androidVersionString))
                        availableRelease = null
                        Toast.makeText(context, "已跳过 v${release.androidVersionString}", Toast.LENGTH_SHORT).show()
                    }) { Text("跳过此版本") }
                    TextButton(onClick = { availableRelease = null }) { Text("稍后") }
                }
            }
        )
    }

    downloadProgress?.let { (done, total) ->
        AlertDialog(
            onDismissRequest = {},
            title = { Text("正在下载更新…") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (total > 0L) {
                        LinearProgressIndicator(
                            progress = { (done.toFloat() / total.toFloat()).coerceIn(0f, 1f) },
                            modifier = Modifier.fillMaxWidth()
                        )
                        Text("已下载 ${done / 1024} KB / ${total / 1024} KB（${(done * 100 / total).coerceIn(0, 100)}%）")
                    } else {
                        LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
                        Text("已下载 ${done / 1024} KB…")
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = {
                    downloadJob?.cancel()
                    downloadJob = null
                    downloadProgress = null
                    Toast.makeText(context, "已取消下载", Toast.LENGTH_SHORT).show()
                }) { Text("取消下载") }
            }
        )
    }

    if (showUnknownSourceDialog) {
        AlertDialog(
            onDismissRequest = { showUnknownSourceDialog = false },
            title = { Text("需要安装未知应用权限") },
            text = { Text("APK 已下载并通过校验。请在系统设置中允许 StickyNotes Pro 安装未知应用，返回后点击「继续安装」。") },
            confirmButton = {
                Button(onClick = {
                    val apk = pendingInstallApk
                    if (apk != null && UpdateManager.canRequestPackageInstalls(context)) {
                        showUnknownSourceDialog = false
                        UpdateManager.launchApkInstaller(context, apk)
                    } else {
                        UpdateManager.openUnknownSourcesSettings(context)
                    }
                }) { Text("去设置 / 继续安装") }
            },
            dismissButton = {
                TextButton(onClick = { showUnknownSourceDialog = false }) { Text("稍后") }
            }
        )
    }

    fallbackMirrorDialog?.let { (errMsg, mirror) ->
        AlertDialog(
            onDismissRequest = { fallbackMirrorDialog = null },
            title = { Text("更新检查或下载失败") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(errMsg, fontSize = 12.5.sp)
                    Spacer(Modifier.height(4.dp))
                    Text("国内镜像（蓝奏云，当前镜像 v${mirror.version}）：", fontWeight = FontWeight.Medium)
                    Text(mirror.lanzouUrl, fontSize = 12.sp)
                    Text("提取码：${mirror.extractCode}", fontSize = 12.5.sp, fontWeight = FontWeight.Bold)
                }
            },
            confirmButton = {
                Button(onClick = {
                    runCatching {
                        context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(mirror.lanzouUrl)))
                    }
                    fallbackMirrorDialog = null
                }) { Text("打开蓝奏云") }
            },
            dismissButton = {
                TextButton(onClick = { fallbackMirrorDialog = null }) { Text("关闭") }
            }
        )
    }
}

private fun executeImport(
    context: android.content.Context,
    repository: NoteRepository,
    uri: Uri,
    notes: MutableList<NoteItem>,
    prefs: AppPrefs,
    strategy: ConflictStrategy,
    onImported: (AppPrefs) -> Unit
) {
    runCatching {
        repository.importBackupZip(
            openZipStream = {
                context.contentResolver.openInputStream(uri)
                    ?: throw IllegalStateException("无法打开备份包")
            },
            currentNotes = notes,
            currentPrefs = prefs,
            strategy = strategy
        )
    }.onSuccess { (nextPrefs, summary) ->
        onImported(nextPrefs)
        Toast.makeText(
            context,
            "导入完成：新增${summary.added} 覆盖${summary.updated} 保留${summary.duplicated} 图片${summary.imagesImported}",
            Toast.LENGTH_LONG
        ).show()
    }.onFailure { ex ->
        Toast.makeText(context, "导入失败：${ex.message}", Toast.LENGTH_LONG).show()
    }
}

@Composable
private fun StickyNoteCard(
    note: NoteItem,
    globalDarkMode: Boolean,
    onClick: () -> Unit,
    onTogglePin: () -> Unit,
    onDelete: () -> Unit
) {
    val theme = NoteThemes.get(note.colorKey, globalDarkMode)
    val (done, total) = note.todoProgress
    val excerpt = remember(note.content) {
        note.content
            .replace(Regex("!\\[[^\\]]*]\\([^)]+\\)"), "[图片]")
            .replace(Regex("==([^=]+)=="), "$1")
            .replace(Regex("\\s+"), " ")
            .trim()
            .ifBlank { "（空便签，点击开始输入）" }
    }

    Column(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(18.dp))
            .background(theme.background)
            .border(1.dp, theme.border, RoundedCornerShape(18.dp))
            .clickable(onClick = onClick)
    ) {
        // Colored sticky-note header strip
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .background(theme.header)
                .padding(horizontal = 14.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Box(
                modifier = Modifier
                    .size(8.dp)
                    .clip(CircleShape)
                    .background(theme.accent)
            )
            Spacer(Modifier.width(8.dp))
            Text(
                text = note.displayTitle,
                color = theme.foreground,
                fontSize = 15.sp,
                fontWeight = FontWeight.Bold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f)
            )
            if (total > 0) {
                Box(
                    modifier = Modifier
                        .clip(RoundedCornerShape(8.dp))
                        .background(theme.accent.copy(alpha = 0.16f))
                        .padding(horizontal = 7.dp, vertical = 2.dp)
                ) {
                    Text(
                        text = "$done/$total",
                        color = theme.accent,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.SemiBold
                    )
                }
                Spacer(Modifier.width(4.dp))
            }
            Icon(
                imageVector = if (note.isPinned) Icons.Filled.PushPin else Icons.Outlined.PushPin,
                contentDescription = "置顶",
                tint = if (note.isPinned) theme.accent else theme.mutedForeground,
                modifier = Modifier
                    .size(20.dp)
                    .clickable(onClick = onTogglePin)
            )
            Spacer(Modifier.width(8.dp))
            Icon(
                imageVector = Icons.Filled.DeleteOutline,
                contentDescription = "删除",
                tint = theme.mutedForeground,
                modifier = Modifier
                    .size(20.dp)
                    .clickable(onClick = onDelete)
            )
        }

        Column(modifier = Modifier.padding(horizontal = 14.dp, vertical = 10.dp)) {
            Text(
                text = excerpt,
                color = theme.foreground.copy(alpha = 0.88f),
                fontSize = 13.5.sp,
                lineHeight = 20.sp,
                maxLines = 3,
                overflow = TextOverflow.Ellipsis
            )

            Spacer(Modifier.height(8.dp))
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                if (note.group.isNotBlank()) {
                    Text(
                        text = note.group,
                        color = theme.accent,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.Medium,
                        modifier = Modifier
                            .clip(RoundedCornerShape(6.dp))
                            .background(theme.surface)
                            .padding(horizontal = 6.dp, vertical = 2.dp)
                    )
                }
                for (tag in note.tags.take(3)) {
                    Text(
                        text = "#$tag",
                        color = theme.mutedForeground,
                        fontSize = 11.sp
                    )
                }
                Spacer(Modifier.weight(1f))
                Text(
                    text = note.updatedAt.replace('T', ' ').take(16),
                    color = theme.mutedForeground,
                    fontSize = 11.sp
                )
            }
        }
    }
}

@Composable
private fun NoteEditorScreen(
    note: NoteItem,
    globalDarkMode: Boolean,
    allGroups: List<String>,
    startInPreview: Boolean,
    resolveImageFile: (String) -> java.io.File,
    onPickImage: (Uri) -> String?,
    onUpdateNote: (NoteItem) -> Unit,
    onAddGroup: (String) -> Unit,
    onDelete: () -> Unit,
    onBack: () -> Unit
) {
    val context = LocalContext.current
    var draft by remember(note.id) { mutableStateOf(note) }
    var isPreview by remember(note.id) { mutableStateOf(startInPreview) }
    var showRawMarkdown by remember(note.id) { mutableStateOf(false) }
    var showColorDialog by remember { mutableStateOf(false) }
    var showOrgDialog by remember { mutableStateOf(false) }
    var showDeleteConfirm by remember { mutableStateOf(false) }

    LaunchedEffect(note.id) {
        draft = note
    }

    val theme = NoteThemes.get(draft.colorKey, globalDarkMode)

    fun commit(next: NoteItem) {
        draft = next
        onUpdateNote(next)
    }

    val imagePicker = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.GetContent()
    ) { uri ->
        if (uri != null) {
            val relPath = onPickImage(uri)
            if (relPath != null) {
                val sep = if (draft.content.isEmpty() || draft.content.endsWith("\n")) "" else "\n"
                commit(draft.copy(content = draft.content + sep + "![图片]($relPath)\n"))
                Toast.makeText(context, "已插入图片", Toast.LENGTH_SHORT).show()
            } else {
                Toast.makeText(context, "读取图片失败", Toast.LENGTH_SHORT).show()
            }
        }
    }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .background(theme.background)
            .statusBarsPadding()
            .navigationBarsPadding()
            .imePadding()
    ) {
        // Editor Header
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .background(theme.header)
                .padding(horizontal = 6.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            IconButton(onClick = onBack) {
                Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "返回", tint = theme.foreground)
            }
            Text(
                text = draft.displayTitle,
                color = theme.foreground,
                fontSize = 15.sp,
                fontWeight = FontWeight.Bold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f)
            )
            IconButton(onClick = { commit(draft.copy(isPinned = !draft.isPinned)) }) {
                Icon(
                    if (draft.isPinned) Icons.Filled.PushPin else Icons.Outlined.PushPin,
                    contentDescription = "置顶",
                    tint = if (draft.isPinned) theme.accent else theme.mutedForeground
                )
            }
            IconButton(onClick = { isPreview = !isPreview }) {
                Icon(
                    if (isPreview) Icons.Filled.Edit else Icons.Filled.Visibility,
                    contentDescription = if (isPreview) "编辑" else "预览",
                    tint = theme.accent
                )
            }
            IconButton(onClick = { showDeleteConfirm = true }) {
                Icon(Icons.Filled.DeleteOutline, contentDescription = "删除", tint = theme.mutedForeground)
            }
        }

        // Body
        Column(
            modifier = Modifier
                .weight(1f)
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 16.dp, vertical = 12.dp)
        ) {
            // Optional custom title
            Box(modifier = Modifier.fillMaxWidth()) {
                if (draft.title.isEmpty()) {
                    Text(
                        text = "自定义标题（留空自动总结：${NoteItem.summarizeTitleFromContent(draft.content)}）",
                        color = theme.mutedForeground.copy(alpha = 0.7f),
                        fontSize = 14.sp
                    )
                }
                BasicTextField(
                    value = draft.title,
                    onValueChange = { value ->
                        commit(draft.copy(title = value, isCustomTitle = value.isNotBlank()))
                    },
                    singleLine = true,
                    textStyle = TextStyle(
                        color = theme.foreground,
                        fontSize = 17.sp,
                        fontWeight = FontWeight.Bold
                    ),
                    cursorBrush = SolidColor(theme.accent),
                    modifier = Modifier.fillMaxWidth()
                )
            }

            Spacer(Modifier.height(10.dp))

            if (isPreview) {
                MarkdownPreview(
                    content = draft.content,
                    theme = theme,
                    resolveImageFile = resolveImageFile,
                    onToggleTodoLine = { lineIdx ->
                        commit(draft.copy(content = NoteItem.toggleTodoAtLine(draft.content, lineIdx)))
                    }
                )
            } else if (showRawMarkdown) {
                Box(modifier = Modifier.fillMaxWidth().height(460.dp)) {
                    if (draft.content.isEmpty()) {
                        Text(
                            text = "源码模式：可直接编辑包含 ![图片](images/...) 的 Markdown 原文",
                            color = theme.mutedForeground.copy(alpha = 0.65f),
                            fontSize = 15.sp
                        )
                    }
                    BasicTextField(
                        value = draft.content,
                        onValueChange = { value -> commit(draft.copy(content = value)) },
                        textStyle = TextStyle(
                            color = theme.foreground,
                            fontSize = 14.5.sp,
                            lineHeight = 22.sp
                        ),
                        cursorBrush = SolidColor(theme.accent),
                        modifier = Modifier.fillMaxSize()
                    )
                }
            } else {
                val segments = remember(draft.content) { splitContentIntoEditorSegments(draft.content) }
                Column(
                    modifier = Modifier.fillMaxWidth(),
                    verticalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    segments.forEachIndexed { idx, segment ->
                        when (segment) {
                            is EditorSegment.TextBlock -> {
                                Box(modifier = Modifier.fillMaxWidth().heightIn(min = if (segments.size == 1) 260.dp else 44.dp)) {
                                    if (segment.text.isEmpty() && idx == 0) {
                                        Text(
                                            text = "开始记录…支持 Markdown、- [ ] 待办、==高亮== 与内联图片/GIF",
                                            color = theme.mutedForeground.copy(alpha = 0.65f),
                                            fontSize = 15.sp
                                        )
                                    }
                                    BasicTextField(
                                        value = segment.text,
                                        onValueChange = { newText ->
                                            val updated = segments.toMutableList()
                                            updated[idx] = EditorSegment.TextBlock(newText)
                                            commit(draft.copy(content = joinEditorSegments(updated)))
                                        },
                                        textStyle = TextStyle(
                                            color = theme.foreground,
                                            fontSize = 15.sp,
                                            lineHeight = 23.sp
                                        ),
                                        cursorBrush = SolidColor(theme.accent),
                                        modifier = Modifier.fillMaxWidth()
                                    )
                                }
                            }
                            is EditorSegment.ImageBlock -> {
                                val file = remember(segment.path) { resolveImageFile(segment.path) }
                                Column(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .clip(RoundedCornerShape(14.dp))
                                        .background(theme.surface)
                                        .border(1.dp, theme.border, RoundedCornerShape(14.dp))
                                        .padding(8.dp),
                                    verticalArrangement = Arrangement.spacedBy(6.dp)
                                ) {
                                    NoteImageView(
                                        file = file,
                                        alt = segment.alt,
                                        theme = theme
                                    )
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        verticalAlignment = Alignment.CenterVertically
                                    ) {
                                        Text(
                                            text = segment.path,
                                            color = theme.mutedForeground,
                                            fontSize = 11.sp,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                            modifier = Modifier
                                                .weight(1f)
                                                .clickable { showRawMarkdown = true }
                                        )
                                        Text(
                                            text = "编辑路径",
                                            color = theme.accent,
                                            fontSize = 11.sp,
                                            fontWeight = FontWeight.Medium,
                                            modifier = Modifier
                                                .clickable { showRawMarkdown = true }
                                                .padding(horizontal = 8.dp, vertical = 2.dp)
                                        )
                                        Text(
                                            text = "移除",
                                            color = Color(0xFFDC2626),
                                            fontSize = 11.sp,
                                            fontWeight = FontWeight.Medium,
                                            modifier = Modifier
                                                .clickable {
                                                    val updated = segments.toMutableList()
                                                    updated.removeAt(idx)
                                                    commit(draft.copy(content = joinEditorSegments(updated)))
                                                }
                                                .padding(horizontal = 6.dp, vertical = 2.dp)
                                        )
                                    }
                                }
                            }
                        }
                    }
                    Spacer(Modifier.height(140.dp))
                }
            }
        }

        // Bottom Toolbar
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .background(theme.header)
                .border(0.5.dp, theme.border)
                .horizontalScroll(rememberScrollState())
                .padding(horizontal = 10.dp, vertical = 6.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            ToolbarChip(Icons.Filled.CheckBox, "待办", theme) {
                val sep = if (draft.content.isEmpty() || draft.content.endsWith("\n")) "" else "\n"
                commit(draft.copy(content = draft.content + sep + "- [ ] "))
                isPreview = false
            }
            ToolbarChip(Icons.Filled.Edit, "高亮", theme) {
                commit(draft.copy(content = draft.content + "==重点内容=="))
                isPreview = false
            }
            ToolbarChip(Icons.Filled.Image, "图片", theme) {
                imagePicker.launch("image/*")
            }
            ToolbarChip(Icons.Filled.Palette, "颜色", theme) {
                showColorDialog = true
            }
            ToolbarChip(Icons.Filled.FolderOpen, draft.group.ifBlank { "分组/标签" }, theme) {
                showOrgDialog = true
            }
            ToolbarChip(if (isPreview) Icons.Filled.Edit else Icons.Filled.Visibility, if (isPreview) "编辑" else "预览", theme) {
                isPreview = !isPreview
            }
            if (!isPreview) {
                ToolbarChip(Icons.Filled.Edit, if (showRawMarkdown) "图文" else "源码", theme) {
                    showRawMarkdown = !showRawMarkdown
                }
            }
        }
    }

    if (showColorDialog) {
        val allThemes = if (globalDarkMode) NoteThemes.darkThemes else NoteThemes.lightThemes
        AlertDialog(
            onDismissRequest = { showColorDialog = false },
            title = { Text("选择便签颜色") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    for (t in allThemes) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(RoundedCornerShape(10.dp))
                                .background(t.background)
                                .border(
                                    width = if (draft.colorKey == t.key) 2.dp else 1.dp,
                                    color = if (draft.colorKey == t.key) t.accent else t.border,
                                    shape = RoundedCornerShape(10.dp)
                                )
                                .clickable {
                                    commit(draft.copy(colorKey = t.key))
                                    showColorDialog = false
                                }
                                .padding(horizontal = 12.dp, vertical = 10.dp),
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Box(
                                modifier = Modifier
                                    .size(16.dp)
                                    .clip(CircleShape)
                                    .background(t.accent)
                            )
                            Spacer(Modifier.width(10.dp))
                            Text(t.name, color = t.foreground, fontWeight = FontWeight.Medium)
                        }
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = { showColorDialog = false }) { Text("关闭") }
            }
        )
    }

    if (showOrgDialog) {
        var groupInput by remember { mutableStateOf(draft.group) }
        var tagsInput by remember { mutableStateOf(draft.tags.joinToString(", ")) }
        AlertDialog(
            onDismissRequest = { showOrgDialog = false },
            title = { Text("分组与标签") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    OutlinedTextField(
                        value = groupInput,
                        onValueChange = { groupInput = it },
                        label = { Text("分组名称") },
                        singleLine = true
                    )
                    if (allGroups.isNotEmpty()) {
                        Row(
                            modifier = Modifier.horizontalScroll(rememberScrollState()),
                            horizontalArrangement = Arrangement.spacedBy(6.dp)
                        ) {
                            for (g in allGroups) {
                                FilterChip(
                                    selected = groupInput == g,
                                    onClick = { groupInput = g },
                                    label = { Text(g) }
                                )
                            }
                        }
                    }
                    OutlinedTextField(
                        value = tagsInput,
                        onValueChange = { tagsInput = it },
                        label = { Text("标签（逗号分隔）") },
                        leadingIcon = { Icon(Icons.AutoMirrored.Filled.Label, contentDescription = null) },
                        singleLine = true
                    )
                }
            },
            confirmButton = {
                Button(onClick = {
                    val cleanGroup = groupInput.trim()
                    val cleanTags = tagsInput
                        .split(',', '，')
                        .map { it.trim().trimStart('#') }
                        .filter { it.isNotEmpty() }
                        .distinctBy { it.lowercase() }
                    if (cleanGroup.isNotEmpty()) onAddGroup(cleanGroup)
                    commit(draft.copy(group = cleanGroup, tags = cleanTags))
                    showOrgDialog = false
                }) { Text("保存") }
            },
            dismissButton = {
                TextButton(onClick = { showOrgDialog = false }) { Text("取消") }
            }
        )
    }

    if (showDeleteConfirm) {
        AlertDialog(
            onDismissRequest = { showDeleteConfirm = false },
            title = { Text("删除便签") },
            text = { Text("确定删除「${draft.displayTitle}」吗？此操作无法撤销。") },
            confirmButton = {
                TextButton(onClick = {
                    showDeleteConfirm = false
                    onDelete()
                }) { Text("删除", color = Color(0xFFDC2626)) }
            },
            dismissButton = {
                TextButton(onClick = { showDeleteConfirm = false }) { Text("取消") }
            }
        )
    }
}

@Composable
private fun ToolbarChip(
    icon: androidx.compose.ui.graphics.vector.ImageVector,
    label: String,
    theme: com.wiking.stickynotespro.model.NoteThemePalette,
    onClick: () -> Unit
) {
    Row(
        modifier = Modifier
            .clip(RoundedCornerShape(10.dp))
            .background(theme.surface)
            .clickable(onClick = onClick)
            .padding(horizontal = 10.dp, vertical = 7.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(4.dp)
    ) {
        Icon(icon, contentDescription = label, tint = theme.accent, modifier = Modifier.size(16.dp))
        Text(label, color = theme.foreground, fontSize = 12.sp, fontWeight = FontWeight.Medium)
    }
}
