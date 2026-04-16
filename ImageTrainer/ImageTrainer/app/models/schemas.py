from __future__ import annotations

from datetime import datetime
from enum import Enum
from typing import Any

from pydantic import BaseModel, Field, model_validator


class JobStatus(str, Enum):
    queued = "queued"
    running = "running"
    completed = "completed"
    failed = "failed"
    cancelled = "cancelled"
    cancel_requested = "cancel_requested"


class DatasetConfig(BaseModel):
    root_path: str
    train_ratio: float = Field(default=0.7, ge=0.0, le=1.0)
    val_ratio: float = Field(default=0.2, ge=0.0, le=1.0)
    test_ratio: float = Field(default=0.1, ge=0.0, le=1.0)
    shuffle: bool = True
    seed: int = 42

    @model_validator(mode="after")
    def validate_ratios(self) -> "DatasetConfig":
        total = self.train_ratio + self.val_ratio + self.test_ratio
        if abs(total - 1.0) > 1e-6:
            raise ValueError("train_ratio + val_ratio + test_ratio must equal 1.0")
        return self


class RotateConfig(BaseModel):
    enabled: bool = False
    min: float = -10.0
    max: float = 10.0


class RangeConfig(BaseModel):
    enabled: bool = False
    min: float = 0.8
    max: float = 1.2


class BlurConfig(BaseModel):
    enabled: bool = False
    kernel_size: int = 3


class NoiseConfig(BaseModel):
    enabled: bool = False
    std: float = 0.01


class AugmentationConfig(BaseModel):
    enabled: bool = True
    rotate: RotateConfig = Field(default_factory=RotateConfig)
    flip_horizontal: bool = False
    flip_vertical: bool = False
    brightness: RangeConfig = Field(default_factory=RangeConfig)
    contrast: RangeConfig = Field(default_factory=RangeConfig)
    blur: BlurConfig = Field(default_factory=BlurConfig)
    noise: NoiseConfig = Field(default_factory=NoiseConfig)


class ModelConfig(BaseModel):
    name: str = "resnet18"
    pretrained: bool = True
    num_classes: int


class HyperParameterConfig(BaseModel):
    epochs: int = Field(default=20, ge=1)
    batch_size: int = Field(default=32, ge=1)
    learning_rate: float = Field(default=1e-3, gt=0)
    optimizer: str = "adam"
    weight_decay: float = 0.0
    scheduler: str | None = None


class EarlyStoppingConfig(BaseModel):
    enabled: bool = False
    patience: int = Field(default=5, ge=1)
    monitor: str = "val_loss"


class CheckpointConfig(BaseModel):
    save_every_epoch: bool = True
    save_best_only: bool = False


class TrainJobRequest(BaseModel):
    job_name: str
    dataset: DatasetConfig
    augmentation: AugmentationConfig = Field(default_factory=AugmentationConfig)
    model: ModelConfig
    hyperparameters: HyperParameterConfig
    early_stopping: EarlyStoppingConfig = Field(default_factory=EarlyStoppingConfig)
    checkpoint: CheckpointConfig = Field(default_factory=CheckpointConfig)


class TrainJobCreateResponse(BaseModel):
    job_id: str
    status: JobStatus
    message: str


class JobStateResponse(BaseModel):
    job_id: str
    status: JobStatus
    current_epoch: int
    total_epochs: int
    started_at: datetime | None
    finished_at: datetime | None
    message: str | None = None


class EpochMetric(BaseModel):
    epoch: int
    train_loss: float
    val_loss: float
    accuracy: float
    precision: float
    recall: float
    f1_score: float
    checkpoint_path: str | None = None


class JobMetricsResponse(BaseModel):
    job_id: str
    metrics: list[EpochMetric]


class CancelResponse(BaseModel):
    job_id: str
    status: JobStatus
    message: str


class JobResultResponse(BaseModel):
    job_id: str
    status: JobStatus
    best_epoch: int | None
    best_metrics: dict[str, float] | None
    best_model_path: str | None
    summary_path: str | None


class CheckpointListResponse(BaseModel):
    job_id: str
    checkpoints: list[str]


class LabelMapResponse(BaseModel):
    job_id: str
    class_to_index: dict[str, int]
    index_to_class: dict[str, str]
    class_names: list[str]


class FileMetricFilesResponse(BaseModel):
    job_id: str
    files: list[str]


class FileMetricEpochResponse(BaseModel):
    job_id: str
    epoch: int
    payload: dict[str, Any]


class BestCaseItem(BaseModel):
    job_id: str
    date: str | None = None
    best_epoch: int | None = None
    best_model_path: str
    summary_path: str
    best_metrics: dict[str, float] | None = None


class BestCaseListResponse(BaseModel):
    best_cases: list[BestCaseItem]


class PredictRequest(BaseModel):
    best_model_path: str
    image_path: str
    top_k: int = Field(default=3, ge=1, le=20)


class PredictTopItem(BaseModel):
    label_index: int
    label: str
    confidence: float


class PredictResponse(BaseModel):
    best_model_path: str
    image_path: str
    predicted_label_index: int
    predicted_label: str
    confidence: float
    top_predictions: list[PredictTopItem]
    class_names: list[str]


class JobRuntimeState(BaseModel):
    job_id: str
    request: TrainJobRequest
    status: JobStatus = JobStatus.queued
    current_epoch: int = 0
    total_epochs: int = 0
    started_at: datetime | None = None
    finished_at: datetime | None = None
    message: str | None = None
    error: str | None = None
    best_epoch: int | None = None
    best_metrics: dict[str, float] | None = None
    best_model_path: str | None = None
    summary_path: str | None = None
    extra: dict[str, Any] = Field(default_factory=dict)
