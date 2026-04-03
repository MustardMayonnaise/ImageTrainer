using ImageTrainer.Models;

namespace ImageTrainer.Services.Interfaces;

public interface IOfflineAugmentationService
{
    IReadOnlyList<string> CreateAugmentedImages(
        string sourceImagePath,
        string outputDirectory,
        string outputFileStem,
        string extension,
        AugmentationSettings settings);
}
