"""Deriv's public WebSocket API (no Login, no token), as the bar uses it for observation (ADR 0002)."""

from __future__ import annotations

import itertools
import json
from decimal import Decimal
from typing import Any

import websockets
from websockets.asyncio.client import ClientConnection

PUBLIC_ENDPOINT = "wss://api.derivws.com/trading/v1/options/ws/public"


class PublicConnection:
    """One request at a time: sends it with a req_id and returns the answer carrying the same req_id."""

    def __init__(self, url: str = PUBLIC_ENDPOINT):
        self._url = url
        self._socket: ClientConnection | None = None
        self._ids = itertools.count(1)

    async def __aenter__(self) -> PublicConnection:
        self._socket = await websockets.connect(self._url, max_size=16 * 1024 * 1024)
        return self

    async def __aexit__(self, *exc: object) -> None:
        if self._socket is not None:
            await self._socket.close()

    async def request(self, payload: dict[str, Any]) -> dict[str, Any]:
        if self._socket is None:
            raise RuntimeError("Use the connection inside `async with`.")
        req_id = next(self._ids)
        await self._socket.send(json.dumps({**payload, "req_id": req_id}))
        while True:
            answer = json.loads(await self._socket.recv(), parse_float=Decimal)   # exact quotes, never binary floats
            if answer.get("req_id") == req_id:
                return answer
