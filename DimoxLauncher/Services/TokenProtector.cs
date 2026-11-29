using System.Security.Cryptography;

namespace DimoxLauncher.Services;

/// <summary>
/// Protects stored authentication tokens with AES-256-GCM. The random key lives next to
/// the database and is restricted to the current user on Unix-like systems.
/// </summary>
public sealed class TokenProtector
{
    private readonly object _lock = new();
    private readonly string _keyPath;
    private byte[]? _key;

    public TokenProtector(AppPaths paths) => _keyPath = paths.SecretsPath;

    public string Protect(string? plaintext)
    {
        if (string.IsNullOrEmpty(plaintext)) return string.Empty;
        var key = GetKey();
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plainBytes = System.Text.Encoding.UTF8.GetBytes(plaintext);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plainBytes, cipher, tag);
        var payload = new byte[nonce.Length + tag.Length + cipher.Length];
        Buffer.BlockCopy(nonce, 0, payload, 0, nonce.Length);
        Buffer.BlockCopy(tag, 0, payload, nonce.Length, tag.Length);
        Buffer.BlockCopy(cipher, 0, payload, nonce.Length + tag.Length, cipher.Length);
        return Convert.ToBase64String(payload);
    }

    public string Unprotect(string? protectedText)
    {
        if (string.IsNullOrWhiteSpace(protectedText)) return string.Empty;
        try
        {
            var payload = Convert.FromBase64String(protectedText);
            if (payload.Length < 29) return string.Empty;
            var nonce = payload.AsSpan(0, 12);
            var tag = payload.AsSpan(12, 16);
            var cipher = payload.AsSpan(28);
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(GetKey(), 16);
            aes.Decrypt(nonce, cipher, tag, plain);
            return System.Text.Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return string.Empty;
        }
    }

    private byte[] GetKey()
    {
        lock (_lock)
        {
            if (_key is not null) return _key;
            if (File.Exists(_keyPath))
            {
                var bytes = File.ReadAllBytes(_keyPath);
                if (bytes.Length == 32)
                {
                    _key = bytes;
                    return _key;
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_keyPath)!);
            _key = RandomNumberGenerator.GetBytes(32);
            var temp = _keyPath + ".tmp";
            File.WriteAllBytes(temp, _key);
            if (!OperatingSystem.IsWindows())
            {
                try { File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
            }
            File.Move(temp, _keyPath, true);
            return _key;
        }
    }
}
