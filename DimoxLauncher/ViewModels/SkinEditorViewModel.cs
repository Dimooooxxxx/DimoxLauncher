using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using DimoxLauncher.Services;

namespace DimoxLauncher.ViewModels;

public sealed class SkinChoiceViewModel : IDisposable
{
    public SkinChoiceViewModel(SkinLibraryItem item, byte[] bytes)
    {
        Item = item;
        Bytes = bytes;
        try
        {
            Thumbnail = new Bitmap(new MemoryStream(bytes));
        }
        catch
        {
        }
    }

    public SkinLibraryItem Item { get; }
    public byte[] Bytes { get; }
    public Bitmap? Thumbnail { get; }
    public string Name => Item.Name;
    public string ModelLabel => Item.ModelLabel;
    public bool BuiltIn => Item.BuiltIn;
    public bool CanDelete => !Item.BuiltIn;
    public string Detail => Item.BuiltIn ? Loc.T("Skins.BuiltIn") : Loc.F("Skins.Dimensions", 64, 64);

    public void Dispose() => Thumbnail?.Dispose();
}

public sealed partial class CapeChoiceViewModel : ObservableObject, IDisposable
{
    [ObservableProperty] private Bitmap? _thumbnail;

    public CapeChoiceViewModel(SkinLibraryItem item, byte[] bytes)
    {
        Item = item;
        Bytes = bytes;
        Name = item.Name;
        try
        {
            Thumbnail = new Bitmap(new MemoryStream(bytes));
        }
        catch
        {
        }
    }

    public CapeChoiceViewModel(MinecraftCape cape)
    {
        Cape = cape;
        Name = cape.DisplayName;
        Url = cape.Url;
        IsOfficial = true;
    }

    public SkinLibraryItem? Item { get; }
    public MinecraftCape? Cape { get; }
    public string Name { get; }
    public string? Url { get; }
    public byte[]? Bytes { get; set; }
    public bool IsOfficial { get; }
    public bool CanDelete => !IsOfficial;
    public string Detail => IsOfficial
        ? (Cape?.IsActive == true ? Loc.T("Capes.OfficialActiveHint") : Loc.T("Capes.OfficialHint"))
        : Loc.T("Capes.LocalHint");

    public void SetBytes(byte[] bytes)
    {
        Bytes = bytes;
        try
        {
            var old = Thumbnail;
            Thumbnail = new Bitmap(new MemoryStream(bytes));
            old?.Dispose();
        }
        catch
        {
        }
    }

    public void Dispose() => Thumbnail?.Dispose();
}

/// <summary>
/// Skin and cape editor. Library skins are applied to the real Microsoft profile through
/// the Minecraft services API; official capes are read-only, while imported capes are
/// explicitly marked as local-only previews because Mojang does not expose cape uploads.
/// </summary>
public partial class SkinEditorViewModel : ViewModelBase
{
    private readonly AppState _appState;
    private readonly SkinService _skins;
    private readonly MicrosoftAuthService _auth;
    private readonly NotificationService _notifications;
    private readonly DialogService _dialogs;
    private readonly IAppLogger _logger;

    [ObservableProperty] private SkinChoiceViewModel? _selectedSkin;
    [ObservableProperty] private CapeChoiceViewModel? _selectedOfficialCape;
    [ObservableProperty] private CapeChoiceViewModel? _selectedLocalCape;
    [ObservableProperty] private byte[]? _previewBytes;
    [ObservableProperty] private byte[]? _capeBytes;
    [ObservableProperty] private SkinModel _previewModel = SkinModel.Classic;
    [ObservableProperty] private bool _showCape = true;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isReady;

    public SkinEditorViewModel(AppState appState, SkinService skins, MicrosoftAuthService auth,
        NotificationService notifications, DialogService dialogs, IAppLogger logger)
    {
        _appState = appState;
        _skins = skins;
        _auth = auth;
        _notifications = notifications;
        _dialogs = dialogs;
        _logger = logger;
        SelectedSkin = null;
    }

    public ObservableCollection<SkinChoiceViewModel> Skins { get; } = new();
    public ObservableCollection<CapeChoiceViewModel> OfficialCapes { get; } = new();
    public ObservableCollection<CapeChoiceViewModel> LocalCapes { get; } = new();

    public Account? Account => _appState.ActiveAccount;
    public string AccountName => Account?.Username ?? Loc.T("Skins.NoAccount");
    public bool IsMicrosoft => Account?.HasMicrosoftSession == true;
    public bool IsOffline => Account?.IsOffline == true;
    public bool HasAccount => Account is not null;
    public bool HasOfficialCapes => OfficialCapes.Count > 0;
    public bool HasLocalCapes => LocalCapes.Count > 0;
    public bool HasNoOfficialCapes => OfficialCapes.Count == 0;
    public bool CanApply => IsReady && !IsBusy && SelectedSkin is not null && HasAccount;
    public bool HasSelectedSkin => SelectedSkin is not null;
    public bool HasCape => CapeBytes is { Length: > 0 };
    public string ApplyHint => IsMicrosoft
        ? Loc.T("Skins.Apply.MicrosoftHint")
        : IsOffline
            ? Loc.T("Skins.Apply.OfflineHint")
            : Loc.T("Skins.Apply.NoAccountHint");
    public string ModelHint => PreviewModel == SkinModel.Slim
        ? Loc.T("Skins.Model.SlimHint")
        : Loc.T("Skins.Model.ClassicHint");
    public bool IsClassic
    {
        get => PreviewModel == SkinModel.Classic;
        set
        {
            if (value) PreviewModel = SkinModel.Classic;
        }
    }

    public bool IsSlim
    {
        get => PreviewModel == SkinModel.Slim;
        set
        {
            if (value) PreviewModel = SkinModel.Slim;
        }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            IsBusy = true;
            StatusMessage = Loc.T("Skins.Loading");
            await _skins.EnsureInitializedAsync(cancellationToken);
            await LoadLibrariesAsync(cancellationToken);
            await LoadLocalCapesAsync(cancellationToken);
            await LoadAccountPreviewAsync(cancellationToken);
            await LoadOfficialCapesAsync(cancellationToken);
            IsReady = true;
            StatusMessage = Loc.F("Skins.Ready", Skins.Count);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Error("Could not initialize the skin editor.", ex, "Skins");
            _notifications.Error(Loc.T("Skins.Error.Title"), ex.Message);
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            RaiseStateProperties();
        }
    }

    [RelayCommand]
    private async Task ImportSkinAsync()
    {
        if (IsBusy) return;
        var path = await _dialogs.PickPngAsync(Loc.T("Skins.PickSkin"));
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            IsBusy = true;
            var item = await _skins.ImportSkinAsync(path, null, PreviewModel);
            await LoadLibrariesAsync();
            SelectedSkin = Skins.FirstOrDefault(choice =>
                choice.Item.FileName.Equals(item.FileName, StringComparison.OrdinalIgnoreCase));
            StatusMessage = Loc.F("Skins.Imported", item.Name);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Skin import failed: {ex.Message}", "Skins");
            _notifications.Error(Loc.T("Skins.Error.ImportTitle"), ex.Message);
        }
        finally
        {
            IsBusy = false;
            RaiseStateProperties();
        }
    }

    [RelayCommand]
    private async Task DeleteSkinAsync(SkinChoiceViewModel? choice)
    {
        if (choice is null || !choice.CanDelete || IsBusy) return;
        var confirmed = await _dialogs.ConfirmAsync(
            Loc.T("Skins.Delete.Title"),
            Loc.F("Skins.Delete.Body", choice.Name),
            Loc.T("Common.Delete"), Loc.T("Common.Cancel"), destructive: true);
        if (!confirmed) return;
        try
        {
            IsBusy = true;
            await _skins.DeleteSkinAsync(choice.Item);
            if (ReferenceEquals(SelectedSkin, choice)) SelectedSkin = null;
            await LoadLibrariesAsync();
            StatusMessage = Loc.F("Skins.Deleted", choice.Name);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Skin delete failed: {ex.Message}", "Skins");
            _notifications.Error(Loc.T("Skins.Error.DeleteTitle"), ex.Message);
        }
        finally
        {
            IsBusy = false;
            RaiseStateProperties();
        }
    }

    [RelayCommand]
    private async Task ImportCapeAsync()
    {
        if (IsBusy) return;
        var path = await _dialogs.PickPngAsync(Loc.T("Capes.PickCape"));
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            IsBusy = true;
            var item = await _skins.ImportCapeAsync(path, null);
            await LoadLocalCapesAsync();
            SelectedLocalCape = LocalCapes.FirstOrDefault(choice =>
                choice.Item?.FileName.Equals(item.FileName, StringComparison.OrdinalIgnoreCase) == true);
            StatusMessage = Loc.F("Capes.Imported", item.Name);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Cape import failed: {ex.Message}", "Skins");
            _notifications.Error(Loc.T("Capes.Error.ImportTitle"), ex.Message);
        }
        finally
        {
            IsBusy = false;
            RaiseStateProperties();
        }
    }

    [RelayCommand]
    private async Task DeleteCapeAsync(CapeChoiceViewModel? choice)
    {
        if (choice?.Item is null || choice.IsOfficial || IsBusy) return;
        var confirmed = await _dialogs.ConfirmAsync(
            Loc.T("Capes.Delete.Title"),
            Loc.F("Capes.Delete.Body", choice.Name),
            Loc.T("Common.Delete"), Loc.T("Common.Cancel"), destructive: true);
        if (!confirmed) return;
        try
        {
            IsBusy = true;
            await _skins.DeleteCapeAsync(choice.Item);
            if (ReferenceEquals(SelectedLocalCape, choice)) SelectedLocalCape = null;
            await LoadLocalCapesAsync();
            StatusMessage = Loc.F("Capes.Deleted", choice.Name);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Cape delete failed: {ex.Message}", "Skins");
            _notifications.Error(Loc.T("Capes.Error.DeleteTitle"), ex.Message);
        }
        finally
        {
            IsBusy = false;
            RaiseStateProperties();
        }
    }

    [RelayCommand]
    private void ClearCape()
    {
        SelectedOfficialCape = null;
        SelectedLocalCape = null;
        CapeBytes = null;
        ShowCape = false;
        RaiseStateProperties();
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        if (!CanApply || SelectedSkin is null || Account is null) return;
        try
        {
            IsBusy = true;
            StatusMessage = Loc.T("Skins.Applying");
            if (IsMicrosoft)
            {
                await _auth.UploadSkinAsync(Account, SelectedSkin.Bytes, PreviewModel);
                _notifications.Success(Loc.T("Skins.Applied.Title"),
                    Loc.F("Skins.Applied.Body", Account.Username));
            }
            else if (IsOffline)
            {
                var path = Path.Combine(_skins.SkinsDirectory, $"account-{Account.Id}.png");
                await File.WriteAllBytesAsync(path, SelectedSkin.Bytes);
                Account.SkinPath = path;
                Account.SkinUrl = null;
                Account.SkinModel = PreviewModel;
                await _appState.SaveAccountAsync(Account);
                _notifications.Success(Loc.T("Skins.Applied.Title"),
                    Loc.F("Skins.Applied.OfflineBody", Account.Username));
            }

            PreviewBytes = SelectedSkin.Bytes;
            PreviewModel = SelectedSkin.Item.Model;
            StatusMessage = Loc.T("Skins.Applied.Status");
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not apply the skin: {ex.Message}", "Skins");
            _notifications.Error(Loc.T("Skins.Error.ApplyTitle"), ex.Message);
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            RaiseStateProperties();
        }
    }

    [RelayCommand]
    private async Task UseCurrentSkinAsync()
    {
        await LoadAccountPreviewAsync();
    }

    partial void OnSelectedSkinChanged(SkinChoiceViewModel? value)
    {
        if (value is null) return;
        PreviewBytes = value.Bytes;
        PreviewModel = value.Item.Model;
        StatusMessage = Loc.F("Skins.Selected", value.Name);
        RaiseStateProperties();
    }

    partial void OnSelectedOfficialCapeChanged(CapeChoiceViewModel? value)
    {
        if (value is null) return;
        SelectedLocalCape = null;
        _ = LoadOfficialCapePreviewAsync(value);
    }

    partial void OnSelectedLocalCapeChanged(CapeChoiceViewModel? value)
    {
        if (value is null) return;
        SelectedOfficialCape = null;
        if (value.Bytes is { Length: > 0 })
        {
            CapeBytes = value.Bytes;
            ShowCape = true;
            RaiseStateProperties();
        }
    }

    partial void OnPreviewModelChanged(SkinModel value)
    {
        OnPropertyChanged(nameof(IsClassic));
        OnPropertyChanged(nameof(IsSlim));
        OnPropertyChanged(nameof(ModelHint));
        StatusMessage = value == SkinModel.Slim
            ? Loc.T("Skins.Model.SlimHint")
            : Loc.T("Skins.Model.ClassicHint");
    }

    partial void OnCapeBytesChanged(byte[]? value)
    {
        OnPropertyChanged(nameof(HasCape));
        if (value is { Length: > 0 }) ShowCape = true;
    }

    private async Task LoadLibrariesAsync(CancellationToken cancellationToken = default)
    {
        var items = await _skins.GetSkinsAsync(cancellationToken);
        foreach (var choice in Skins) choice.Dispose();
        Skins.Clear();
        foreach (var item in items)
        {
            try
            {
                var bytes = await File.ReadAllBytesAsync(item.FilePath, cancellationToken);
                Skins.Add(new SkinChoiceViewModel(item, bytes));
            }
            catch (Exception ex)
            {
                _logger.Debug($"Could not read skin {item.FilePath}: {ex.Message}", "Skins");
            }
        }
    }

    private async Task LoadLocalCapesAsync(CancellationToken cancellationToken = default)
    {
        var items = await _skins.GetCapesAsync(cancellationToken);
        foreach (var choice in LocalCapes) choice.Dispose();
        LocalCapes.Clear();
        foreach (var item in items)
        {
            try
            {
                var bytes = await File.ReadAllBytesAsync(item.FilePath, cancellationToken);
                LocalCapes.Add(new CapeChoiceViewModel(item, bytes));
            }
            catch (Exception ex)
            {
                _logger.Debug($"Could not read cape {item.FilePath}: {ex.Message}", "Skins");
            }
        }

        OnPropertyChanged(nameof(HasLocalCapes));
    }

    private async Task LoadAccountPreviewAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var (bytes, model, fallback) = await _skins.GetSkinAsync(Account, cancellationToken);
            PreviewBytes = bytes;
            PreviewModel = model;
            if (Account is not null && !string.IsNullOrWhiteSpace(Account.SkinPath))
            {
                var name = Path.GetFileName(Account.SkinPath);
                SelectedSkin = Skins.FirstOrDefault(choice =>
                    choice.Item.FileName.Equals(name, StringComparison.OrdinalIgnoreCase));
            }

            if (!fallback)
                StatusMessage = Loc.F("Skins.Current", Account?.Username ?? string.Empty);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not load the account skin: {ex.Message}", "Skins");
            var fallback = await _skins.GetDefaultSkinAsync(SkinModel.Classic, cancellationToken);
            PreviewBytes = fallback;
            PreviewModel = SkinModel.Classic;
        }
    }

    private async Task LoadOfficialCapesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var cape in OfficialCapes) cape.Dispose();
        OfficialCapes.Clear();
        if (!IsMicrosoft) return;

        try
        {
            var capes = await _auth.GetCapesAsync(Account!, cancellationToken);
            foreach (var cape in capes)
            {
                var choice = new CapeChoiceViewModel(cape);
                OfficialCapes.Add(choice);
                if (cape.IsActive)
                    SelectedOfficialCape = choice;
            }

            OnPropertyChanged(nameof(HasOfficialCapes));
            OnPropertyChanged(nameof(HasNoOfficialCapes));

            // Preload real cape PNG thumbnails for every official cape on the account.
            await Task.WhenAll(OfficialCapes.Select(async choice =>
            {
                if (choice.Bytes is { Length: > 0 } || string.IsNullOrWhiteSpace(choice.Url)) return;
                var bytes = await _skins.GetCapeBytesAsync(choice.Url, cancellationToken);
                if (bytes is not { Length: > 0 } || cancellationToken.IsCancellationRequested) return;
                choice.SetBytes(bytes);
                if (ReferenceEquals(SelectedOfficialCape, choice))
                {
                    CapeBytes = bytes;
                    ShowCape = true;
                    RaiseStateProperties();
                }
            }));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not load official capes: {ex.Message}", "Skins");
        }

        OnPropertyChanged(nameof(HasOfficialCapes));
        OnPropertyChanged(nameof(HasNoOfficialCapes));
    }

    private async Task LoadOfficialCapePreviewAsync(CapeChoiceViewModel choice)
    {
        if (choice.Bytes is { Length: > 0 })
        {
            CapeBytes = choice.Bytes;
            RaiseStateProperties();
            return;
        }

        try
        {
            var bytes = await _skins.GetCapeBytesAsync(choice.Url);
            if (bytes is null)
            {
                _notifications.Warning(Loc.T("Capes.Error.LoadTitle"), Loc.F("Capes.Error.LoadBody", choice.Name));
                return;
            }

            choice.SetBytes(bytes);
            CapeBytes = bytes;
            RaiseStateProperties();
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not load cape preview: {ex.Message}", "Skins");
        }
    }

    private void RaiseStateProperties()
    {
        OnPropertyChanged(nameof(Account));
        OnPropertyChanged(nameof(AccountName));
        OnPropertyChanged(nameof(IsMicrosoft));
        OnPropertyChanged(nameof(IsOffline));
        OnPropertyChanged(nameof(HasAccount));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(HasSelectedSkin));
        OnPropertyChanged(nameof(HasCape));
        OnPropertyChanged(nameof(ApplyHint));
        OnPropertyChanged(nameof(HasOfficialCapes));
        OnPropertyChanged(nameof(HasLocalCapes));
        OnPropertyChanged(nameof(HasNoOfficialCapes));
    }
}
