from __future__ import annotations

import logging
import logging.config
from pathlib import Path


class LogConfig:
    @staticmethod
    def setup(log_level: str = "INFO") -> None:
        logs_dir = Path("logs")
        logs_dir.mkdir(parents=True, exist_ok=True)

        logging.config.dictConfig(
            {
                "version": 1,
                "disable_existing_loggers": False,
                "formatters": {
                    "standard": {
                        "format": "%(asctime)s | %(levelname)s | %(name)s | %(message)s",
                    }
                },
                "handlers": {
                    "console": {
                        "class": "logging.StreamHandler",
                        "formatter": "standard",
                        "level": log_level,
                    },
                    "file": {
                        "class": "logging.handlers.RotatingFileHandler",
                        "formatter": "standard",
                        "level": log_level,
                        "filename": str(logs_dir / "server.log"),
                        "maxBytes": 5 * 1024 * 1024,
                        "backupCount": 3,
                        "encoding": "utf-8",
                    },
                },
                "root": {
                    "level": log_level,
                    "handlers": ["console", "file"],
                },
            }
        )


def get_logger(name: str) -> logging.Logger:
    return logging.getLogger(name)
