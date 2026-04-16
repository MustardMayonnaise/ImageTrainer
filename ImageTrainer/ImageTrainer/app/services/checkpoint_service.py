from __future__ import annotations

import json
from pathlib import Path
from typing import Any

import torch

from app.core.logging_config import get_logger


logger = get_logger(__name__)


class CheckpointService:
    def __init__(self, runs_root: str = "runs") -> None:
        self.runs_root = Path(runs_root)
        self.runs_root.mkdir(parents=True, exist_ok=True)

    def get_run_dir(self, job_id: str) -> Path:
        run_dir = self.runs_root / job_id
        run_dir.mkdir(parents=True, exist_ok=True)
        return run_dir

    def save_epoch_checkpoint(self, job_id: str, epoch: int, payload: dict[str, Any]) -> str:
        run_dir = self.get_run_dir(job_id)
        path = run_dir / f"epoch_{epoch:03d}.pth"
        torch.save(payload, path)
        logger.info("Epoch checkpoint saved: job_id=%s epoch=%s path=%s", job_id, epoch, path)
        return str(path)

    def save_best_model(self, job_id: str, payload: dict[str, Any]) -> str:
        run_dir = self.get_run_dir(job_id)
        path = run_dir / "best_model.pth"
        torch.save(payload, path)
        logger.info("Best model saved: job_id=%s path=%s", job_id, path)
        return str(path)

    def save_summary(self, job_id: str, summary: dict[str, Any]) -> str:
        run_dir = self.get_run_dir(job_id)
        path = run_dir / "summary.json"
        with path.open("w", encoding="utf-8") as f:
            json.dump(summary, f, ensure_ascii=False, indent=2)
        logger.info("Summary saved: job_id=%s path=%s", job_id, path)
        return str(path)

    def save_label_map(self, job_id: str, class_names: list[str]) -> str:
        run_dir = self.get_run_dir(job_id)
        path = run_dir / "labels.json"
        payload = {
            "class_to_index": {name: idx for idx, name in enumerate(class_names)},
            "index_to_class": {str(idx): name for idx, name in enumerate(class_names)},
            "class_names": class_names,
        }
        with path.open("w", encoding="utf-8") as f:
            json.dump(payload, f, ensure_ascii=False, indent=2)
        logger.info("Label map saved: job_id=%s path=%s", job_id, path)
        return str(path)

    def save_epoch_file_metrics(self, job_id: str, epoch: int, payload: dict[str, Any]) -> str:
        run_dir = self.get_run_dir(job_id)
        path = run_dir / f"epoch_{epoch:03d}_file_metrics.json"
        with path.open("w", encoding="utf-8") as f:
            json.dump(payload, f, ensure_ascii=False, indent=2)
        logger.info("Per-file metrics saved: job_id=%s epoch=%s path=%s", job_id, epoch, path)
        return str(path)

    def list_checkpoints(self, job_id: str) -> list[str]:
        run_dir = self.get_run_dir(job_id)
        checkpoints = sorted(run_dir.glob("*.pth"))
        return [str(path) for path in checkpoints]

    def read_label_map(self, job_id: str) -> dict[str, Any] | None:
        run_dir = self.get_run_dir(job_id)
        path = run_dir / "labels.json"
        if not path.exists():
            return None
        with path.open("r", encoding="utf-8") as f:
            return json.load(f)

    def list_epoch_file_metrics(self, job_id: str) -> list[str]:
        run_dir = self.get_run_dir(job_id)
        files = sorted(run_dir.glob("epoch_*_file_metrics.json"))
        return [str(path) for path in files]

    def read_epoch_file_metrics(self, job_id: str, epoch: int) -> dict[str, Any] | None:
        run_dir = self.get_run_dir(job_id)
        path = run_dir / f"epoch_{epoch:03d}_file_metrics.json"
        if not path.exists():
            return None
        with path.open("r", encoding="utf-8") as f:
            return json.load(f)

    def list_best_cases(self, date: str | None = None) -> list[dict[str, Any]]:
        items: list[dict[str, Any]] = []
        for summary_file in self.runs_root.glob("*/summary.json"):
            with summary_file.open("r", encoding="utf-8") as f:
                summary = json.load(f)

            best_model_path = summary.get("best_model_path")
            job_id = summary.get("job_id")
            if not best_model_path or not job_id:
                continue

            job_date = self._extract_job_date(job_id)
            if date is not None and job_date != date:
                continue

            items.append(
                {
                    "job_id": job_id,
                    "date": job_date,
                    "best_epoch": summary.get("best_epoch"),
                    "best_model_path": best_model_path,
                    "summary_path": str(summary_file),
                    "best_metrics": summary.get("best_metrics"),
                }
            )

        items.sort(key=lambda x: x["job_id"], reverse=True)
        return items

    def _extract_job_date(self, job_id: str) -> str | None:
        parts = job_id.split("_")
        if len(parts) < 2 or len(parts[1]) != 8 or not parts[1].isdigit():
            return None
        raw = parts[1]
        return f"{raw[:4]}-{raw[4:6]}-{raw[6:8]}"
