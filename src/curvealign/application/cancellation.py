"""Cooperative cancellation primitive."""

from threading import Event

from curvealign.domain.errors import CancellationRequested


class CancellationToken:
    """Thread-safe cooperative cancellation token."""

    def __init__(self) -> None:
        self._event = Event()

    def cancel(self) -> None:
        """Request cancellation."""
        self._event.set()

    @property
    def is_cancelled(self) -> bool:
        """Return whether cancellation was requested."""
        return self._event.is_set()

    def raise_if_cancelled(self) -> None:
        """Raise at a safe cancellation point."""
        if self.is_cancelled:
            raise CancellationRequested("alignment session cancelled")
