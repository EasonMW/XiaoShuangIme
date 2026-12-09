using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShuangpinIme.Core.Stats;

public sealed class TypingStatsSnapshot
{
    [JsonPropertyName("totalChars")]
    public long TotalChars { get; set; }

    [JsonPropertyName("totalKeystrokes")]
    public long TotalKeystrokes { get; set; }

    [JsonPropertyName("totalBackspaces")]
    public long TotalBackspaces { get; set; }

    [JsonPropertyName("totalCommits")]
    public long TotalCommits { get; set; }

    [JsonPropertyName("firstChoiceCommits")]
    public long FirstChoiceCommits { get; set; }

    [JsonPropertyName("peakCpm")]
    public int PeakCpm { get; set; }
}

public sealed record TypingScoreSummary(
    int CurrentCpm,
    int PeakCpm,
    double AccuracyPercent,
    double FirstChoicePercent,
    double KeysPerChar,
    int SessionChars,
    long TotalChars,
    long TotalBackspaces,
    int OverallScore,
    string Grade,
    string GradeTitle);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(TypingStatsSnapshot))]
public partial class StatsJsonContext : JsonSerializerContext
{
}

/// <summary>
/// Tracks real-time typing speed (CPM), accuracy, first-choice hit rate, keys-per-char, and computes an S+/S/A/B/C rating.
/// </summary>
public sealed class TypingStatsTracker
{
    private readonly Queue<(long TimestampMs, int Chars)> _recentCommits = new();
    private long _lastActivityMs;
    private long _activeTypingMs;

    private int _sessionChars;
    private int _sessionKeystrokes;
    private int _sessionBackspaces;
    private int _sessionCommits;
    private int _sessionFirstChoice;

    private TypingStatsSnapshot _persisted = new();
    private int _unsavedEvents;

    public void RecordKeystroke()
    {
        long now = Environment.TickCount64;
        AccumulateActiveTime(now);
        _sessionKeystrokes++;
        _persisted.TotalKeystrokes++;
    }

    public void RecordBackspace()
    {
        long now = Environment.TickCount64;
        AccumulateActiveTime(now);
        _sessionBackspaces++;
        _persisted.TotalBackspaces++;
    }

    public void RecordCommit(int charCount, bool isFirstChoice)
    {
        if (charCount <= 0) return;
        long now = Environment.TickCount64;
        AccumulateActiveTime(now);

        _sessionChars += charCount;
        _sessionCommits++;
        if (isFirstChoice) _sessionFirstChoice++;

        _persisted.TotalChars += charCount;
        _persisted.TotalCommits++;
        if (isFirstChoice) _persisted.FirstChoiceCommits++;

        _recentCommits.Enqueue((now, charCount));
        PruneOldCommits(now);

        int cpm = ComputeCurrentCpm(now);
        if (cpm > _persisted.PeakCpm && _sessionChars >= 4)
            _persisted.PeakCpm = cpm;

        _unsavedEvents++;
    }

    public void ResetSession()
    {
        _recentCommits.Clear();
        _lastActivityMs = 0;
        _activeTypingMs = 0;
        _sessionChars = 0;
        _sessionKeystrokes = 0;
        _sessionBackspaces = 0;
        _sessionCommits = 0;
        _sessionFirstChoice = 0;
    }

    public TypingScoreSummary GetSummary()
    {
        long now = Environment.TickCount64;
        PruneOldCommits(now);

        int cpm = ComputeCurrentCpm(now);
        if (cpm > _persisted.PeakCpm && _sessionChars >= 4)
            _persisted.PeakCpm = cpm;

        // Accuracy: penalize backspaces relative to total typing keystrokes
        long ks = _sessionKeystrokes > 0 ? _sessionKeystrokes : _persisted.TotalKeystrokes;
        long bs = _sessionKeystrokes > 0 ? _sessionBackspaces : _persisted.TotalBackspaces;
        double accuracy = ks > 0
            ? Math.Clamp(100.0 * (1.0 - (double)bs / Math.Max(1.0, ks + bs)), 0.0, 100.0)
            : 100.0;

        long commits = _sessionCommits > 0 ? _sessionCommits : _persisted.TotalCommits;
        long firsts = _sessionCommits > 0 ? _sessionFirstChoice : _persisted.FirstChoiceCommits;
        double firstRate = commits > 0 ? Math.Clamp(100.0 * firsts / commits, 0.0, 100.0) : 100.0;

        long chars = _sessionChars > 0 ? _sessionChars : _persisted.TotalChars;
        double kpc = chars > 0 ? Math.Clamp((double)ks / chars, 1.0, 9.9) : 0.0;

        // Weighted 0..100 score: 45% speed (100 CPM = full), 35% accuracy, 20% first-choice rate
        double speedScore = Math.Min(100.0, cpm / 100.0 * 100.0);
        int overall = chars == 0
            ? 0
            : (int)Math.Round(speedScore * 0.45 + accuracy * 0.35 + firstRate * 0.20);

        var (grade, title) = overall switch
        {
            >= 90 => ("S+", "输入宗师"),
            >= 80 => ("S", "双拼大师"),
            >= 68 => ("A", "熟练高手"),
            >= 52 => ("B", "稳步进阶"),
            > 0 => ("C", "初学入门"),
            _ => ("-", "等待打字")
        };

        return new TypingScoreSummary(
            cpm,
            _persisted.PeakCpm,
            Math.Round(accuracy, 1),
            Math.Round(firstRate, 1),
            Math.Round(kpc, 2),
            _sessionChars,
            _persisted.TotalChars,
            _persisted.TotalBackspaces,
            overall,
            grade,
            title);
    }

    private void AccumulateActiveTime(long now)
    {
        if (_lastActivityMs > 0)
        {
            long delta = now - _lastActivityMs;
            if (delta > 0 && delta < 5000)
                _activeTypingMs += delta;
        }
        _lastActivityMs = now;
    }

    private void PruneOldCommits(long now)
    {
        while (_recentCommits.Count > 0 && now - _recentCommits.Peek().TimestampMs > 60_000)
            _recentCommits.Dequeue();
    }

    private int ComputeCurrentCpm(long now)
    {
        if (_recentCommits.Count == 0)
        {
            if (_sessionChars > 0 && _activeTypingMs >= 1000)
                return (int)Math.Round(_sessionChars / (_activeTypingMs / 60000.0));
            return 0;
        }

        int recentChars = 0;
        long oldest = long.MaxValue;
        foreach (var (ts, ch) in _recentCommits)
        {
            recentChars += ch;
            if (ts < oldest) oldest = ts;
        }

        // Use elapsed window (minimum 3 seconds to avoid huge spikes on first word)
        double spanMs = Math.Max(3000.0, Math.Min(60_000.0, now - oldest + 1200.0));
        return (int)Math.Min(300, Math.Round(recentChars / (spanMs / 60000.0)));
    }

    public void Load(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            var snap = JsonSerializer.Deserialize(File.ReadAllText(path), StatsJsonContext.Default.TypingStatsSnapshot);
            if (snap is not null) _persisted = snap;
        }
        catch { }
    }

    public void SaveIfDirty(string path, bool force = false)
    {
        if (!force && _unsavedEvents < 5) return;
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(_persisted, StatsJsonContext.Default.TypingStatsSnapshot));
            _unsavedEvents = 0;
        }
        catch { }
    }
}
