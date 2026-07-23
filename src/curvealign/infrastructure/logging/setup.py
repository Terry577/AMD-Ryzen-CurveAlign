"""Structured and human-readable session logging."""

import json
import logging
from datetime import UTC, datetime
from pathlib import Path
from typing import Any


class JsonLineFormatter(logging.Formatter):
    """Format standard log records as one JSON object per line."""

    def format(self, record: logging.LogRecord) -> str:
        """Serialize a log record."""
        payload: dict[str, Any] = {
            "timestamp": datetime.fromtimestamp(record.created, tz=UTC).isoformat(),
            "level": record.levelname,
            "logger": record.name,
            "message": record.getMessage(),
        }
        if record.exc_info:
            payload["exception"] = self.formatException(record.exc_info)
        return json.dumps(payload, ensure_ascii=False)


def configure_session_logging(log_directory: Path, session_id: str) -> logging.Logger:
    """Create per-session text and JSONL log files."""
    log_directory.mkdir(parents=True, exist_ok=True)
    stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    logger = logging.getLogger(f"curvealign.session.{session_id}")
    logger.setLevel(logging.INFO)
    logger.propagate = False
    logger.handlers.clear()

    text_handler = logging.FileHandler(
        log_directory / f"curvealign-{stamp}-{session_id}.log",
        encoding="utf-8",
    )
    text_handler.setFormatter(logging.Formatter("%(asctime)s %(levelname)s %(name)s %(message)s"))
    json_handler = logging.FileHandler(
        log_directory / f"curvealign-{stamp}-{session_id}.jsonl",
        encoding="utf-8",
    )
    json_handler.setFormatter(JsonLineFormatter())
    logger.addHandler(text_handler)
    logger.addHandler(json_handler)
    return logger
