# Deriv's new public WebSocket endpoint, without an app ID

The feed connects to `wss://api.derivws.com/trading/v1/options/ws/public`, which serves `active_symbols` and `ticks_history` (including `subscribe`) with no app ID and no login. The endpoint is a configuration value.

## Considered Options

- **Legacy endpoint `wss://ws.derivws.com/websockets/v3?app_id=1089`**: originally planned. Rejected because, when checked on 2026-12-12, every legacy host (`ws.derivws.com`, `ws.binaryws.com`, `green.`, `blue.`) returned HTTP 520 instead of upgrading to a WebSocket. Deriv's docs also say legacy app IDs do not work with the new APIs.

## Consequences

- The message shapes differ from the legacy docs. `active_symbols` uses `underlying_symbol`, `underlying_symbol_name` and `pip_size` (as a pip value, e.g. `0.01`). The history response gives `pip_size` as a decimal count (`2.0`) and ticks give it as an integer (`2`). The parser in `LastDigit.Deriv` and, for history only, the digit study's collector (ADR 0005) are the only places that know this.
- On a symbol switch, the new `ticks_history` must wait for the `forget_all` reply. Sent straight after `forget_all`, it is rejected with `InternalServerError` (reproduced every time on 2026-12-12).
