using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DimoxLauncher.Localization;
using DimoxLauncher.Utilities;

namespace DimoxLauncher.Services;

/// <summary>
/// Shared HTTP layer with a required user agent, disk-backed GET caching, retries and
/// a dedicated long-lived client for streaming file downloads.
/// </summary>
public sealed class HttpClientService : IDisposable
{
    private const string UserAgent = "DimoxLauncher/1.2.0 (https://github.com/Dimooooxxxx/DimoxLauncher)";
    private readonly AppPaths _paths;
    private readonly IAppLogger _logger;
    private readonly HttpClient _apiClient;
    private readonly HttpClient _downloadClient;
    private readonly ConcurrentDictionary<string, (DateTime ExpiryUtc, string Json)> _memoryCache = new();
    private readonly JsonSerializerOptions _jsonOptions;

    public HttpClientService(AppPaths paths, IAppLogger logger)
    {
        _paths = paths;
        _logger = logger;
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            NumberHandling = JsonNumberHandling.AllowReadingFromString
        };

        var apiHandler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            MaxConnectionsPerServer = 16
        };
        _apiClient = new HttpClient(apiHandler) { Timeout = TimeSpan.FromSeconds(100) };
        _apiClient.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        _apiClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var downloadHandler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            MaxConnectionsPerServer = 16
        };
        _downloadClient = new HttpClient(downloadHandler) { Timeout = Timeout.InfiniteTimeSpan };
        _downloadClient.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }

    public HttpClient DownloadClient => _downloadClient;
    public JsonSerializerOptions JsonOptions => _jsonOptions;

    public async Task<T> GetJsonAsync<T>(string url, TimeSpan? cacheTtl = null, CancellationToken cancellationToken = default)
    {
        var json = await GetStringAsync(url, cacheTtl, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(json, _jsonOptions)
               ?? throw new InvalidDataException(Loc.F("Http.ParseFailed", url));
    }

    public async Task<string> GetStringAsync(string url, TimeSpan? cacheTtl = null, CancellationToken cancellationToken = default,
        params (string Name, string Value)[] headers)
    {
        if (cacheTtl is not null && headers.Length == 0)
        {
            var cached = TryGetCache(url, cacheTtl.Value);
            if (cached is not null) return cached;
        }

        using var response = await SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Get, url), headers, cancellationToken)
            .ConfigureAwait(false);
        var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(Loc.F("Http.StatusWithBody", (int)response.StatusCode, url, Truncate(content)), null, response.StatusCode);

        if (cacheTtl is not null && headers.Length == 0)
            StoreCache(url, content, cacheTtl.Value);
        return content;
    }

    public async Task<byte[]> GetBytesAsync(string url, CancellationToken cancellationToken = default,
        params (string Name, string Value)[] headers)
    {
        using var response = await SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Get, url), headers, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(Loc.F("Http.Status", (int)response.StatusCode, url), null, response.StatusCode);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<TResponse?> PostJsonAsync<TRequest, TResponse>(string url, TRequest body, CancellationToken cancellationToken = default,
        params (string Name, string Value)[] headers)
    {
        using var response = await SendWithRetryAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Content = new StringContent(JsonSerializer.Serialize(body, _jsonOptions), Encoding.UTF8, "application/json");
            return request;
        }, headers, cancellationToken).ConfigureAwait(false);
        var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(Loc.F("Http.StatusWithBody", (int)response.StatusCode, url, Truncate(content)), null, response.StatusCode);
        if (string.IsNullOrWhiteSpace(content)) return default;
        return JsonSerializer.Deserialize<TResponse>(content, _jsonOptions);
    }

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        var response = await _apiClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        return response;
    }

    public async Task<string> SendFormAsync(string url, IEnumerable<KeyValuePair<string, string>> form, CancellationToken cancellationToken = default)
    {
        using var response = await SendWithRetryAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new FormUrlEncodedContent(form)
            };
            return request;
        }, Array.Empty<(string, string)>(), cancellationToken).ConfigureAwait(false);
        var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var error = new HttpRequestException(Loc.F("Http.StatusWithBody", (int)response.StatusCode, url, Truncate(content)), null, response.StatusCode);
            error.Data["Body"] = content;
            throw error;
        }
        return content;
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(Func<HttpRequestMessage> requestFactory,
        (string Name, string Value)[] headers, CancellationToken cancellationToken)
    {
        Exception? last = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var request = requestFactory();
                foreach (var (name, value) in headers)
                    request.Headers.TryAddWithoutValidation(name, value);
                var response = await _apiClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
                if ((int)response.StatusCode >= 500 && attempt < 2)
                {
                    response.Dispose();
                    await Task.Delay(350 * (attempt + 1), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                return response;
            }
            catch (HttpRequestException ex) when (attempt < 2)
            {
                last = ex;
                _logger.Warning($"HTTP request failed (attempt {attempt + 1}): {ex.Message}", "HTTP");
                await Task.Delay(350 * (attempt + 1), cancellationToken).ConfigureAwait(false);
            }
            catch (TaskCanceledException ex) when (attempt < 2 && !cancellationToken.IsCancellationRequested)
            {
                last = ex;
                await Task.Delay(350 * (attempt + 1), cancellationToken).ConfigureAwait(false);
            }
        }

        throw last ?? new HttpRequestException(Loc.T("Download.HttpRequestFailed"));
    }

    private string? TryGetCache(string url, TimeSpan ttl)
    {
        if (_memoryCache.TryGetValue(url, out var entry) && entry.ExpiryUtc > DateTime.UtcNow)
            return entry.Json;

        var path = GetCachePath(url);
        try
        {
            if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < ttl)
            {
                var content = File.ReadAllText(path);
                _memoryCache[url] = (DateTime.UtcNow.Add(ttl), content);
                return content;
            }
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not read HTTP cache for {url}: {ex.Message}", "HTTP");
        }
        return null;
    }

    private void StoreCache(string url, string content, TimeSpan ttl)
    {
        _memoryCache[url] = (DateTime.UtcNow.Add(ttl), content);
        try
        {
            Directory.CreateDirectory(Path.Combine(_paths.CacheDirectory, "api"));
            File.WriteAllText(GetCachePath(url), content);
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not write HTTP cache for {url}: {ex.Message}", "HTTP");
        }
    }

    private string GetCachePath(string url)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant();
        return Path.Combine(_paths.CacheDirectory, "api", hash + ".json");
    }

    private static string Truncate(string text) => text.Length <= 400 ? text : text[..400] + "…";

    public void Dispose()
    {
        _apiClient.Dispose();
        _downloadClient.Dispose();
    }
}
