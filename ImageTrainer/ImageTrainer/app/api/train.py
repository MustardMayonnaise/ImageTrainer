from __future__ import annotations

import asyncio
import json

from fastapi import APIRouter, HTTPException, Request
from fastapi.responses import StreamingResponse
from app.core.logging_config import get_logger

from app.models.schemas import (
    CancelResponse,
    CheckpointListResponse,
    FileMetricEpochResponse,
    FileMetricFilesResponse,
    JobMetricsResponse,
    JobResultResponse,
    JobStateResponse,
    JobStatus,
    LabelMapResponse,
    TrainJobCreateResponse,
    TrainJobRequest,
)

router = APIRouter(prefix="/train", tags=["train"])
logger = get_logger(__name__)


@router.post("/jobs", response_model=TrainJobCreateResponse)
async def create_training_job(payload: TrainJobRequest, request: Request):
    service = request.app.state.training_service
    logger.info(
        "Create training job request received: job_name=%s dataset_root=%s epochs=%s batch_size=%s",
        payload.job_name,
        payload.dataset.root_path,
        payload.hyperparameters.epochs,
        payload.hyperparameters.batch_size,
    )
    job_id = await service.start_job(payload)
    logger.info("Training job created: job_id=%s", job_id)
    return TrainJobCreateResponse(
        job_id=job_id,
        status=JobStatus.queued,
        message="Training job created successfully.",
    )


@router.get("/jobs/{job_id}", response_model=JobStateResponse)
async def get_training_job_state(job_id: str, request: Request):
    manager = request.app.state.job_state_manager
    state = manager.get_job(job_id)
    if state is None:
        logger.warning("Job state request failed: job_id=%s not found", job_id)
        raise HTTPException(status_code=404, detail="Job not found")

    logger.info("Job state requested: job_id=%s status=%s epoch=%s", job_id, state.status.value, state.current_epoch)

    return JobStateResponse(
        job_id=state.job_id,
        status=state.status,
        current_epoch=state.current_epoch,
        total_epochs=state.total_epochs,
        started_at=state.started_at,
        finished_at=state.finished_at,
        message=state.message,
    )


@router.get("/jobs/{job_id}/metrics", response_model=JobMetricsResponse)
async def get_training_job_metrics(job_id: str, request: Request):
    manager = request.app.state.job_state_manager
    if manager.get_job(job_id) is None:
        logger.warning("Job metrics request failed: job_id=%s not found", job_id)
        raise HTTPException(status_code=404, detail="Job not found")

    metric_logger = request.app.state.metric_logger
    metrics = metric_logger.get_metrics(job_id)
    logger.info("Job metrics requested: job_id=%s count=%s", job_id, len(metrics))
    return JobMetricsResponse(job_id=job_id, metrics=metrics)


@router.get("/jobs/{job_id}/metrics/stream")
async def stream_training_job_metrics(job_id: str, request: Request):
    manager = request.app.state.job_state_manager
    if manager.get_job(job_id) is None:
        logger.warning("Metric stream request failed: job_id=%s not found", job_id)
        raise HTTPException(status_code=404, detail="Job not found")

    metric_logger = request.app.state.metric_logger
    logger.info("Metric stream opened: job_id=%s", job_id)

    async def event_generator():
        index = 0
        while True:
            state = manager.get_job(job_id)
            metrics = metric_logger.get_metrics(job_id)

            while index < len(metrics):
                payload = metrics[index].model_dump_json()
                index += 1
                yield f"event: metric\ndata: {payload}\n\n"

            if state is None:
                logger.info("Metric stream closed with missing state: job_id=%s", job_id)
                yield "event: done\ndata: {}\n\n"
                break

            if state.status in {JobStatus.completed, JobStatus.failed, JobStatus.cancelled}:
                logger.info("Metric stream closed: job_id=%s status=%s", job_id, state.status.value)
                end_payload = json.dumps({"status": state.status.value})
                yield f"event: done\ndata: {end_payload}\n\n"
                break

            await asyncio.sleep(1.0)

    return StreamingResponse(event_generator(), media_type="text/event-stream")


@router.post("/jobs/{job_id}/cancel", response_model=CancelResponse)
async def cancel_training_job(job_id: str, request: Request):
    manager = request.app.state.job_state_manager
    ok = manager.request_cancel(job_id)
    if not ok:
        logger.warning("Cancel request rejected: job_id=%s", job_id)
        raise HTTPException(status_code=400, detail="Cancel request is not available for this job")

    logger.info("Cancel requested: job_id=%s", job_id)

    return CancelResponse(
        job_id=job_id,
        status=JobStatus.cancel_requested,
        message="Cancellation requested.",
    )


@router.get("/jobs/{job_id}/result", response_model=JobResultResponse)
async def get_training_job_result(job_id: str, request: Request):
    manager = request.app.state.job_state_manager
    state = manager.get_job(job_id)
    if state is None:
        logger.warning("Result request failed: job_id=%s not found", job_id)
        raise HTTPException(status_code=404, detail="Job not found")

    logger.info("Result requested: job_id=%s status=%s", job_id, state.status.value)

    return JobResultResponse(
        job_id=state.job_id,
        status=state.status,
        best_epoch=state.best_epoch,
        best_metrics=state.best_metrics,
        best_model_path=state.best_model_path,
        summary_path=state.summary_path,
    )


@router.get("/jobs/{job_id}/checkpoints", response_model=CheckpointListResponse)
async def get_checkpoints(job_id: str, request: Request):
    manager = request.app.state.job_state_manager
    if manager.get_job(job_id) is None:
        logger.warning("Checkpoint list request failed: job_id=%s not found", job_id)
        raise HTTPException(status_code=404, detail="Job not found")

    checkpoint_service = request.app.state.checkpoint_service
    checkpoints = checkpoint_service.list_checkpoints(job_id)
    logger.info("Checkpoint list requested: job_id=%s count=%s", job_id, len(checkpoints))
    return CheckpointListResponse(job_id=job_id, checkpoints=checkpoints)


@router.get("/jobs/{job_id}/labels", response_model=LabelMapResponse)
async def get_job_labels(job_id: str, request: Request):
    manager = request.app.state.job_state_manager
    if manager.get_job(job_id) is None:
        logger.warning("Label map request failed: job_id=%s not found", job_id)
        raise HTTPException(status_code=404, detail="Job not found")

    checkpoint_service = request.app.state.checkpoint_service
    payload = checkpoint_service.read_label_map(job_id)
    if payload is None:
        logger.warning("Label map request failed: job_id=%s labels not ready", job_id)
        raise HTTPException(status_code=404, detail="Label map not found")

    logger.info("Label map requested: job_id=%s class_count=%s", job_id, len(payload.get("class_names", [])))
    return LabelMapResponse(job_id=job_id, **payload)


@router.get("/jobs/{job_id}/file-metrics", response_model=FileMetricFilesResponse)
async def list_job_file_metrics(job_id: str, request: Request):
    manager = request.app.state.job_state_manager
    if manager.get_job(job_id) is None:
        logger.warning("File metric list request failed: job_id=%s not found", job_id)
        raise HTTPException(status_code=404, detail="Job not found")

    checkpoint_service = request.app.state.checkpoint_service
    files = checkpoint_service.list_epoch_file_metrics(job_id)
    logger.info("File metric list requested: job_id=%s count=%s", job_id, len(files))
    return FileMetricFilesResponse(job_id=job_id, files=files)


@router.get("/jobs/{job_id}/file-metrics/{epoch}", response_model=FileMetricEpochResponse)
async def get_job_file_metrics_for_epoch(job_id: str, epoch: int, request: Request):
    manager = request.app.state.job_state_manager
    if manager.get_job(job_id) is None:
        logger.warning("File metric epoch request failed: job_id=%s not found", job_id)
        raise HTTPException(status_code=404, detail="Job not found")

    checkpoint_service = request.app.state.checkpoint_service
    payload = checkpoint_service.read_epoch_file_metrics(job_id, epoch)
    if payload is None:
        logger.warning("File metric epoch request failed: job_id=%s epoch=%s not found", job_id, epoch)
        raise HTTPException(status_code=404, detail="File metrics for epoch not found")

    logger.info("File metric epoch requested: job_id=%s epoch=%s", job_id, epoch)
    return FileMetricEpochResponse(job_id=job_id, epoch=epoch, payload=payload)
