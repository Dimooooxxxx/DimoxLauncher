using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.ViewModels;
using DimoxLauncher.Views;

namespace DimoxLauncher.Services;

public sealed record ConfirmDialogResult(bool Confirmed, bool OptionChecked);

/// <summary>
/// Central place for modal windows, native file pickers and shell integration. View models
/// never reach into the window tree themselves, which keeps them testable and portable.
/// </summary>
public sealed class DialogService
{
    private readonly IAppLogger _logger;
    private readonly IconService _icons;

    public DialogService(IAppLogger logger, IconService icons)
    {
        _logger = logger;
        _icons = icons;
    }

    public Window? MainWindow
    {
        get
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                return desktop.MainWindow;
            return null;
        }
    }

    public async Task<InstallationEditorResult?> ShowInstallationEditorAsync(InstallationEditorViewModel viewModel)
    {
        var owner = MainWindow;
        if (owner is null) return null;
        var window = new InstallationEditorWindow { DataContext = viewModel };
        await window.ShowDialog(owner);
        return window.Result;
    }

    public async Task ShowModBrowserAsync(ModBrowserViewModel viewModel)
    {
        var owner = ResolveDialogOwner();
        if (owner is null) return;
        var window = new ModBrowserWindow { DataContext = viewModel };
        await window.ShowDialog(owner);
    }

    public async Task ShowModpackBrowserAsync(ModpackBrowserViewModel viewModel)
    {
        var owner = ResolveDialogOwner();
        if (owner is null) return;
        var window = new ModpackBrowserWindow { DataContext = viewModel };
        await window.ShowDialog(owner);
    }

    public async Task ShowSkinEditorAsync(SkinEditorViewModel viewModel)
    {
        var owner = MainWindow;
        if (owner is null) return;
        var window = new SkinEditorWindow { DataContext = viewModel };
        await window.ShowDialog(owner);
    }

    public async Task ShowCoopAsync(CoopViewModel viewModel)
    {
        var owner = MainWindow;
        if (owner is null) return;
        var window = new CoopWindow { DataContext = viewModel };
        await window.ShowDialog(owner);
    }

    /// <summary>
    /// Uses the active editor dialog as the owner when one is open, so the mod browser is
    /// stacked above the editor instead of appearing behind it.
    /// </summary>
    private static Window? ResolveDialogOwner()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;

        var active = desktop.Windows.LastOrDefault(window =>
            window.IsVisible && window is not Views.MainWindow);
        return active ?? desktop.MainWindow;
    }

    public async Task<IconCropResult?> ShowIconCropAsync(string sourcePath)
    {
        var owner = MainWindow;
        if (owner is null) return null;
        var window = new IconCropWindow(sourcePath, _icons);
        await window.ShowDialog(owner);
        return window.Result;
    }

    public async Task<bool> ConfirmAsync(string title, string message, string? confirmText = null,
        string? cancelText = null, bool destructive = false)
    {
        var result = await ConfirmWithOptionAsync(title, message,
            confirmText ?? Loc.T("Common.Confirm"), cancelText ?? Loc.T("Common.Cancel"),
            destructive, null, false);
        return result.Confirmed;
    }

    public async Task<ConfirmDialogResult> ConfirmWithOptionAsync(string title, string message, string confirmText,
        string cancelText, bool destructive, string? optionLabel, bool optionDefault)
    {
        var owner = MainWindow;
        if (owner is null) return new ConfirmDialogResult(false, false);
        var dialog = new ConfirmDialog();
        dialog.Configure(title, message, confirmText, cancelText, destructive, optionLabel, optionDefault);
        await dialog.ShowDialog(owner);
        return dialog.Result;
    }

    public async Task<string?> PickImageAsync()
    {
        var files = await PickFilesAsync(Loc.T("Dialog.PickIcon"), false,
            new FilePickerFileType(Loc.T("Dialog.Images"))
            {
                Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp" },
                MimeTypes = new[] { "image/png", "image/jpeg", "image/webp", "image/bmp" }
            });
        return files.FirstOrDefault();
    }

    public async Task<string?> PickPngAsync(string title)
    {
        var files = await PickFilesAsync(title, false,
            new FilePickerFileType(Loc.T("Dialog.Png"))
            {
                Patterns = new[] { "*.png" },
                MimeTypes = new[] { "image/png" }
            });
        return files.FirstOrDefault();
    }

    public async Task<string?> PickContentFileAsync(ContentType type)
    {
        var filter = type switch
        {
            ContentType.Mod => new FilePickerFileType(Loc.T("Dialog.ModFiles"))
            {
                Patterns = new[] { "*.jar" },
                MimeTypes = new[] { "application/java-archive" }
            },
            ContentType.ResourcePack => new FilePickerFileType(Loc.T("Dialog.ResourcePackFiles"))
            {
                Patterns = new[] { "*.zip" },
                MimeTypes = new[] { "application/zip" }
            },
            _ => new FilePickerFileType(Loc.T("Dialog.ShaderPackFiles"))
            {
                Patterns = new[] { "*.zip" },
                MimeTypes = new[] { "application/zip" }
            }
        };

        var files = await PickFilesAsync(Loc.T("Editor.Content.Import"), false, filter);
        return files.FirstOrDefault();
    }

    public async Task<string?> PickInstallationArchiveAsync()    {
        var files = await PickFilesAsync(Loc.T("Dialog.ImportInstallation"), false,
            new FilePickerFileType(Loc.T("Dialog.DimoxInstallation"))
            {
                Patterns = new[] { "*.dimox", "*.zip", "*.json" }
            });
        return files.FirstOrDefault();
    }

    public async Task<string?> PickExportDestinationAsync(string suggestedName)
    {
        var window = MainWindow;
        if (window is null) return null;
        var safe = string.Concat(suggestedName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)).Trim();
        if (string.IsNullOrWhiteSpace(safe)) safe = Loc.T("Dialog.DefaultInstallationFileName");
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.T("Dialog.ExportInstallation"),
            SuggestedFileName = safe + ".dimox",
            DefaultExtension = "dimox",
            ShowOverwritePrompt = true,
            FileTypeChoices = new[]
            {
                new FilePickerFileType(Loc.T("Dialog.DimoxInstallation")) { Patterns = new[] { "*.dimox" } }
            }
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickFolderAsync(string title, string? suggestedPath = null)
    {
        var window = MainWindow;
        if (window is null) return null;
        IStorageFolder? start = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(suggestedPath) && Directory.Exists(suggestedPath))
                start = await window.StorageProvider.TryGetFolderFromPathAsync(suggestedPath);
        }
        catch { }

        var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = start
        });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public void OpenFolder(string path)
    {
        try
        {
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo
            {
                FileName = AppPaths.OpenFolderCommand(),
                Arguments = path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not open folder {path}: {ex.Message}", "Shell");
        }
    }

    public void MinimizeMainWindow()
    {
        var window = MainWindow;
        if (window is not null && window.WindowState != WindowState.Minimized)
            window.WindowState = WindowState.Minimized;
    }

    private async Task<IReadOnlyList<string>> PickFilesAsync(string title, bool allowMultiple,
        params FilePickerFileType[] types)
    {
        var window = MainWindow;
        if (window is null) return Array.Empty<string>();
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = allowMultiple,
            FileTypeFilter = types
        });
        return files.Select(file => file.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .ToList();
    }
}

public sealed record IconCropResult(string TemporaryPath, string SourceFileName);
