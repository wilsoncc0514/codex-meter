using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CodexMeter.App.Interop;
using CodexMeter.Core.Services;

namespace CodexMeter.App.Services;

public sealed class MuseQuotaService : IDisposable
{
    private const string ClientId = "1031625952748946";
    private const string DeviceAuthUrl = "https://auth.meta.com/oidc/device/authorization/";
    private const string DeviceTokenUrl = "https://auth.meta.com/oidc/device/token/";
    private const string KeyEndpointUrl = "https://api.meta.ai/muse-code/key";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly HttpClient _http;
    private readonly string _credFilePath;

    private sealed class DeviceAuthDto
    {
        public string? device_code { get; set; }
        public string? user_code { get; set; }
        public string? verification_uri { get; set; }
        public string? verification_uri_complete { get; set; }
        public double? interval { get; set; }
    }

    private sealed class TokenDto
    {
        public string? access_token { get; set; }
        public string? refresh_token { get; set; }
        public double? expires_in { get; set; }
        public string? error { get; set; }
    }

    private sealed class ExpiredAuthException : Exception;

    public MuseQuotaService()
    {
        var handler = new HttpClientHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CodexMeter");
        Directory.CreateDirectory(dir);
        _credFilePath = Path.Combine(dir, "muse.dat");
    }

    public async Task<(string DeviceCode, string? UserCode, Uri VerificationUri, TimeSpan Interval)> BeginLoginAsync(CancellationToken ct = default)
    {
        var (_, json) = await SendFormAsync(DeviceAuthUrl, new Dictionary<string, string>
        {
            ["client_id"] = ClientId
        }, allowBadRequest: false, ct);

        var auth = JsonSerializer.Deserialize<DeviceAuthDto>(json, JsonOptions);
        var rawUri = auth?.verification_uri_complete ?? auth?.verification_uri;
        if (auth is null || string.IsNullOrEmpty(auth.device_code) ||
            !Uri.TryCreate(rawUri, UriKind.Absolute, out var uri) ||
            !MuseParser.IsTrustedVerificationUri(uri))
        {
            throw new InvalidOperationException("Invalid Muse verification URL.");
        }

        var intervalSec = Math.Clamp(auth.interval ?? 5, 2, 30);
        return (auth.device_code, auth.user_code, uri, TimeSpan.FromSeconds(intervalSec));
    }

    public async Task CompleteLoginAsync(string deviceCode, TimeSpan interval, CancellationToken ct = default)
    {
        var pollDelay = interval;
        for (var i = 0; i < 90; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (status, json) = await SendFormAsync(DeviceTokenUrl, new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                ["client_id"] = ClientId,
                ["device_code"] = deviceCode
            }, allowBadRequest: true, ct);

            var token = JsonSerializer.Deserialize<TokenDto>(json, JsonOptions);
            if (status == HttpStatusCode.OK && token is { access_token.Length: > 0 })
            {
                var creds = new MuseCredentials
                {
                    AccessToken = token.access_token,
                    RefreshToken = token.refresh_token,
                    ExpiresAt = WorkBuddyParser.ComputeExpiry(token.expires_in, DateTimeOffset.UtcNow)
                };
                SaveCredentials(creds);
                return;
            }

            switch (token?.error)
            {
                case null or "authorization_pending":
                    break;
                case "slow_down":
                    pollDelay = TimeSpan.FromSeconds(Math.Min(pollDelay.TotalSeconds + 5, 30));
                    break;
                default:
                    throw new InvalidOperationException($"Muse login failed: {token.error}");
            }

            await Task.Delay(pollDelay, ct);
        }

        throw new TimeoutException("Muse login timed out.");
    }

    public async Task<MuseStatus> FetchAsync(CancellationToken ct = default)
    {
        try
        {
            // 优先读本地用量文件（由用户的 Muse agent 定时写入，见 docs/muse-usage.md）
            var localUsagePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CodexMeter", "muse-usage.json");
            if (File.Exists(localUsagePath))
            {
                var local = MuseParser.ParseLocalUsage(await File.ReadAllTextAsync(localUsagePath, ct));
                if (local is not null) return MuseStatus.Ready(local);
            }

            var creds = LoadCredentials();
            if (creds is null) return MuseStatus.Disconnected;

            if (creds.ExpiresAt.HasValue && (creds.ExpiresAt.Value - DateTimeOffset.UtcNow).TotalSeconds < 60)
            {
                if (string.IsNullOrEmpty(creds.RefreshToken)) return MuseStatus.Expired;
                var (status, refreshJson) = await SendFormAsync(DeviceTokenUrl, new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = ClientId,
                    ["refresh_token"] = creds.RefreshToken
                }, allowBadRequest: true, ct);

                var token = JsonSerializer.Deserialize<TokenDto>(refreshJson, JsonOptions);
                if (status != HttpStatusCode.OK || token is not { access_token.Length: > 0 })
                    return MuseStatus.Expired;

                creds.AccessToken = token.access_token;
                creds.RefreshToken = token.refresh_token ?? creds.RefreshToken;
                creds.ExpiresAt = WorkBuddyParser.ComputeExpiry(token.expires_in, DateTimeOffset.UtcNow);
                ct.ThrowIfCancellationRequested();
                SaveCredentials(creds);
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, KeyEndpointUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.TryAddWithoutValidation("x-api-version", "1.0.0");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", creds.AccessToken);
            request.Content = new StringContent("""{"onboard":false}""", Encoding.UTF8, "application/json");

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return MuseStatus.Expired;

            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is > 1_000_000)
                return MuseStatus.Unavailable;

            var body = await PublicResetNewsService.ReadBoundedAsync(response.Content, 1_000_000, ct);
            if (body is null) return MuseStatus.Unavailable;

            return MuseStatus.Ready(MuseParser.ParseSummary(body));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ExpiredAuthException)
        {
            return MuseStatus.Expired;
        }
        catch
        {
            return MuseStatus.Unavailable;
        }
    }

    public void Disconnect()
    {
        if (File.Exists(_credFilePath)) File.Delete(_credFilePath);
    }

    private async Task<(HttpStatusCode Status, string Body)> SendFormAsync(
        string url,
        IReadOnlyDictionary<string, string> form,
        bool allowBadRequest,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.TryAddWithoutValidation("x-api-version", "1.0.0");
        request.Content = new FormUrlEncodedContent(form);

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new ExpiredAuthException();

        if (!response.IsSuccessStatusCode && !(allowBadRequest && response.StatusCode == HttpStatusCode.BadRequest))
            throw new HttpRequestException($"HTTP {(int)response.StatusCode}");

        if (response.Content.Headers.ContentLength is > 1_000_000)
            throw new InvalidOperationException("Response exceeded size limit.");

        var body = await PublicResetNewsService.ReadBoundedAsync(response.Content, 1_000_000, ct)
            ?? throw new InvalidOperationException("Response exceeded size limit.");
        return (response.StatusCode, body);
    }

    private MuseCredentials? LoadCredentials()
    {
        if (!File.Exists(_credFilePath)) return null;
        var encrypted = File.ReadAllBytes(_credFilePath);
        var plain = Win32Native.UnprotectDpapi(encrypted);
        return JsonSerializer.Deserialize<MuseCredentials>(Encoding.UTF8.GetString(plain));
    }

    private void SaveCredentials(MuseCredentials credentials)
    {
        var json = JsonSerializer.Serialize(credentials);
        var encrypted = Win32Native.ProtectDpapi(Encoding.UTF8.GetBytes(json));
        File.WriteAllBytes(_credFilePath, encrypted);
    }

    public void Dispose() => _http.Dispose();
}
