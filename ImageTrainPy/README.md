# ImageTrainPy Backend

PyTorch + FastAPI classification training backend.

## Features
- Async training jobs with `job_id`
- Epoch metric logging (`loss`, `accuracy`, `precision`, `recall`, `f1_score`)
- Job state polling and metric history API
- Server-sent events stream endpoint for metrics
- Job cancellation
- Checkpoint (`.pth`) and summary (`summary.json`) management

## API Endpoints
- `POST /train/jobs`
- `GET /train/jobs/{job_id}`
- `GET /train/jobs/{job_id}/metrics`
- `GET /train/jobs/{job_id}/metrics/stream`
- `POST /train/jobs/{job_id}/cancel`
- `GET /train/jobs/{job_id}/result`
- `GET /train/jobs/{job_id}/checkpoints`
- `GET /health`

## Run
```bash
pip install -r requirements.txt
uvicorn app.main:app --host 0.0.0.0 --port 8000 --reload
```

## Dependency Files
- `requirements.txt`: 개발/업데이트용 범위 지정 의존성
- `requirements.lock.txt`: 운영/배포 재현성용 고정 버전 의존성

운영 배포 시에는 아래 명령을 권장합니다.

```bash
pip install -r requirements.lock.txt
```

## Dataset Layout
Use torchvision `ImageFolder` style:

```text
dataset_root/
  class_a/
    img1.jpg
    img2.jpg
  class_b/
    img3.jpg
```

`dataset.root_path` should point to `dataset_root`.
