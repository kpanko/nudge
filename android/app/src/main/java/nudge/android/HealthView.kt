package nudge.android

import android.content.ActivityNotFoundException
import android.widget.Toast
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import java.time.ZoneId
import kotlinx.coroutines.delay

/**
 * The Health page: each check with what it found, and a button to
 * the system screen that fixes it. Read again every few seconds
 * while it shows, so coming back from a settings screen shows the
 * change.
 */
@Composable
fun HealthView(modifier: Modifier) {
    val context = LocalContext.current
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    var refresh by remember { mutableIntStateOf(0) }
    val facts by produceState(Health.facts(context), refresh, lifecycle) {
        lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
            while (true) {
                value = Health.facts(context)
                delay(5_000)
            }
        }
    }
    val rows = Health.rows(facts, ZoneId.systemDefault())
    Column(modifier) {
        val problems = rows.count { !it.ok }
        Text(
            if (problems == 0) {
                "All good: this phone can be trusted with reminders."
            } else {
                "$problems ${if (problems == 1) "thing needs" else "things need"} a look."
            },
            style = MaterialTheme.typography.titleMedium,
            modifier = Modifier.padding(16.dp),
        )
        LazyColumn(Modifier.fillMaxSize()) {
            items(rows, key = { it.title }) { row ->
                HealthLine(
                    row,
                    onFix = { fix ->
                        try {
                            context.startActivity(Health.intentFor(context, fix))
                        } catch (e: ActivityNotFoundException) {
                            Toast.makeText(
                                context,
                                "This phone has no screen for that; look in Settings.",
                                Toast.LENGTH_LONG,
                            ).show()
                        }
                    },
                    onTest = if (row.title == "Test alarm") {
                        {
                            if (!Health.setTestAlarm(context)) {
                                Toast.makeText(
                                    context,
                                    "Exact alarms are not allowed, so it cannot be set.",
                                    Toast.LENGTH_LONG,
                                ).show()
                            }
                            refresh++
                        }
                    } else {
                        null
                    },
                )
                HorizontalDivider()
            }
        }
    }
}

@Composable
private fun HealthLine(
    row: HealthRow,
    onFix: (HealthFix) -> Unit,
    onTest: (() -> Unit)?,
) {
    Row(
        Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Text(
            if (row.ok) "✓" else "!",
            color = if (row.ok) {
                MaterialTheme.colorScheme.primary
            } else {
                MaterialTheme.colorScheme.error
            },
            fontWeight = FontWeight.Bold,
        )
        Column(Modifier.weight(1f)) {
            Text(row.title, style = MaterialTheme.typography.bodyLarge)
            Text(row.detail, style = MaterialTheme.typography.bodySmall)
        }
        row.fix?.let { fix ->
            TextButton(onClick = { onFix(fix) }) { Text("Fix") }
        }
        onTest?.let { test ->
            TextButton(onClick = test) { Text("Test") }
        }
    }
}
