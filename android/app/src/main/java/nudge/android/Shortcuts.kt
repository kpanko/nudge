package nudge.android

import android.content.Context
import android.content.Intent
import androidx.core.content.pm.ShortcutInfoCompat
import androidx.core.content.pm.ShortcutManagerCompat
import androidx.core.graphics.drawable.IconCompat

/**
 * Projects the owner put on the app icon: a long press on the icon
 * lists them, and a tap opens the project ready to add to. Android
 * keeps the list (these are its dynamic shortcuts, with the project
 * id as theirs), so the app stores nothing of its own.
 */
object Shortcuts {
    /** Launchers show about four, whatever Android allows. */
    const val MOST = 4

    private const val ACTION_ADD = "nudge.android.ADD_TO_PROJECT"
    private const val EXTRA_PROJECT = "project"

    /** Before the project's id in a microphone button's own. */
    private const val MICROPHONE = "microphone/"

    /** The ids of the projects on the icon. */
    fun projects(context: Context): Set<String> =
        ShortcutManagerCompat.getDynamicShortcuts(context)
            .map { it.id }
            .toSet()

    /** False if the icon is full or Android would not take it. */
    fun add(context: Context, project: ProjectView): Boolean {
        val there = projects(context)
        val most = minOf(
            MOST,
            ShortcutManagerCompat.getMaxShortcutCountPerActivity(context),
        )
        if (project.id !in there && there.size >= most) {
            return false
        }

        return ShortcutManagerCompat.addDynamicShortcuts(
            context,
            listOf(info(context, project, rank = there.size)),
        )
    }

    fun remove(context: Context, projectId: String) =
        ShortcutManagerCompat.removeDynamicShortcuts(context, listOf(projectId))

    /**
     * Asks Android to put a microphone button for [project] on the
     * home screen (VoiceActivity); it shows a question of its own.
     * It takes no place on the app icon's menu. False if the home
     * screen takes no buttons.
     */
    fun pinMicrophone(context: Context, project: ProjectView): Boolean =
        ShortcutManagerCompat.isRequestPinShortcutSupported(context) &&
            ShortcutManagerCompat.requestPinShortcut(
                context,
                microphone(context, project),
                null,
            )

    /**
     * Brings the shortcuts up to date with the [projects] a sync
     * left: new names, and none for a project that is gone. One
     * dragged to the home screen is Android's to keep; it gets the
     * new name too.
     */
    fun refresh(context: Context, projects: List<ProjectView>) {
        val shown = ShortcutManagerCompat.getShortcuts(
            context,
            ShortcutManagerCompat.FLAG_MATCH_DYNAMIC or
                ShortcutManagerCompat.FLAG_MATCH_PINNED,
        )
        val (microphones, adds) = shown.partition { it.id.startsWith(MICROPHONE) }
        val changes = changes(
            adds.associate { it.id to it.shortLabel.toString() },
            projects,
        )
        // One for a project that is gone stays, as Android gives no
        // way to take it off; it says so when tapped.
        val microphoneNames = changes(
            microphones.associate {
                it.id.removePrefix(MICROPHONE) to it.shortLabel.toString()
            },
            projects,
        ).renamed
        if (microphoneNames.isNotEmpty()) {
            ShortcutManagerCompat.updateShortcuts(
                context,
                microphoneNames.map { microphone(context, it) },
            )
        }
        // Only when something changed: Android limits how often an
        // app in the background may do this. One refused is tried
        // again at the next sync.
        if (changes.renamed.isNotEmpty()) {
            val ranks = shown.associate { it.id to it.rank }
            ShortcutManagerCompat.updateShortcuts(
                context,
                changes.renamed.map { info(context, it, ranks.getValue(it.id)) },
            )
        }
        val gone = changes.gone.intersect(projects(context))
        if (gone.isNotEmpty()) {
            ShortcutManagerCompat.removeDynamicShortcuts(context, gone.toList())
        }
    }

    /** What takes [shown] (names by project id) to [projects]. */
    fun changes(shown: Map<String, String>, projects: List<ProjectView>): Changes {
        val known = projects.associateBy { it.id }
        return Changes(
            renamed = shown.mapNotNull { (id, name) ->
                known[id]?.takeIf { it.name != name }
            },
            gone = shown.keys - known.keys,
        )
    }

    data class Changes(val renamed: List<ProjectView>, val gone: Set<String>)

    /** The project a tapped shortcut names, or null if [intent] is
     * not from one, or is an old one replayed from Recents. */
    fun projectOf(intent: Intent?): String? {
        if (intent?.action != ACTION_ADD
            || intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY != 0
        ) {
            return null
        }

        return intent.getStringExtra(EXTRA_PROJECT)
    }

    private fun microphone(context: Context, project: ProjectView) =
        ShortcutInfoCompat.Builder(context, MICROPHONE + project.id)
            .setShortLabel(project.name)
            .setLongLabel("Add to ${project.name} by voice")
            .setIcon(IconCompat.createWithResource(context, R.drawable.ic_shortcut_mic))
            .setIntent(VoiceActivity.intent(context, project.id))
            .build()

    private fun info(context: Context, project: ProjectView, rank: Int) =
        ShortcutInfoCompat.Builder(context, project.id)
            .setShortLabel(project.name)
            .setIcon(IconCompat.createWithResource(context, R.drawable.ic_shortcut_project))
            .setRank(rank)
            .setIntent(
                Intent(context, MainActivity::class.java)
                    .setAction(ACTION_ADD)
                    .putExtra(EXTRA_PROJECT, project.id),
            )
            .build()
}
