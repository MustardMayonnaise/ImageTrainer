from __future__ import annotations

from dataclasses import dataclass
from datetime import datetime
from threading import Event, RLock

from app.models.schemas import JobRuntimeState, JobStatus, TrainJobRequest


@dataclass
class JobControl:
    cancel_event: Event


class JobStateManager:
    def __init__(self) -> None:
        self._jobs: dict[str, JobRuntimeState] = {}
        self._controls: dict[str, JobControl] = {}
        self._lock = RLock()

    def create_job(self, job_id: str, request: TrainJobRequest) -> JobRuntimeState:
        with self._lock:
            state = JobRuntimeState(
                job_id=job_id,
                request=request,
                status=JobStatus.queued,
                total_epochs=request.hyperparameters.epochs,
                message="Training job created successfully.",
            )
            self._jobs[job_id] = state
            self._controls[job_id] = JobControl(cancel_event=Event())
            return state

    def get_job(self, job_id: str) -> JobRuntimeState | None:
        with self._lock:
            return self._jobs.get(job_id)

    def get_control(self, job_id: str) -> JobControl | None:
        with self._lock:
            return self._controls.get(job_id)

    def update_status(
        self,
        job_id: str,
        status: JobStatus,
        message: str | None = None,
        error: str | None = None,
    ) -> None:
        with self._lock:
            state = self._jobs[job_id]
            state.status = status
            state.message = message
            state.error = error
            if status == JobStatus.running and state.started_at is None:
                state.started_at = datetime.utcnow()
            if status in {JobStatus.completed, JobStatus.failed, JobStatus.cancelled}:
                state.finished_at = datetime.utcnow()

    def update_epoch(self, job_id: str, epoch: int) -> None:
        with self._lock:
            self._jobs[job_id].current_epoch = epoch

    def update_best(
        self,
        job_id: str,
        best_epoch: int,
        best_metrics: dict[str, float],
        best_model_path: str,
    ) -> None:
        with self._lock:
            state = self._jobs[job_id]
            state.best_epoch = best_epoch
            state.best_metrics = best_metrics
            state.best_model_path = best_model_path

    def set_summary_path(self, job_id: str, summary_path: str) -> None:
        with self._lock:
            self._jobs[job_id].summary_path = summary_path

    def request_cancel(self, job_id: str) -> bool:
        with self._lock:
            state = self._jobs.get(job_id)
            control = self._controls.get(job_id)
            if state is None or control is None:
                return False
            if state.status in {JobStatus.completed, JobStatus.failed, JobStatus.cancelled}:
                return False
            control.cancel_event.set()
            state.status = JobStatus.cancel_requested
            state.message = "Cancellation requested."
            return True

    def is_cancel_requested(self, job_id: str) -> bool:
        with self._lock:
            control = self._controls[job_id]
            return control.cancel_event.is_set()
