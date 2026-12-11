using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.VisualTree;
using DimoxLauncher.ViewModels;

namespace DimoxLauncher.Views;

public partial class MainWindow : Window
{
    private bool _closing;

    public MainWindow()
    {
        InitializeComponent();
        using var iconStream = AssetLoader.Open(new Uri("avares://DimoxLauncher/Assets/Icons/dimox.png"));
        Icon = new WindowIcon(iconStream);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (DataContext is not MainWindowViewModel vm) return;
        var (width, height, maximized) = vm.GetWindowState();
        if (width >= 900 && height >= 600)
        {
            Width = Math.Min(width, 3840);
            Height = Math.Min(height, 2160);
        }

        if (maximized)
            WindowState = WindowState.Maximized;

        _ = vm.InitializeAsync();
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Control control &&
            (control is Button || control.FindAncestorOfType<Button>() is not null))
            return;
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        BeginMoveDrag(e);
    }

    private void MinimizeButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        => ToggleMaximize();

    private void CloseButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => Close();

    private void ToggleMaximize()
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (!_closing && DataContext is MainWindowViewModel vm && !e.IsProgrammatic)
        {
            e.Cancel = true;
            _closing = true;
            try
            {
                var width = double.IsNaN(Width) ? Bounds.Width : Width;
                var height = double.IsNaN(Height) ? Bounds.Height : Height;
                await vm.SaveWindowStateAsync(width, height, WindowState == WindowState.Maximized);
            }
            catch
            {
                // closing must not be blocked by a settings write failure
            }
            finally
            {
                Close();
            }
            return;
        }

        base.OnClosing(e);
    }
}
