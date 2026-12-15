using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 錄影區段索引（§4 segments 表；§15.6 區段記錄與存取）。
/// 時間戳一律 ISO8601 UTC（TEXT），狀態以文字暫存 tmp／final／corrupt。
/// </summary>
public sealed class SegmentRepository
{
    private readonly SqliteStore _store;
    private readonly SegmentShardRegistry? _registry;

    public SegmentRepository(SqliteStore store)
    {
        _store = store;
        try { _registry = new SegmentShardRegistry(store); } catch { _registry = null; }
    }

    public SegmentRepository(SqliteStore store, SegmentShardRegistry registry)
    {
        _store = store;
        _registry = registry;
    }

    /// <summary>開啟一個錄影區段（暫存檔，status=tmp），回傳區段 ID。</summary>
    public long BeginSegment(int channelId, string stream, string filePath, DateTime startUtc)
    {
        return _store.Query(
            """
            INSERT INTO segments (channel_id, stream, start_time, file_path, status)
            VALUES ($c, $s, $st, $p, 'tmp');
            SELECT last_insert_rowid();
            """,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", channelId);
                cmd.Parameters.AddWithValue("$s", stream);
                cmd.Parameters.AddWithValue("$st", SqliteStore.Iso(startUtc));
                cmd.Parameters.AddWithValue("$p", filePath);
            });
    }

    /// <summary>
    /// 把一個還在錄的區段起點移到「第一張影格到達」的時刻。
    /// </summary>
    /// <param name="id">區段 ID。</param>
    /// <param name="firstFrameUtc">錄影端觀察到第一張影格被寫進容器的時刻。</param>
    /// <remarks>
    /// <para>
    /// <see cref="BeginSegment"/> 寫的是 ffmpeg 的<b>啟動</b>時刻（連 RTSP 之前），而檔案的
    /// 第一格要等工作階段建立後才到：實測健康相機 0.6–0.9 秒、慢相機 2–14 秒。這段偏移
    /// 會原封不動地傳給時間軸、事件跳轉與多路同步——每一格都宣稱比內容早幾秒。
    /// 檔案本身沒有 wall clock（PTS 從 0 起、沒有 <c>creation_time</c>），所以只能在錄的
    /// 時候記下來。
    /// </para>
    /// <para>
    /// 只改 <c>tmp</c> 列：<c>final</c> 的結束時刻已經用「起點＋段長」寫死，事後搬動起點
    /// 會讓 <c>end_time</c> 與 <c>duration_sec</c> 互相矛盾（時間軸畫到 45 秒、點下去卻
    /// 回報沒有錄影）。<c>corrupt</c> 同理，而且它已經沒有可回放的內容。
    /// </para>
    /// </remarks>
    public void AnchorStart(long id, DateTime firstFrameUtc)
    {
        _store.Execute(
            """
            UPDATE segments SET start_time = $st
            WHERE id = $id AND status = 'tmp';
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$st", SqliteStore.Iso(firstFrameUtc));
                cmd.Parameters.AddWithValue("$id", id);
            });
    }

    /// <summary>
    /// 完成錄影區段（status=final，含 SHA-256 與時長）。
    /// </summary>
    /// <remarks>
    /// 條件是 <c>tmp</c> <b>或</b> <c>corrupt</c>：corrupt 也代表「這段還沒收尾」。收尾是
    /// 「改名 → 算雜湊 → 寫索引」三步，中間失敗會留下「正式檔在磁碟上、索引記成 corrupt」，
    /// 啟動時的暫存救援就是要把它補完（見 <c>TemporarySegmentRecovery</c>）。只認 tmp 的話，
    /// 救援會算出正確的大小與 SHA-256 卻一行都寫不進去，那段影片照樣看不到。
    /// </remarks>
    public void CompleteSegment(long id, DateTime endUtc, long sizeBytes, double durationSec, string sha256)
    {
        _store.Execute(
            """
            UPDATE segments
            SET end_time = $e, size_bytes = $s, duration_sec = $d, sha256 = $h, status = 'final',
                failure_reason = NULL
            WHERE id = $id AND status IN ('tmp', 'corrupt');
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$e", SqliteStore.Iso(endUtc));
                cmd.Parameters.AddWithValue("$s", sizeBytes);
                cmd.Parameters.AddWithValue("$d", durationSec);
                cmd.Parameters.AddWithValue("$h", sha256);
                cmd.Parameters.AddWithValue("$id", id);
            });
    }

    /// <summary>
    /// 標記區段異常（status=corrupt），並留下「為什麼失敗」的一行原因。
    /// </summary>
    /// <param name="id">區段 ID。</param>
    /// <param name="reason">
    /// 失敗原因（例外訊息、ffmpeg stderr 節錄……）。寫入前會遮掉帳密、壓成單行並截斷
    /// （見 <see cref="NormalizeFailureReason"/>）；傳 null／空字串表示「這次呼叫沒有新的診斷」，
    /// 既有原因會保留——後到的泛型標記不得抹掉先到的具體原因。
    /// </param>
    /// <remarks>
    /// 索引裡的 corrupt 列過去只有狀態沒有原因：現場 ch107 一百多列 corrupt，時間軸上的洞
    /// 說不出是「攝影機拒絕連線」還是「磁碟寫入失敗」，操作員只能拿 audit_log 的
    /// <c>recording.stalled</c> 對時間。原因就留在列上，回放清單與工具提示才有得說。
    /// </remarks>
    public void MarkCorrupt(long id, string? reason = null)
    {
        var normalized = NormalizeFailureReason(reason);
        _store.Execute(
            """
            UPDATE segments
            SET status = 'corrupt',
                failure_reason = COALESCE($r, failure_reason)
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$r", (object?)normalized ?? DBNull.Value);
            });
    }

    /// <summary>失敗原因寫進索引前的上限（字元）。時間軸工具提示一行能讀完的量。</summary>
    public const int FailureReasonMaxLength = 200;

    /// <summary>
    /// 把任意失敗文字整理成適合放進索引的單行原因：遮帳密 → 壓平換行 → 截斷。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 順序不可對調：必須<b>先遮蔽再截斷</b>。拿遮蔽前的長度去切遮蔽後的字串，會因為遮蔽
    /// 讓字串變短而把使用者資訊切進前 200 字裡（<c>RecordingScheduler.OnRecordingStalled</c>
    /// 的稽核欄就是先踩過這個坑）。
    /// </para>
    /// <para>
    /// 來源常是 <c>ex.ToString()</c> 與 ffmpeg stderr：前者可能內嵌含帳密的命令列，後者一定
    /// 回顯 <c>rtsp://user:pass@host</c>。換行壓平是因為例外與 stderr 都是多行，而這個值
    /// 會被放進單行的提示列與工具提示。
    /// </para>
    /// </remarks>
    public static string? NormalizeFailureReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        // 先遮蔽再壓平：帳密藏在「rtsp://user:pass@host」裡，必須在截斷前移除。
        var redacted = RtspUri.RedactText(reason);
        var flat = string.Join(' ', redacted.Split(
            new[] { '\r', '\n' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        flat = flat.Trim();
        if (flat.Length == 0)
        {
            return null;
        }

        return flat.Length <= FailureReasonMaxLength
            ? flat
            : flat[..FailureReasonMaxLength];
    }

    /// <summary>
    /// 標記區段的檔案已不存在（status=missing）。
    ///
    /// <para>
    /// 只動 <c>final</c> 的列：<c>tmp</c> 是正在寫入的段（磁碟缺席時本來就寫不進去，標它等於
    /// 把正在錄的段弄丟），<c>corrupt</c>／<c>missing</c> 不該被重複改寫，而 <c>retired</c>
    /// 是保留清理已經處理過的段——把它改成 missing 會讓清理紀錄失真。
    /// </para>
    /// <para>
    /// 標記而不刪列：列本身只有幾十位元組，留著才能回答「這天原本有錄影、只是檔案不在了」，
    /// 而用量統計與汰除候選都以 <c>status='final'</c> 為準，會自動把它排除。
    /// </para>
    /// </summary>
    public void MarkMissing(long id)
    {
        _store.Execute(
            "UPDATE segments SET status = 'missing' WHERE id = $id AND status = 'final';",
            cmd => cmd.Parameters.AddWithValue("$id", id));
    }

    /// <summary>
    /// 把一筆「檔案確定不在」的未收尾段（<c>tmp</c>）收斂成 <c>missing</c>。
    ///
    /// <para>
    /// 刻意不是 <see cref="MarkCorrupt"/>：corrupt 說的是「檔案在、但壞了」，而這裡的檔案
    /// 根本不在，兩者對操作員是完全不同的兩件事。選 missing 還有一個實際好處——
    /// <see cref="AdoptOrReviveFinal"/> 會把檔案重新出現的 missing 列復活，磁碟拔掉再插回來、
    /// 或救援跑在檔案複製完成之前，都還有第二次機會；標成 corrupt 就再也回不來了。
    /// </para>
    /// <para>
    /// 只動 <c>tmp</c>：final 由對帳負責、corrupt 是歷史失敗紀錄，不該被這裡覆寫。
    /// </para>
    /// </summary>
    public void MarkMissingTemporary(long id)
    {
        _store.Execute(
            "UPDATE segments SET status = 'missing' WHERE id = $id AND status = 'tmp';",
            cmd => cmd.Parameters.AddWithValue("$id", id));
    }

    /// <summary>
    /// 把某個資料夾底下所有 final 段一次標成 missing（同 <see cref="MarkMissing"/> 的理由只動 final）。
    ///
    /// <para>
    /// 供索引對帳用：整天的資料夾被刪掉時，逐檔 stat 只是白花 I/O（資料夾本身不存在，
    /// 一次判定就能涵蓋整天的段），而這是使用者手動清理磁碟後最常見的形狀。
    /// </para>
    /// <para>
    /// <paramref name="folderPrefix"/> 必須帶結尾分隔符號，比對用 <c>substr</c> 精確相等而非
    /// <c>LIKE</c>：路徑裡有 <c>_</c>（頻道資料夾名稱、使用者自選根目錄）時，LIKE 會把它當萬用字元，
    /// 一次就會誤標到同前綴的其他資料夾。
    /// </para>
    /// </summary>
    public void MarkMissingInFolder(string folderPrefix)
    {
        _store.Execute(
            """
            UPDATE segments SET status = 'missing'
            WHERE status = 'final' AND substr(file_path, 1, length($p)) = $p;
            """,
            cmd => cmd.Parameters.AddWithValue("$p", folderPrefix));
    }

    /// <summary>
    /// 某個資料夾底下目前仍是 final 的段數；供對帳在整批標記前先量出規模（統計回報用）。
    ///
    /// <para>
    /// 前綴比對口徑與 <see cref="MarkMissingInFolder"/> 完全相同（<c>substr</c> 精確相等而非
    /// <c>LIKE</c>），兩者若不同就會回報一個沒人看得懂的數字。
    /// </para>
    /// </summary>
    public long CountFinalInFolder(string folderPrefix)
    {
        return _store.Query(
            """
            SELECT COUNT(*) FROM segments
            WHERE status = 'final' AND substr(file_path, 1, length($p)) = $p;
            """,
            static r => r.Read() ? r.GetInt64(0) : 0L,
            cmd => cmd.Parameters.AddWithValue("$p", folderPrefix));
    }

    /// <summary>
    /// final 段依所在資料夾分組（資料夾、段數），供索引對帳以資料夾層級一次判定整天。
    ///
    /// <para>
    /// 資料夾由檔案路徑中檔名標記（<see cref="SegmentFileMarker"/>）之前的部分取出；取不出來的
    /// （舊版命名、人工搬動過的路徑）以空字串歸為一組，交由呼叫端逐檔檢查——讓它們靜靜消失會變成
    /// 「換了命名規則之後對帳就無聲失效」。回傳的成本只與「天數 × 頻道數」有關，所以整段歷史都能
    /// 在一輪內涵蓋，不必逐檔 stat。
    /// </para>
    /// </summary>
    public IReadOnlyList<(string Folder, long Count)> ListFinalFolders()
    {
        return _store.Query(
            """
            SELECT CASE WHEN instr(file_path, $marker) > 1
                        THEN rtrim(substr(file_path, 1, instr(file_path, $marker) - 1), '/\')
                        ELSE '' END AS folder,
                   COUNT(*)
            FROM segments
            WHERE status = 'final'
            GROUP BY folder;
            """,
            static r =>
            {
                var list = new List<(string, long)>();
                while (r.Read())
                {
                    list.Add((r.GetString(0), r.GetInt64(1)));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$marker", SegmentFileMarker));
    }

    /// <summary>
    /// 與 <paramref name="fromUtc"/>..<paramref name="toUtc"/> 重疊的 final 段所在資料夾（去重）。
    ///
    /// <para>
    /// 供回放日曆在標記粗體之前就地對帳：月份格位對應的 42 個窗口先收斂成一個時間範圍問出
    /// 涉及的資料夾（數量 = 頻道 × 該月有錄影的天數），呼叫端每資料夾一次
    /// <c>Directory.Exists</c> 就能把「整資料夾被刪掉」的那天從粗體清掉，成本與逐格查詢同一等級。
    /// 資料夾取出規則與 <see cref="ListFinalFolders"/> 完全相同。
    /// </para>
    /// </summary>
    public IReadOnlyList<string> ListFinalFoldersInRange(
        int channelId,
        string stream,
        DateTime fromUtc,
        DateTime toUtc)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(SqliteStore store)
        {
            try
            {
                var list = store.Query(
                    """
                    SELECT DISTINCT CASE WHEN instr(file_path, $marker) > 1
                                         THEN rtrim(substr(file_path, 1, instr(file_path, $marker) - 1), '/\')
                                         ELSE '' END AS folder
                    FROM segments
                    WHERE channel_id = $c AND stream = $s AND status = 'final'
                      AND start_time < $to
                      AND ((end_time IS NOT NULL AND end_time > $from)
                        OR (end_time IS NULL AND start_time >= $from));
                    """,
                    static r =>
                    {
                        var l = new List<string>();
                        while (r.Read()) l.Add(r.GetString(0));
                        return l;
                    },
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("$c", channelId);
                        cmd.Parameters.AddWithValue("$s", stream);
                        cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(fromUtc));
                        cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(toUtc));
                        cmd.Parameters.AddWithValue("$marker", SegmentFileMarker);
                    });
                foreach (var f in list) set.Add(f);
            }
            catch { }
        }

        Add(_store);

        if (_registry != null)
        {
            try
            {
                var from = fromUtc.Kind == DateTimeKind.Utc ? fromUtc : fromUtc.ToUniversalTime();
                var to = toUtc.Kind == DateTimeKind.Utc ? toUtc : toUtc.ToUniversalTime();
                var cursor = new DateTime(from.Year, from.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                var endMonth = new DateTime(to.Year, to.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                while (cursor <= endMonth)
                {
                    var shardPath = _registry.GetShardPath(cursor.Year, cursor.Month);
                    if (File.Exists(shardPath))
                    {
                        try { using var shard = _registry.OpenShard(shardPath); Add(shard); } catch { }
                    }
                    cursor = cursor.AddMonths(1);
                    var md = (cursor.Year - from.Year) * 12 + (cursor.Month - from.Month);
                    if (md > 60) break;
                }
            }
            catch { }
        }

        return set.ToList();
    }

    /// <summary>最新的 <paramref name="take"/> 個 final 段（由新到舊），供索引對帳逐檔檢查近期資料。</summary>
    public IReadOnlyList<SegmentRecord> ListFinalNewest(int take)
    {
        return _store.Query(
            $"""
            SELECT id, channel_id, stream, start_time, end_time, file_path,
                   size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
            FROM segments
            WHERE status = 'final'
            ORDER BY id DESC
            LIMIT {Math.Max(1, take)};
            """,
            ReadRecords);
    }

    /// <summary>
    /// 路徑取不出資料夾（<see cref="ListFinalFolders"/> 的空字串組）的 final 段，最多
    /// <paramref name="take"/> 筆，供索引對帳逐檔檢查。
    /// </summary>
    public IReadOnlyList<SegmentRecord> ListFinalWithoutFolderMarker(int take)
    {
        return _store.Query(
            $"""
            SELECT id, channel_id, stream, start_time, end_time, file_path,
                   size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
            FROM segments
            WHERE status = 'final' AND instr(file_path, $marker) <= 1
            ORDER BY id
            LIMIT {Math.Max(1, take)};
            """,
            ReadRecords,
            cmd => cmd.Parameters.AddWithValue("$marker", SegmentFileMarker));
    }

    /// <summary>段檔名的固定字首；資料夾判定與 <c>SegmentRecorder</c> 的命名共用這一個事實來源。</summary>
    public const string SegmentFileMarker = "seg-";

    /// <summary>
    /// 小時合併檔的字首（<c>HourlySegmentMerger</c>）：
    /// 時間編碼與 <see cref="SegmentFileMarker"/> 相同，但字首不同——同一小時資料夾裡
    /// 才不會和「真的從整點開始的段」撞名。
    /// </summary>
    public const string MergedFileMarker = "merged-";

    /// <summary>
    /// 取出尚未做完整性檢查的 final 區段（由舊至新，最多 <paramref name="take"/> 筆）。
    ///
    /// <para>
    /// 供錄影完整性自我檢查（§11.1 寫盤保護、§15.7）分頁取樣。以 <c>checked_at_utc IS NULL</c>
    /// 過濾、由部分索引 <c>idx_seg_unchecked</c> 支撐，檢查過的不再取出，逐圈前進直到全部查過。
    /// 只回傳輕量欄位（編號、頻道、路徑），不載入整列——抽查一次只看少數段，但呼叫端不該為此背整張表的欄位。
    /// </para>
    /// </summary>
    public IReadOnlyList<(long Id, int ChannelId, string FilePath)> ListFinalUnchecked(int take)
    {
        return _store.Query(
            $"""
            SELECT id, channel_id, file_path
            FROM segments
            WHERE status = 'final' AND checked_at_utc IS NULL
            ORDER BY start_time
            LIMIT {Math.Max(1, take)};
            """,
            static r =>
            {
                var list = new List<(long, int, string)>();
                while (r.Read())
                {
                    list.Add((r.GetInt64(0), r.GetInt32(1), r.GetString(2)));
                }

                return list;
            });
    }

    /// <summary>標記區段已完成完整性檢查（含查得損壞者），使其不再被後續輪次重驗。</summary>
    public void MarkChecked(long id, DateTime whenUtc)
    {
        _store.Execute(
            "UPDATE segments SET checked_at_utc = $t WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(whenUtc));
                cmd.Parameters.AddWithValue("$id", id);
            });
    }

    /// <summary>
    /// 由舊至新列出 <paramref name="afterId"/> 之後的 final 區段（最多 <paramref name="take"/> 筆）。
    ///
    /// <para>
    /// 供「以檔案自身長度修正段長」的整檔掃描分頁使用（<c>SegmentDurationRepair</c>）。
    /// 用主鍵而不是 <c>checked_at_utc</c> 分頁：完整性抽查的那個游標只前進一次，改動前的段
    /// 大多早已標記過，靠它永遠輪不到要修的那幾段。
    /// </para>
    /// </summary>
    public IReadOnlyList<SegmentRecord> ListFinalAfter(long afterId, int take)
    {
        return _store.Query(
            $"""
            SELECT id, channel_id, stream, start_time, end_time, file_path,
                   size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
            FROM segments
            WHERE status = 'final' AND id > $after
            ORDER BY id
            LIMIT {Math.Max(1, take)};
            """,
            ReadRecords,
            cmd => cmd.Parameters.AddWithValue("$after", afterId));
    }

    /// <summary>
    /// 尚未留下失敗原因的 corrupt 段（主鍵遞增、最多 <paramref name="take"/> 筆），
    /// 供失敗原因回填掃描（<c>SegmentFailureReasonBackfill</c>）使用。
    /// </summary>
    public IReadOnlyList<SegmentRecord> ListCorruptWithoutReasonAfter(long afterId, int take)
    {
        return _store.Query(
            $"""
            SELECT id, channel_id, stream, start_time, end_time, file_path,
                   size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
            FROM segments
            WHERE status = 'corrupt' AND failure_reason IS NULL AND id > $after
            ORDER BY id
            LIMIT {Math.Max(1, take)};
            """,
            ReadRecords,
            cmd => cmd.Parameters.AddWithValue("$after", afterId));
    }

    /// <summary>
    /// 以檔案自己的長度改寫一段的 <c>duration_sec</c> 與 <c>end_time</c>。
    ///
    /// <para>
    /// 只動 <c>final</c>：其他狀態的段沒有可回放的檔案，改它們的長度只會讓索引更難解讀。
    /// <c>end_time</c> 必須跟著 <c>duration_sec</c> 一起寫（<c>end = start + 長度</c>），
    /// 否則時間軸（用起點＋長度換算）與索引會各自說出不同的結束時刻。
    /// </para>
    /// </summary>
    public void RepairDuration(long id, DateTime endUtc, double durationSec)
    {
        _store.Execute(
            """
            UPDATE segments
            SET end_time = $e, duration_sec = $d
            WHERE id = $id AND status = 'final';
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$e", SqliteStore.Iso(endUtc));
                cmd.Parameters.AddWithValue("$d", durationSec);
                cmd.Parameters.AddWithValue("$id", id);
            });
    }

    /// <summary>段長修正游標的執行期設定鍵（<c>app_settings</c>）。</summary>
    public const string DurationRepairCursorKey = "recording.duration_repair.cursor";

    /// <summary>
    /// 讀取段長修正游標。
    /// </summary>
    /// <returns>
    /// <c>null</c>＝從未跑過（下一輪由第一段開始）；
    /// <c>-1</c>＝整份索引已掃完（不再重掃，見 <c>SegmentDurationRepair</c>）；
    /// 其他值＝下次從這個編號之後繼續。
    /// </returns>
    public long? GetDurationRepairCursor()
    {
        var raw = _store.Query<string?>(
            "SELECT value FROM app_settings WHERE key = $k;",
            r => r.Read() && !r.IsDBNull(0) ? r.GetString(0) : null,
            cmd => cmd.Parameters.AddWithValue("$k", DurationRepairCursorKey));

        return long.TryParse(raw, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var cursor)
            ? cursor
            : null;
    }

    /// <summary>寫入段長修正游標，刻意用原始 UPSERT 而不走 <see cref="SettingsRepository.Set"/>：
    /// 後者每寫一次就記一筆 <c>settings.set</c> 稽核（那是給「誰改了設定」看的），
    /// 而這是機器自己的掃描進度（與磁碟健康 <c>DiskHealthCoordinator</c> 同一條規則）。
    /// </summary>
    public void SetDurationRepairCursor(long cursor, DateTime nowUtc)
    {
        _store.Execute(
            """
            INSERT INTO app_settings (key, value, updated_at)
            VALUES ($k, $v, $t)
            ON CONFLICT(key) DO UPDATE SET value = $v, updated_at = $t;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$k", DurationRepairCursorKey);
                cmd.Parameters.AddWithValue("$v", cursor.ToString(System.Globalization.CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(nowUtc));
            });
    }

    /// <summary>失敗原因回填游標的執行期設定鍵（<c>app_settings</c>）。</summary>
    public const string FailureBackfillCursorKey = "recording.failure_backfill.cursor";

    /// <summary>
    /// 讀取失敗原因回填游標（語意同 <see cref="GetDurationRepairCursor"/>：
    /// null＝從未跑過、-1＝掃完、其他＝續掃起點）。
    /// </summary>
    public long? GetFailureBackfillCursor()
    {
        var raw = _store.Query<string?>(
            "SELECT value FROM app_settings WHERE key = $k;",
            r => r.Read() && !r.IsDBNull(0) ? r.GetString(0) : null,
            cmd => cmd.Parameters.AddWithValue("$k", FailureBackfillCursorKey));

        return long.TryParse(raw, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var cursor)
            ? cursor
            : null;
    }

    /// <summary>寫入失敗原因回填游標（原始 UPSERT，理由同 <see cref="SetDurationRepairCursor"/>）。</summary>
    public void SetFailureBackfillCursor(long cursor, DateTime nowUtc)
    {
        _store.Execute(
            """
            INSERT INTO app_settings (key, value, updated_at)
            VALUES ($k, $v, $t)
            ON CONFLICT(key) DO UPDATE SET value = $v, updated_at = $t;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$k", FailureBackfillCursorKey);
                cmd.Parameters.AddWithValue("$v", cursor.ToString(System.Globalization.CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(nowUtc));
            });
    }

    /// <summary>取得某頻道在 t（含）之前最後一次成功收錄的完成時刻。</summary>
    /// <remarks>
    /// 成功（final 段）是失敗事件（連續失敗，直到下一次成功）的天然邊界：
    /// 失敗原因回填以它劃分「這一列屬於哪一次連續失敗」。
    /// </remarks>
    public DateTime? GetLastFinalCompletionBefore(int channelId, DateTime t)
    {
        return _store.Query<DateTime?>(
            """
            SELECT MAX(coalesce(end_time, start_time)) FROM segments
            WHERE channel_id = $c AND status = 'final' AND coalesce(end_time, start_time) <= $t;
            """,
            r => r.Read() && !r.IsDBNull(0) ? SqliteStore.FromIso(r.GetString(0)) : null,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", channelId);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(t));
            });
    }

    /// <summary>某頻道在 (from, to) 之間是否有成功收錄的完成時刻。</summary>
    public bool HasFinalCompletionBetween(int channelId, DateTime from, DateTime to)
    {
        return _store.Query(
            """
            SELECT EXISTS (
                SELECT 1 FROM segments
                WHERE channel_id = $c AND status = 'final'
                  AND coalesce(end_time, start_time) > $f
                  AND coalesce(end_time, start_time) < $t
            );
            """,
            r =>
            {
                r.Read();
                return r.GetInt32(0) == 1;
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", channelId);
                cmd.Parameters.AddWithValue("$f", SqliteStore.Iso(from));
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(to));
            });
    }

    /// <summary>依時間範圍列出區段（§3.4 時間軸回放）。</summary>
    /// <remarks>
    /// 口徑是「與 [from, to) 重疊」而非「start 落在窗內」：60 秒一段的錄影裡，
    /// 若使用者從 10:00:30 開始回放，覆蓋到 10:00:30 的那段（start=10:00:00）
    /// 必須出現在清單開頭，否則 HLS 播放清單與回放清單會從下一段才開始，
    /// 前 30 秒畫面直接缺角，而日誌完全看不出問題。`PlaybackTimelineBuilder`
    /// 本來就把區段裁切到窗內，也印證這裡的語意本來就該是重疊式。
    ///
    /// 未完成（tmp／corrupt）的段沒有 <c>end_time</c>，無法判斷重疊，退回
    /// 「start 落在窗內」的舊口徑：它們不可播放，只在起始日的時間軸上點一下，
    /// 不該因為結束時間未知就散落到之後每一天的查詢裡。
    /// </remarks>
    public IReadOnlyList<SegmentRecord> ListByRange(int channelId, string stream, DateTime fromUtc, DateTime toUtc)
        => ListByRange(channelId, stream, fromUtc, toUtc, out _);

    /// <summary>
    /// 依時間範圍列出區段，並把「查詢為什麼失敗」帶回去。
    /// </summary>
    /// <param name="channelId">頻道。</param>
    /// <param name="stream">主／次流。</param>
    /// <param name="fromUtc">窗起（含）。</param>
    /// <param name="toUtc">窗迄（不含）。</param>
    /// <param name="error">查詢失敗的原因；null 表示這次查詢本身沒出錯（清單仍可能是空的）。</param>
    /// <remarks>
    /// 這裡的 <c>catch</c> 必須留下原因：索引讀不到（缺欄位、資料庫被鎖、檔案毀損）與
    /// 「這段時間真的沒錄影」對回放清單來說都是空陣列，但處理方式天差地遠。現場回報的
    /// 「磁碟裡有錄影、回放裡沒有資料」就是前者——查詢擲了 <c>no such column</c>，
    /// 被吞掉之後畫面只說「今天沒有錄影」。
    /// </remarks>
    public IReadOnlyList<SegmentRecord> ListByRange(
        int channelId,
        string stream,
        DateTime fromUtc,
        DateTime toUtc,
        out string? error)
    {
        var results = new List<SegmentRecord>();
        var seen = new HashSet<long>();
        string? failure = null;

        void AddRange(SqliteStore store)
        {
            try
            {
                var list = store.Query(
                    """
                    SELECT id, channel_id, stream, start_time, end_time, file_path,
                           size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
                    FROM segments
                    WHERE channel_id = $c AND stream = $s
                      AND start_time < $to
                      AND ((end_time IS NOT NULL AND end_time > $from)
                        OR (end_time IS NULL AND start_time >= $from))
                    ORDER BY start_time;
                    """,
                    ReadRecords,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("$c", channelId);
                        cmd.Parameters.AddWithValue("$s", stream);
                        cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(fromUtc));
                        cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(toUtc));
                    });

                foreach (var s in list)
                {
                    if (seen.Add(s.Id))
                    {
                        results.Add(s);
                    }
                }
            }
            catch (Exception ex)
            {
                failure ??= ex.Message;
            }
        }

        AddRange(_store);

        if (_registry != null)
        {
            try
            {
                var from = fromUtc.Kind == DateTimeKind.Utc ? fromUtc : fromUtc.ToUniversalTime();
                var to = toUtc.Kind == DateTimeKind.Utc ? toUtc : toUtc.ToUniversalTime();
                var cursor = new DateTime(from.Year, from.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                var endMonth = new DateTime(to.Year, to.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                while (cursor <= endMonth)
                {
                    var shardPath = _registry.GetShardPath(cursor.Year, cursor.Month);
                    if (File.Exists(shardPath))
                    {
                        try
                        {
                            using var shard = _registry.OpenShard(shardPath);
                            AddRange(shard);
                        }
                        catch (Exception ex)
                        {
                            failure ??= ex.Message;
                        }
                    }
                    cursor = cursor.AddMonths(1);
                    var monthsDiff = (cursor.Year - from.Year) * 12 + (cursor.Month - from.Month);
                    if (monthsDiff > 48)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                failure ??= ex.Message;
            }
        }

        results.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));
        error = failure;
        return results;
    }

    /// <summary>
    /// 某頻道某段時間內「錄影當下失敗」的段（<c>status='corrupt'</c>），並帶回索引讀取失敗的原因。
    /// </summary>
    /// <remarks>
    /// 可播的段自 2-1e 起一律走 <c>IPlaybackSource</c>（<see cref="LocalPlaybackSource"/> 等）；
    /// 但 corrupt 段不是「可播的段」——它們從來沒有存成檔案，任何來源轉接器都不該把它們列成
    /// 可播。回放提示列要說明時間軸上的洞是誰留下的（以及 <see cref="SegmentRecord.FailureReason"/>），
    /// 所以這一問留在索引端。
    /// </remarks>
    public IReadOnlyList<SegmentRecord> ListCorruptByRange(
        int channelId,
        string stream,
        DateTime fromUtc,
        DateTime toUtc,
        out string? error)
    {
        var rows = ListByRange(channelId, stream, fromUtc, toUtc, out error);
        return [.. rows.Where(static row => row.Status == SegmentStatus.Corrupt)];
    }

    /// <summary>
    /// 與 <paramref name="fromUtc"/>..<paramref name="toUtc"/> 重疊、且真的還能播的段。
    ///
    /// <para>
    /// 給調閱型消費者用（回放解碼、匯出、去扭曲、遠端播放清單）：<see cref="ListByRange(int, string, DateTime, DateTime)"/>
    /// 為了診斷與對帳會把 tmp／corrupt／missing／retired 全都回傳，呼叫端得自己記得濾；
    /// 只要有一個消費端忘記，就會把已被刪除的段丟進 ffmpeg 的 concat 清單或解碼佇列，
    /// 症狀是「匯出整批失敗」或「播放到一半卡住」，而錯誤訊息指向檔案讀取、看不出是索引過期。
    /// 這裡把「還能播」的口徑收斂成一個查詢，讓每一個消費端不必各自複製同一條 WHERE。
    /// </para>
    /// <para>
    /// 只認 <c>status='final'</c>：tmp 正在寫、corrupt 已知損壞、missing 檔案已不在、
    /// retired 已被汰除，四者都不是可播放的錄影。
    /// </para>
    /// </summary>
    public IReadOnlyList<SegmentRecord> ListPlayableByRange(int channelId, string stream, DateTime fromUtc, DateTime toUtc)
    {
        var results = new List<SegmentRecord>();
        var seen = new HashSet<long>();

        void AddRange(SqliteStore store)
        {
            try
            {
                var list = store.Query(
                    """
                    SELECT id, channel_id, stream, start_time, end_time, file_path,
                           size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
                    FROM segments
                    WHERE channel_id = $c AND stream = $s AND status = 'final'
                      AND start_time < $to
                      AND ((end_time IS NOT NULL AND end_time > $from)
                        OR (end_time IS NULL AND start_time >= $from))
                    ORDER BY start_time;
                    """,
                    ReadRecords,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("$c", channelId);
                        cmd.Parameters.AddWithValue("$s", stream);
                        cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(fromUtc));
                        cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(toUtc));
                    });

                foreach (var s in list)
                {
                    if (seen.Add(s.Id))
                    {
                        results.Add(s);
                    }
                }
            }
            catch { }
        }

        AddRange(_store);

        if (_registry != null)
        {
            try
            {
                var from = fromUtc.Kind == DateTimeKind.Utc ? fromUtc : fromUtc.ToUniversalTime();
                var to = toUtc.Kind == DateTimeKind.Utc ? toUtc : toUtc.ToUniversalTime();
                var cursor = new DateTime(from.Year, from.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                var endMonth = new DateTime(to.Year, to.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                while (cursor <= endMonth)
                {
                    var shardPath = _registry.GetShardPath(cursor.Year, cursor.Month);
                    if (File.Exists(shardPath))
                    {
                        try
                        {
                            using var shard = _registry.OpenShard(shardPath);
                            AddRange(shard);
                        }
                        catch { }
                    }
                    cursor = cursor.AddMonths(1);
                    var monthsDiff = (cursor.Year - from.Year) * 12 + (cursor.Month - from.Month);
                    if (monthsDiff > 60)
                    {
                        break;
                    }
                }
            }
            catch { }
        }

        results.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));
        return results;
    }

    /// <summary>
    /// 逐窗檢查是否各有至少一段可播放的 final 錄影，回傳與 <paramref name="windows"/> 等長的
    /// 布林清單（同順位對應：第 i 個元素回答第 i 個窗口）。
    ///
    /// <para>
    /// 供回放日曆把「當天有錄影」的日期加粗（§3.4）。口徑刻意與 <see cref="ListByRange(int, string, DateTime, DateTime)"/>之後
    /// 由呼叫端過濾 <c>SegmentStatus.Final</c> 的結果一致——重疊式而非「start 落在窗內」，且只認
    /// status='final'：粗體是「點下去看得到東西」的指標，兩者若不同，操作員會看到有粗體的日期
    /// 點開是空的，或當天明明有錄影卻不粗。tmp／corrupt 段不可播放，一律不算。
    /// </para>
    /// <para>
    /// start_time 的下界刻意多往回看一天，是為了涵蓋「23:58 起、跨午夜才結束」的段；
    /// 若只寫 start_time &lt; to 沒有下界，索引 idx_seg_channel_time 的探尋無法提前停下
    /// （早於窗口卻很舊的段同樣滿足 start_time &lt; to），會退化成整段歷史掃描。
    /// 段長以分鐘計、遠小於一天，所以回看一天即完整涵蓋任何與窗口重疊的段。
    /// </para>
    /// <para>
    /// 一次陳述式回答全部窗口（每窗一次索引探尋），歷史累積千萬段也不影響；
    /// 改成撈出窗口內所有 start_time 再在記憶體判斷，24/7 錄影的六週就有約六萬列，
    /// 成本會隨錄影天數線性成長。
    /// </para>
    /// </summary>
    public IReadOnlyList<bool> HasSegmentsInWindows(
        int channelId,
        string stream,
        IReadOnlyList<(DateTime StartUtc, DateTime EndUtc)> windows)
    {
        if (windows.Count == 0)
        {
            return [];
        }

        var values = string.Join(
            ", ",
            Enumerable.Range(0, windows.Count).Select(i => $"({i}, $f{i}, $t{i}, $l{i})"));

        var hits = _store.Query(
            $"""
            WITH w(i, f, t, l) AS (VALUES {values})
            SELECT w.i
            FROM w
            WHERE EXISTS (
                SELECT 1 FROM segments s
                WHERE s.channel_id = $c AND s.stream = $s AND s.status = 'final'
                  AND s.start_time >= w.l AND s.start_time < w.t
                  AND ((s.end_time IS NOT NULL AND s.end_time > w.f)
                    OR (s.end_time IS NULL AND s.start_time >= w.f))
            );
            """,
            static r =>
            {
                var list = new List<int>();
                while (r.Read())
                {
                    list.Add(r.GetInt32(0));
                }

                return list;
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", channelId);
                cmd.Parameters.AddWithValue("$s", stream);
                for (var i = 0; i < windows.Count; i++)
                {
                    cmd.Parameters.AddWithValue($"$f{i}", SqliteStore.Iso(windows[i].StartUtc));
                    cmd.Parameters.AddWithValue($"$t{i}", SqliteStore.Iso(windows[i].EndUtc));
                    cmd.Parameters.AddWithValue($"$l{i}", SqliteStore.Iso(windows[i].StartUtc.AddDays(-1)));
                }
            });

        var flags = new bool[windows.Count];
        foreach (var i in hits)
        {
            flags[i] = true;
        }

        return flags;
    }

    /// <summary>
    /// 某頻道在某時間窗內、某種狀態的段落數。
    /// </summary>
    /// <remarks>
    /// 日曆粗體「整個月都沒有藍色」時，用它分辨「真的沒錄過」與「錄了但已被汰除」：
    /// 兩者在畫面上都是沒有藍色，但後者需要一句解釋，否則操作員會以為系統壞了。
    /// </remarks>
    public int CountByStatusInRange(
        int channelId,
        string stream,
        string status,
        DateTime fromUtc,
        DateTime toUtc)
    {
        return _store.Query(
            """
            SELECT COUNT(*) FROM segments
            WHERE channel_id = $c AND stream = $s AND status = $st
              AND start_time < $t AND coalesce(end_time, start_time) > $f
            """,
            r =>
            {
                r.Read();
                return r.GetInt32(0);
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", channelId);
                cmd.Parameters.AddWithValue("$s", stream);
                cmd.Parameters.AddWithValue("$st", status);
                cmd.Parameters.AddWithValue("$f", SqliteStore.Iso(fromUtc));
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(toUtc));
            });
    }

    /// <summary>統計某頻道錄影總量（位元組）。</summary>
    public long GetChannelTotalSize(int channelId)
    {
        return _store.Query(
            """
            SELECT COALESCE(SUM(size_bytes), 0)
            FROM segments WHERE channel_id = $c AND status = 'final';
            """,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$c", channelId));
    }

    /// <summary>統計全部頻道錄影總量（位元組，final 限定）。</summary>
    public long GetTotalUsage()
    {
        return _store.Query(
            """
            SELECT COALESCE(SUM(size_bytes), 0)
            FROM segments WHERE status = 'final';
            """,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            });
    }

    /// <summary>
    /// 全部頻道的 final 區段用量與段數。
    ///
    /// 刻意與 <see cref="GetTotalUsage"/> 用同一個口徑（DB 索引裡的 final 段）：
    /// 設定畫面顯示的用量若與配額清理實際使用的數字不同，使用者會看到
    /// 「畫面寫 5GB，清理卻在 20GB 才動」，然後認為系統壞了。
    /// 一致比精確重要——真的要知道磁碟實際佔了多少，該看磁碟，不是這個畫面。
    /// </summary>
    public (long Bytes, int Count) GetTotalUsageSummary()
    {
        return _store.Query(
            """
            SELECT COALESCE(SUM(size_bytes), 0), COUNT(*)
            FROM segments WHERE status = 'final';
            """,
            static r =>
            {
                r.Read();
                return (r.GetInt64(0), r.GetInt32(1));
            });
    }

    /// <summary>
    /// 依配額汰除優先序取出候選 final 區段（§11.1 磁碟滿策略第二階段）。
    ///
    /// <para>
    /// 排序是「先天後地」兩層：<b>先</b>全時／排程／手動錄影的區段、<b>再</b>事件觸發錄影
    /// （<c>channels.recording_mode = 2</c>）的區段，同一層內一律由舊至新。
    /// </para>
    ///
    /// <para>
    /// 事件段排在<b>最後</b>（2026-11-11 修正，先前排在第一位）。舊的理由是「事件段是全時段的
    /// 補充、連續錄影才是主證」，但 HeliVMS 的錄影模式是<b>互斥</b>的：事件模式的頻道只在事件
    /// 窗口內錄影，那些片段是<b>它唯一的畫面</b>，不是任何東西的補充。舊排序在配額壓力下會讓
    /// 混用模式的站台先失去事件模式頻道的全部證據，而全時頻道好幾天的量反而原封不動——正是
    /// 「先捨補充、後捨主證」想避免的相反結果。連續錄影是會再生的（同一條走廊明天照樣錄），
    /// 事件片段不會再發生一次。
    /// </para>
    ///
    /// <para>
    /// 這一層只決定「先刪哪一個」；「絕不刪」仍然只有保存鎖定（<c>LegalHoldRepository</c>）一個
    /// 機制。事件段仍然會被刪（配額小於事件量時由舊至新刪），只是排在其他段之後。
    /// 用 <c>LEFT JOIN</c> 是為了不因頻道列缺失而漏掉區段。
    /// </para>
    /// </summary>
    public IReadOnlyList<SegmentRecord> ListReclaimCandidates(int take)
    {
        return _store.Query(
            $"""
            SELECT s.id, s.channel_id, s.stream, s.start_time, s.end_time, s.file_path,
                   s.size_bytes, s.duration_sec, s.status, s.sha256
            FROM segments s
            LEFT JOIN channels c ON c.id = s.channel_id
            WHERE s.status = 'final'
            ORDER BY CASE WHEN c.recording_mode = 2 THEN 1 ELSE 0 END, s.start_time, s.id
            LIMIT {Math.Max(1, take)};
            """,
            ReadRecords);
    }

    /// <summary>
    /// 從 <paramref name="afterStartUtc"/>／<paramref name="afterId"/> 之後取出最舊之 final 區段
    /// （浮水印清理分頁用；start_time 由舊至新）。
    ///
    /// <para>
    /// 與 <see cref="ListRetiredAfter"/> 同理：以游標單調前進，才能在受保存鎖定的區段夾在最舊端時
    /// 仍繼續往新的方向找可刪目標，不會整輪卡住（見 <c>RetentionService</c>）。
    /// </para>
    /// </summary>
    public IReadOnlyList<SegmentRecord> ListOldestFinalAfter(DateTime afterStartUtc, long afterId, int take)
    {
        return _store.Query(
            $"""
            SELECT id, channel_id, stream, start_time, end_time, file_path,
                   size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
            FROM segments
            WHERE status = 'final'
              AND (start_time > $afterStart OR (start_time = $afterStart AND id > $afterId))
            ORDER BY start_time, id
            LIMIT {Math.Max(1, take)};
            """,
            ReadRecords,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$afterStart", SqliteStore.Iso(afterStartUtc));
                cmd.Parameters.AddWithValue("$afterId", afterId);
            });
    }

    /// <summary>列出早於截止點之最舊 final 區段（保留期清理用；start_time 由舊至新）。</summary>
    public IReadOnlyList<SegmentRecord> ListRetired(DateTime cutoffUtc, int take)
    {
        return _store.Query(
            $"""
            SELECT id, channel_id, stream, start_time, end_time, file_path,
                   size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
            FROM segments
            WHERE status = 'final' AND start_time < $cut
            ORDER BY start_time
            LIMIT {Math.Max(1, take)};
            """,
            ReadRecords,
            cmd => cmd.Parameters.AddWithValue("$cut", SqliteStore.Iso(cutoffUtc)));
    }

    /// <summary>
    /// 從 <paramref name="afterStartUtc"/>／<paramref name="afterId"/> 之後，列出早於截止點之最舊 final 區段
    /// （保留期清理分頁用；start_time 由舊至新）。
    ///
    /// <para>
    /// 保留清理必須能「跳過」受保存鎖定而刪不掉的舊區段、繼續往新的方向找可刪的目標。
    /// 若每次都只取最舊的一批，一旦最舊那批全部被鎖住，清理就會卡在原地永遠刪不動新的
    /// （見 <c>RetentionService</c>）。以 <c>(start_time, id)</c> 為游標單調前進即可繞過鎖住的前綴。
    /// </para>
    /// </summary>
    public IReadOnlyList<SegmentRecord> ListRetiredAfter(
        DateTime cutoffUtc, DateTime afterStartUtc, long afterId, int take)
    {
        return _store.Query(
            $"""
            SELECT id, channel_id, stream, start_time, end_time, file_path,
                   size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
            FROM segments
            WHERE status = 'final' AND start_time < $cut
              AND (start_time > $afterStart OR (start_time = $afterStart AND id > $afterId))
            ORDER BY start_time, id
            LIMIT {Math.Max(1, take)};
            """,
            ReadRecords,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$cut", SqliteStore.Iso(cutoffUtc));
                cmd.Parameters.AddWithValue("$afterStart", SqliteStore.Iso(afterStartUtc));
                cmd.Parameters.AddWithValue("$afterId", afterId);
            });
    }

    /// <summary>刪除區段記錄（檔案移除由配額策略負責）。</summary>
    public void Delete(long id)
    {
        _store.Execute(
            "DELETE FROM segments WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));
    }

    /// <summary>列出時間窗內、所有頻道／串流的 final 段（小時合併的候選掃描用）。</summary>
    /// <remarks>
    /// 與 <see cref="ListByRange(int, string, DateTime, DateTime)"/> 同一套多磁碟／分片遍歷；
    /// 呼叫端（小時合併）只處理 final，tmp／corrupt／missing 一律略過。
    /// </remarks>
    public IReadOnlyList<SegmentRecord> ListFinalBetween(DateTime fromUtc, DateTime toUtc)
    {
        var results = new List<SegmentRecord>();
        var seen = new HashSet<long>();

        void AddRange(SqliteStore store)
        {
            try
            {
                var list = store.Query(
                    """
                    SELECT id, channel_id, stream, start_time, end_time, file_path,
                           size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
                    FROM segments
                    WHERE status = 'final' AND start_time >= $from AND start_time < $to
                    ORDER BY start_time;
                    """,
                    ReadRecords,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(fromUtc));
                        cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(toUtc));
                    });

                foreach (var s in list)
                {
                    if (seen.Add(s.Id))
                    {
                        results.Add(s);
                    }
                }
            }
            catch (Exception)
            {
                // 掃描候選是 best-effort：一個分片讀不到就跳過，下一輪再試。
            }
        }

        AddRange(_store);

        if (_registry != null)
        {
            var from = fromUtc.Kind == DateTimeKind.Utc ? fromUtc : fromUtc.ToUniversalTime();
            var to = toUtc.Kind == DateTimeKind.Utc ? toUtc : toUtc.ToUniversalTime();
            var cursor = new DateTime(from.Year, from.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var endMonth = new DateTime(to.Year, to.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            while (cursor <= endMonth)
            {
                var shardPath = _registry.GetShardPath(cursor.Year, cursor.Month);
                if (File.Exists(shardPath))
                {
                    try
                    {
                        using var shard = _registry.OpenShard(shardPath);
                        AddRange(shard);
                    }
                    catch (Exception)
                    {
                        // 同上：分片讀不到不該讓整輪合併失敗。
                    }
                }

                cursor = cursor.AddMonths(1);
                var monthsDiff = (cursor.Year - from.Year) * 12 + (cursor.Month - from.Month);
                if (monthsDiff > 48)
                {
                    break;
                }
            }
        }

        results.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));
        return results;
    }

    /// <summary>
    /// 小時合併的原子換列：merged 檔的新列進來、被合併的舊列出場，同一個交易。
    /// </summary>
    /// <remarks>
    /// 呼叫端（<c>HourlySegmentMerger</c>）的順序是 remux → 驗證 →
    /// 改名 → <b>這裡</b> → 刪舊檔。交易失敗時舊列與舊檔都還在（只是多一個孤兒 merged 檔），
    /// 下一輪重做；若把刪檔放在交易前，交易一失敗就是「索引指著已刪掉的檔案」。
    /// merged 列以 <c>tier='merged'</c> 標記，SHA-256 由呼叫端對新檔重算。
    /// </remarks>
    public void ReplaceWithMerged(SegmentRecord merged, IReadOnlyList<long> replacedIds)
    {
        ArgumentNullException.ThrowIfNull(merged);
        ArgumentNullException.ThrowIfNull(replacedIds);
        if (replacedIds.Count == 0)
        {
            throw new ArgumentException("at least one replaced segment id", nameof(replacedIds));
        }

        _store.InTransaction(() =>
        {
            // 先刪舊列再插入：segments 有 (channel_id, stream, start_time) 唯一鍵，merged 列的
            // 開始時間就是第一個舊列的開始時間，順序顛倒會撞鍵。同一個交易內，先後不影響
            // 崩潰安全——交易要嘛整個生效、要嘛整個回滾。
            var ids = string.Join(", ", replacedIds.Select((_, i) => $"$id{i}"));
            _store.Execute(
                $"DELETE FROM segments WHERE id IN ({ids});",
                cmd =>
                {
                    for (var i = 0; i < replacedIds.Count; i++)
                    {
                        cmd.Parameters.AddWithValue($"$id{i}", replacedIds[i]);
                    }
                });

            _store.Execute(
                """
                INSERT INTO segments (channel_id, stream, start_time, end_time, file_path,
                                      size_bytes, duration_sec, status, sha256, tier)
                VALUES ($c, $s, $st, $e, $p, $sz, $d, 'final', $h, 'merged');
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$c", merged.ChannelId);
                    cmd.Parameters.AddWithValue("$s", merged.Stream);
                    cmd.Parameters.AddWithValue("$st", SqliteStore.Iso(merged.StartUtc));
                    cmd.Parameters.AddWithValue("$e", SqliteStore.Iso(merged.EndUtc ?? merged.StartUtc));
                    cmd.Parameters.AddWithValue("$p", merged.FilePath);
                    cmd.Parameters.AddWithValue("$sz", merged.SizeBytes);
                    cmd.Parameters.AddWithValue("$d", merged.DurationSec ?? 0);
                    cmd.Parameters.AddWithValue("$h", (object?)merged.Sha256 ?? DBNull.Value);
                });
        });
    }

    /// <summary>依編號取得單一區段（§14.3 串流：遠程只給編號，路徑一律取自索引）。</summary>
    public SegmentRecord? Get(long id)
    {
        return _store.Query(
            """
            SELECT id, channel_id, stream, start_time, end_time, file_path,
                   size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
            FROM segments
            WHERE id = $id;
            """,
            ReadRecords,
            cmd => cmd.Parameters.AddWithValue("$id", id)).FirstOrDefault();
    }

    /// <summary>依時長計算統計（供 §15 配額/RPO 報告）。</summary>
    public IReadOnlyList<SegmentRecord> ListFinal(int channelId)
    {
        return _store.Query(
            """
            SELECT id, channel_id, stream, start_time, end_time, file_path,
                   size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
            FROM segments
            WHERE channel_id = $c AND status = 'final'
            ORDER BY start_time;
            """,
            ReadRecords,
            cmd => cmd.Parameters.AddWithValue("$c", channelId));
    }

    /// <summary>全部 final 區段（開始時間由舊至新；§14.4 異地備援與統計用）。</summary>
    public IReadOnlyList<SegmentRecord> ListAllFinal()
    {
        return _store.Query(
            """
            SELECT id, channel_id, stream, start_time, end_time, file_path,
                   size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
            FROM segments
            WHERE status = 'final'
            ORDER BY start_time;
            """,
            ReadRecords);
    }

    /// <summary>
    /// 尚未收尾的區段（<c>status='tmp'</c>），由舊至新，最多 <paramref name="take"/> 筆。
    ///
    /// <para>
    /// 供啟動時的暫存救援（<c>TemporarySegmentRecovery</c>）使用。正常結束的段收尾後就是 final，
    /// 會留在 tmp 的只有「收尾那一刻行程被砍掉」的那幾段：索引寫的是正式檔名，磁碟上卻只剩
    /// <c>+.tmp</c>，索引對帳因此把它判成 missing，那段影片就從時間軸上消失了。
    /// </para>
    /// </summary>
    public IReadOnlyList<SegmentRecord> ListTemporary(int take)
    {
        return _store.Query(
            $"""
            SELECT id, channel_id, stream, start_time, end_time, file_path,
                   size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
            FROM segments
            WHERE status = 'tmp'
            ORDER BY start_time
            LIMIT {Math.Max(1, take)};
            """,
            ReadRecords);
    }

    /// <summary>
    /// 已判定損壞、但可能還有正式檔在磁碟上的段（<c>status='corrupt'</c>），由新至舊。
    ///
    /// <para>
    /// 為什麼要撈這個狀態：錄影收尾是「改名成正式檔 → 算雜湊 → 寫索引」三步，中間任何一步
    /// 失敗（磁碟忙、防毒鎖檔、行程被砍）都會留下「正式檔好好地在磁碟上、索引卻記成 corrupt」。
    /// 回放只讀 <c>final</c>，這些檔案就永遠看不到。由新至舊是刻意的：真正還有檔案的
    /// corrupt 幾乎都是剛剛才發生的那幾筆，而堆積在表底的是「ffmpeg 連不上」留下、檔案本來
    /// 就不存在的舊紀錄——從舊的一端撈會讓批次被那些救不回來的列吃光。
    /// </para>
    /// </summary>
    public IReadOnlyList<SegmentRecord> ListCorruptNewest(int take)
    {
        return _store.Query(
            $"""
            SELECT id, channel_id, stream, start_time, end_time, file_path,
                   size_bytes, duration_sec, status, sha256, tier, origin_path, failure_reason
            FROM segments
            WHERE status = 'corrupt'
            ORDER BY start_time DESC
            LIMIT {Math.Max(1, take)};
            """,
            ReadRecords);
    }

    /// <summary>
    /// 只回傳「頻道資料夾仍是舊制 <c>ch…</c>」的區段（僅編號、頻道、路徑）。
    /// <para>
    /// 供資料夾搬移（<see cref="RecordingFolderMigrator"/>）使用。24/7 全時錄影下 segments 一年可達千萬列，
    /// 若每次都整表載入，單是啟動就會吃掉 GB 級記憶體；搬移只對「頻道名稱化之前的舊制目錄」有興趣，
    /// 已命名為頻道名稱的列（絕大多數）在 SQL 就先濾掉，穩定狀態下這裡一列都不會回傳。
    /// </para>
    /// <para>
    /// 過濾條件是路徑中含有 <c>\ch</c>（含分隔符），而非嚴格的 <c>ch{id}</c>：如此連「頻道被改名、
    /// 舊目錄含 ch」的殘留也能被帶出來搬正；已正確命名的目錄不會命中，不會被無謂載入。
    /// </para>
    /// </summary>
    public IReadOnlyList<(long Id, int ChannelId, string FilePath)> ListLegacyFolderPaths()
    {
        return _store.Query(
            "SELECT id, channel_id, file_path FROM segments WHERE instr(file_path, char(92) || 'ch') > 0 OR instr(file_path, '/ch') > 0;",
            static r =>
            {
                var list = new List<(long, int, string)>();
                while (r.Read())
                {
                    list.Add((r.GetInt64(0), r.GetInt32(1), r.GetString(2)));
                }

                return list;
            });
    }

    /// <summary>更新區段檔案路徑（資料夾搬移後回寫）。</summary>
    public void UpdateFilePath(long id, string filePath)
    {
        _store.Execute(
            "UPDATE segments SET file_path = $p WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$p", filePath);
                cmd.Parameters.AddWithValue("$id", id);
            });
    }

    /// <summary>索引裡這個檔案路徑的列 id（任何狀態）；沒有則回 <see langword="null"/>。</summary>
    /// <remarks>
    /// 孤兒收編會重試（檔案被鎖住時這次改名失敗、下一輪再試），沒有這個檢查就會替
    /// 同一個檔案插出第二列——時間軸上同一段出現兩次，而且其中一列永遠是 tmp。
    /// </remarks>
    public long? FindIdByPath(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var id = _store.Query(
            "SELECT id FROM segments WHERE file_path = $p LIMIT 1;",
            static r => r.Read() ? r.GetInt64(0) : -1L,
            cmd => cmd.Parameters.AddWithValue("$p", filePath));
        return id < 0 ? null : id;
    }

    /// <summary>
    /// 匯入磁碟上既有的 final 段；若同路徑的列已被標成 <c>missing</c>／<c>tmp</c>／<c>corrupt</c>
    /// 則復活它。
    /// </summary>
    /// <param name="channelId">要掛到的頻道。</param>
    /// <param name="stream">串流種類（<c>main</c>／<c>sub</c>）。</param>
    /// <param name="startUtc">段開始時間。</param>
    /// <param name="endUtc">段結束時間；未知時傳入 <paramref name="startUtc"/>。</param>
    /// <param name="filePath">磁碟上的完整路徑。</param>
    /// <param name="sizeBytes">檔案大小。</param>
    /// <param name="durationSec">時長（秒）；未知時為 0。</param>
    /// <remarks>
    /// <para>
    /// 以「頻道 ＋ 串流 ＋ 開始時間」的唯一鍵去重（<c>INSERT OR IGNORE</c>），所以同一顆磁碟
    /// 重複掃描是安全的；不會因為兩次掃描就讓回放時間軸出現重複段。
    /// 刻意<b>不</b>覆寫已存在的 final 列：磁碟上的檔案可能只是同名，索引裡那一筆才有
    /// 完整性檢查與 SHA-256 的結果。
    /// </para>
    /// <para>
    /// 復活條件刻意包含 <c>tmp</c> 與 <c>corrupt</c>，不只是 <c>missing</c>：收尾三步
    /// （改名 → 算雜湊 → 寫索引）中間失敗時，索引記的是 tmp／corrupt 而正式檔已經在磁碟上，
    /// 回放只讀 final。若把這兩種狀態當成「已索引」跳過，那種段會永遠留在清單外，
    /// 而且每一次掃描都會再跳過一次。補值只用 <c>COALESCE</c>：tmp 列的結束時間／大小是空的
    /// 才由磁碟補上，missing 列既有的真值不會被掃描結果蓋掉。
    /// </para>
    /// <para>
    /// 復活時清掉 <c>failure_reason</c>：final 段是能播的檔案，留著「當年標成 corrupt」的舊原因，
    /// 之後任何「顯示失敗原因」的畫面都會指控一份好檔案。
    /// </para>
    /// </remarks>
    public AdoptOutcome AdoptOrReviveFinal(
        int channelId,
        string stream,
        DateTime startUtc,
        DateTime endUtc,
        string filePath,
        long sizeBytes,
        double durationSec)
    {
        var revived = _store.Query(
            """
            UPDATE segments
            SET status = 'final',
                end_time = COALESCE(end_time, $e),
                size_bytes = COALESCE(size_bytes, $size),
                duration_sec = COALESCE(duration_sec, $d),
                failure_reason = NULL
            WHERE status IN ('missing', 'tmp', 'corrupt') AND file_path = $p
              AND channel_id = $c AND stream = $s;
            SELECT changes();
            """,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$p", filePath);
                cmd.Parameters.AddWithValue("$c", channelId);
                cmd.Parameters.AddWithValue("$s", stream);
                cmd.Parameters.AddWithValue("$e", SqliteStore.Iso(endUtc));
                cmd.Parameters.AddWithValue("$size", sizeBytes);
                cmd.Parameters.AddWithValue("$d", durationSec);
            });

        if (revived > 0)
        {
            return AdoptOutcome.Revived;
        }

        var inserted = _store.Query(
            """
            INSERT OR IGNORE INTO segments
                (channel_id, stream, start_time, end_time, file_path, size_bytes, duration_sec, status)
            VALUES ($c, $s, $st, $e, $p, $size, $d, 'final');
            SELECT changes();
            """,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", channelId);
                cmd.Parameters.AddWithValue("$s", stream);
                cmd.Parameters.AddWithValue("$st", SqliteStore.Iso(startUtc));
                cmd.Parameters.AddWithValue("$e", SqliteStore.Iso(endUtc));
                cmd.Parameters.AddWithValue("$p", filePath);
                cmd.Parameters.AddWithValue("$size", sizeBytes);
                cmd.Parameters.AddWithValue("$d", durationSec);
            });

        return inserted > 0 ? AdoptOutcome.Inserted : AdoptOutcome.Skipped;
    }

    /// <summary>
    /// 列出某個資料夾底下的索引路徑與狀態（供磁碟匯入判斷「哪些檔案已經建過索引」）。
    /// </summary>
    /// <param name="folderPath">頻道資料夾完整路徑，結尾不需帶分隔符號。</param>
    /// <remarks>
    /// 用 <c>substr</c> 精確比對而非 <c>LIKE</c>：路徑裡常有 <c>_</c> 與 <c>%</c>（頻道名稱、
    /// 使用者自選根目錄），<c>LIKE</c> 會把它們當萬用字元，一次就撈到別的資料夾的列。
    /// </remarks>
    public IReadOnlyList<(string FilePath, SegmentStatus Status)> ListPathsInFolder(string folderPath)
    {
        var prefix = folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return _store.Query(
            """
            SELECT file_path, status FROM segments
            WHERE substr(file_path, 1, length($p)) = $p;
            """,
            static r =>
            {
                var list = new List<(string, SegmentStatus)>();
                while (r.Read())
                {
                    list.Add((r.GetString(0), ParseStatus(r.GetString(1))));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$p", prefix));
    }

    private static IReadOnlyList<SegmentRecord> ReadRecords(SqliteDataReader reader)
    {
        var list = new List<SegmentRecord>();
        while (reader.Read())
        {
            list.Add(new SegmentRecord
            {
                Id = reader.GetInt64(0),
                ChannelId = reader.GetInt32(1),
                Stream = reader.GetString(2),
                StartUtc = SqliteStore.FromIso(reader.GetString(3)),
                EndUtc = reader.IsDBNull(4) ? null : SqliteStore.FromIso(reader.GetString(4)),
                FilePath = reader.GetString(5),
                SizeBytes = reader.IsDBNull(6) ? 0 : reader.GetInt64(6),
                DurationSec = reader.IsDBNull(7) ? null : reader.GetDouble(7),
                Status = ParseStatus(reader.GetString(8)),
                Sha256 = reader.IsDBNull(9) ? null : reader.GetString(9),
                Tier = reader.FieldCount > 10 && !reader.IsDBNull(10) ? reader.GetString(10) : "hot",
                OriginPath = reader.FieldCount > 11 && !reader.IsDBNull(11) ? reader.GetString(11) : null,
                FailureReason = reader.FieldCount > 12 && !reader.IsDBNull(12) ? reader.GetString(12) : null,
            });
        }

        return list;
    }

    private static SegmentStatus ParseStatus(string text) => text switch
    {
        "tmp" => SegmentStatus.Temporary,
        "final" => SegmentStatus.Final,
        "corrupt" => SegmentStatus.Corrupt,
        "missing" => SegmentStatus.Missing,
        "retired" => SegmentStatus.Retired,
        _ => SegmentStatus.Temporary,
    };
}

/// <summary>磁碟段匯入索引的結果（見 <see cref="SegmentRepository.AdoptOrReviveFinal"/>）。</summary>
public enum AdoptOutcome
{
    /// <summary>新增了一列 final。</summary>
    Inserted,

    /// <summary>原本標成 missing／tmp／corrupt 的列因為檔案還在而復活。</summary>
    Revived,

    /// <summary>索引已有同頻道同時段的列（或同路徑），未改動。</summary>
    Skipped,
}