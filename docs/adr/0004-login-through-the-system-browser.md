# Login through the system browser, with a pasted token as fallback

A Login uses Deriv's OAuth 2.0 with PKCE: the login window opens Deriv's own sign-in page in the system browser, and Deriv returns to the app on the fixed loopback address `http://localhost:53682/callback`, registered with the app. The user's password never passes through the app, and the same code works on Windows and Linux. A Personal Access Token pasted into the login window is the fallback. Nothing from a Login is ever stored: not on disk, not in preferences, not in the log.

## Considered Options

- **Sign-in page embedded in an app window**: one window instead of a browser hop. Rejected, because MAUI's web view on the experimental GTK4 backend (see 0001) is unreliable, and an embedded page lets the app see the password, which defeats OAuth.
- **Pasted Personal Access Token only**: no browser and no redirect. Kept only as the fallback, because the user would have to create, copy and protect long-lived tokens by hand.

## Consequences

- Both routes need a Deriv app registered by the user, with the trade scope: OAuth needs its client ID and the exact redirect URL above, and a pasted token needs its ID in the `Deriv-App-ID` header. The App ID is kept outside the repository (local preferences, or the `LASTDIGIT_DERIV_APP_ID` environment variable, which wins). It identifies the app and is not a secret.
- Deriv issues no refresh tokens, so when a Login expires the user signs in again.
