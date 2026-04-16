from __future__ import annotations

from pathlib import Path

import torch
import torch.nn.functional as F
from PIL import Image
from torchvision import transforms

from app.core.logging_config import get_logger
from app.models.schemas import ModelConfig
from app.services.model_factory import ModelFactory


logger = get_logger(__name__)


class InferenceService:
    def __init__(self, model_factory: ModelFactory, image_size: int = 224) -> None:
        self.model_factory = model_factory
        self.image_size = image_size
        self._cache: dict[str, tuple[float, torch.nn.Module, list[str], torch.device]] = {}
        self._transform = transforms.Compose(
            [
                transforms.Resize((self.image_size, self.image_size)),
                transforms.ToTensor(),
                transforms.Normalize(mean=[0.485, 0.456, 0.406], std=[0.229, 0.224, 0.225]),
            ]
        )

    def predict(self, best_model_path: str, image_path: str, top_k: int = 3) -> dict:
        image_file = Path(image_path)
        if not image_file.exists():
            raise FileNotFoundError(f"Image path does not exist: {image_path}")

        model, class_names, device = self._load_model(best_model_path)

        image = Image.open(image_file).convert("RGB")
        tensor = self._transform(image).unsqueeze(0).to(device)

        with torch.no_grad():
            logits = model(tensor)
            probs = F.softmax(logits, dim=1)[0].detach().cpu()

        pred_idx = int(torch.argmax(probs).item())
        pred_label = class_names[pred_idx] if pred_idx < len(class_names) else str(pred_idx)
        confidence = float(probs[pred_idx].item())

        k = max(1, min(top_k, probs.shape[0]))
        top_values, top_indices = torch.topk(probs, k=k)
        top_predictions = []
        for value, idx in zip(top_values.tolist(), top_indices.tolist()):
            label = class_names[idx] if idx < len(class_names) else str(idx)
            top_predictions.append(
                {
                    "label_index": int(idx),
                    "label": label,
                    "confidence": float(value),
                }
            )

        return {
            "best_model_path": best_model_path,
            "image_path": image_path,
            "predicted_label_index": pred_idx,
            "predicted_label": pred_label,
            "confidence": confidence,
            "top_predictions": top_predictions,
            "class_names": class_names,
        }

    def _load_model(self, best_model_path: str):
        model_file = Path(best_model_path)
        if not model_file.exists():
            raise FileNotFoundError(f"Best model path does not exist: {best_model_path}")

        mtime = model_file.stat().st_mtime
        cache_key = str(model_file.resolve())

        cached = self._cache.get(cache_key)
        if cached is not None and cached[0] == mtime:
            return cached[1], cached[2], cached[3]

        device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
        checkpoint = torch.load(model_file, map_location=device)

        config = checkpoint.get("config", {})
        model_config_raw = config.get("model")
        if model_config_raw is None:
            raise ValueError("Checkpoint does not include model config")

        model_config = ModelConfig(**model_config_raw)
        model_config.pretrained = False

        model = self.model_factory.create(model_config).to(device)
        model.load_state_dict(checkpoint["model_state_dict"])
        model.eval()

        class_names = checkpoint.get("class_names")
        if not class_names:
            class_names = [str(i) for i in range(model_config.num_classes)]

        self._cache[cache_key] = (mtime, model, class_names, device)
        logger.info("Inference model loaded: path=%s classes=%s device=%s", best_model_path, len(class_names), device.type)
        return model, class_names, device
