using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DimoxLauncher.ViewModels;

namespace DimoxLauncher.Views;

public partial class InstallationEditorWindow : Window
{
    private InstallationEditorViewModel? _viewModel;
    private bool _closing;
    private readonly CancellationTokenSource _lifetime = new();

    public InstallationEditorWindow()
    {
        InitializeComponent();
        Opened += OnOpened;
        Closed += OnClosed;
    }

    public InstallationEditorResult? Result { get; private set; }

    private async void OnOpened(object? sender, EventArgs e)
    {
        _viewModel = DataContext as InstallationEditorViewModel;
        if (_viewModel is null) return;
        _viewModel.Completed += OnCompleted;
        try
        {
            await _viewModel.InitializeAsync(_lifetime.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnCompleted(InstallationEditorResult? result)
    {
        if (_closing) return;
        _closing = true;
        Result = result;
        if (_viewModel is not null)
            _viewModel.Completed -= OnCompleted;
        Close();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        if (_viewModel is not null)
        {
            _viewModel.Completed -= OnCompleted;
            if (!_closing)
            {
                _closing = true;
                _viewModel.CancelCommand.Execute(null);
            }
        }
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
            _viewModel.CancelCommand.Execute(null);
        else
            Close();
    }
}
