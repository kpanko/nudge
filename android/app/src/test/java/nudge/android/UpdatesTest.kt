package nudge.android

import android.content.pm.PackageInstaller
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.withTimeout
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.SocketPolicy
import okio.Buffer
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class UpdatesTest {
    private val server = MockWebServer()

    @After
    fun stop() {
        server.shutdown()
    }

    private fun updates() = Updates(server.url("/latest.json").toString())

    @Test
    fun aNewerBuild_IsOffered() = runTest {
        server.enqueue(
            MockResponse().setBody(
                """{"versionCode":12,"versionName":"0.1.12","sha":"abc"}""",
            ),
        )

        val update = updates().newerThan(11)

        assertEquals("0.1.12", update?.versionName)
    }

    @Test
    fun theSameOrAnOlderBuild_IsNot() = runTest {
        server.enqueue(
            MockResponse().setBody("""{"versionCode":12,"versionName":"0.1.12"}"""),
        )
        server.enqueue(
            MockResponse().setBody("""{"versionCode":12,"versionName":"0.1.12"}"""),
        )

        assertNull(updates().newerThan(12))
        assertNull(updates().newerThan(13))
    }

    @Test
    fun noReleaseOrABadAnswer_OffersNothing() = runTest {
        server.enqueue(MockResponse().setResponseCode(404))
        server.enqueue(MockResponse().setBody("not json"))

        assertNull(updates().newerThan(1))
        assertNull(updates().newerThan(1))
    }

    private fun downloads() =
        Updates(apkUrl = server.url("/nudge.apk").toString())

    @Test
    fun aDownload_WritesTheWholeFileAndTellsHowFar() = runTest {
        val apk = ByteArray(200_000) { it.toByte() }
        server.enqueue(MockResponse().setBody(Buffer().write(apk)))
        val out = ByteArrayOutputStream()
        val told = mutableListOf<Pair<Long, Long>>()

        downloads().download(out) { done, total -> told += done to total }

        assertArrayEquals(apk, out.toByteArray())
        assertEquals(200_000L to 200_000L, told.last())
    }

    @Test
    fun aDownloadCutShortOrRefused_Fails() = runTest {
        server.enqueue(
            MockResponse()
                .setBody(Buffer().write(ByteArray(200_000)))
                .setSocketPolicy(SocketPolicy.DISCONNECT_DURING_RESPONSE_BODY),
        )
        server.enqueue(MockResponse().setResponseCode(404))

        repeat(2) {
            val failure = runCatching {
                downloads().download(ByteArrayOutputStream()) { _, _ -> }
            }.exceptionOrNull()
            assertTrue("$failure", failure is IOException)
        }
    }

    @Test
    fun aCancelledDownload_StopsWithoutWaitingForTheServer() = runBlocking {
        // A server that would take minutes to send it.
        server.enqueue(
            MockResponse()
                .setBody(Buffer().write(ByteArray(200_000)))
                .throttleBody(1_000, 1, TimeUnit.SECONDS),
        )
        val started = CompletableDeferred<Unit>()
        val job = launch {
            downloads().download(ByteArrayOutputStream()) { _, _ ->
                started.complete(Unit)
            }
        }
        started.await()

        withTimeout(5_000) { job.cancelAndJoin() }

        assertTrue(job.isCancelled)
    }

    @Test
    fun progress_IsAPercentWhenTheSizeIsKnown() {
        assertEquals(50, AppUpdate.percent(10, 20))
        assertEquals(100, AppUpdate.percent(20, 20))
        assertNull(AppUpdate.percent(10, -1))
    }

    @Test
    fun aFailedInstall_SaysWhy() {
        assertEquals(
            "The update was cancelled.",
            AppUpdate.failure(PackageInstaller.STATUS_FAILURE_ABORTED, "x"),
        )
        assertEquals(
            "The update did not install (signatures differ).",
            AppUpdate.failure(
                PackageInstaller.STATUS_FAILURE_CONFLICT,
                "signatures differ",
            ),
        )
        assertEquals(
            "The update did not install.",
            AppUpdate.failure(PackageInstaller.STATUS_FAILURE, null),
        )
    }
}
