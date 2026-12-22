# Trade Mode uses its own connection; observation stays public

Observation keeps using the public endpoint (see 0002) whether or not the user is logged in. Trade Mode opens a second, authenticated WebSocket to the Active Account's demo or real endpoint, reached through a one-time password from Deriv's REST API. We chose this so the bar works identically without a Login, and so a failed, expired or cancelled Login can never interrupt the ticks.

## Considered Options

- **One authenticated connection for both ticks and trading**: fewer sockets. Rejected, because the tick feed would then depend on the Login: every expiry or re-login would restart the observation, and switching off Trade Mode would mean reconnecting the feed.

## Consequences

- Two independent reconnect loops. The trading one must fetch a fresh one-time password (valid 120 s, single use) before every reconnect.
