using Avalonia.Controls;
using Avalonia.Input;
using DimoxLauncher.ViewModels;

namespace DimoxLauncher.Views;

public partial class SkinEditorWindow : Window
{
    private readonly CancellationTokenSource _lifetime = new();
    private bool _initialized;

    public SkinEditorWindow()
    {
        InitializeComponent();
        Opened += OnOpened;
        Closed += (_, _) => _lifetime.Cancel();
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        if (_initialized || DataContext is not SkinEditorViewModel viewModel) return;
        _initialized = true;
        try
        {
            await viewModel.InitializeAsync(_lifetime.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void CloseButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => Close();
}
