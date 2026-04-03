# ImageTrainPy Inference API Handoff

이 문서는 WPF/프론트 에이전트가 검증(추론) 기능을 바로 연동할 수 있도록 만든 전용 API 문서입니다.

## 목적

- 학습 결과(best model) 목록을 조회한다.
- 선택한 best model(.pth)과 입력 이미지 경로로 추론을 수행한다.
- 예측 라벨, 신뢰도, Top-K 후보를 반환해 UI 시각화에 사용한다.

## Base URL

- Local: http://localhost:8000

## 엔드포인트 요약

1. GET /inference/best-cases
- 역할: 저장된 학습 결과 중 best model 목록을 반환
- 선택 파라미터: date=YYYY-MM-DD

2. POST /inference/predict
- 역할: best model 경로 + 이미지 경로로 단건 추론 수행
- 입력: best_model_path, image_path, top_k

---

## 1) Best Case 목록 조회

경로
- GET /inference/best-cases

Query
- date (선택): YYYY-MM-DD

기능
- runs 하위의 summary.json 파일들을 스캔한다.
- best_model_path가 존재하는 항목만 추린다.
- date가 주어지면 해당 날짜(job_id에서 추출)만 반환한다.

Response 200 예시

{
  "best_cases": [
    {
      "job_id": "job_20260403_010101_bottle_classifier_v1_a1b2c3",
      "date": "2026-04-03",
      "best_epoch": 18,
      "best_model_path": "runs/job_20260403_010101_bottle_classifier_v1_a1b2c3/best_model.pth",
      "summary_path": "runs/job_20260403_010101_bottle_classifier_v1_a1b2c3/summary.json",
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

UI 사용 포인트
- 목록 다이얼로그의 모델 선택 리스트 소스로 사용.
- date 필터(달력/콤보)와 함께 조회하면 운영이 편함.

---

## 2) Best Model 기반 이미지 추론

경로
- POST /inference/predict

Request Body

{
  "best_model_path": "runs/job_20260403_010101_bottle_classifier_v1_a1b2c3/best_model.pth",
  "image_path": "D:/datasets/project1/test/cup/img_001.jpg",
  "top_k": 3
}

필드 설명
- best_model_path: 선택한 best_model.pth 절대/상대 경로
- image_path: 검사할 이미지 파일 경로
- top_k: 상위 후보 개수 (1~20)

기능
- pth 체크포인트를 로드하고 모델을 복원한다.
- 체크포인트의 class_names를 사용해 인덱스를 라벨로 변환한다.
- 입력 이미지를 학습과 동일한 기본 정규화 파이프라인으로 전처리한다.
- softmax 기반 확률로 최종 예측과 Top-K 후보를 반환한다.

Response 200 예시

{
  "best_model_path": "runs/job_20260403_010101_bottle_classifier_v1_a1b2c3/best_model.pth",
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

UI 사용 포인트
- predicted_label + confidence를 메인 결과 영역에 크게 표시.
- top_predictions를 바 차트/리스트로 시각화.
- class_names를 기준으로 범례/라벨 색상 고정 가능.

---

## 오류 응답 규약

공통 형태

{
  "detail": "..."
}

주요 케이스
1. 404 Not Found
- best model 파일이 없을 때
- 이미지 파일이 없을 때

2. 400 Bad Request
- 체크포인트에 model config가 없거나 손상된 경우
- 모델 복원/추론 중 입력 오류가 있는 경우

---

## 프론트 연동 권장 순서

1. 다이얼로그 오픈 시 GET /inference/best-cases 호출
2. 사용자가 모델 선택 (best_model_path 확보)
3. 카메라 프레임 저장 또는 파일 선택 후 image_path 확보
4. POST /inference/predict 호출
5. 응답으로 라벨/신뢰도/Top-K를 화면 시각화

---

## 운영 메모

- 모델 로딩은 서버에서 캐시되어 동일 pth 재사용 시 성능이 좋아진다.
- best model은 학습 완료 시 runs/job_id/best_model.pth로 저장된다.
- OpenAPI 문서도 병행 사용 가능
  - /docs
  - /openapi.json
