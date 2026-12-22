package nudge.android

import kotlinx.coroutines.test.runTest
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.fail
import org.junit.Test

class PushTest {
    private val server = MockWebServer()

    @After
    fun stop() {
        server.shutdown()
    }

    private fun client() = NudgeClient(server.url("/").toString(), "invented-token")

    @Test
    fun pushConfig_ReadsTheServersValues() = runTest {
        server.enqueue(
            MockResponse().setBody(
                """{"projectId":"nudge-test","applicationId":"1:1234:android:abc",""" +
                    """"apiKey":"key-abc","senderId":"1234"}""",
            ),
        )

        val config = client().pushConfig()

        val request = server.takeRequest()
        assertEquals("/api/push/config", request.path)
        assertEquals("Bearer invented-token", request.getHeader("Authorization"))
        assertEquals(PushConfig("nudge-test", "1:1234:android:abc", "key-abc", "1234"), config)
    }

    @Test
    fun pushConfig_WhenPushIsOff_IsNull() = runTest {
        server.enqueue(MockResponse().setResponseCode(404))

        assertNull(client().pushConfig())
    }

    @Test
    fun pushConfig_ServerError_Throws() = runTest {
        server.enqueue(MockResponse().setResponseCode(500))

        try {
            client().pushConfig()
            fail("no failure")
        } catch (e: SyncFailure) {
            // Tried again later.
        }
    }

    @Test
    fun registerPush_SendsTheToken() = runTest {
        server.enqueue(MockResponse().setBody("""{"device":"phone-1"}"""))

        client().registerPush("push-token-1")

        val request = server.takeRequest()
        assertEquals("POST", request.method)
        assertEquals("/api/push/devices", request.path)
        assertEquals("""{"token":"push-token-1"}""", request.body.readUtf8())
    }

    @Test
    fun registerPush_Refused_Throws() = runTest {
        server.enqueue(MockResponse().setResponseCode(401))

        try {
            client().registerPush("push-token-1")
            fail("no failure")
        } catch (e: SyncFailure) {
            // Tried again later.
        }
    }

    @Test
    fun registrationKey_ChangesWithServerTokenAndPushToken() {
        val signIn = SignIn("https://nudge.example", "invented-token")
        val key = Push.registrationKey(signIn, "push-token-1")

        assertEquals(key, Push.registrationKey(signIn, "push-token-1"))
        assertNotEquals(key, Push.registrationKey(signIn, "push-token-2"))
        assertNotEquals(
            key,
            Push.registrationKey(signIn.copy(token = "other-token"), "push-token-1"),
        )
        assertNotEquals(
            key,
            Push.registrationKey(signIn.copy(serverUrl = "https://other.example"), "push-token-1"),
        )
    }

    @Test
    fun needsWhole_OnceADay_AndOnceAfterAnUpdate() {
        val day = "2026-11-20"
        assertEquals(false, Syncer.needsWhole(day, day, lastBuild = 7, build = 7))
        assertEquals(true, Syncer.needsWhole("2026-11-19", day, lastBuild = 7, build = 7))
        assertEquals(true, Syncer.needsWhole(day, day, lastBuild = 6, build = 7))
        // An app from before builds were kept.
        assertEquals(true, Syncer.needsWhole(day, day, lastBuild = 0, build = 7))
    }

    @Test
    fun httpUntil_LeavesAMarginBeforeTheDeadline() {
        val http = Syncer.httpUntil(deadlineMs = 15_000, nowMs = 0)!!

        assertEquals(14_000, http.callTimeoutMillis)
    }

    @Test
    fun httpUntil_AfterWaitingForAnotherSync_HasOnlyWhatIsLeft() {
        val http = Syncer.httpUntil(deadlineMs = 15_000, nowMs = 10_000)!!

        assertEquals(4_000, http.callTimeoutMillis)
    }

    @Test
    fun httpUntil_TooLate_IsNull() {
        assertNull(Syncer.httpUntil(deadlineMs = 15_000, nowMs = 13_500))
        assertNull(Syncer.httpUntil(deadlineMs = 15_000, nowMs = 20_000))
    }
}
