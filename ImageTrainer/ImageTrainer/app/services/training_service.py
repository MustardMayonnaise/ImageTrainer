from __future__ import annotations

import asyncio
from datetime import datetime
from uuid import uuid4

import torch
import torch.nn as nn
import torch.nn.functional as F
from sklearn.metrics import precision_recall_fscore_support
from torch.optim import SGD, Adam, AdamW
from torch.optim.lr_scheduler import CosineAnnealingLR, StepLR

from app.core.job_state_manager import JobStateManager
from app.core.logging_config import get_logger
from app.models.schemas import EpochMetric, JobStatus, TrainJobRequest
from app.services.checkpoint_service import CheckpointService
from app.services.dataset_service import DatasetService
from app.services.metric_logger import MetricLogger
from app.services.model_factory import ModelFactory


logger = get_logger(__name__)


class TrainingService:
    def __init__(
        self,
        job_state_manager: JobStateManager,
        dataset_service: DatasetService,
        model_factory: ModelFactory,
        checkpoint_service: CheckpointService,
        metric_logger: MetricLogger,
    ) -> None:
        self.job_state_manager = job_state_manager
        self.dataset_service = dataset_service
        self.model_factory = model_factory
        self.checkpoint_service = checkpoint_service
        self.metric_logger = metric_logger
        self._tasks: dict[str, asyncio.Task] = {}

    async def start_job(self, request: TrainJobRequest) -> str:
        job_id = self._build_job_id(request.job_name)
        self.job_state_manager.create_job(job_id, request)
        self.metric_logger.init_job(job_id)
        self._tasks[job_id] = asyncio.create_task(self._run_job(job_id))
        logger.info("Training task scheduled: job_id=%s job_name=%s", job_id, request.job_name)
        return job_id

    async def _run_job(self, job_id: str) -> None:
        self.job_state_manager.update_status(job_id, JobStatus.running, "Training started.")
        logger.info("Training started: job_id=%s", job_id)
        try:
            await asyncio.to_thread(self._train_loop, job_id)
        except Exception as ex:
            logger.exception("Training failed: job_id=%s error=%s", job_id, ex)
            self.job_state_manager.update_status(
                job_id,
                JobStatus.failed,
                message="Training failed.",
                error=str(ex),
            )

    def _train_loop(self, job_id: str) -> None:
        state = self.job_state_manager.get_job(job_id)
        if state is None:
            logger.warning("Training loop stopped: missing state for job_id=%s", job_id)
            return

        request = state.request
        run_dir = self.checkpoint_service.get_run_dir(job_id)
        logger.info("Preparing dataloaders: job_id=%s dataset_root=%s", job_id, request.dataset.root_path)

        data = self.dataset_service.create_dataloaders(
            dataset_config=request.dataset,
            aug_config=request.augmentation,
            batch_size=request.hyperparameters.batch_size,
        )
        label_map_path = self.checkpoint_service.save_label_map(job_id, data.class_names)

        device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
        model = self.model_factory.create(request.model).to(device)
        logger.info("Model initialized: job_id=%s model=%s device=%s", job_id, request.model.name, device.type)
        criterion = nn.CrossEntropyLoss()
        optimizer = self._create_optimizer(model, request)
        scheduler = self._create_scheduler(optimizer, request)

        best_value = float("inf") if request.early_stopping.monitor == "val_loss" else float("-inf")
        best_epoch = None
        best_metrics = None
        best_model_path = None
        no_improve_count = 0
        epoch_file_metric_paths: list[str] = []

        for epoch in range(1, request.hyperparameters.epochs + 1):
            if self.job_state_manager.is_cancel_requested(job_id):
                logger.info("Training cancelled before epoch: job_id=%s epoch=%s", job_id, epoch)
                self.job_state_manager.update_status(job_id, JobStatus.cancelled, "Training cancelled.")
                return

            self.job_state_manager.update_epoch(job_id, epoch)
            train_loss = self._train_one_epoch(model, data.train_loader, criterion, optimizer, device)
            val_loss, accuracy, precision, recall, f1_score, file_records = self._validate(
                model,
                data.val_loader,
                criterion,
                device,
                data.class_names,
            )

            checkpoint_path = None
            save_checkpoint = request.checkpoint.save_every_epoch
            if request.checkpoint.save_best_only:
                save_checkpoint = False

            payload = {
                "epoch": epoch,
                "model_state_dict": model.state_dict(),
                "optimizer_state_dict": optimizer.state_dict(),
                "train_loss": train_loss,
                "val_loss": val_loss,
                "accuracy": accuracy,
                "precision": precision,
                "recall": recall,
                "f1_score": f1_score,
                "class_names": data.class_names,
                "config": request.model_dump(),
                "timestamp": datetime.utcnow().isoformat(),
            }

            if save_checkpoint:
                checkpoint_path = self.checkpoint_service.save_epoch_checkpoint(job_id, epoch, payload)

            per_file_payload = {
                "job_id": job_id,
                "epoch": epoch,
                "split": "val",
                "aggregate": {
                    "train_loss": float(train_loss),
                    "val_loss": float(val_loss),
                    "accuracy": float(accuracy),
                    "precision": float(precision),
                    "recall": float(recall),
                    "f1_score": float(f1_score),
                },
                "label_map_path": label_map_path,
                "class_names": data.class_names,
                "files": file_records,
            }
            per_file_path = self.checkpoint_service.save_epoch_file_metrics(job_id, epoch, per_file_payload)
            epoch_file_metric_paths.append(per_file_path)

            epoch_metric = EpochMetric(
                epoch=epoch,
                train_loss=float(train_loss),
                val_loss=float(val_loss),
                accuracy=float(accuracy),
                precision=float(precision),
                recall=float(recall),
                f1_score=float(f1_score),
                checkpoint_path=checkpoint_path,
            )
            self.metric_logger.log_metric(job_id, epoch_metric, run_dir)
            logger.info(
                "Epoch completed: job_id=%s epoch=%s train_loss=%.4f val_loss=%.4f accuracy=%.4f f1=%.4f",
                job_id,
                epoch,
                epoch_metric.train_loss,
                epoch_metric.val_loss,
                epoch_metric.accuracy,
                epoch_metric.f1_score,
            )

            monitor_value = val_loss if request.early_stopping.monitor == "val_loss" else accuracy
            improved = (
                monitor_value < best_value
                if request.early_stopping.monitor == "val_loss"
                else monitor_value > best_value
            )

            if improved:
                best_value = monitor_value
                best_epoch = epoch
                best_metrics = {
                    "val_loss": float(val_loss),
                    "accuracy": float(accuracy),
                    "precision": float(precision),
                    "recall": float(recall),
                    "f1_score": float(f1_score),
                }
                best_model_path = self.checkpoint_service.save_best_model(job_id, payload)
                self.job_state_manager.update_best(
                    job_id=job_id,
                    best_epoch=best_epoch,
                    best_metrics=best_metrics,
                    best_model_path=best_model_path,
                )
                logger.info(
                    "Best model updated: job_id=%s epoch=%s monitor=%s value=%.4f",
                    job_id,
                    best_epoch,
                    request.early_stopping.monitor,
                    float(monitor_value),
                )
                no_improve_count = 0
            else:
                no_improve_count += 1

            if scheduler is not None:
                scheduler.step()

            if request.early_stopping.enabled and no_improve_count >= request.early_stopping.patience:
                logger.info(
                    "Early stopping triggered: job_id=%s epoch=%s patience=%s",
                    job_id,
                    epoch,
                    request.early_stopping.patience,
                )
                break

        if self.job_state_manager.is_cancel_requested(job_id):
            logger.info("Training cancelled after loop: job_id=%s", job_id)
            self.job_state_manager.update_status(job_id, JobStatus.cancelled, "Training cancelled.")
            return

        summary = {
            "job_id": job_id,
            "status": "completed",
            "best_epoch": best_epoch,
            "best_metrics": best_metrics,
            "best_model_path": best_model_path,
            "label_map_path": label_map_path,
            "metric_history": [metric.model_dump() for metric in self.metric_logger.get_metrics(job_id)],
            "per_epoch_file_metrics": epoch_file_metric_paths,
            "checkpoints": self.checkpoint_service.list_checkpoints(job_id),
        }
        summary_path = self.checkpoint_service.save_summary(job_id, summary)
        self.job_state_manager.set_summary_path(job_id, summary_path)
        self.job_state_manager.update_status(job_id, JobStatus.completed, "Training completed.")
        logger.info("Training completed: job_id=%s summary_path=%s", job_id, summary_path)

    def _train_one_epoch(self, model, loader, criterion, optimizer, device) -> float:
        model.train()
        total_loss = 0.0
        num_batches = 0

        for inputs, labels, _ in loader:
            inputs = inputs.to(device, non_blocking=True)
            labels = labels.to(device, non_blocking=True)

            optimizer.zero_grad(set_to_none=True)
            outputs = model(inputs)
            loss = criterion(outputs, labels)
            loss.backward()
            optimizer.step()

            total_loss += loss.item()
            num_batches += 1

        if num_batches == 0:
            return 0.0
        return total_loss / num_batches

    def _validate(self, model, loader, criterion, device, class_names: list[str]):
        model.eval()
        total_loss = 0.0
        num_batches = 0
        all_labels = []
        all_preds = []
        file_records = []

        with torch.no_grad():
            for inputs, labels, paths in loader:
                inputs = inputs.to(device, non_blocking=True)
                labels = labels.to(device, non_blocking=True)
                outputs = model(inputs)
                loss = criterion(outputs, labels)

                preds = torch.argmax(outputs, dim=1)
                probs = F.softmax(outputs, dim=1)
                confidences = torch.max(probs, dim=1).values
                all_labels.extend(labels.cpu().tolist())
                all_preds.extend(preds.cpu().tolist())

                label_cpu = labels.cpu().tolist()
                pred_cpu = preds.cpu().tolist()
                conf_cpu = confidences.cpu().tolist()

                for file_path, true_idx, pred_idx, confidence in zip(paths, label_cpu, pred_cpu, conf_cpu):
                    file_records.append(
                        {
                            "file_path": str(file_path),
                            "true_label_index": int(true_idx),
                            "true_label": class_names[int(true_idx)],
                            "pred_label_index": int(pred_idx),
                            "pred_label": class_names[int(pred_idx)],
                            "confidence": float(confidence),
                            "correct": bool(int(true_idx) == int(pred_idx)),
                        }
                    )

                total_loss += loss.item()
                num_batches += 1

        if num_batches == 0:
            return 0.0, 0.0, 0.0, 0.0, 0.0, []

        val_loss = total_loss / num_batches
        correct = sum(1 for y, p in zip(all_labels, all_preds) if y == p)
        accuracy = correct / len(all_labels) if all_labels else 0.0
        precision, recall, f1_score, _ = precision_recall_fscore_support(
            all_labels,
            all_preds,
            average="macro",
            zero_division=0,
        )

        return val_loss, accuracy, precision, recall, f1_score, file_records

    def _create_optimizer(self, model, request: TrainJobRequest):
        hp = request.hyperparameters
        optim = hp.optimizer.lower()
        params = model.parameters()

        if optim == "adam":
            return Adam(params, lr=hp.learning_rate, weight_decay=hp.weight_decay)
        if optim == "adamw":
            return AdamW(params, lr=hp.learning_rate, weight_decay=hp.weight_decay)
        if optim == "sgd":
            return SGD(params, lr=hp.learning_rate, weight_decay=hp.weight_decay, momentum=0.9)

        raise ValueError(f"Unsupported optimizer: {hp.optimizer}")

    def _create_scheduler(self, optimizer, request: TrainJobRequest):
        scheduler_name = request.hyperparameters.scheduler
        if scheduler_name is None:
            return None

        name = scheduler_name.lower()
        if name == "step":
            return StepLR(optimizer, step_size=10, gamma=0.1)
        if name == "cosine":
            return CosineAnnealingLR(optimizer, T_max=request.hyperparameters.epochs)

        raise ValueError(f"Unsupported scheduler: {scheduler_name}")

    def _build_job_id(self, job_name: str) -> str:
        now = datetime.utcnow().strftime("%Y%m%d_%H%M%S")
        suffix = uuid4().hex[:6]
        normalized = "".join(ch if ch.isalnum() or ch in "-_" else "_" for ch in job_name)
        return f"job_{now}_{normalized}_{suffix}"
