using System.Windows;
using ImageTrainer.Infrastructure.Storage;
using ImageTrainer.Services;
using ImageTrainer.Services.Implementations;
using ImageTrainer.Services.Interfaces;
using ImageTrainer.Validators;
using ImageTrainer.ViewModels;
using ImageTrainer.ViewModels.Services;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using System.IO;
using System.Text;

namespace ImageTrainer;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ConfigureLogging();

        try
        {
            var services = new ServiceCollection();
            ConfigureServices(services);
            _serviceProvider = services.BuildServiceProvider();

            var mainViewModel = _serviceProvider.GetRequiredService<MainViewModel>();
            await mainViewModel.InitializeAsync();

            var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
            mainWindow.Show();
            Log.Information("ImageTrainer startup completed.");
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "ImageTrainer startup failed.");
            throw;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_serviceProvider is IAsyncDisposable asyncDisposableProvider)
        {
            asyncDisposableProvider.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        else
        {
            _serviceProvider?.Dispose();
        }

        Log.Information("ImageTrainer shutting down.");
        Log.CloseAndFlush();
        base.OnExit(e);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<CameraConfigValidator>();
        services.AddSingleton<ICameraConfigService, CameraConfigService>();
        services.AddSingleton<ICameraDeviceDiscoveryService, CameraDeviceDiscoveryService>();
        services.AddSingleton<ICameraServiceFactory, CameraServiceFactory>();
        services.AddSingleton<IProjectDataStore, JsonProjectDataStore>();
        services.AddSingleton<ITrainingSettingsStore, JsonTrainingSettingsStore>();
        services.AddSingleton<IOfflineAugmentationService, OfflineAugmentationService>();
        services.AddSingleton<ITrainingApiClient, TrainingApiClient>();
        services.AddSingleton<IValidationApiClient, ValidationApiClient>();
        services.AddSingleton<IUserInteractionService, UserInteractionService>();
        services.AddSingleton<ITrainingDialogService, TrainingDialogService>();
        services.AddSingleton<IValidationDialogService, ValidationDialogService>();

        services.AddSingleton<MainViewModel>();
        services.AddTransient<ValidationViewModel>();
        services.AddSingleton<MainWindow>();
    }

    private static void ConfigureLogging()
    {
        var logDirectory = Path.Combine(AppContext.BaseDirectory, "Logs");
        Directory.CreateDirectory(logDirectory);
        var logPath = Path.Combine(logDirectory, "imagetrainer-.log");

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(
                path: logPath,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}",
                encoding: Encoding.UTF8,
                shared: true)
            .CreateLogger();
    }
}