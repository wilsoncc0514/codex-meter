using System.Text;
using CodexMeter.Core.Models;

namespace CodexMeter.Core.Parsing;

public sealed class SessionQuotaReader
{
    private readonly QuotaLogParser _parser = new();

    public static IReadOnlyList<string> DefaultRoots()
    {
        var codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(codexHome))
        {
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            codexHome = Path.Combine(userProfile, ".codex");
        }
        return
        [
            Path.Combine(codexHome, "sessions"),
            Path.Combine(codexHome, "archived_sessions")
        ];
    }

    public QuotaReading Read(
        IEnumerable<string> roots,
        DateTimeOffset? now = null,
        int maxFiles = 40,
        int maxBytesPerFile = 512 * 1024)
    {
        var checkTime = now ?? DateTimeOffset.UtcNow;
        var existingRoots = roots.Where(Directory.Exists).ToList();
        if (existingRoots.Count == 0)
        {
            return new QuotaReading([], null, checkTime, QuotaDiagnostic.NoSessionDirectories, 0);
        }

        var files = existingRoots
            .SelectMany(RecentJsonlFiles)
            .OrderBy(f => f.IsSubagent)
            .ThenByDescending(f => f.ModifiedUtc)
            .Take(maxFiles)
            .ToList();

        if (files.Count == 0)
        {
            return new QuotaReading([], null, checkTime, QuotaDiagnostic.NoSessionFiles, 0);
        }

        var lines = new List<string>();
        foreach (var file in files)
        {
            var tail = ReadTail(file.Path, maxBytesPerFile);
            if (tail is null) continue;
            lines.AddRange(tail.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        }

        return _parser.Parse(lines, checkTime);
    }

    private static IEnumerable<(string Path, DateTime ModifiedUtc, bool IsSubagent)> RecentJsonlFiles(string root)
    {
        IEnumerable<string> enumerated;
        try
        {
            enumerated = Directory.EnumerateFiles(root, "*.jsonl", SearchOption.AllDirectories);
        }
        catch
        {
            yield break;
        }

        foreach (var path in enumerated)
        {
            DateTime modified;
            try
            {
                modified = File.GetLastWriteTimeUtc(path);
            }
            catch
            {
                continue;
            }
            var parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var isSubagent = parts.Contains("subagents", StringComparer.OrdinalIgnoreCase);
            yield return (path, modified, isSubagent);
        }
    }

    private static string? ReadTail(string path, int maxBytes)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var offset = fs.Length > maxBytes ? fs.Length - maxBytes : 0;
            fs.Seek(offset, SeekOrigin.Begin);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch
        {
            return null;
        }
    }
}
