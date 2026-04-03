using System.Windows;
using ImageTrainer.Models;

namespace ImageTrainer.Dialogs;

public partial class TrainingSettingsWindow : Window
{
    public TrainingSettingsWindow(TrainingSettingsRoot settings)
    {
        InitializeComponent();
        Settings = settings;
        ExcludeSlot1 = settings.ExcludedSlots.Contains(1);
        ExcludeSlot2 = settings.ExcludedSlots.Contains(2);
        ExcludeSlot3 = settings.ExcludedSlots.Contains(3);
        ExcludeSlot4 = settings.ExcludedSlots.Contains(4);
        DataContext = this;
    }

    public TrainingSettingsRoot Settings { get; }

    public bool ExcludeSlot1 { get; set; }

    public bool ExcludeSlot2 { get; set; }

    public bool ExcludeSlot3 { get; set; }

    public bool ExcludeSlot4 { get; set; }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var excludedSlots = new List<int>();
        if (ExcludeSlot1)
        {
            excludedSlots.Add(1);
        }

        if (ExcludeSlot2)
        {
            excludedSlots.Add(2);
        }

        if (ExcludeSlot3)
        {
            excludedSlots.Add(3);
        }

        if (ExcludeSlot4)
        {
            excludedSlots.Add(4);
        }

        Settings.ExcludedSlots = excludedSlots;
        DialogResult = true;
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
