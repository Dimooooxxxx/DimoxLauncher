using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DimoxLauncher.Services;

namespace DimoxLauncher.Views;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog()
    {
        InitializeComponent();
    }

    public ConfirmDialogResult Result { get; private set; } = new(false, false);

    public void Configure(string title, string message, string confirmText, string cancelText, bool destructive,
        string? optionLabel, bool optionDefault)
    {
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        CancelButton.Content = cancelText;
        Title = title;

        if (destructive)
        {
            ConfirmButton.Classes.Remove("primary");
            ConfirmButton.Classes.Add("dangerSolid");
        }

        if (!string.IsNullOrWhiteSpace(optionLabel))
        {
            OptionPanel.IsVisible = true;
            OptionCheck.Content = optionLabel;
            OptionCheck.IsChecked = optionDefault;
        }
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void ConfirmButton_Click(object? sender, RoutedEventArgs e)
    {
        Result = new ConfirmDialogResult(true, OptionCheck.IsChecked == true);
        Close();
    }

    private void CancelButton_Click(object? sender, RoutedEventArgs e)
    {
        Result = new ConfirmDialogResult(false, false);
        Close();
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        Result = new ConfirmDialogResult(false, false);
        Close();
    }
}
