using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using CodexMeter.Core.Services;

namespace CodexMeter.App.Services;

public sealed class PublicResetNewsService : IDisposable
{
    private static readonly Uri Endpoint = new("https://aihot.news/api/v1/codex-resets");
    private readonly HttpClient _http;
    private PublicResetEvent? _lastEvent;
    private DateTimeOffset? _nextAllowedAt;

    public PublicResetNewsService()
    {
        var handler = new HttpClientHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false
        };
        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
    }

    public async Task<PublicResetNewsState> FetchAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        if (_nextAllowedAt.HasValue && now < _nextAllowedAt.Value)
        {
            return Fallback(now);
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retryAfter = response.Headers.TryGetValues("Retry-After", out var values) ? values.FirstOrDefault() : null;
                _nextAllowedAt = PublicResetNewsParser.RetryDate(retryAfter, now);
                return Fallback(now);
            }

            if (!response.IsSuccessStatusCode) return Fallback(now);
            if (response.Content.Headers.ContentLength is > 1_000_000) return Fallback(now);

            var body = await ReadBoundedAsync(response.Content, 1_000_000, cancellationToken);
            if (body is null) return Fallback(now);

            var evt = PublicResetNewsParser.Decode(body, now);
            _nextAllowedAt = null;
            _lastEvent = evt;
            return evt is not null ? PublicResetNewsState.FromEvent(evt, false) : PublicResetNewsState.Empty;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return Fallback(now);
        }
    }

    private PublicResetNewsState Fallback(DateTimeOffset now)
    {
        if (_lastEvent is not null && _lastEvent.IsCurrent(now))
        {
            return PublicResetNewsState.FromEvent(_lastEvent, true);
        }
        return PublicResetNewsState.Unavailable;
    }

    internal static async Task<string?> ReadBoundedAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + read > maxBytes) return null;
            ms.Write(buffer, 0, read);
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    public void Dispose() => _http.Dispose();
}
