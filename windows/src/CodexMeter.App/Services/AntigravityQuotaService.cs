using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using CodexMeter.Core.Services;

namespace CodexMeter.App.Services;

public sealed class AntigravityQuotaService : IDisposable
{
    private readonly HttpClient _http;

    public AntigravityQuotaService()
    {
        var handler = new HttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false
        };
        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(5)
        };
    }

    public Task<AntigravityFetchResult> FetchDetailedAsync(CancellationToken cancellationToken = default)
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "antigravity", "daemon");

        var endpoints = AntigravityQuotaParser.DiscoverEndpoints(dir, IsProcessAlive);
        return AntigravityQuotaParser.FetchDetailedAsync(endpoints, SendLocalRequestAsync, cancellationToken);
    }

    private async Task<(int StatusCode, string Body)> SendLocalRequestAsync(
        string method,
        int port,
        string token,
        string payload,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"http://127.0.0.1:{port}/exa.language_server_pb.LanguageServerService/{method}");
        request.Headers.Add("Connect-Protocol-Version", "1");
        request.Headers.Add("x-codeium-csrf-token", token);
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        var code = (int)response.StatusCode;
        if (code != 200 || response.Content.Headers.ContentLength is > 1_000_000)
        {
            return (code, "");
        }
        var body = await PublicResetNewsService.ReadBoundedAsync(response.Content, 1_000_000, ct);
        return (code, body ?? "");
    }

    private static bool IsProcessAlive(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var proc = Process.GetProcessById(pid);
            return !proc.HasExited;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose() => _http.Dispose();
}
