from __future__ import annotations

import json
from pathlib import Path
from threading import RLock

from app.models.schemas import EpochMetric


class MetricLogger:
    def __init__(self) -> None:
        self._metrics: dict[str, list[EpochMetric]] = {}
        self._lock = RLock()

    def init_job(self, job_id: str) -> None:
        with self._lock:
            self._metrics[job_id] = []

    def log_metric(self, job_id: str, metric: EpochMetric, run_dir: Path) -> None:
        with self._lock:
            self._metrics.setdefault(job_id, []).append(metric)

        metrics_file = run_dir / "metrics.jsonl"
        with metrics_file.open("a", encoding="utf-8") as f:
            f.write(json.dumps(metric.model_dump(), ensure_ascii=False) + "\n")

    def get_metrics(self, job_id: str) -> list[EpochMetric]:
        with self._lock:
            return list(self._metrics.get(job_id, []))
