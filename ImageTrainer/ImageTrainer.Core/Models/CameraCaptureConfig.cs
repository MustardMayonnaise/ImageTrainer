namespace ImageTrainer.Models;

public sealed class CameraCaptureConfig
{
    public int Width { get; set; } = 1920;

    public int Height { get; set; } = 1080;

    public int Fps { get; set; } = 30;
}
