using System.Windows;
using ImageTrainer.ViewModels;
using Microsoft.Win32;

namespace ImageTrainer.Dialogs;

public partial class ValidationWindow : Window
{
    private bool _disposed;

    public ValidationWindow(ValidationViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = viewModel;
    }

    public ValidationViewModel ViewModel { get; }

    private async void LoadImageButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Image Files|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        await ViewModel.LoadImageFromPathAsync(dialog.FileName);
    }

    private async void CloseButton_OnClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private async void Window_OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await ViewModel.DisposeAsync();
    }
}
