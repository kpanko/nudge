package nudge.android

import kotlinx.coroutines.test.runTest
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

class PhoneSignInTest {
    private val server = MockWebServer()

    @After
    fun stop() {
        server.shutdown()
    }

    private fun client() = NudgeClient(server.url("/").toString(), "")

    @Test
    fun challenge_IsS256AsTheRfcExampleGivesIt() {
        // RFC 7636, appendix B.
        assertEquals(
            "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            PhoneSignIn.challengeOf("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"),
        )
    }

    @Test
    fun verifiers_Are43UrlSafeCharacters_AndDiffer() {
        val one = PhoneSignIn.newVerifier()
        val two = PhoneSignIn.newVerifier()

        assertEquals(43, one.length)
        assertTrue(one.all { it.isLetterOrDigit() || it == '-' || it == '_' })
        assertNotEquals(one, two)
    }

    @Test
    fun signInPage_CarriesTheChallenge() {
        val page = client().signInPage("invented-challenge")

        assertEquals(
            server.url("/phone/signin?challenge=invented-challenge").toString(),
            page,
        )
    }

    @Test
    fun signIn_SendsCodeAndVerifier_AndReturnsTheToken() = runTest {
        server.enqueue(
            MockResponse().setBody(
                """{"token":"nudge_invented","name":"phone-1"}""",
            ),
        )

        val token = client().signIn("invented-code", "invented-verifier")

        val request = server.takeRequest()
        assertEquals("/phone/token", request.path)
        assertEquals(null, request.getHeader("Authorization"))
        assertEquals(
            """{"code":"invented-code","verifier":"invented-verifier"}""",
            request.body.readUtf8(),
        )
        assertEquals("nudge_invented", token)
    }

    @Test
    fun signIn_SendsThePhonesName_AndTheTokenItReplaces() = runTest {
        server.enqueue(
            MockResponse().setBody(
                """{"token":"nudge_invented","name":"phone-1"}""",
            ),
        )

        client().signIn(
            "invented-code",
            "invented-verifier",
            device = "Invented Phone",
            replaces = "nudge_earlier",
        )

        assertEquals(
            """{"code":"invented-code","verifier":"invented-verifier","""
                + """"device":"Invented Phone","replaces":"nudge_earlier"}""",
            server.takeRequest().body.readUtf8(),
        )
    }

    @Test
    fun signIn_Refused_SaysSo() = runTest {
        server.enqueue(MockResponse().setResponseCode(400))

        try {
            client().signIn("invented-code", "invented-verifier")
            fail("expected a failure")
        } catch (e: SyncFailure) {
            assertEquals("The sign-in did not work. Try again.", e.message)
        }
    }
}
