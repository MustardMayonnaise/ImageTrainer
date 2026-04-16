from __future__ import annotations

from fastapi import APIRouter, HTTPException, Query, Request

from app.core.logging_config import get_logger
from app.models.schemas import (
    BestCaseItem,
    BestCaseListResponse,
    PredictRequest,
    PredictResponse,
)

router = APIRouter(prefix="/inference", tags=["inference"])
logger = get_logger(__name__)


@router.get("/best-cases", response_model=BestCaseListResponse)
async def list_best_cases(
    request: Request,
    date: str | None = Query(default=None, description="YYYY-MM-DD"),
):
    checkpoint_service = request.app.state.checkpoint_service
    items = checkpoint_service.list_best_cases(date=date)
    logger.info("Best cases listed: date=%s count=%s", date, len(items))
    return BestCaseListResponse(best_cases=[BestCaseItem(**item) for item in items])


@router.post("/predict", response_model=PredictResponse)
async def predict_with_best_case(payload: PredictRequest, request: Request):
    service = request.app.state.inference_service
    logger.info(
        "Predict request received: model=%s image=%s top_k=%s",
        payload.best_model_path,
        payload.image_path,
        payload.top_k,
    )

    try:
        result = service.predict(
            best_model_path=payload.best_model_path,
            image_path=payload.image_path,
            top_k=payload.top_k,
        )
    except FileNotFoundError as ex:
        logger.warning("Predict request failed: %s", ex)
        raise HTTPException(status_code=404, detail=str(ex))
    except Exception as ex:
        logger.exception("Predict request failed")
        raise HTTPException(status_code=400, detail=str(ex))

    logger.info(
        "Predict request completed: image=%s predicted_label=%s confidence=%.4f",
        payload.image_path,
        result["predicted_label"],
        result["confidence"],
    )
    return PredictResponse(**result)
