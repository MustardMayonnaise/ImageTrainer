from __future__ import annotations

import torch.nn as nn
from torchvision import models

from app.models.schemas import ModelConfig


class ModelFactory:
    def create(self, config: ModelConfig):
        name = config.name.lower()
        pretrained = config.pretrained

        if name == "resnet18":
            model = models.resnet18(weights=models.ResNet18_Weights.DEFAULT if pretrained else None)
            in_features = model.fc.in_features
            model.fc = nn.Linear(in_features, config.num_classes)
            return model

        if name == "resnet34":
            model = models.resnet34(weights=models.ResNet34_Weights.DEFAULT if pretrained else None)
            in_features = model.fc.in_features
            model.fc = nn.Linear(in_features, config.num_classes)
            return model

        if name == "mobilenet_v3_small":
            model = models.mobilenet_v3_small(
                weights=models.MobileNet_V3_Small_Weights.DEFAULT if pretrained else None
            )
            in_features = model.classifier[-1].in_features
            model.classifier[-1] = nn.Linear(in_features, config.num_classes)
            return model

        if name == "efficientnet_b0":
            model = models.efficientnet_b0(
                weights=models.EfficientNet_B0_Weights.DEFAULT if pretrained else None
            )
            in_features = model.classifier[-1].in_features
            model.classifier[-1] = nn.Linear(in_features, config.num_classes)
            return model

        raise ValueError(f"Unsupported model name: {config.name}")
