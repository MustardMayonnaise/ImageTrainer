from __future__ import annotations

import time
import uvicorn

from fastapi import FastAPI
from fastapi import Request

from api.inference import router as inference_router
from api.train import router as train_router
from core.job_state_manager import JobStateManager
from core.logging_config import LogConfig, get_logger
from services.checkpoint_service import CheckpointService
from services.dataset_service import DatasetService
from services.inference_service import InferenceService
from services.metric_logger import MetricLogger
from services.model_factory import ModelFactory
from services.training_service import TrainingService


logger = get_logger(__name__)


def create_app() -> FastAPI:
    LogConfig.setup(log_level="INFO")
    app = FastAPI(title="ImageTrainPy Backend", version="0.1.0")
    logger.info("Starting application initialization")

    job_state_manager = JobStateManager()
    metric_logger = MetricLogger()
    checkpoint_service = CheckpointService(runs_root="runs")
    dataset_service = DatasetService(image_size=224, num_workers=0)
    model_factory = ModelFactory()
    training_service = TrainingService(
        job_state_manager=job_state_manager,
        dataset_service=dataset_service,
        model_factory=model_factory,
        checkpoint_service=checkpoint_service,
        metric_logger=metric_logger,
    )
    inference_service = InferenceService(model_factory=model_factory, image_size=224)

    app.state.job_state_manager = job_state_manager
    app.state.metric_logger = metric_logger
    app.state.checkpoint_service = checkpoint_service
    app.state.training_service = training_service
    app.state.inference_service = inference_service

    @app.middleware("http")
    async def request_logging_middleware(request: Request, call_next):
        started = time.perf_counter()
        logger.info("HTTP request started: %s %s", request.method, request.url.path)

        response = await call_next(request)

        elapsed_ms = (time.perf_counter() - started) * 1000
        logger.info(
            "HTTP request finished: %s %s status=%s elapsed_ms=%.2f",
            request.method,
            request.url.path,
            response.status_code,
            elapsed_ms,
        )
        return response

    @app.get("/health")
    async def health() -> dict[str, str]:
        logger.info("Health check requested")
        return {"status": "ok"}

    app.include_router(train_router)
    app.include_router(inference_router)
    logger.info("Application initialization completed")
    return app

app = create_app()


if __name__ == "__main__":
    uvicorn.run("main:app", host="127.0.0.1", port=8000, reload=False)
