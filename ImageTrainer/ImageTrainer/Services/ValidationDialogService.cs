using ImageTrainer.Dialogs;
using ImageTrainer.ViewModels;
using ImageTrainer.ViewModels.Services;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace ImageTrainer.Services;

public sealed class ValidationDialogService : IValidationDialogService
{
    private readonly IServiceProvider _serviceProvider;

    public ValidationDialogService(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    public async Task ShowValidationAsync(CancellationToken cancellationToken = default)
    {
        var viewModel = _serviceProvider.GetRequiredService<ValidationViewModel>();
        await viewModel.InitializeAsync(cancellationToken);

        var dialog = new ValidationWindow(viewModel);
        var owner = WindowOwnerResolver.Resolve();
        if (owner is not null)
        {
            dialog.Owner = owner;
        }

        Log.Information("Validation dialog opened.");
        dialog.ShowDialog();
        Log.Information("Validation dialog closed.");
    }
}
