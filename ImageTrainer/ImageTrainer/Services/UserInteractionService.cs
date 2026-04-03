using System.IO;
using System.Windows;
using ImageTrainer.Dialogs;
using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;
using ImageTrainer.ViewModels.Services;
using Microsoft.Win32;

namespace ImageTrainer.Services;

public sealed class UserInteractionService : IUserInteractionService
{
    private readonly ICameraConfigService _cameraConfigService;
    private readonly ICameraDeviceDiscoveryService _cameraDeviceDiscoveryService;

    public UserInteractionService(
        ICameraConfigService cameraConfigService,
        ICameraDeviceDiscoveryService cameraDeviceDiscoveryService)
    {
        _cameraConfigService = cameraConfigService;
        _cameraDeviceDiscoveryService = cameraDeviceDiscoveryService;
    }

    public Task<string?> PromptTextAsync(string title, string message, string? initialValue = null)
    {
        var dialog = new TextInputDialog(title, message, initialValue);
        var owner = WindowOwnerResolver.Resolve();
        if (owner is not null)
        {
            dialog.Owner = owner;
        }

        var result = dialog.ShowDialog();
        return Task.FromResult(result == true ? dialog.InputText : null);
    }

    public Task<bool> ConfirmAsync(string title, string message)
    {
        var owner = WindowOwnerResolver.Resolve();
        var result = owner is null
            ? MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question)
            : MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question);

        return Task.FromResult(result == MessageBoxResult.Yes);
    }

    public void ShowInfo(string title, string message)
    {
        ShowOwnedMessageBox(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public async Task<bool> EditCameraSlotAsync(CameraSlotConfig slotConfig, CancellationToken cancellationToken = default)
    {
        var initialDevices = await SafeDiscoverDevicesAsync(cancellationToken);
        var dialog = new CameraSlotSettingsWindow(slotConfig, initialDevices, SafeDiscoverDevicesAsync);
        var owner = WindowOwnerResolver.Resolve();
        if (owner is not null)
        {
            dialog.Owner = owner;
        }

        var result = dialog.ShowDialog();
        if (result != true || dialog.EditedSlot is null)
        {
            return false;
        }

        var saveResult = await _cameraConfigService.SaveSlotAsync(dialog.EditedSlot, cancellationToken);
        var failedMessage = saveResult.Messages.LastOrDefault(
            message => message.Contains("save failed", StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(failedMessage))
        {
            ShowOwnedMessageBox(failedMessage, "카메라 설정 저장 실패", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        var savedSlot = saveResult.Slots.FirstOrDefault(slot => slot.SlotNumber == dialog.EditedSlot.SlotNumber);
        if (savedSlot is null)
        {
            ShowOwnedMessageBox("저장 결과에서 슬롯을 찾을 수 없습니다.", "카메라 설정", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        if (dialog.EditedSlot.Enabled && !savedSlot.Enabled)
        {
            var validationMessage = savedSlot.ValidationError
                ?? saveResult.Messages.LastOrDefault(message =>
                    message.Contains($"Slot{savedSlot.SlotNumber}", StringComparison.OrdinalIgnoreCase))
                ?? "저장 값이 유효성 검사에서 비활성화되었습니다.";

            ShowOwnedMessageBox(validationMessage, "카메라 설정 유효성", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        return true;
    }

    public Task<IReadOnlyList<string>> PickImageFilesAsync(string? initialDirectory = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var dialog = new OpenFileDialog
        {
            Filter = "Image Files|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.webp",
            Multiselect = true,
            CheckFileExists = true
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory))
        {
            try
            {
                var resolved = Path.GetFullPath(initialDirectory);
                if (Directory.Exists(resolved))
                {
                    dialog.InitialDirectory = resolved;
                }
            }
            catch
            {
                // Ignore invalid initial directory.
            }
        }

        var owner = WindowOwnerResolver.Resolve();
        var result = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        if (result != true)
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        var files = dialog.FileNames
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return Task.FromResult<IReadOnlyList<string>>(files);
    }

    private async Task<IReadOnlyList<CameraDeviceInfo>> SafeDiscoverDevicesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _cameraDeviceDiscoveryService.DiscoverAsync(cancellationToken);
        }
        catch
        {
            return [];
        }
    }

    private static void ShowOwnedMessageBox(string message, string title, MessageBoxButton buttons, MessageBoxImage image)
    {
        var owner = WindowOwnerResolver.Resolve();
        if (owner is null)
        {
            MessageBox.Show(message, title, buttons, image);
            return;
        }

        MessageBox.Show(owner, message, title, buttons, image);
    }
}
