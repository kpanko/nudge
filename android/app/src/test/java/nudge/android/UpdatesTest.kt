package nudge.android

import kotlinx.coroutines.test.runTest
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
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
}
