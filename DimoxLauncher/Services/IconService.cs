using SkiaSharp;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services;

public sealed record BuiltInIcon(string Key)
{
    public string Name => Loc.T($"Icon.{Key}.Name");
    public string Tagline => Loc.T($"Icon.{Key}.Tagline");
}

/// <summary>
/// Creates and stores installation artwork. Uploaded images are centre-cropped with the
/// user's zoom/pan, scaled to a crisp 256 px square and written as PNG. Temporary crops are
/// only committed when the editor is saved.
/// </summary>
public sealed class IconService
{
    public const int IconSize = 256;
    private readonly AppPaths _paths;
    private readonly IAppLogger _logger;

    public IconService(AppPaths paths, IAppLogger logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public static IReadOnlyList<BuiltInIcon> BuiltIns { get; } = new[]
    {
        new BuiltInIcon("grass"),
        new BuiltInIcon("dirt"),
        new BuiltInIcon("stone"),
        new BuiltInIcon("cobblestone"),
        new BuiltInIcon("oak"),
        new BuiltInIcon("diamond"),
        new BuiltInIcon("gold"),
        new BuiltInIcon("iron"),
        new BuiltInIcon("emerald"),
        new BuiltInIcon("redstone"),
        new BuiltInIcon("lapis"),
        new BuiltInIcon("amethyst"),
        new BuiltInIcon("nether"),
        new BuiltInIcon("ender"),
        new BuiltInIcon("obsidian"),
        new BuiltInIcon("tnt")
    };

    public static BuiltInIcon DefaultIcon => BuiltIns[0];

    public static bool IsBuiltIn(string? key)
        => !string.IsNullOrWhiteSpace(key) && BuiltIns.Any(icon => icon.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    public static string NormalizeKey(string? key)
        => BuiltIns.FirstOrDefault(icon => icon.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Key ?? DefaultIcon.Key;

    public string? GetCustomIconPath(Installation installation)
    {
        if (string.IsNullOrWhiteSpace(installation.IconPath))
            return null;
        return File.Exists(installation.IconPath) ? installation.IconPath : null;
    }

    /// <summary>
    /// Crops an uploaded image to a square icon without touching the installation.
    /// The returned path lives in the cache and must be committed or discarded.
    /// </summary>
    public async Task<string> CreateTemporaryIconAsync(string sourcePath, double zoom = 1, double offsetX = 0,
        double offsetY = 0, double viewportSize = 300, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            throw new FileNotFoundException(Loc.T("Icon.Error.NotFound"), sourcePath);

        var directory = Path.Combine(_paths.CacheDirectory, "icon-crops");
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".png");

        try
        {
            await Task.Run(() => Crop(sourcePath, destination, zoom, offsetX, offsetY, viewportSize), cancellationToken)
                .ConfigureAwait(false);
            _logger.Info($"Icon crop created from {Path.GetFileName(sourcePath)}.", "Icons");
            return destination;
        }
        catch
        {
            TryDelete(destination);
            throw;
        }
    }

    public async Task<string> CommitIconAsync(string temporaryPath, string installationId, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_paths.IconsDirectory);
        var destination = Path.Combine(_paths.IconsDirectory, AppPathsSafe(installationId) + ".png");
        await Task.Run(() =>
        {
            using var input = File.OpenRead(temporaryPath);
            using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
        }, cancellationToken).ConfigureAwait(false);
        TryDelete(temporaryPath);
        _logger.Info($"Icon committed for installation {installationId}.", "Icons");
        return destination;
    }

    public void DiscardTemporary(string? temporaryPath)
    {
        if (string.IsNullOrWhiteSpace(temporaryPath)) return;
        var full = Path.GetFullPath(temporaryPath);
        var cacheRoot = Path.GetFullPath(Path.Combine(_paths.CacheDirectory, "icon-crops"));
        if (full.StartsWith(cacheRoot, StringComparison.OrdinalIgnoreCase))
            TryDelete(full);
    }

    public async Task<SourceImageInfo?> InspectImageAsync(string sourcePath, CancellationToken cancellationToken = default)
    {
        try
        {
            return await Task.Run(() =>
            {
                using var codec = SKCodec.Create(sourcePath);
                if (codec is null) return null;
                return new SourceImageInfo(codec.Info.Width, codec.Info.Height, Path.GetFileName(sourcePath));
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not inspect icon image {sourcePath}: {ex.Message}", "Icons");
            return null;
        }
    }

    private static void Crop(string sourcePath, string destinationPath, double zoom, double offsetX, double offsetY,
        double viewportSize)
    {
        using var source = SKBitmap.Decode(sourcePath)
                           ?? throw new InvalidDataException(Loc.T("Icon.Error.Unsupported"));

        if (source.Width < 8 || source.Height < 8)
            throw new InvalidDataException(Loc.T("Icon.Error.TooSmall"));

        viewportSize = Math.Max(32, viewportSize);
        zoom = Math.Clamp(zoom, 1, 6);

        var baseScale = Math.Max(viewportSize / source.Width, viewportSize / source.Height);
        var scale = baseScale * zoom;

        var displayedWidth = source.Width * scale;
        var displayedHeight = source.Height * scale;
        var maxOffsetX = Math.Max(0, (displayedWidth - viewportSize) / 2);
        var maxOffsetY = Math.Max(0, (displayedHeight - viewportSize) / 2);
        var clampedX = Math.Clamp(offsetX, -maxOffsetX, maxOffsetX);
        var clampedY = Math.Clamp(offsetY, -maxOffsetY, maxOffsetY);

        var imageLeft = (viewportSize - displayedWidth) / 2 + clampedX;
        var imageTop = (viewportSize - displayedHeight) / 2 + clampedY;

        var sourceRect = new SKRect(
            (float)Math.Clamp(-imageLeft / scale, 0, source.Width),
            (float)Math.Clamp(-imageTop / scale, 0, source.Height),
            (float)Math.Clamp((-imageLeft + viewportSize) / scale, 0, source.Width),
            (float)Math.Clamp((-imageTop + viewportSize) / scale, 0, source.Height));

        if (sourceRect.Width < 1 || sourceRect.Height < 1)
            throw new InvalidOperationException(Loc.T("Icon.Error.CropOutside"));

        using var output = new SKBitmap(IconSize, IconSize, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(output);
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint
        {
            IsAntialias = true,
            FilterQuality = SKFilterQuality.High
        };
        using var image = SKImage.FromBitmap(source);
        var destination = new SKRect(0, 0, IconSize, IconSize);
        canvas.DrawImage(image, sourceRect, destination, paint);
        canvas.Flush();

        using var encoded = SKImage.FromBitmap(output).Encode(SKEncodedImageFormat.Png, 100)
                            ?? throw new InvalidDataException(Loc.T("Icon.Error.Encode"));
        using var stream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
        encoded.SaveTo(stream);
    }

    public static string AppPathsSafe(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(value.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? Guid.NewGuid().ToString("N") : cleaned;
    }

    private void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not delete icon file {path}: {ex.Message}", "Icons");
        }
    }
}

public sealed record SourceImageInfo(int Width, int Height, string FileName)
{
    public string SizeLabel => Loc.F("Crop.Pixels", Width, Height);
}
