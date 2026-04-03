# ImageTrainPy API Contract (Frontend Handoff)

이 문서는 현재 FastAPI 구현 기준의 실제 API 계약입니다.

## Base URL
- Local: `http://localhost:8000`

## Status Values
- `queued`
- `running`
- `completed`
- `failed`
- `cancel_requested`
- `cancelled`

## Common Error Response
```json
{
  "detail": "Job not found"
}
```

## 1) Health Check
### GET /health
Response 200
```json
{
  "status": "ok"
}
```

## 2) Create Training Job
### POST /train/jobs
Request body
```json
{
  "job_name": "bottle_classifier_v1",
  "dataset": {
    "root_path": "D:/datasets/project1",
    "train_ratio": 0.7,
    "val_ratio": 0.2,
    "test_ratio": 0.1,
    "shuffle": true,
    "seed": 42
  },
  "augmentation": {
    "enabled": true,
    "rotate": { "enabled": true, "min": -10, "max": 10 },
    "flip_horizontal": true,
    "flip_vertical": false,
    "brightness": { "enabled": true, "min": 0.8, "max": 1.2 },
    "contrast": { "enabled": true, "min": 0.8, "max": 1.2 },
    "blur": { "enabled": false, "kernel_size": 3 },
    "noise": { "enabled": false, "std": 0.01 }
  },
  "model": {
    "name": "resnet18",
    "pretrained": true,
    "num_classes": 4
  },
  "hyperparameters": {
    "epochs": 30,
    "batch_size": 32,
    "learning_rate": 0.001,
    "optimizer": "adam",
    "weight_decay": 0.0001,
    "scheduler": "step"
  },
  "early_stopping": {
    "enabled": true,
    "patience": 5,
    "monitor": "val_loss"
  },
  "checkpoint": {
    "save_every_epoch": true,
    "save_best_only": false
  }
}
```

Response 200
```json
{
  "job_id": "job_20260402_140001_bottle_classifier_v1_abc123",
  "status": "queued",
  "message": "Training job created successfully."
}
```

Validation rules
- `dataset.train_ratio + val_ratio + test_ratio == 1.0` 이어야 함
- `epochs >= 1`, `batch_size >= 1`, `learning_rate > 0`

## 3) Get Job State
### GET /train/jobs/{job_id}
Response 200
```json
{
  "job_id": "job_20260402_140001_bottle_classifier_v1_abc123",
  "status": "running",
  "current_epoch": 7,
  "total_epochs": 30,
  "started_at": "2026-04-02T14:00:00.000000",
  "finished_at": null,
  "message": "Training started."
}
```

Response 404
```json
{
  "detail": "Job not found"
}
```

## 4) Get Metric History
### GET /train/jobs/{job_id}/metrics
Response 200
```json
{
  "job_id": "job_20260402_140001_bottle_classifier_v1_abc123",
  "metrics": [
    {
      "epoch": 1,
      "train_loss": 1.24,
      "val_loss": 1.12,
      "accuracy": 0.61,
      "precision": 0.60,
      "recall": 0.61,
      "f1_score": 0.60,
      "checkpoint_path": "runs/job_.../epoch_001.pth"
    }
  ]
}
```

Response 404
```json
{
  "detail": "Job not found"
}
```

## 5) Stream Metrics (SSE)
### GET /train/jobs/{job_id}/metrics/stream
Content-Type
- `text/event-stream`

Event types
- `metric`: epoch metric 도착 시
- `done`: 작업 종료 시

`metric` event data example
```json
{
  "epoch": 2,
  "train_loss": 1.01,
  "val_loss": 0.92,
  "accuracy": 0.71,
  "precision": 0.70,
  "recall": 0.71,
  "f1_score": 0.70,
  "checkpoint_path": "runs/job_.../epoch_002.pth"
}
```

`done` event data example
```json
{
  "status": "completed"
}
```

## 6) Cancel Training Job
### POST /train/jobs/{job_id}/cancel
Response 200
```json
{
  "job_id": "job_20260402_140001_bottle_classifier_v1_abc123",
  "status": "cancel_requested",
  "message": "Cancellation requested."
}
```

Response 400
```json
{
  "detail": "Cancel request is not available for this job"
}
```

## 7) Get Final Result
### GET /train/jobs/{job_id}/result
Response 200
```json
{
  "job_id": "job_20260402_140001_bottle_classifier_v1_abc123",
  "status": "completed",
  "best_epoch": 18,
  "best_metrics": {
    "val_loss": 0.42,
    "accuracy": 0.89,
    "precision": 0.88,
    "recall": 0.89,
    "f1_score": 0.88
  },
  "best_model_path": "runs/job_.../best_model.pth",
  "summary_path": "runs/job_.../summary.json"
}
```

Response 404
```json
{
  "detail": "Job not found"
}
```

## 8) Get Checkpoints
### GET /train/jobs/{job_id}/checkpoints
Response 200
```json
{
  "job_id": "job_20260402_140001_bottle_classifier_v1_abc123",
  "checkpoints": [
    "runs/job_.../epoch_001.pth",
    "runs/job_.../epoch_002.pth",
    "runs/job_.../best_model.pth"
  ]
}
```

Response 404
```json
{
  "detail": "Job not found"
}
```

## 9) Get Label Map
### GET /train/jobs/{job_id}/labels
Response 200
```json
{
  "job_id": "job_20260402_140001_bottle_classifier_v1_abc123",
  "class_to_index": {
    "bottle": 0,
    "can": 1,
    "cup": 2,
    "other": 3
  },
  "index_to_class": {
    "0": "bottle",
    "1": "can",
    "2": "cup",
    "3": "other"
  },
  "class_names": ["bottle", "can", "cup", "other"]
}
```

Response 404
```json
{
  "detail": "Label map not found"
}
```

## 10) List Per-Epoch File Metrics Files
### GET /train/jobs/{job_id}/file-metrics
Response 200
```json
{
  "job_id": "job_20260402_140001_bottle_classifier_v1_abc123",
  "files": [
    "runs/job_.../epoch_001_file_metrics.json",
    "runs/job_.../epoch_002_file_metrics.json"
  ]
}
```

## 11) Get Per-File Metrics By Epoch
### GET /train/jobs/{job_id}/file-metrics/{epoch}
Response 200
```json
{
  "job_id": "job_20260402_140001_bottle_classifier_v1_abc123",
  "epoch": 2,
  "payload": {
    "job_id": "job_20260402_140001_bottle_classifier_v1_abc123",
    "epoch": 2,
    "split": "val",
    "aggregate": {
      "train_loss": 1.01,
      "val_loss": 0.92,
      "accuracy": 0.71,
      "precision": 0.70,
      "recall": 0.71,
      "f1_score": 0.70
    },
    "label_map_path": "runs/job_.../labels.json",
    "class_names": ["bottle", "can", "cup", "other"],
    "files": [
      {
        "file_path": "D:/datasets/project1/cup/img_001.jpg",
        "true_label_index": 2,
        "true_label": "cup",
        "pred_label_index": 2,
        "pred_label": "cup",
        "confidence": 0.973,
        "correct": true
      }
    ]
  }
}
```

Response 404
```json
{
  "detail": "File metrics for epoch not found"
}
```

## Notes for Frontend Agent
- Job 생성 직후에는 `status=queued`를 기대하고, 폴링 또는 SSE를 시작.
- 권장 흐름: `POST /train/jobs` -> `GET /train/jobs/{job_id}` 폴링 + `GET /metrics/stream` 구독.
- 완료 판단: state API에서 `completed|failed|cancelled` 또는 SSE `done` 이벤트 수신.
- 결과 화면은 `GET /train/jobs/{job_id}/result`와 `GET /train/jobs/{job_id}/checkpoints`를 함께 사용.
- 파일 단위 분석 화면은 `GET /train/jobs/{job_id}/labels`로 라벨 맵을 받고, `GET /train/jobs/{job_id}/file-metrics/{epoch}`를 에폭별로 호출.

## OpenAPI
FastAPI 기본 문서도 함께 제공됨.
- Swagger UI: `/docs`
- ReDoc: `/redoc`
- OpenAPI JSON: `/openapi.json`

## 12) List Best Cases (Best Model List)
### GET /inference/best-cases
Query
- `date` (optional): `YYYY-MM-DD`

Response 200
```json
{
  "best_cases": [
    {
      "job_id": "job_20260403_010101_bottle_classifier_v1_a1b2c3",
      "date": "2026-04-03",
      "best_epoch": 18,
      "best_model_path": "runs/job_.../best_model.pth",
      "summary_path": "runs/job_.../summary.json",
      "best_metrics": {
        "val_loss": 0.42,
        "accuracy": 0.89,
        "precision": 0.88,
        "recall": 0.89,
        "f1_score": 0.88
      }
    }
  ]
}
```

## 13) Predict By Best Case Model
### POST /inference/predict
Request body
```json
{
  "best_model_path": "runs/job_.../best_model.pth",
  "image_path": "D:/datasets/project1/test/cup/img_001.jpg",
  "top_k": 3
}
```

Response 200
```json
{
  "best_model_path": "runs/job_.../best_model.pth",
  "image_path": "D:/datasets/project1/test/cup/img_001.jpg",
  "predicted_label_index": 2,
  "predicted_label": "cup",
  "confidence": 0.973,
  "top_predictions": [
    {
      "label_index": 2,
      "label": "cup",
      "confidence": 0.973
    },
    {
      "label_index": 0,
      "label": "bottle",
      "confidence": 0.019
    },
    {
      "label_index": 1,
      "label": "can",
      "confidence": 0.008
    }
  ],
  "class_names": ["bottle", "can", "cup", "other"]
}
```

Response 404
```json
{
  "detail": "Best model path does not exist: runs/job_.../best_model.pth"
}
```

Response 400
```json
{
  "detail": "Checkpoint does not include model config"
}
```
