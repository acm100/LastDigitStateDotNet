"""A stand-in for Deriv's public ticks_history API, serving a fixed list of ticks the way Deriv does."""

from decimal import Decimal


class ConnectionLost(Exception):
    pass


class FakeDeriv:
    """Answers ticks_history like Deriv: the newest `count` ticks with start <= time <= end, at most `page_size`."""

    def __init__(self, ticks: list[tuple[int, Decimal]], page_size: int = 2000, fail_after: int | None = None,
                 pip_size: int = 2):
        self.ticks = sorted(ticks)
        self.pip_size = pip_size
        self.page_size = page_size
        self.fail_after = fail_after
        self.requests: list[dict] = []

    async def request(self, payload: dict) -> dict:
        if self.fail_after is not None and len(self.requests) >= self.fail_after:
            raise ConnectionLost("connection dropped")
        self.requests.append(payload)
        start, end = payload["start"], payload["end"]
        inside = [t for t in self.ticks if start <= t[0] <= end]
        newest = inside[-min(payload["count"], self.page_size):] if inside else []
        return {
            "echo_req": payload,
            "msg_type": "history",
            "pip_size": self.pip_size,
            "history": {"times": [t for t, _ in newest], "prices": [p for _, p in newest]},
        }


def every_two_seconds(first: int, last: int) -> list[tuple[int, Decimal]]:
    """A tick every 2 s from `first` to `last` (Unix seconds); the price's last digit cycles 0..9."""
    return [(t, Decimal("1000.00") + Decimal(i % 10) / 100) for i, t in enumerate(range(first, last + 1, 2))]
