package nudge.android

import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64

/**
 * The phone's side of signing in with Google (PKCE, RFC 7636): a
 * random verifier that stays on the phone, and its challenge, which
 * goes to the server's sign-in page. The page hands back a one-time
 * code that only this verifier turns into a token.
 */
object PhoneSignIn {
    /** Where the page sends the code: nudge://signed-in?code=... */
    const val SCHEME = "nudge"
    const val HOST = "signed-in"

    private val encoder = Base64.getUrlEncoder().withoutPadding()

    /** 32 random bytes in base64url: 43 characters. */
    fun newVerifier(): String {
        val bytes = ByteArray(32)
        SecureRandom().nextBytes(bytes)
        return encoder.encodeToString(bytes)
    }

    /** S256: the SHA-256 of the verifier, in base64url. */
    fun challengeOf(verifier: String): String =
        encoder.encodeToString(
            MessageDigest.getInstance("SHA-256")
                .digest(verifier.toByteArray(Charsets.US_ASCII)),
        )
}
