using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using DimoxLauncher.ViewModels;

namespace DimoxLauncher.Views;

public partial class EditorContentTabView : UserControl
{
    public EditorContentTabView()
    {
        InitializeComponent();

        InstalledDropZone.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        InstalledDropZone.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        InstalledDropZone.AddHandler(DragDrop.DropEvent, OnDropAsync);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var hasFiles = e.DataTransfer.TryGetFiles() is { Length: > 0 };
        if (hasFiles && DataContext is EditorContentTabViewModel { CanChangeContent: true })
        {
            e.DragEffects = DragDropEffects.Copy;
            DropOverlay.IsVisible = true;
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
            DropOverlay.IsVisible = false;
        }

        e.Handled = true;
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
    }

    private async void OnDropAsync(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
        e.Handled = true;

        if (DataContext is not EditorContentTabViewModel vm) return;
        var items = e.DataTransfer.TryGetFiles();
        if (items is null || items.Length == 0) return;

        var paths = items.Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .ToList();

        if (paths.Count > 0)
            await vm.ImportDroppedPathsAsync(paths);
    }
}
