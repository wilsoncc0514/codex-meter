using CodexMeter.Core.Models;

namespace CodexMeter.App.Services;

public sealed class HybridQuotaProvider
{
    private readonly CodexAppServerClient _appServer = new();
    private readonly TimeSpan _requestTimeout = TimeSpan.FromSeconds(20);
    private readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(1500);

    public QuotaSnapshot CurrentSnapshot()
    {
        var (reading, error, attempts) = ReadLiveRateLimits();
        if (reading is not null)
        {
            var snap = QuotaSnapshot.FromReading(reading, "官方实时接口");
            if (snap.IsUnavailable) return snap with { SourceNote = "实时数据不完整" };
            if (attempts > 1)
            {
                snap = snap with { SourceNote = $"实时查询重试后第 {attempts} 次成功" };
            }
            return snap;
        }

        var appErr = error as CodexAppServerException;
        var requiresLogin = appErr?.Kind == CodexAppServerErrorKind.ChatGPTLoginRequired;
        return QuotaSnapshot.Unavailable() with
        {
            RequiresCodexLogin = requiresLogin,
            SourceName = requiresLogin ? "请先登录 Codex" : "实时查询失败",
            SourceNote = $"实时查询失败（{attempts} 次）：{appErr?.Kind.ToString() ?? error?.GetType().Name} {appErr?.Method}"
        };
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

}
