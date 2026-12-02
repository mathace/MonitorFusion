using System.Windows;
using FluentMessageBox = Wpf.Ui.Controls.MessageBox;
using FluentMessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace MonitorFusion.App.Services;

/// <summary>
/// Fluent-styled message boxes, so confirmations and errors match the rest of the UI
/// instead of the classic Win32 MessageBox.
/// </summary>
internal static class Dialogs
{
    /// <summary>Asks a yes/no question. Returns true when the confirm button was chosen.</summary>
    public static async Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", string cancelText = "Cancel")
    {
        var box = Create(title, message);
        box.PrimaryButtonText = confirmText;
        box.CloseButtonText = cancelText;
        return await box.ShowDialogAsync() == FluentMessageBoxResult.Primary;
    }

    /// <summary>Shows a message with a single close button.</summary>
    public static async Task ShowAsync(string title, string message, string closeText = "OK")
    {
        var box = Create(title, message);
        box.CloseButtonText = closeText;
        await box.ShowDialogAsync();
    }

    private static FluentMessageBox Create(string title, string message)
    {
        var box = new FluentMessageBox
        {
            Title = title,
            Content = new System.Windows.Controls.TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
        };
        var owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
                    ?? Application.Current?.MainWindow;
        if (owner is { IsVisible: true } && owner != box) box.Owner = owner;
        return box;
    }
}
