using System.Windows.Controls;
using System.Windows.Input;
using ImageTrainer.ViewModels;
using System.Windows;

namespace ImageTrainer.Presentation.Control;

public partial class CameraControl : UserControl
{
    public CameraControl()
    {
        InitializeComponent();
    }

    private void ThumbnailBorder_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not CameraSlotViewModel vm)
        {
            return;
        }

        if (sender is FrameworkElement element && element.Tag is ThumbnailItemViewModel thumbnail)
        {
            var useRangeSelection = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            vm.SelectThumbnailFromUi(thumbnail, useRangeSelection);
        }

        e.Handled = true;
    }

    private void ThumbnailBorder_OnMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not CameraSlotViewModel vm)
        {
            return;
        }

        vm.ClearSelectionFromUi();
        e.Handled = true;
    }
}
