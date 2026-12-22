using CodexMeter.Core.Models;
using CodexMeter.Core.Parsing;

namespace CodexMeter.App.Services;

public sealed class HybridQuotaProvider
{
    private readonly CodexAppServerClient _appServer = new();
    private readonly SessionQuotaReader _sessionReader = new();
    private readonly SettingsStore _settings;
    private readonly TimeSpan _requestTimeout = TimeSpan.FromSeconds(20);
    private readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(1500);

    public HybridQuotaProvider(SettingsStore settings)
    {
        _settings = settings;
    }

    public QuotaSnapshot CurrentSnapshot()
    {
        var (reading, error, attempts) = ReadLiveRateLimits();
        if (reading is not null)
        {
            var snap = QuotaSnapshot.FromReading(reading, "官方实时接口");
            if (attempts > 1)
            {
                snap = snap with { SourceNote = $"实时查询重试后第 {attempts} 次成功" };
            }
            return snap;
        }

        var appErr = error as CodexAppServerException;
        var requiresLogin = appErr?.Kind == CodexAppServerErrorKind.ChatGPTLoginRequired;
        var executableMissing = appErr?.Kind == CodexAppServerErrorKind.ExecutableNotFound;
        var transientFailure = appErr?.IsTransient == true;

        var fallbackReading = _sessionReader.Read(SessionQuotaReader.DefaultRoots());
        var fallback = QuotaSnapshot.FromReading(fallbackReading, "Codex 会话");

        var sourceName = fallback.IsUnavailable
            ? requiresLogin ? "请先登录 Codex"
            : executableMissing ? "未找到 Codex"
            : transientFailure ? "实时接口暂时不可用"
            : "额度未获取"
            : requiresLogin ? "会话日志（需登录）"
            : executableMissing ? "会话日志（未找到 Codex）"
            : transientFailure ? "会话日志（实时查询异常）"
            : "会话日志（降级）";

        var note = SafeMessage(error!, attempts);
        fallback = fallback with
        {
            RequiresCodexLogin = requiresLogin,
            SourceName = sourceName,
            SourceNote = note
        };

        if (fallback.IsUnavailable && _settings.LoadCachedSnapshot() is { } cached)
        {
            var cachedSource = requiresLogin ? "本机缓存（需登录）"
                : transientFailure ? "本机缓存（实时查询异常）"
                : "本机缓存（降级）";
            return cached with
            {
                RequiresCodexLogin = requiresLogin,
                SourceName = cachedSource,
                SourceNote = note
            };
        }

        return fallback;
    }

    private (QuotaReading? Reading, Exception? Error, int Attempts) ReadLiveRateLimits()
    {
        var attempts = 0;
        while (true)
        {
            attempts++;
            try
            {
                return (_appServer.ReadRateLimits(_requestTimeout), null, attempts);
            }
            catch (Exception ex)
            {
                if (ex is CodexAppServerException appEx && appEx.IsTransient && attempts == 1)
                {
                    Thread.Sleep(_retryDelay);
                    continue;
                }
                return (null, ex, attempts);
            }
        }
    }

    private static string SafeMessage(Exception error, int attempts)
    {
        if (error is CodexAppServerException { Kind: CodexAppServerErrorKind.ChatGPTLoginRequired })
        {
            return error.Message;
        }
        var attemptText = attempts > 1 ? $"（已尝试 {attempts} 次）" : "";
        return $"实时查询失败{attemptText}，已使用本地数据：{error.Message}";
    }
}
