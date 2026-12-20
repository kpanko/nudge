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
    fun sync_SendsTheCheckWithTheCursor() = runTest {
        server.enqueue(MockResponse().setBody(Fixtures.FULL))

        val answer = client().sync(41, 638700000000000000)

        assertEquals(
            "/api/sync?after=41&check=638700000000000000",
            server.takeRequest().path,
        )
        assertEquals(638700000000000000L, answer.cursorCheck)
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
    fun complete_SendsTheOccurrenceAndTheKey() = runTest {
        server.enqueue(MockResponse().setBody("{}"))

        val outcome = client().complete(
            PendingComplete("item-1", "2026-11-20", key = "key-1"),
        )

        val request = server.takeRequest()
        assertEquals(CompleteOutcome.Done, outcome)
        assertEquals("POST", request.method)
        assertEquals("/api/items/item-1/complete", request.path)
        assertEquals("key-1", request.getHeader("Idempotency-Key"))
        assertEquals("""{"occurrence":"2026-11-20"}""", request.body.readUtf8())
    }

    @Test
    fun complete_OfAnItemThatDoesNotRepeat_SendsAnEmptyObject() = runTest {
        server.enqueue(MockResponse().setBody("{}"))

        client().complete(PendingComplete("item-1", null))

        assertEquals("{}", server.takeRequest().body.readUtf8())
    }

    @Test
    fun complete_RefusedForGood_IsRefused() = runTest {
        server.enqueue(MockResponse().setResponseCode(409))
        server.enqueue(MockResponse().setResponseCode(404))

        assertEquals(
            CompleteOutcome.Refused("The server answered 409."),
            client().complete(PendingComplete("item-1", "2026-11-20")),
        )
        assertEquals(
            CompleteOutcome.Refused("The server answered 404."),
            client().complete(PendingComplete("item-1", null)),
        )
    }

    @Test
    fun complete_ServerError_IsTriedAgainLater() = runTest {
        server.enqueue(MockResponse().setResponseCode(503))

        try {
            client().complete(PendingComplete("item-1", null))
            fail("no failure")
        } catch (e: SyncFailure) {
            assertTrue(e.message!!.contains("503"))
        }
    }

    @Test
    fun reschedule_ToADay_PutsTheDateAndTime() = runTest {
        server.enqueue(MockResponse().setBody("{}"))

        val outcome = client().reschedule(
            PendingReschedule(
                "item-1",
                date = "2026-12-21",
                time = "07:00:00",
                key = "key-1",
            ),
        )

        val request = server.takeRequest()
        assertEquals(CompleteOutcome.Done, outcome)
        assertEquals("PUT", request.method)
        assertEquals("/api/items/item-1/due", request.path)
        assertEquals("key-1", request.getHeader("Idempotency-Key"))
        assertEquals(
            """{"date":"2026-12-21","time":"07:00:00"}""",
            request.body.readUtf8(),
        )
    }

    @Test
    fun reschedule_ToADay_SendsTheOccurrenceItMoves() = runTest {
        server.enqueue(MockResponse().setBody("{}"))

        client().reschedule(
            PendingReschedule(
                "item-1",
                date = "2026-12-23",
                occurrence = "2026-12-22",
            ),
        )

        assertEquals(
            """{"date":"2026-12-23","occurrence":"2026-12-22"}""",
            server.takeRequest().body.readUtf8(),
        )
    }

    // The server keeps a key only for a write it made, so a key used
    // before with another body (an older app's wording) was done.
    @Test
    fun keyUsedBefore_IsDone() = runTest {
        server.enqueue(MockResponse().setResponseCode(422))
        server.enqueue(MockResponse().setResponseCode(422))
        server.enqueue(MockResponse().setResponseCode(422))

        assertEquals(
            CompleteOutcome.Done,
            client().reschedule(
                PendingReschedule("item-1", date = "2026-12-23", occurrence = "2026-12-22"),
            ),
        )
        assertEquals(
            CompleteOutcome.Done,
            client().complete(PendingComplete("item-1", "2026-12-22")),
        )
        assertEquals(
            CompleteOutcome.Done,
            client().write("DELETE", listOf("api", "items", "i"), null, "k"),
        )
    }

    @Test
    fun refused_GivesTheServersReason() = runTest {
        val problem = "application/problem+json"
        server.enqueue(
            MockResponse()
                .setResponseCode(409)
                .setHeader("Content-Type", problem)
                .setBody(
                    """{"title":"Conflict","status":409,""" +
                        """"detail":"It may have been completed already."}""",
                ),
        )
        server.enqueue(
            MockResponse()
                .setResponseCode(400)
                .setHeader("Content-Type", problem)
                .setBody(
                    """{"title":"Invalid","status":400,""" +
                        """"errors":{"title":["Give the item a title."]}}""",
                ),
        )
        server.enqueue(MockResponse().setResponseCode(404).setBody("not json"))

        val pending = PendingComplete("item-1", null)
        assertEquals(
            CompleteOutcome.Refused("It may have been completed already."),
            client().complete(pending),
        )
        assertEquals(
            CompleteOutcome.Refused("Give the item a title."),
            client().write("PATCH", listOf("api", "items", "i"), "{}", "k"),
        )
        assertEquals(
            CompleteOutcome.Refused("The server answered 404."),
            client().complete(pending),
        )
    }

    @Test
    fun createItem_PostsTheBody_AndAConflictIsRefused() = runTest {
        server.enqueue(MockResponse().setResponseCode(201).setBody("{}"))
        server.enqueue(MockResponse().setResponseCode(409))
        val body = NudgeJson.encodeToString(
            NewItem.serializer(),
            NewItem("item-9", "Buy compost", due = DueView("2026-12-21")),
        )

        val created = client().createItem(body, "key-9")
        val again = client().createItem(body, "key-10")

        val request = server.takeRequest()
        assertEquals(CompleteOutcome.Done, created)
        assertEquals(CompleteOutcome.Refused("The server answered 409."), again)
        assertEquals("POST", request.method)
        assertEquals("/api/items", request.path)
        assertEquals("key-9", request.getHeader("Idempotency-Key"))
        assertEquals(
            """{"id":"item-9","title":"Buy compost","due":{"date":"2026-12-21"}}""",
            request.body.readUtf8(),
        )
    }

    @Test
    fun write_SendsAnEmptyBodyWithPut_AndNoneWithDelete() = runTest {
        server.enqueue(MockResponse().setBody("{}"))
        server.enqueue(MockResponse().setResponseCode(404))

        val put = client().write("PUT", listOf("api", "items", "i", "contexts", "c"), null, "k1")
        val delete = client().write("DELETE", listOf("api", "items", "i"), null, "k2")

        val first = server.takeRequest()
        val second = server.takeRequest()
        assertEquals(CompleteOutcome.Done, put)
        assertEquals(CompleteOutcome.Refused("The server answered 404."), delete)
        assertEquals("PUT /api/items/i/contexts/c", "${first.method} ${first.path}")
        assertEquals(0L, first.bodySize)
        assertEquals("DELETE /api/items/i", "${second.method} ${second.path}")
        assertEquals("k2", second.getHeader("Idempotency-Key"))
    }

    @Test
    fun reschedule_ToTheNextOccurrence_PostsASkip() = runTest {
        server.enqueue(MockResponse().setBody("{}"))

        client().reschedule(
            PendingReschedule("item-1", skip = "2026-12-15", key = "key-2"),
        )

        val request = server.takeRequest()
        assertEquals("POST", request.method)
        assertEquals("/api/items/item-1/skip", request.path)
        assertEquals("key-2", request.getHeader("Idempotency-Key"))
        assertEquals("""{"occurrence":"2026-12-15"}""", request.body.readUtf8())
    }

    @Test
    fun reschedule_RefusedForGood_IsRefused_AndAServerErrorWaits() = runTest {
        server.enqueue(MockResponse().setResponseCode(409))
        server.enqueue(MockResponse().setResponseCode(503))
        val pending = PendingReschedule("item-1", skip = "2026-12-15")

        assertEquals(
            CompleteOutcome.Refused("The server answered 409."),
            client().reschedule(pending),
        )
        try {
            client().reschedule(pending)
            fail("no failure")
        } catch (e: SyncFailure) {
            assertTrue(e.message!!.contains("503"))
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
