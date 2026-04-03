using System.Windows;

namespace ImageTrainer.Dialogs;

public partial class TextInputDialog : Window
{
    public TextInputDialog(string titleText, string messageText, string? initialValue = null)
    {
        InitializeComponent();
        DataContext = this;

        Title = titleText;
        TitleText = titleText;
        MessageText = messageText;
        InputText = initialValue ?? string.Empty;
    }

    public string TitleText { get; }

    public string MessageText { get; }

    public string InputText { get; set; }

    private void OkButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
