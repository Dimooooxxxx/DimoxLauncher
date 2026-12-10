using System.Text.Json;
using System.Text.Json.Serialization;
using DimoxLauncher.Localization;
using DimoxLauncher.Models;
using SkiaSharp;

namespace DimoxLauncher.Services;

public sealed record SkinValidationResult(bool IsValid, int Width, int Height, string? ErrorKey)
{
    public string? Error => ErrorKey is null ? null : Loc.T(ErrorKey);
}

public sealed class SkinLibraryItem
{
    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public SkinModel Model { get; init; } = SkinModel.Classic;
    public bool BuiltIn { get; init; }
    public bool IsCape { get; init; }
    public DateTime AddedUtc { get; init; } = DateTime.UtcNow;
    public string ModelLabel => Model == SkinModel.Slim ? Loc.T("Accounts.Skin.Slim") : Loc.T("Accounts.Skin.Classic");
    public string FullLabel => BuiltIn ? Loc.F("Skins.BuiltInLabel", Name) : Name;
}

/// <summary>
/// Owns the local skin and cape libraries. Skins are validated 64x64 (or legacy 64x32)
/// PNG files. Before a Microsoft account signs in, the launcher shows the embedded base
/// skin from <c>Resources/Skins/DefaultSkin.png</c>; Steve/Alex stay available in the
/// library for offline previews.
/// </summary>
public sealed class SkinService
{
    public const int SkinSize = 64;

    /// <summary>Embedded base skin shown in the launcher until a real account signs in.</summary>
    private const string BaseSkinName = "dimox.png";
    private const string EmbeddedBaseSkin = "DimoxLauncher.Resources.Skins.DefaultSkin.png";
    private static readonly object BaseSkinGate = new();
    private static byte[]? _baseSkin;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AppPaths _paths;
    private readonly HttpClientService _http;
    private readonly IAppLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SkinService(AppPaths paths, HttpClientService http, IAppLogger logger)
    {
        _paths = paths;
        _http = http;
        _logger = logger;
    }

    public string CapesDirectory => Path.Combine(_paths.SkinsDirectory, "capes");
    public string SkinsDirectory => _paths.SkinsDirectory;
    private string LibraryPath => Path.Combine(_paths.SkinsDirectory, "library.json");
    private string CapeLibraryPath => Path.Combine(_paths.SkinsDirectory, "capes.json");

    public async Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_paths.SkinsDirectory);
            Directory.CreateDirectory(_paths.DefaultSkinsDirectory);
            Directory.CreateDirectory(CapesDirectory);
            foreach (var model in new[] { SkinModel.Classic, SkinModel.Slim })
            {
                var path = Path.Combine(_paths.DefaultSkinsDirectory,
                    model == SkinModel.Slim ? "alex.png" : "steve.png");
                if (!File.Exists(path))
                    await File.WriteAllBytesAsync(path, GenerateDefaultSkin(model), cancellationToken)
                        .ConfigureAwait(false);
            }

            // The base skin is embedded in the assembly, so it survives a portable install
            // and is always identical on every platform.
            var baseSkinPath = Path.Combine(_paths.DefaultSkinsDirectory, BaseSkinName);
            if (!File.Exists(baseSkinPath))
            {
                var baseSkin = GetBaseSkin();
                if (baseSkin.Length > 0)
                    await File.WriteAllBytesAsync(baseSkinPath, baseSkin, cancellationToken)
                        .ConfigureAwait(false);
            }

            var document = await ReadLibraryAsync(LibraryPath, cancellationToken).ConfigureAwait(false);
            var changed = EnsureDefaultRecords(document);
            changed |= AddMissingSkinFiles(document);
            if (changed)
                await WriteLibraryAsync(LibraryPath, document, cancellationToken).ConfigureAwait(false);

            var capes = await ReadLibraryAsync(CapeLibraryPath, cancellationToken).ConfigureAwait(false);
            var capeChanged = AddMissingCapeFiles(capes);
            if (capeChanged)
                await WriteLibraryAsync(CapeLibraryPath, capes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<SkinLibraryItem>> GetSkinsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var document = await ReadLibraryAsync(LibraryPath, cancellationToken).ConfigureAwait(false);
            return document.Items
                .Select(record => ToItem(record, isCape: false))
                .Where(item => File.Exists(item.FilePath))
                .OrderByDescending(item => item.BuiltIn)
                .ThenBy(item => item.Model)
                .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<SkinLibraryItem> ImportSkinAsync(string sourcePath, string? name, SkinModel model,
        CancellationToken cancellationToken = default)
    {
        var validation = ValidateSkin(sourcePath);
        if (!validation.IsValid)
            throw new InvalidDataException(validation.Error ?? Loc.T("Skins.Error.Invalid"));
        if (model == SkinModel.Slim && validation.Height < 64)
            throw new InvalidDataException(Loc.T("Skins.Error.SlimLegacy"));

        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var bytes = await File.ReadAllBytesAsync(sourcePath, cancellationToken).ConfigureAwait(false);
            var fileName = UniqueFileName(_paths.SkinsDirectory, Path.GetFileName(sourcePath));
            var target = Path.Combine(_paths.SkinsDirectory, fileName);
            await File.WriteAllBytesAsync(target, bytes, cancellationToken).ConfigureAwait(false);

            var document = await ReadLibraryAsync(LibraryPath, cancellationToken).ConfigureAwait(false);
            var record = new SkinLibraryRecord
            {
                FileName = fileName,
                Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(fileName) : name.Trim(),
                Model = model,
                AddedUtc = DateTime.UtcNow
            };
            document.Items.Add(record);
            await WriteLibraryAsync(LibraryPath, document, cancellationToken).ConfigureAwait(false);
            _logger.Info($"Imported skin '{record.Name}' ({validation.Width}x{validation.Height}).", "Skins");
            return ToItem(record, isCape: false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteSkinAsync(SkinLibraryItem item, CancellationToken cancellationToken = default)
    {
        if (item.BuiltIn) throw new InvalidOperationException(Loc.T("Skins.Error.BuiltIn"));
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var document = await ReadLibraryAsync(LibraryPath, cancellationToken).ConfigureAwait(false);
            document.Items.RemoveAll(record => record.FileName.Equals(item.FileName, StringComparison.OrdinalIgnoreCase));
            await WriteLibraryAsync(LibraryPath, document, cancellationToken).ConfigureAwait(false);
            TryDelete(item.FilePath);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<SkinLibraryItem>> GetCapesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var document = await ReadLibraryAsync(CapeLibraryPath, cancellationToken).ConfigureAwait(false);
            return document.Items
                .Select(record => ToItem(record, isCape: true))
                .Where(item => File.Exists(item.FilePath))
                .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<SkinLibraryItem> ImportCapeAsync(string sourcePath, string? name,
        CancellationToken cancellationToken = default)
    {
        var validation = ValidateCape(sourcePath);
        if (!validation.IsValid)
            throw new InvalidDataException(validation.Error ?? Loc.T("Capes.Error.Invalid"));

        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var bytes = await File.ReadAllBytesAsync(sourcePath, cancellationToken).ConfigureAwait(false);
            var fileName = UniqueFileName(CapesDirectory, Path.GetFileName(sourcePath));
            var target = Path.Combine(CapesDirectory, fileName);
            await File.WriteAllBytesAsync(target, bytes, cancellationToken).ConfigureAwait(false);

            var document = await ReadLibraryAsync(CapeLibraryPath, cancellationToken).ConfigureAwait(false);
            var record = new SkinLibraryRecord
            {
                FileName = fileName,
                Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(fileName) : name.Trim(),
                AddedUtc = DateTime.UtcNow
            };
            document.Items.Add(record);
            await WriteLibraryAsync(CapeLibraryPath, document, cancellationToken).ConfigureAwait(false);
            return ToItem(record, isCape: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteCapeAsync(SkinLibraryItem item, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var document = await ReadLibraryAsync(CapeLibraryPath, cancellationToken).ConfigureAwait(false);
            document.Items.RemoveAll(record => record.FileName.Equals(item.FileName, StringComparison.OrdinalIgnoreCase));
            await WriteLibraryAsync(CapeLibraryPath, document, cancellationToken).ConfigureAwait(false);
            TryDelete(item.FilePath);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Returns the best texture for an account, falling back to a built-in skin.</summary>
    public async Task<(byte[] Bytes, SkinModel Model, bool IsFallback)> GetSkinAsync(Account? account,
        CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var model = account?.SkinModel ?? SkinModel.Classic;
        if (account is not null)
        {
            if (!string.IsNullOrWhiteSpace(account.SkinPath) && File.Exists(account.SkinPath))
            {
                var local = await File.ReadAllBytesAsync(account.SkinPath, cancellationToken).ConfigureAwait(false);
                if (local.Length > 0) return (local, model, false);
            }

            if (!string.IsNullOrWhiteSpace(account.SkinUrl))
            {
                try
                {
                    var bytes = await _http.GetBytesAsync(account.SkinUrl!, cancellationToken).ConfigureAwait(false);
                    if (bytes.Length > 0)
                    {
                        var path = Path.Combine(_paths.SkinsDirectory, $"account-{account.Id}.png");
                        await File.WriteAllBytesAsync(path, bytes, cancellationToken).ConfigureAwait(false);
                        account.SkinPath = path;
                        return (bytes, model, false);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.Warning($"Could not refresh the skin for {account.Username}: {ex.Message}", "Skins");
                }
            }
        }

        return (await GetDefaultSkinAsync(model, cancellationToken).ConfigureAwait(false), model, true);
    }

    public async Task<byte[]> GetDefaultSkinAsync(SkinModel model, CancellationToken cancellationToken = default)
    {
        // Until a Microsoft account provides a real texture, the launcher previews the
        // bundled base skin instead of a procedurally generated placeholder.
        if (model == SkinModel.Classic)
        {
            var baseSkin = GetBaseSkin();
            if (baseSkin.Length > 0) return baseSkin;
        }

        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var path = Path.Combine(_paths.DefaultSkinsDirectory, model == SkinModel.Slim ? "alex.png" : "steve.png");
        return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the PNG bytes of the bundled base skin. Loaded from the assembly so the
    /// preview also works before <see cref="EnsureInitializedAsync"/> has run.
    /// </summary>
    public static byte[] GetBaseSkin()
    {
        if (_baseSkin is not null) return _baseSkin;
        lock (BaseSkinGate)
        {
            if (_baseSkin is not null) return _baseSkin;
            try
            {
                using var stream = typeof(SkinService).Assembly.GetManifestResourceStream(EmbeddedBaseSkin);
                if (stream is null)
                {
                    _baseSkin = Array.Empty<byte>();
                    return _baseSkin;
                }

                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                _baseSkin = buffer.ToArray();
            }
            catch
            {
                _baseSkin = Array.Empty<byte>();
            }

            return _baseSkin;
        }
    }

    public async Task<byte[]?> GetCapeBytesAsync(string? url, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            var cacheDir = Path.Combine(CapesDirectory, "official");
            Directory.CreateDirectory(cacheDir);
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(url))).ToLowerInvariant();
            var cachePath = Path.Combine(cacheDir, $"{hash[..24]}.png");
            if (File.Exists(cachePath))
            {
                var cached = await File.ReadAllBytesAsync(cachePath, cancellationToken).ConfigureAwait(false);
                if (cached.Length > 0) return cached;
            }

            var bytes = await _http.GetBytesAsync(url, cancellationToken).ConfigureAwait(false);
            if (bytes.Length == 0) return null;
            await File.WriteAllBytesAsync(cachePath, bytes, cancellationToken).ConfigureAwait(false);
            return bytes;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not download cape: {ex.Message}", "Skins");
            return null;
        }
    }

    public static SkinValidationResult ValidateSkin(string path)
    {
        using var stream = File.OpenRead(path);
        using var codec = SKCodec.Create(stream);
        if (codec is null || !Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
            return new SkinValidationResult(false, 0, 0, "Skins.Error.NotPng");
        if (codec.Info.Width != 64 || codec.Info.Height is not (32 or 64))
            return new SkinValidationResult(false, codec.Info.Width, codec.Info.Height, "Skins.Error.Dimensions");
        if (stream.Length > 2 * 1024 * 1024)
            return new SkinValidationResult(false, codec.Info.Width, codec.Info.Height, "Skins.Error.TooLarge");
        return new SkinValidationResult(true, codec.Info.Width, codec.Info.Height, null);
    }

    public static SkinValidationResult ValidateCape(string path)
    {
        using var stream = File.OpenRead(path);
        using var codec = SKCodec.Create(stream);
        if (codec is null || !Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
            return new SkinValidationResult(false, 0, 0, "Capes.Error.NotPng");
        if (codec.Info.Width != 64 || codec.Info.Height != 32)
            return new SkinValidationResult(false, codec.Info.Width, codec.Info.Height, "Capes.Error.Dimensions");
        return new SkinValidationResult(true, codec.Info.Width, codec.Info.Height, null);
    }

    private static byte[] GenerateDefaultSkin(SkinModel model)
    {
        using var bitmap = new SKBitmap(64, 64, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);

        var skin = new SKColor(0xC6, 0x8B, 0x5E);
        var skinShadow = new SKColor(0xB2, 0x77, 0x4C);
        var hair = new SKColor(0x3A, 0x28, 0x1B);
        var shirt = new SKColor(0x2B, 0x9C, 0x9A);
        var shirtDark = new SKColor(0x23, 0x7F, 0x7E);
        var pants = new SKColor(0x3A, 0x4A, 0x8C);
        var shoes = new SKColor(0x55, 0x55, 0x5D);
        var white = new SKColor(0xF2, 0xF2, 0xF2);
        var iris = new SKColor(0x39, 0x66, 0xB5);

        using var paint = new SKPaint { IsAntialias = false };

        void Fill(float x, float y, float w, float h, SKColor color)
        {
            paint.Color = color;
            canvas.DrawRect(SKRect.Create(x, y, w, h), paint);
        }

        // Head: all six faces + hair top/back.
        Fill(8, 0, 8, 8, hair);
        Fill(16, 0, 8, 8, skinShadow);
        Fill(0, 8, 8, 8, skinShadow);
        Fill(8, 8, 8, 8, skin);
        Fill(16, 8, 8, 8, skin);
        Fill(24, 8, 8, 8, hair);
        // Hair fringe on the face + eyes.
        Fill(8, 8, 8, 2, hair);
        Fill(10, 11, 1, 1, white);
        Fill(13, 11, 1, 1, white);
        Fill(10, 11, 1, 1, iris);
        Fill(13, 11, 1, 1, iris);
        Fill(11, 14, 2, 1, skinShadow);

        // Body faces.
        Fill(20, 16, 8, 4, shirt);
        Fill(28, 16, 8, 4, shirtDark);
        Fill(16, 20, 4, 12, shirtDark);
        Fill(20, 20, 8, 12, shirt);
        Fill(28, 20, 4, 12, shirtDark);
        Fill(32, 20, 8, 12, shirt);

        // Right leg.
        Fill(4, 16, 4, 4, pants);
        Fill(8, 16, 4, 4, pants);
        Fill(0, 20, 4, 12, pants);
        Fill(4, 20, 4, 12, pants);
        Fill(8, 20, 4, 12, pants);
        Fill(12, 20, 4, 12, pants);
        Fill(4, 29, 4, 3, shoes);
        Fill(8, 29, 4, 3, shoes);

        // Left leg mirrors the right one in the modern layout.
        Fill(20, 48, 4, 4, pants);
        Fill(24, 48, 4, 4, pants);
        Fill(16, 52, 4, 12, pants);
        Fill(20, 52, 4, 12, pants);
        Fill(24, 52, 4, 12, pants);
        Fill(28, 52, 4, 12, pants);
        Fill(20, 61, 4, 3, shoes);
        Fill(24, 61, 4, 3, shoes);

        var rightArmWidth = model == SkinModel.Slim ? 3 : 4;
        // Right arm.
        Fill(44, 16, rightArmWidth, 4, shirt);
        Fill(44 + rightArmWidth, 16, rightArmWidth, 4, shirt);
        Fill(40, 20, 4, 12, shirtDark);
        Fill(44, 20, rightArmWidth, 12, shirt);
        Fill(44 + rightArmWidth, 20, 4, 12, shirt);
        Fill(48, 20, rightArmWidth, 12, shirtDark);
        // Hand tone at the bottom.
        Fill(44, 29, rightArmWidth, 3, skin);
        Fill(48, 29, rightArmWidth, 3, skin);
        if (model == SkinModel.Classic)
        {
            Fill(48, 29, 4, 3, skin);
        }

        // Left arm.
        Fill(36, 48, rightArmWidth, 4, shirt);
        Fill(36 + rightArmWidth, 48, rightArmWidth, 4, shirt);
        Fill(32, 52, 4, 12, shirtDark);
        Fill(36, 52, rightArmWidth, 12, shirt);
        Fill(36 + rightArmWidth, 52, 4, 12, shirt);
        Fill(40, 52, rightArmWidth, 12, shirtDark);
        Fill(36, 61, rightArmWidth, 3, skin);

        // Subtle jacket overlay so the second layer is visible in the 3D view.
        Fill(20, 36, 8, 12, new SKColor(0x1F, 0x6F, 0x72, 0x96));
        Fill(44, 36, rightArmWidth, 12, new SKColor(0x1F, 0x6F, 0x72, 0x96));
        Fill(52, 52, rightArmWidth, 12, new SKColor(0x1F, 0x6F, 0x72, 0x96));

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private SkinLibraryItem ToItem(SkinLibraryRecord record, bool isCape)
    {
        var directory = isCape ? CapesDirectory : record.BuiltIn ? _paths.DefaultSkinsDirectory : _paths.SkinsDirectory;
        return new SkinLibraryItem
        {
            FilePath = Path.Combine(directory, record.FileName),
            FileName = record.FileName,
            Name = record.Name,
            Model = record.Model,
            BuiltIn = record.BuiltIn,
            IsCape = isCape,
            AddedUtc = record.AddedUtc
        };
    }

    private static bool EnsureDefaultRecords(SkinLibraryDocument document)
    {
        var changed = false;
        foreach (var (fileName, name, model) in new[]
                 {
                     (BaseSkinName, "Dimox", SkinModel.Classic),
                     ("steve.png", "Steve", SkinModel.Classic),
                     ("alex.png", "Alex", SkinModel.Slim)
                 })
        {
            if (document.Items.Any(record => record.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase)))
                continue;
            document.Items.Add(new SkinLibraryRecord
            {
                FileName = fileName,
                Name = name,
                Model = model,
                BuiltIn = true,
                AddedUtc = DateTime.UtcNow
            });
            changed = true;
        }

        return changed;
    }

    private bool AddMissingSkinFiles(SkinLibraryDocument document)
    {
        var changed = false;
        foreach (var path in Directory.EnumerateFiles(_paths.SkinsDirectory, "*.png"))
        {
            var name = Path.GetFileName(path);
            if (name.StartsWith("account-", StringComparison.OrdinalIgnoreCase)) continue;
            if (document.Items.Any(record => record.FileName.Equals(name, StringComparison.OrdinalIgnoreCase)))
                continue;
            var validation = ValidateSkin(path);
            document.Items.Add(new SkinLibraryRecord
            {
                FileName = name,
                Name = Path.GetFileNameWithoutExtension(name),
                Model = validation.Width == 64 && validation.Height == 64 ? SkinModel.Classic : SkinModel.Classic,
                AddedUtc = File.GetCreationTimeUtc(path)
            });
            changed = true;
        }

        return changed;
    }

    private bool AddMissingCapeFiles(SkinLibraryDocument document)
    {
        Directory.CreateDirectory(CapesDirectory);
        var changed = false;
        foreach (var path in Directory.EnumerateFiles(CapesDirectory, "*.png"))
        {
            var name = Path.GetFileName(path);
            if (document.Items.Any(record => record.FileName.Equals(name, StringComparison.OrdinalIgnoreCase)))
                continue;
            document.Items.Add(new SkinLibraryRecord
            {
                FileName = name,
                Name = Path.GetFileNameWithoutExtension(name),
                AddedUtc = File.GetCreationTimeUtc(path)
            });
            changed = true;
        }

        return changed;
    }

    private async Task<SkinLibraryDocument> ReadLibraryAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(path)) return new SkinLibraryDocument();
            var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<SkinLibraryDocument>(json, JsonOptions) ?? new SkinLibraryDocument();
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not read {path}: {ex.Message}", "Skins");
            return new SkinLibraryDocument();
        }
    }

    private async Task WriteLibraryAsync(string path, SkinLibraryDocument document, CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var json = JsonSerializer.Serialize(document, JsonOptions);
            await File.WriteAllTextAsync(path, json, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not save {path}.", ex, "Skins");
        }
    }

    /// <summary>
    /// Crops the 8x8 head face (plus hat overlay when present) from a Minecraft skin PNG and
    /// scales it using nearest-neighbor sampling to a crisp square PNG avatar.
    /// </summary>
    public static byte[]? RenderHeadAvatarPng(byte[]? skinBytes, int outputSize = 64)
    {
        if (skinBytes is not { Length: > 0 } || outputSize <= 0)
            return null;

        try
        {
            using var source = SKBitmap.Decode(skinBytes);
            if (source is null || source.Width < 16 || source.Height < 16)
                return null;

            var scale = Math.Max(1, source.Width / 64);
            var faceRect = new SKRectI(8 * scale, 8 * scale, 16 * scale, 16 * scale);
            var hatRect = new SKRectI(40 * scale, 8 * scale, 48 * scale, 16 * scale);

            using var surface = SKSurface.Create(new SKImageInfo(outputSize, outputSize, SKColorType.Rgba8888, SKAlphaType.Premul));
            if (surface is null)
                return null;

            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);

            using var paint = new SKPaint
            {
                FilterQuality = SKFilterQuality.None,
                IsAntialias = false
            };

            var destRect = new SKRect(0, 0, outputSize, outputSize);
            canvas.DrawBitmap(source, faceRect, destRect, paint);

            if (source.Width >= hatRect.Right && source.Height >= hatRect.Bottom)
            {
                var pad = outputSize * 0.05f;
                var hatDest = new SKRect(-pad, -pad, outputSize + pad, outputSize + pad);
                canvas.DrawBitmap(source, hatRect, hatDest, paint);
            }

            using var image = surface.Snapshot();
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            return encoded?.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static string UniqueFileName(string directory, string name)
    {
        var safe = Path.GetFileName(name);
        foreach (var invalid in Path.GetInvalidFileNameChars())
            safe = safe.Replace(invalid, '_');
        if (!safe.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) safe += ".png";
        var path = Path.Combine(directory, safe);
        if (!File.Exists(path)) return safe;
        var baseName = Path.GetFileNameWithoutExtension(safe);
        for (var index = 2; index < 1000; index++)
        {
            var candidate = $"{baseName} ({index}).png";
            if (!File.Exists(Path.Combine(directory, candidate))) return candidate;
        }

        return $"{baseName}-{Guid.NewGuid():N}.png";
    }

    private void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not delete {path}: {ex.Message}", "Skins");
        }
    }

    private sealed class SkinLibraryDocument
    {
        public int FormatVersion { get; set; } = 1;
        public List<SkinLibraryRecord> Items { get; set; } = new();
    }

    private sealed class SkinLibraryRecord
    {
        public string FileName { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public SkinModel Model { get; set; } = SkinModel.Classic;
        public bool BuiltIn { get; set; }
        public DateTime AddedUtc { get; set; } = DateTime.UtcNow;
    }
}
