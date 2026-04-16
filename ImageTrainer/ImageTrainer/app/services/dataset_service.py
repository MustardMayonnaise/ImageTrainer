from __future__ import annotations

from dataclasses import dataclass
from pathlib import Path

import torch
from torch.utils.data import DataLoader, Dataset
from torchvision import transforms
from torchvision.datasets import ImageFolder
from torchvision.datasets.folder import default_loader

from app.core.logging_config import get_logger
from app.models.schemas import AugmentationConfig, DatasetConfig


logger = get_logger(__name__)


class PathLabelDataset(Dataset):
    def __init__(self, samples: list[tuple[str, int]], transform=None) -> None:
        self.samples = samples
        self.transform = transform

    def __len__(self) -> int:
        return len(self.samples)

    def __getitem__(self, idx: int):
        path, label = self.samples[idx]
        image = default_loader(path)
        if self.transform is not None:
            image = self.transform(image)
        return image, label, path


@dataclass
class DataLoaders:
    train_loader: DataLoader
    val_loader: DataLoader
    test_loader: DataLoader
    class_names: list[str]


class DatasetService:
    def __init__(self, image_size: int = 224, num_workers: int = 0) -> None:
        self.image_size = image_size
        self.num_workers = num_workers

    def create_dataloaders(
        self,
        dataset_config: DatasetConfig,
        aug_config: AugmentationConfig,
        batch_size: int,
    ) -> DataLoaders:
        root = Path(dataset_config.root_path)
        if not root.exists():
            raise FileNotFoundError(f"Dataset path does not exist: {root}")

        base_dataset = ImageFolder(root=str(root))
        samples = base_dataset.samples
        class_names = base_dataset.classes
        logger.info(
            "Dataset discovered: root=%s classes=%s samples=%s",
            str(root),
            len(class_names),
            len(samples),
        )

        if len(samples) == 0:
            raise ValueError("No images found in dataset root.")

        train_transform = self._build_transform(aug_config, is_train=True)
        eval_transform = self._build_transform(aug_config, is_train=False)

        generator = torch.Generator().manual_seed(dataset_config.seed)
        indices = torch.randperm(len(samples), generator=generator).tolist()

        train_end = int(len(indices) * dataset_config.train_ratio)
        val_end = train_end + int(len(indices) * dataset_config.val_ratio)

        train_samples = [samples[i] for i in indices[:train_end]]
        val_samples = [samples[i] for i in indices[train_end:val_end]]
        test_samples = [samples[i] for i in indices[val_end:]]
        logger.info(
            "Dataset split completed: train=%s val=%s test=%s",
            len(train_samples),
            len(val_samples),
            len(test_samples),
        )

        train_dataset = PathLabelDataset(train_samples, transform=train_transform)
        val_dataset = PathLabelDataset(val_samples, transform=eval_transform)
        test_dataset = PathLabelDataset(test_samples, transform=eval_transform)

        train_loader = DataLoader(
            train_dataset,
            batch_size=batch_size,
            shuffle=dataset_config.shuffle,
            num_workers=self.num_workers,
            pin_memory=True,
        )
        val_loader = DataLoader(
            val_dataset,
            batch_size=batch_size,
            shuffle=False,
            num_workers=self.num_workers,
            pin_memory=True,
        )
        test_loader = DataLoader(
            test_dataset,
            batch_size=batch_size,
            shuffle=False,
            num_workers=self.num_workers,
            pin_memory=True,
        )

        return DataLoaders(
            train_loader=train_loader,
            val_loader=val_loader,
            test_loader=test_loader,
            class_names=class_names,
        )

    def _build_transform(self, aug: AugmentationConfig, is_train: bool):
        transform_list: list = []
        if is_train and aug.enabled:
            if aug.rotate.enabled:
                transform_list.append(transforms.RandomRotation((aug.rotate.min, aug.rotate.max)))
            if aug.flip_horizontal:
                transform_list.append(transforms.RandomHorizontalFlip())
            if aug.flip_vertical:
                transform_list.append(transforms.RandomVerticalFlip())
            if aug.brightness.enabled or aug.contrast.enabled:
                brightness = None
                contrast = None
                if aug.brightness.enabled:
                    brightness = (aug.brightness.min, aug.brightness.max)
                if aug.contrast.enabled:
                    contrast = (aug.contrast.min, aug.contrast.max)
                transform_list.append(
                    transforms.ColorJitter(brightness=brightness, contrast=contrast)
                )
            if aug.blur.enabled:
                kernel_size = max(1, aug.blur.kernel_size)
                if kernel_size % 2 == 0:
                    kernel_size += 1
                transform_list.append(transforms.GaussianBlur(kernel_size=kernel_size))

        transform_list.extend(
            [
                transforms.Resize((self.image_size, self.image_size)),
                transforms.ToTensor(),
            ]
        )

        if is_train and aug.enabled and aug.noise.enabled:
            transform_list.append(
                transforms.Lambda(lambda x: x + torch.randn_like(x) * aug.noise.std)
            )

        transform_list.append(
            transforms.Normalize(mean=[0.485, 0.456, 0.406], std=[0.229, 0.224, 0.225])
        )

        return transforms.Compose(transform_list)
