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
    private const long PauseThresholdMs = 5_000;
    private const long SpeedWindowMs = 60_000;
    private readonly Func<long> _getTimestampMs;
    private readonly Queue<(long ActiveMs, int Chars)> _recentCommits = new();
    private long? _lastActivityMs;
    private long _activeTypingMs;
    private int _recentChars;
    private int _currentCpm;

    private int _sessionChars;
    private int _sessionKeystrokes;
    private int _sessionBackspaces;
    private int _sessionCommits;
    private int _sessionFirstChoice;

    private TypingStatsSnapshot _persisted = new();
    private int _unsavedEvents;

    public TypingStatsTracker() : this(() => Environment.TickCount64) { }

    internal TypingStatsTracker(Func<long> getTimestampMs) => _getTimestampMs = getTimestampMs;

    public void RecordKeystroke()
    {
        AccumulateActiveTime();
        _sessionKeystrokes++;
        _persisted.TotalKeystrokes++;
    }

    public void RecordBackspace()
    {
        AccumulateActiveTime();
        _sessionBackspaces++;
        _persisted.TotalBackspaces++;
    }

    public void RecordCommit(int charCount, bool isFirstChoice)
    {
        if (charCount <= 0) return;
        AccumulateActiveTime();

        _sessionChars += charCount;
        _sessionCommits++;
        if (isFirstChoice) _sessionFirstChoice++;

        _persisted.TotalChars += charCount;
        _persisted.TotalCommits++;
        if (isFirstChoice) _persisted.FirstChoiceCommits++;

        _recentCommits.Enqueue((_activeTypingMs, charCount));
        _recentChars += charCount;
        while (_recentCommits.TryPeek(out var oldest) && _activeTypingMs - oldest.ActiveMs > SpeedWindowMs)
            _recentChars -= _recentCommits.Dequeue().Chars;

        long spanMs = Math.Clamp(_activeTypingMs, 3_000, SpeedWindowMs);
        _currentCpm = (int)Math.Min(300, Math.Round(_recentChars * 60_000.0 / spanMs));
        if (_currentCpm > _persisted.PeakCpm && _sessionChars >= 4)
            _persisted.PeakCpm = _currentCpm;

        _unsavedEvents++;
    }

    public void ResetSession()
    {
        _recentCommits.Clear();
        _lastActivityMs = null;
        _activeTypingMs = 0;
        _recentChars = 0;
        _currentCpm = 0;
        _sessionChars = 0;
        _sessionKeystrokes = 0;
        _sessionBackspaces = 0;
        _sessionCommits = 0;
        _sessionFirstChoice = 0;
    }

    public TypingScoreSummary GetSummary()
    {
        long keystrokes = (long)_sessionKeystrokes + _sessionBackspaces;
        double accuracy = keystrokes > 0 ? 100.0 * _sessionKeystrokes / keystrokes : 0.0;
        double firstRate = _sessionCommits > 0 ? 100.0 * _sessionFirstChoice / _sessionCommits : 0.0;
        double kpc = _sessionChars > 0 ? (double)_sessionKeystrokes / _sessionChars : 0.0;

        // Weighted 0..100 score: 45% speed (100 CPM = full), 35% accuracy, 20% first-choice rate
        double speedScore = Math.Min(100, _currentCpm);
        int overall = _sessionChars == 0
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
            _currentCpm,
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

    private void AccumulateActiveTime()
    {
        long now = _getTimestampMs();
        if (_lastActivityMs is long last)
        {
            long delta = now - last;
            if (delta > 0 && delta < PauseThresholdMs)
                _activeTypingMs += delta;
        }
        _lastActivityMs = now;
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
