using System.Windows;
using Wpf.Ui.Controls;

namespace MonitorFusion.App.Views;

public partial class SaveLayoutDialog : FluentWindow
{
    public string LayoutName { get; private set; } = string.Empty;

    public SaveLayoutDialog(string defaultName = "")
    {
        InitializeComponent();
        NameTextBox.Text = defaultName;
        SaveButton.IsEnabled = !string.IsNullOrWhiteSpace(defaultName);
        Loaded += (_, _) => { NameTextBox.Focus(); NameTextBox.SelectAll(); };
    }

    private void NameTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        => SaveButton.IsEnabled = !string.IsNullOrWhiteSpace(NameTextBox.Text);

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameTextBox.Text)) return;
        LayoutName = NameTextBox.Text.Trim();
        DialogResult = true;
        Close();
    }
}
