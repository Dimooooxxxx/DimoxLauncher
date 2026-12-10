using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DimoxLauncher.ViewModels;

namespace DimoxLauncher.Views;

public partial class CoopWindow : Window
{
    public CoopWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Closed += (_, _) =>
        {
            if (DataContext is CoopViewModel vm)
            {
                vm.RequestClose -= Close;
                vm.Dispose();
            }
        };
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is CoopViewModel vm)
            vm.RequestClose += Close;
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e) => Close();
}
