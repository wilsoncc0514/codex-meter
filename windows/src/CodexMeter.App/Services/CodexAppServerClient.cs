using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CodexMeter.Core.Models;
using CodexMeter.Core.Parsing;

namespace CodexMeter.App.Services;

public enum CodexAppServerErrorKind
{
    ExecutableNotFound,
    LaunchFailed,
    RequestTimedOut,
    ConnectionClosed,
    ChatGPTLoginRequired,
    ServerError,
    UnexpectedResponse
}

public sealed class CodexAppServerException : Exception
{
    public CodexAppServerErrorKind Kind { get; }
    public string? Method { get; }
    public TimeSpan? TimeoutDuration { get; }
    public int? ErrorCode { get; }
    public string? CurrentAccountType { get; }

    public CodexAppServerException(
        CodexAppServerErrorKind kind,
        string message,
        string? method = null,
        TimeSpan? timeoutDuration = null,
        int? errorCode = null,
        string? currentAccountType = null) : base(message)
    {
        Kind = kind;
        Method = method;
        TimeoutDuration = timeoutDuration;
        ErrorCode = errorCode;
        CurrentAccountType = currentAccountType;
    }

    public bool IsTransient => Kind switch
    {
        CodexAppServerErrorKind.RequestTimedOut or CodexAppServerErrorKind.ConnectionClosed => true,
        CodexAppServerErrorKind.ServerError =>
            Message.Contains("fetch", StringComparison.OrdinalIgnoreCase) ||
            Message.Contains("network", StringComparison.OrdinalIgnoreCase) ||
            Message.Contains("timed out", StringComparison.OrdinalIgnoreCase) ||
            Message.Contains("connection", StringComparison.OrdinalIgnoreCase),
        _ => false
    };
}

public static class CodexWindowsExecutableLocator
{
    public static string FailureDetails =>
        "未在桌面端、应用包、用户安装目录或 PATH 中找到 CLI";

    private static string? _packageCli;

    private static string? ResolvePackageCli()
    {
        if (File.Exists(_packageCli)) return _packageCli;
        try
        {
            using var ps = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments = "-NoProfile -NonInteractive -Command \"(Get-AppxPackage OpenAI.Codex | Select-Object -First 1).InstallLocation\"",
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
            });
            if (ps == null) return null;
            if (!ps.WaitForExit(6000)) { ps.Kill(); return null; }
            var root = ps.StandardOutput.ReadToEnd().Trim();
            if (Path.IsPathFullyQualified(root))
                _packageCli = Path.Combine(root, @"app\resources\codex.exe");
        }
        catch (Exception ex) { MeterLog.Write($"包定位失败: {ex.GetType().Name}"); }
        return File.Exists(_packageCli) ? _packageCli : null;
    }

    public static string? Resolve()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        var candidateDirs = new List<string>
        {
            Path.Combine(localAppData, "Programs", "Codex"),
            Path.Combine(localAppData, "Programs", "OpenAI Codex"),
            Path.Combine(localAppData, "Codex"),
            Path.Combine(programFiles, "Codex"),
            Path.Combine(programFiles, "OpenAI", "Codex"),
            Path.Combine(programFiles, "OpenAI Codex"),
            Path.Combine(programFiles, "ChatGPT"),
            Path.Combine(programFilesX86, "Codex")
        };

        if (ResolvePackageCli() is { } cli) return cli;
        var bin = Path.Combine(localAppData, @"OpenAI\Codex\bin");
        candidateDirs.Add(bin);
        try
        {
            if (Directory.Exists(bin))
                candidateDirs.AddRange(Directory.GetDirectories(bin).OrderByDescending(Directory.GetLastWriteTimeUtc));
        }
        catch (Exception ex) { MeterLog.Write($"目录定位失败: {ex.GetType().Name}"); }
        candidateDirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Where(Path.IsPathFullyQualified));

        // Check Microsoft Store MSIX package folders under ProgramFiles\WindowsApps\OpenAI.Codex_*
        var windowsApps = Path.Combine(programFiles, "WindowsApps");
        if (Directory.Exists(windowsApps))
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(windowsApps, "OpenAI.Codex_*")
                    .Concat(Directory.EnumerateDirectories(windowsApps, "OpenAI.ChatGPTDesktop_*"))
                    .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    candidateDirs.Add(dir);
                    candidateDirs.Add(Path.Combine(dir, "app"));
                }
            }
            catch
            {
                // WindowsApps listing may be restricted by ACL; continue checking explicit paths.
            }
        }

        var relativeExecutables = new[]
        {
            Path.Combine("resources", "codex-cli", "bin", "codex.exe"),
            Path.Combine("resources", "codex.exe"),
            Path.Combine("resources", "codex", "codex.exe"),
            "codex.exe"
        };

        foreach (var root in candidateDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var rel in relativeExecutables)
            {
                var full = Path.Combine(root, rel);
                if (File.Exists(full))
                {
                    return full;
                }
            }
        }

        // Also check Windows Store execution alias only if official OpenAI package exists in LocalAppData\Packages
        var packagesDir = Path.Combine(localAppData, "Packages");
        if (Directory.Exists(packagesDir))
        {
            try
            {
                var hasOfficialPackage = Directory.EnumerateDirectories(packagesDir, "OpenAI.Codex_*").Any()
                    || Directory.EnumerateDirectories(packagesDir, "OpenAI.ChatGPTDesktop_*").Any();
                if (hasOfficialPackage)
                {
                    var alias = Path.Combine(localAppData, "Microsoft", "WindowsApps", "codex.exe");
                    if (File.Exists(alias)) return alias;
                }
            }
            catch
            {
                // Ignore ACL errors.
            }
        }

        return null;
    }

    public static string? ResolveDesktopAppLaunchTarget()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var candidates = new[]
        {
            Path.Combine(localAppData, "Programs", "Codex", "Codex.exe"),
            Path.Combine(programFiles, "Codex", "Codex.exe"),
            Path.Combine(programFiles, "OpenAI", "Codex", "Codex.exe"),
            Path.Combine(programFiles, "ChatGPT", "ChatGPT.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static string DiagnosticExecutablePath() =>
        Resolve() ?? $"not found ({FailureDetails})";
}

public sealed class CodexAppServerClient
{
    public QuotaReading ReadRateLimits(TimeSpan timeout)
    {
        var executable = CodexWindowsExecutableLocator.Resolve()
            ?? throw new CodexAppServerException(
                CodexAppServerErrorKind.ExecutableNotFound,
                $"未找到 Codex 桌面端内置 CLI：{CodexWindowsExecutableLocator.FailureDetails}");

        using var session = new AppServerSession(executable);
        session.Start();

        session.Request(1, "initialize", new
        {
            clientInfo = new { name = "codex_meter", title = "Codex 额度", version = "0.4.6" },
            capabilities = new { }
        }, timeout);

        session.Notify("initialized", new { });

        var accountResult = session.Request(2, "account/read", new { refreshToken = false }, timeout);
        if (!accountResult.TryGetProperty("account", out var accountEl) || accountEl.ValueKind != JsonValueKind.Object)
        {
            throw new CodexAppServerException(CodexAppServerErrorKind.ChatGPTLoginRequired, "Codex 尚未登录");
        }

        var accountType = AppServerQuotaParser.GetString(accountEl, "type");
        if (!string.Equals(accountType, "chatgpt", StringComparison.Ordinal))
        {
            var desc = accountType is null ? "Codex 尚未登录" : $"当前账户模式为 {accountType}，需要 Codex 登录";
            throw new CodexAppServerException(
                CodexAppServerErrorKind.ChatGPTLoginRequired,
                desc,
                currentAccountType: accountType);
        }

        var result = session.Request(3, "account/rateLimits/read", null, timeout);
        var reading = AppServerQuotaParser.Parse(result)
            ?? throw new CodexAppServerException(
                CodexAppServerErrorKind.UnexpectedResponse,
                "Codex App Server 返回了无法识别的数据");

        var email = AppServerQuotaParser.GetString(accountEl, "email")?.Trim().ToLowerInvariant();
        var plan = AppServerQuotaParser.GetString(accountEl, "planType") ?? "";
        string? identity = null;
        if (!string.IsNullOrEmpty(email))
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{email}|{plan}"));
            identity = Convert.ToHexString(hash).ToLowerInvariant();
        }

        return reading with { AccountIdentity = identity };
    }

    private sealed class AppServerSession : IDisposable
    {
        private readonly string _executable;
        private readonly Process _process = new();
        private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
        private readonly StringBuilder _stderr = new();
        private readonly object _writeLock = new();
        private readonly object _stderrLock = new();
        private volatile bool _closed;

        public AppServerSession(string executable) => _executable = executable;

        public void Start()
        {
            _process.StartInfo = new ProcessStartInfo
            {
                FileName = _executable,
                Arguments = "app-server",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            _process.EnableRaisingEvents = true;
            _process.Exited += (_, _) => MarkClosed();

            try
            {
                if (!_process.Start())
                {
                    throw new CodexAppServerException(CodexAppServerErrorKind.LaunchFailed, "无法启动 Codex CLI");
                }
            }
            catch (CodexAppServerException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CodexAppServerException(CodexAppServerErrorKind.LaunchFailed, $"无法启动 Codex CLI：{ex.Message}");
            }

            _ = Task.Run(ReadStdoutLoop);
            _ = Task.Run(ReadStderrLoop);
        }

        public void Notify(string method, object paramsObj) =>
            WriteLine(new { method, @params = paramsObj });

        public JsonElement Request(int id, string method, object? paramsObj, TimeSpan timeout)
        {
            var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;

            if (paramsObj is not null)
                WriteLine(new { id, method, @params = paramsObj });
            else
                WriteLine(new { id, method });

            try
            {
                return tcs.Task.WaitAsync(timeout).GetAwaiter().GetResult();
            }
            catch (TimeoutException)
            {
                _pending.TryRemove(id, out _);
                throw new CodexAppServerException(
                    CodexAppServerErrorKind.RequestTimedOut,
                    $"Codex App Server 在 {method} 阶段等待超过 {(int)timeout.TotalSeconds} 秒",
                    method: method,
                    timeoutDuration: timeout);
            }

        }

        private void WriteLine(object payload)
        {
            var json = JsonSerializer.Serialize(payload);
            lock (_writeLock)
            {
                _process.StandardInput.WriteLine(json);
                _process.StandardInput.Flush();
            }
        }

        private async Task ReadStdoutLoop()
        {
            try
            {
                while (await _process.StandardOutput.ReadLineAsync() is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var root = doc.RootElement;
                        if (root.ValueKind != JsonValueKind.Object ||
                            !root.TryGetProperty("id", out var idProp) ||
                            !idProp.TryGetInt32(out var id))
                        {
                            continue;
                        }

                        if (!_pending.TryRemove(id, out var tcs)) continue;

                        if (root.TryGetProperty("error", out var errorEl) && errorEl.ValueKind == JsonValueKind.Object)
                        {
                            var code = AppServerQuotaParser.GetInt(errorEl, "code") ?? -1;
                            var msg = AppServerQuotaParser.GetString(errorEl, "message") ?? "unknown error";
                            tcs.TrySetException(new CodexAppServerException(
                                CodexAppServerErrorKind.ServerError,
                                $"Codex App Server 错误 {code}：{msg}",
                                errorCode: code));
                        }
                        else if (root.TryGetProperty("result", out var resultEl) && resultEl.ValueKind == JsonValueKind.Object)
                        {
                            tcs.TrySetResult(resultEl.Clone());
                        }
                        else
                        {
                            tcs.TrySetException(new CodexAppServerException(
                                CodexAppServerErrorKind.UnexpectedResponse,
                                "Codex App Server 返回了无法识别的数据"));
                        }
                    }
                    catch
                    {
                        // Ignore malformed non-JSON lines.
                    }
                }
            }
            catch
            {
                // Stream closed.
            }
            finally
            {
                MarkClosed();
            }
        }

        private async Task ReadStderrLoop()
        {
            try
            {
                var buffer = new char[1024];
                while (true)
                {
                    var read = await _process.StandardError.ReadAsync(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    lock (_stderrLock)
                    {
                        if (_stderr.Length < 4096)
                        {
                            _stderr.Append(buffer, 0, Math.Min(read, 4096 - _stderr.Length));
                        }
                    }
                }
            }
            catch
            {
                // Ignore.
            }
        }

        private void MarkClosed()
        {
            if (_closed) return;
            _closed = true;
            string? err;
            lock (_stderrLock)
            {
                err = _stderr.ToString().Trim();
            }
            var msg = string.IsNullOrEmpty(err)
                ? "Codex App Server 连接已关闭"
                : $"Codex App Server 连接已关闭：{err[..Math.Min(err.Length, 400)]}";

            foreach (var kv in _pending)
            {
                if (_pending.TryRemove(kv.Key, out var tcs))
                {
                    tcs.TrySetException(new CodexAppServerException(CodexAppServerErrorKind.ConnectionClosed, msg));
                }
            }
        }

        public void Dispose()
        {
            try { _process.StandardInput.Close(); } catch { }
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                    _process.WaitForExit(1000);
                }
            }
            catch { }
            _process.Dispose();
        }
    }
}
