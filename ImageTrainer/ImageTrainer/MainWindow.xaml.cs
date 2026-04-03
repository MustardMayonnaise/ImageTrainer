using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.ComponentModel;
using ImageTrainer.ViewModels;

namespace ImageTrainer;

public partial class MainWindow : Window
{
    private bool _isClosingConfirmed;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (_isClosingConfirmed)
        {
            base.OnClosing(e);
            return;
        }

        if (DataContext is not MainViewModel vm)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        try
        {
            await vm.FlushAsync();
        }
        finally
        {
            _isClosingConfirmed = true;
            Close();
        }
    }

    private async void MainWindow_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        if (e.OriginalSource is TextBoxBase or ComboBox or PasswordBox)
        {
            return;
        }

        var slotNumber = e.Key switch
        {
            Key.D1 or Key.NumPad1 => 1,
            Key.D2 or Key.NumPad2 => 2,
            Key.D3 or Key.NumPad3 => 3,
            Key.D4 or Key.NumPad4 => 4,
            _ => 0
        };

        if (slotNumber == 0)
        {
            return;
        }

        var parameter = slotNumber.ToString();
        if (viewModel.KeyboardCaptureCommand.CanExecute(parameter))
        {
            await viewModel.KeyboardCaptureCommand.ExecuteAsync(parameter);
            e.Handled = true;
        }
    }
}
