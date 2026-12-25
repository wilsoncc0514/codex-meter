using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CodexMeter.App.Interop;
using CodexMeter.Core.Services;

namespace CodexMeter.App.Services;

public sealed class WorkBuddyQuotaService : IDisposable
{
    private const string BaseUrl = "https://copilot.tencent.com";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly HttpClient _http;
    private readonly string _credFilePath;

    private sealed class EnvelopeDto<T>
    {
        public int Code { get; set; }
        public T? Data { get; set; }
    }

    private sealed class LoginDto
    {
        public string? State { get; set; }
        public string? AuthUrl { get; set; }
    }

    private sealed class TokenDto
    {
        public string? AccessToken { get; set; }
        public string? RefreshToken { get; set; }
        public double? ExpiresIn { get; set; }
        public string? Domain { get; set; }
        public string? Uid { get; set; }
    }

    private sealed class AccountDto
    {
        public string? Uid { get; set; }
        public string? UserId { get; set; }
    }

    public WorkBuddyQuotaService()
    {
        var handler = new HttpClientHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false
        };
        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CodexMeter");
        Directory.CreateDirectory(dir);
        _credFilePath = Path.Combine(dir, "workbuddy.dat");
    }

    public async Task<(string State, Uri AuthUri)> BeginLoginAsync(CancellationToken ct = default)
    {
        var json = await RequestAsync(
            "/v2/plugin/auth/state?platform=workbuddy",
            post: true,
            new Dictionary<string, string>
            {
                ["x-no-authorization"] = "true",
                ["x-no-user-id"] = "true",
                ["x-no-enterprise-id"] = "true",
                ["x-no-department-info"] = "true"
            },
            ct);

        var env = JsonSerializer.Deserialize<EnvelopeDto<LoginDto>>(json, JsonOptions);
        if (env is null || env.Code != 0 || env.Data is null ||
            string.IsNullOrEmpty(env.Data.State) ||
            !Uri.TryCreate(env.Data.AuthUrl, UriKind.Absolute, out var parsed) ||
            !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(parsed.Host, "www.workbuddy.cn", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(parsed.UserInfo) ||
            !(parsed.IsDefaultPort || parsed.Port == 443))
        {
            throw new InvalidOperationException("Invalid WorkBuddy login URL.");
        }

        var ub = new UriBuilder(parsed);
        var queryParts = (ub.Query ?? "").TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !p.StartsWith("version=", StringComparison.OrdinalIgnoreCase) &&
                        !p.StartsWith("loginSessionId=", StringComparison.OrdinalIgnoreCase))
            .ToList();
        queryParts.Add("version=5.9.3");
        queryParts.Add($"loginSessionId={Guid.NewGuid():N}");
        ub.Query = string.Join("&", queryParts);

        return (env.Data.State, ub.Uri);
    }

    public async Task CompleteLoginAsync(string state, CancellationToken ct = default)
    {
        var encodedState = Uri.EscapeDataString(state);
        for (var i = 0; i < 90; i++)
        {
            ct.ThrowIfCancellationRequested();
            var json = await RequestAsync($"/v2/plugin/auth/token?state={encodedState}", post: false, null, ct);
            var env = JsonSerializer.Deserialize<EnvelopeDto<TokenDto>>(json, JsonOptions)
                ?? throw new InvalidOperationException("Invalid token response.");

            if (env.Code == 0 && env.Data is { AccessToken.Length: > 0 } token)
            {
                var domain = string.IsNullOrWhiteSpace(token.Domain) ? "www.workbuddy.cn" : token.Domain;
                AccountDto? account = null;
                try
                {
                    var accountJson = await RequestAsync(
                        $"/v2/plugin/login/account?state={encodedState}",
                        post: false,
                        new Dictionary<string, string>
                        {
                            ["Authorization"] = $"Bearer {token.AccessToken}",
                            ["x-domain"] = domain,
                            ["x-no-user-id"] = "true",
                            ["x-no-enterprise-id"] = "true"
                        },
                        ct);
                    account = JsonSerializer.Deserialize<EnvelopeDto<AccountDto>>(accountJson, JsonOptions)?.Data;
                }
                catch
                {
                    // Optional account metadata.
                }

                ct.ThrowIfCancellationRequested();
                var creds = new WorkBuddyCredentials
                {
                    AccessToken = token.AccessToken,
                    RefreshToken = token.RefreshToken,
                    ExpiresAt = WorkBuddyParser.ComputeExpiry(token.ExpiresIn, DateTimeOffset.UtcNow),
                    Uid = account?.Uid ?? account?.UserId ?? token.Uid,
                    Domain = domain
                };
                SaveCredentials(creds);
                return;
            }

            if (env.Code != 11217 && env.Code != 0)
            {
                throw new InvalidOperationException($"WorkBuddy login failed ({env.Code}).");
            }

            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }

        throw new TimeoutException("WorkBuddy login timed out.");
    }

    public async Task<WorkBuddyStatus> FetchAsync(CancellationToken ct = default)
    {
        try
        {
            var creds = LoadCredentials();
            if (creds is null) return WorkBuddyStatus.Disconnected;

            if (creds.ExpiresAt.HasValue && (creds.ExpiresAt.Value - DateTimeOffset.UtcNow).TotalSeconds < 60)
            {
                if (string.IsNullOrEmpty(creds.RefreshToken)) return WorkBuddyStatus.Expired;
                var refreshJson = await RequestAsync(
                    "/v2/plugin/auth/token/refresh",
                    post: true,
                    new Dictionary<string, string>
                    {
                        ["x-refresh-token"] = creds.RefreshToken,
                        ["x-auth-refresh-source"] = "plugin",
                        ["x-domain"] = creds.Domain ?? "www.workbuddy.cn"
                    },
                    ct);
                var env = JsonSerializer.Deserialize<EnvelopeDto<TokenDto>>(refreshJson, JsonOptions);
                if (env?.Code != 0 || env.Data is not { AccessToken.Length: > 0 } token)
                    return WorkBuddyStatus.Expired;

                creds.AccessToken = token.AccessToken;
                creds.RefreshToken = token.RefreshToken ?? creds.RefreshToken;
                creds.ExpiresAt = WorkBuddyParser.ComputeExpiry(token.ExpiresIn, DateTimeOffset.UtcNow);
                creds.Domain = token.Domain ?? creds.Domain;
                ct.ThrowIfCancellationRequested();
                SaveCredentials(creds);
            }

            var summaryJson = await RequestAsync(
                "/billing/meter/get-user-resource-summary",
                post: true,
                new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {creds.AccessToken}",
                    ["x-user-id"] = creds.Uid ?? "",
                    ["x-domain"] = creds.Domain ?? "www.workbuddy.cn",
                    ["x-product"] = "SaaS",
                    ["x-ide-type"] = "WorkBuddy"
                },
                ct);

            return WorkBuddyStatus.Ready(WorkBuddyParser.ParseSummary(summaryJson));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ExpiredAuthException)
        {
            return WorkBuddyStatus.Expired;
        }
        catch
        {
            return WorkBuddyStatus.Unavailable;
        }
    }

    public void Disconnect()
    {
        if (File.Exists(_credFilePath))
        {
            File.Delete(_credFilePath);
        }
    }

    private WorkBuddyCredentials? LoadCredentials()
    {
        if (!File.Exists(_credFilePath)) return null;
        var encrypted = File.ReadAllBytes(_credFilePath);
        var plain = Win32Native.UnprotectDpapi(encrypted);
        var json = Encoding.UTF8.GetString(plain);
        return JsonSerializer.Deserialize<WorkBuddyCredentials>(json);
    }

    private void SaveCredentials(WorkBuddyCredentials credentials)
    {
        var json = JsonSerializer.Serialize(credentials);
        var plain = Encoding.UTF8.GetBytes(json);
        var encrypted = Win32Native.ProtectDpapi(plain);
        File.WriteAllBytes(_credFilePath, encrypted);
    }

    private sealed class ExpiredAuthException : Exception;

    private async Task<string> RequestAsync(
        string path,
        bool post,
        IReadOnlyDictionary<string, string>? headers,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(post ? HttpMethod.Post : HttpMethod.Get, BaseUrl + path);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.TryAddWithoutValidation("User-Agent", "WorkBuddy/5.9.3");
        if (headers is not null)
        {
            foreach (var (k, v) in headers)
            {
                request.Headers.TryAddWithoutValidation(k, v);
            }
        }
        if (post)
        {
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        }

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
        {
            throw new ExpiredAuthException();
        }
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is > 1_000_000)
        {
            throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
        }
        var body = await PublicResetNewsService.ReadBoundedAsync(response.Content, 1_000_000, ct);
        return body ?? throw new InvalidOperationException("Response exceeded size limit.");
    }

    public void Dispose() => _http.Dispose();
}
