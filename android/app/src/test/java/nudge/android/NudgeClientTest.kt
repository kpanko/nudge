package nudge.android

import kotlinx.coroutines.test.runTest
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

class NudgeClientTest {
    private val server = MockWebServer()

    @After
    fun stop() {
        server.shutdown()
    }

    private fun client(token: String = "invented-token") =
        NudgeClient(server.url("/").toString(), token)

    @Test
    fun sync_SendsTheTokenAndTheCursor() = runTest {
        server.enqueue(MockResponse().setBody(Fixtures.FULL))

        val answer = client().sync(41)

        val request = server.takeRequest()
        assertEquals("/api/sync?after=41", request.path)
        assertEquals("Bearer invented-token", request.getHeader("Authorization"))
        assertEquals(12L, answer.cursor)
    }

    @Test
    fun sync_WithoutACursor_AsksForEverything() = runTest {
        server.enqueue(MockResponse().setBody(Fixtures.FULL))

        client().sync(null)

        assertEquals("/api/sync", server.takeRequest().path)
    }

    @Test
    fun sync_RefusedToken_SaysSo() = runTest {
        server.enqueue(MockResponse().setResponseCode(401))

        try {
            client().sync(null)
            fail("no failure")
        } catch (e: SyncFailure) {
            assertTrue(e.message!!.contains("refused the API token"))
        }
    }

    @Test
    fun sync_UnreadableAnswer_SaysSo() = runTest {
        server.enqueue(MockResponse().setBody("<html>"))

        try {
            client().sync(null)
            fail("no failure")
        } catch (e: SyncFailure) {
            assertTrue(e.message!!.contains("could not be read"))
        }
    }

    @Test
    fun sync_PlainHttpToAnotherHost_IsRefusedBeforeSending() = runTest {
        val client = NudgeClient("http://nudge.example.com", "invented-token")

        try {
            client.sync(null)
            fail("no failure")
        } catch (e: SyncFailure) {
            assertTrue(e.message!!.contains("https://"))
        }
    }

    @Test
    fun sync_TokenWithCharactersAHeaderCannotCarry_SaysSo() = runTest {
        try {
            client(token = "caf\u00e9").sync(null)
            fail("no failure")
        } catch (e: SyncFailure) {
            assertTrue(e.message!!.contains("API token"))
        }

        assertEquals(0, server.requestCount)
    }
}
