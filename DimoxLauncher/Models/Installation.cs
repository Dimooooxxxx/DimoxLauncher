using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using DimoxLauncher.Localization;

namespace DimoxLauncher.Models;

public partial class Installation : ObservableObject
{
    [ObservableProperty] private string _id = Guid.NewGuid().ToString("N");
    [ObservableProperty] private string _name = "New Installation";
    [ObservableProperty] private string _iconKey = "grass";
    [ObservableProperty] private string? _iconPath;
    [ObservableProperty] private string _minecraftVersion = string.Empty;
    [ObservableProperty] private ModLoaderType _loader = ModLoaderType.Vanilla;
    [ObservableProperty] private string _loaderVersion = string.Empty;
    [ObservableProperty] private string _versionId = string.Empty;
    [ObservableProperty] private string _gameDirectory = string.Empty;
    [ObservableProperty] private string? _javaPath;
    [ObservableProperty] private int _minMemoryMb = 1024;
    [ObservableProperty] private int _maxMemoryMb = 4096;
    [ObservableProperty] private string _jvmArguments = string.Empty;
    [ObservableProperty] private string _gameArguments = string.Empty;
    [ObservableProperty] private bool _isEnabled = true;
    [ObservableProperty] private DateTime _createdUtc = DateTime.UtcNow;
    [ObservableProperty] private DateTime? _lastPlayedUtc;
    [ObservableProperty] private string _notes = string.Empty;

    [JsonIgnore] public string ModsDirectory => Path.Combine(GameDirectory, "mods");
    [JsonIgnore] public string ResourcePacksDirectory => Path.Combine(GameDirectory, "resourcepacks");
    [JsonIgnore] public string ShaderPacksDirectory => Path.Combine(GameDirectory, "shaderpacks");
    [JsonIgnore] public string ConfigDirectory => Path.Combine(GameDirectory, "config");
    [JsonIgnore] public string LogsDirectory => Path.Combine(GameDirectory, "logs");
    [JsonIgnore] public string LoaderLabel => Loader.DisplayName();
    [JsonIgnore] public string VersionLabel => Loader == ModLoaderType.Vanilla
        ? MinecraftVersion
        : $"{MinecraftVersion} · {Loader.DisplayName()} {LoaderVersion}";
    [JsonIgnore] public string StatusLabel => IsEnabled ? Loc.T("Installations.Status.Ready") : Loc.T("Installations.Status.Disabled");
    [JsonIgnore] public string IconDisplay => string.IsNullOrWhiteSpace(IconPath) ? IconKey : IconPath;

    partial void OnGameDirectoryChanged(string value)
    {
        OnPropertyChanged(nameof(ModsDirectory));
        OnPropertyChanged(nameof(ResourcePacksDirectory));
        OnPropertyChanged(nameof(ShaderPacksDirectory));
        OnPropertyChanged(nameof(ConfigDirectory));
        OnPropertyChanged(nameof(LogsDirectory));
    }

    partial void OnLoaderChanged(ModLoaderType value)
    {
        OnPropertyChanged(nameof(VersionLabel));
        OnPropertyChanged(nameof(LoaderLabel));
    }

    partial void OnMinecraftVersionChanged(string value) => OnPropertyChanged(nameof(VersionLabel));
    partial void OnLoaderVersionChanged(string value) => OnPropertyChanged(nameof(VersionLabel));
    partial void OnIsEnabledChanged(bool value) => OnPropertyChanged(nameof(StatusLabel));
    partial void OnIconKeyChanged(string value) => OnPropertyChanged(nameof(IconDisplay));
    partial void OnIconPathChanged(string? value) => OnPropertyChanged(nameof(IconDisplay));

    public Installation Clone(string? newId = null) => new()
    {
        Id = newId ?? Guid.NewGuid().ToString("N"),
        Name = Loc.F("Installations.CloneName", Name),
        IconKey = IconKey,
        IconPath = IconPath,
        MinecraftVersion = MinecraftVersion,
        Loader = Loader,
        LoaderVersion = LoaderVersion,
        VersionId = VersionId,
        GameDirectory = GameDirectory,
        JavaPath = JavaPath,
        MinMemoryMb = MinMemoryMb,
        MaxMemoryMb = MaxMemoryMb,
        JvmArguments = JvmArguments,
        GameArguments = GameArguments,
        IsEnabled = IsEnabled,
        CreatedUtc = DateTime.UtcNow,
        LastPlayedUtc = null,
        Notes = Notes
    };
}
