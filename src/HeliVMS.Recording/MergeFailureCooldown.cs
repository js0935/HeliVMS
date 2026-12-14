using System.Globalization;
using System.Text;
using HeliVMS.Storage;

namespace HeliVMS.Recording;

/// <summary>
/// 記住「這個小時試過、而且內容合併不了」，在 <see cref="HourlyMergePolicy.FailureCooldownHours"/>
/// 之內不再重試。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼要跨執行期保存：合併是每小時一輪的背景工作，而註定失敗的小時每一輪都會重跑一次
/// remux＋N 次 ffprobe（實測 2026-12-15：67 個小時、853 次 <c>DurationMismatch</c>）。
/// 那不只是 CPU：每次都在錄影碟上寫幾十 MB 的 <c>.tmp</c> 再刪掉，和錄影搶同一顆碟。
/// 只存在記憶體裡的話，程式每晚重啟一次就等於每天重來一輪。
/// </para>
/// <para>
/// 存的是機器狀態，不是人做的設定，所以寫入走 <see cref="SettingsRepository.SetWithoutAudit"/>：
/// 用 <c>Set</c> 會讓每個壞小時在稽核留下一筆「有人改了設定」，把真正的人為變更淹掉
/// （這是 <c>decode.hwaccel</c> 368 筆假稽核的同一課）。
/// </para>
/// <para>
/// 只有 <see cref="MergeFailureReason.DurationMismatch"/> 會進冷卻：那個判決代表
/// 「輸出比輸入內容少」，來源檔的位元流真的壞了，重試不會好；其餘原因
/// （ffmpeg 不在 PATH、檔案被鎖、探測失敗）是環境問題，下一輪就該再試。
/// </para>
/// </remarks>
public sealed class MergeFailureCooldown
{
    /// <summary>設定鍵：值是一行一小時的 <c>unix秒\t資料夾</c>。</summary>
    public const string SettingKey = "recording.hourly_merge.retry_after";

    /// <summary>保留的最大筆數：超過就丟最舊的，避免這個設定值無限長大。</summary>
    public const int MaxEntries = 400;

    private readonly SettingsRepository _settings;
    private readonly TimeSpan _cooldown;
    private Dictionary<string, DateTime>? _entries;

    public MergeFailureCooldown(SettingsRepository settings, TimeSpan? cooldown = null)
    {
        _settings = settings;
        _cooldown = cooldown ?? TimeSpan.FromHours(HourlyMergePolicy.FailureCooldownHours);
    }

    /// <summary>這個資料夾（＝那一小時）是否還在冷卻中。</summary>
    public bool IsBlocked(string folder, DateTime nowUtc)
    {
        EnsureLoaded();
        return _entries!.TryGetValue(folder, out var retryAt) && retryAt > nowUtc;
    }

    /// <summary>記下一次內容合併失敗：再試的時間＝now＋冷卻。</summary>
    public void RecordFailure(string folder, DateTime nowUtc)
    {
        EnsureLoaded();
        _entries![folder] = nowUtc.Add(_cooldown);

        // 清掉已經過期的，再壓到上限：壞小時不會自己變好，但保留策略刪掉壞檔之後
        // 那個資料夾的段就不見了，舊記錄留著只會讓值愈長愈大。
        foreach (var key in _entries.Where(kv => kv.Value <= nowUtc).Select(kv => kv.Key).ToList())
        {
            _entries.Remove(key);
        }

        if (_entries.Count > MaxEntries)
        {
            foreach (var key in _entries.OrderBy(kv => kv.Value).Take(_entries.Count - MaxEntries)
                         .Select(kv => kv.Key).ToList())
            {
                _entries.Remove(key);
            }
        }

        Persist();
    }

    /// <summary>合併成功或小時已不存在時清掉記錄。</summary>
    public void Clear(string folder)
    {
        EnsureLoaded();
        if (_entries!.Remove(folder))
        {
            Persist();
        }
    }

    private void EnsureLoaded()
    {
        if (_entries is not null)
        {
            return;
        }

        _entries = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        var raw = _settings.Get(SettingKey);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        foreach (var line in raw.Split('\n'))
        {
            var tab = line.IndexOf('\t');
            if (tab <= 0)
            {
                continue;
            }

            if (long.TryParse(
                    line.AsSpan(0, tab),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var unix))
            {
                _entries[line[(tab + 1)..]] = DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
            }
        }
    }

    private void Persist()
    {
        var builder = new StringBuilder();
        foreach (var (folder, retryAt) in _entries!.OrderBy(kv => kv.Value))
        {
            if (builder.Length > 0)
            {
                builder.Append('\n');
            }

            builder.Append(retryAt.ToUnixTimeSecondsUtc())
                .Append('\t')
                .Append(folder);
        }

        _settings.SetWithoutAudit(SettingKey, builder.ToString());
    }
}

file static class UnixTimeExtensions
{
    public static long ToUnixTimeSecondsUtc(this DateTime value)
        => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)).ToUnixTimeSeconds();
}
