using HeliVMS.Shared.Models;
using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 磁碟錄影補回索引（<see cref="RecordingDiskImporter"/>）的行為契約。
/// </summary>
/// <remarks>
/// 現場症狀是「磁碟裡有錄影、回放裡什麼都沒有」：索引被重建、還原成舊備份、頻道刪掉又
/// 重加（<c>segments</c> 是 CASCADE），或整顆錄影碟換機器時，檔案都還在，索引卻不認得。
/// 這裡鎖住三件容易默默做錯的事：資料夾怎麼對回頻道（含舊制 <c>chNNN</c>）、
/// 時間怎麼從檔名還原，以及重複掃描不能把同一段匯入兩次（回放時間軸會出現重複段）。
/// </remarks>
public sealed class RecordingDiskImporterTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 10, 9, 16, 53, 10, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly string _root;
    private readonly SqliteStore _store;

    public RecordingDiskImporterTests()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"helivms-import-{Guid.NewGuid():N}");
        _root = Path.Combine(dir, "recordings");
        Directory.CreateDirectory(_root);
        _dbPath = Path.Combine(dir, "index.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(_root)!, recursive: true); } catch { }
        try { File.Delete(_dbPath); } catch { }
        try { File.Delete(_dbPath + "-wal"); } catch { }
        try { File.Delete(_dbPath + "-shm"); } catch { }
    }

    [Fact]
    public void 掃描會依頻道名稱找到對應的錄影資料夾()
    {
        var id = AddChannel("攝影機01");
        WriteSegment("攝影機01", Start, size: 4096);

        var folder = Assert.Single(Scan());

        Assert.Equal(id, folder.ChannelId);
        Assert.Equal("攝影機01", folder.FolderName);
        Assert.Equal(1, folder.FileCount);
        Assert.Equal(Start, folder.FromUtc);
        Assert.Equal(Start, folder.ToUtc);
    }

    [Fact]
    public void 舊制ch編號資料夾也能對回頻道()
    {
        var id = AddChannel("攝影機01");
        WriteSegment("ch001", Start, size: 1024);

        Assert.Equal(id, Assert.Single(Scan()).ChannelId);
    }

    /// <summary>
    /// 舊目錄（例如 ch072）對不到任何頻道時，不能自己猜一個。
    /// </summary>
    /// <remarks>
    /// 這正是實機上「C:\HeliVMSData\recordings\ch072 有 10 月的錄影、回放卻空白」的形狀：
    /// 頻道 72 已經被刪掉。把它的錄影隨便掛到別的頻道名下，等於讓證據指向錯的攝影機；
    /// 正確做法是回報「未指定」，由操作員在匯入畫面選。
    /// </remarks>
    [Fact]
    public void 對不到頻道的資料夾會回報為未指定()
    {
        AddChannel("攝影機01");
        WriteSegment("ch072", Start, size: 2048);

        var folder = Assert.Single(Scan());

        Assert.Null(folder.ChannelId);
        Assert.Equal("ch072", folder.FolderName);
    }

    [Fact]
    public void 匯入後回放查得到且時間與時長正確()
    {
        var id = AddChannel("攝影機01");
        WriteSegment("攝影機01", Start, size: 4096, durationSeconds: 20);
        var folder = Assert.Single(Scan());

        var report = Import(folder, id);

        Assert.Equal(1, report.Imported);
        Assert.Equal(0, report.Skipped);

        var rows = new SegmentRepository(_store).ListByRange(
            id, "main", Start.AddMinutes(-1), Start.AddMinutes(1));
        var row = Assert.Single(rows);
        Assert.Equal(Start, row.StartUtc);
        Assert.Equal(SegmentStatus.Final, row.Status);
        Assert.Equal(4096, row.SizeBytes);
        Assert.Equal(20, row.DurationSec!.Value, 3);
        Assert.EndsWith("seg-165310000.mp4", row.FilePath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void 重複掃描不會把同一段匯入兩次()
    {
        var id = AddChannel("攝影機01");
        WriteSegment("攝影機01", Start, size: 4096);

        Import(Assert.Single(Scan()), id);

        Assert.Empty(Scan());
        Assert.Equal(0, Import(
            new RecordingImportFolder(
                Path.Combine(_root, "攝影機01"), "攝影機01", id, 1, 4096, Start, Start),
            id).Imported);
    }

    [Fact]
    public void 被標成missing的段在檔案還在時會復活()
    {
        var id = AddChannel("攝影機01");
        var path = WriteSegment("攝影機01", Start, size: 4096);
        var repo = new SegmentRepository(_store);
        var segmentId = repo.BeginSegment(id, "main", path, Start);
        repo.CompleteSegment(segmentId, Start.AddSeconds(20), 4096, 20, "abc");
        repo.MarkMissing(segmentId);
        // ListByRange 不篩狀態（呼叫端負責只取 final），所以這裡看狀態而不是「有沒有列」。
        Assert.DoesNotContain(
            repo.ListByRange(id, "main", Start.AddMinutes(-1), Start.AddMinutes(1)),
            r => r.Status == SegmentStatus.Final);

        var report = Import(Assert.Single(Scan()), id);

        Assert.Equal(1, report.Revived);
        Assert.Equal(0, report.Imported);
        Assert.Contains(
            repo.ListByRange(id, "main", Start.AddMinutes(-1), Start.AddMinutes(1)),
            r => r.Status == SegmentStatus.Final);
    }

    [Fact]
    public void 沒有收尾時間的檔案仍會匯入且時長不是零()
    {
        var id = AddChannel("攝影機01");
        // 複製、還原回來的檔案常把 LastWriteTimeUtc 蓋成「現在」，而不是收尾時刻。
        WriteSegment("攝影機01", Start, size: 4096, lastWriteUtc: Start.AddDays(3));

        Import(Assert.Single(Scan()), id);

        var row = Assert.Single(new SegmentRepository(_store).ListByRange(
            id, "main", Start.AddMinutes(-1), Start.AddMinutes(1)));
        Assert.Equal(Start, row.StartUtc);

        // 零長度的段在回放時間軸上會被略過，等於「匯入了還是看不到」。
        Assert.NotNull(row.DurationSec);
        Assert.True(row.DurationSec > 0, "時長必須是正值，否則時間軸畫不出這一段");
        Assert.NotNull(row.EndUtc);
        Assert.True(row.EndUtc > row.StartUtc);
    }

    /// <summary>
    /// 收尾時間不可信時，用下一段的開始時間推算時長；稀疏的事件錄影則退回固定值。
    /// </summary>
    /// <remarks>
    /// 實機孤兒錄影（<c>C:\HeliVMSData\recordings\ch072</c>）的 LastWriteTime 全都比檔名時間
    /// 晚了十幾個小時，若因此記成零長度，匯入後時間軸仍然一片空白——正是使用者回報的症狀。
    /// </remarks>
    [Fact]
    public void 收尾時間不可信時用下一段推算時長且不會無限延伸()
    {
        var id = AddChannel("攝影機01");
        var bad = Start.AddDays(3);
        WriteSegment("攝影機01", Start, size: 1024, lastWriteUtc: bad);
        WriteSegment("攝影機01", Start.AddSeconds(20), size: 1024, lastWriteUtc: bad);
        // 第三段自己收尾正常，距離第二段 20 秒；第四段隔了兩小時（稀疏事件錄影的形狀）。
        WriteSegment("攝影機01", Start.AddSeconds(40), size: 1024, durationSeconds: 20);
        WriteSegment("攝影機01", Start.AddHours(2), size: 1024, lastWriteUtc: bad);

        Import(Assert.Single(Scan()), id);

        var rows = new SegmentRepository(_store)
            .ListByRange(id, "main", Start.AddMinutes(-1), Start.AddHours(3))
            .Where(r => r.Status == SegmentStatus.Final)
            .OrderBy(r => r.StartUtc)
            .ToList();

        Assert.Equal(4, rows.Count);
        Assert.Equal(20, rows[0].DurationSec!.Value, 3);
        Assert.Equal(20, rows[1].DurationSec!.Value, 3);
        Assert.Equal(20, rows[2].DurationSec!.Value, 3);
        // 兩小時的缺口不能讓最後一段蓋掉整個下午，退回固定值。
        Assert.Equal(10, rows[3].DurationSec!.Value, 3);
    }

    /// <summary>
    /// 匯入的段必須真的畫在回放時間軸上（索引有、畫面沒有＝使用者仍然看不到錄影）。
    /// </summary>
    [Fact]
    public void 匯入後回放時間軸畫得出這一段()
    {
        var id = AddChannel("攝影機01");
        WriteSegment("攝影機01", Start, size: 4096, lastWriteUtc: Start.AddDays(3));

        Import(Assert.Single(Scan()), id);

        var rows = new SegmentRepository(_store).ListByRange(
            id, "main", Start.Date, Start.Date.AddDays(1));
        var timeline = PlaybackTimelineBuilder.Build(rows, [], Start.Date);

        var bar = Assert.Single(timeline.Bars);
        Assert.True(bar.WidthFraction > 0);
    }

    [Fact]
    public void 暫存檔與空檔不會被匯入()
    {
        AddChannel("攝影機01");
        var dir = Path.Combine(_root, "攝影機01", "20261009");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "seg-165310.mp4.tmp"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(dir, "seg-165320.mp4"), []);
        File.WriteAllBytes(Path.Combine(dir, "random.mp4"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(dir, "seg-notatime.mp4"), [1, 2, 3]);

        Assert.Empty(Scan());
    }

    [Fact]
    public void 對不到頻道的資料夾預設是略過而不是猜一個頻道()
    {
        var id = AddChannel("攝影機01");
        WriteSegment("ch072", Start, size: 1024);

        var folder = Assert.Single(Scan());

        Assert.Equal(0, RecordingDiskImporter.DefaultChannelId(folder));
        Assert.NotEqual(id, RecordingDiskImporter.DefaultChannelId(folder));
    }

    [Fact]
    public void 對得到頻道的資料夾預設就選好那個頻道()
    {
        var id = AddChannel("攝影機01");
        WriteSegment("攝影機01", Start, size: 1024);

        Assert.Equal(id, RecordingDiskImporter.DefaultChannelId(Assert.Single(Scan())));
    }

    /// <summary>
    /// 畫面每一列的選擇要收斂成實際要寫入的清單：略過的不送、同一資料夾只送一次。
    /// </summary>
    /// <remarks>
    /// 同一顆碟可能同時是「目前根目錄」與「已知舊根目錄」，掃描去重後仍可能在清單裡
    /// 出現兩列同路徑；若兩列都送進匯入，回報的段數會重複計算，操作員看到的數字就對不上。
    /// </remarks>
    [Fact]
    public void 略過的資料夾不匯入且同一資料夾只匯一次()
    {
        var id = AddChannel("攝影機01");
        var folder = Path.Combine(_root, "攝影機01");

        var picked = RecordingDiskImporter.SelectAssignments(
        [
            (folder, 0),
            (folder, id),
            (folder.ToUpperInvariant(), id),
        ]);

        var only = Assert.Single(picked);
        Assert.Equal(folder, only.FolderPath);
        Assert.Equal(id, only.ChannelId);
    }

    /// <summary>
    /// 索引記成 tmp、正式檔卻在磁碟上的段要能匯入成 final。
    ///
    /// 症狀：收尾三步（改名 → 算雜湊 → 寫索引）在最後一步失敗，索引停在 tmp、正式檔好好的。
    /// 回放只讀 final，所以看不到；以前的匯入把 tmp 當成「已索引」跳過，於是怎麼掃都掃不回來。
    /// </summary>
    [Fact]
    public void 被標成tmp的段在正式檔還在時會復活成final()
    {
        var id = AddChannel("攝影機01");
        var path = WriteMp4Segment("攝影機01", Start);
        var repo = new SegmentRepository(_store);
        var segmentId = repo.BeginSegment(id, "main", path, Start);

        var report = Import(Assert.Single(Scan()), id);

        Assert.Equal(1, report.Revived);
        var row = Assert.IsType<SegmentRecord>(repo.Get(segmentId));
        Assert.Equal(SegmentStatus.Final, row.Status);
        // tmp 列的結束時間、大小、時長都是空的，必須由磁碟補上；補 0 的話時間軸畫不出來。
        Assert.Equal(new FileInfo(path).Length, row.SizeBytes);
        Assert.NotNull(row.EndUtc);
        Assert.True(row.EndUtc > row.StartUtc);
        Assert.True(row.DurationSec > 0, "時長必須是正值，否則回放時間軸上沒有這一段");
    }

    /// <summary>
    /// 索引記成 corrupt、正式檔卻在磁碟上的段一樣要能匯入：這是收尾途中失敗留下來的完整錄影，
    /// 不是壞檔。兩者（tmp 與 corrupt）在磁碟上的樣子完全一樣，只差索引寫到哪一步。
    /// </summary>
    [Fact]
    public void 被標成corrupt的段在正式檔是MP4時會復活成final()
    {
        var id = AddChannel("攝影機01");
        var path = WriteMp4Segment("攝影機01", Start);
        var repo = new SegmentRepository(_store);
        var segmentId = repo.BeginSegment(id, "main", path, Start);
        repo.MarkCorrupt(segmentId);

        var report = Import(Assert.Single(Scan()), id);

        Assert.Equal(1, report.Revived);
        Assert.Equal(SegmentStatus.Final, Assert.IsType<SegmentRecord>(repo.Get(segmentId)).Status);
    }

    /// <summary>
    /// corrupt 的檔案若不是 MP4（半截、垃圾、其他程式留下的東西），不能因為「檔案在」就匯入。
    ///
    /// 匯入一段播不出來的影片，是把「看不到」換成「點下去報錯」，而且回放時間軸會多一條永遠
    /// 失敗的段——比維持原狀更難查。
    /// </summary>
    [Fact]
    public void 被標成corrupt而檔案不是MP4時不會被復活()
    {
        var id = AddChannel("攝影機01");
        var path = WriteSegment("攝影機01", Start, size: 4096);
        var repo = new SegmentRepository(_store);
        var segmentId = repo.BeginSegment(id, "main", path, Start);
        repo.MarkCorrupt(segmentId);

        Assert.Empty(Scan());

        var report = Import(
            new RecordingImportFolder(
                Path.Combine(_root, "攝影機01"), "攝影機01", id, 1, 4096, Start, Start),
            id);

        Assert.Equal(0, report.Revived);
        Assert.Equal(SegmentStatus.Corrupt, Assert.IsType<SegmentRecord>(repo.Get(segmentId)).Status);
    }

    private int AddChannel(string name)
    {
        var id = new ChannelRepository(_store).Add(name, "rtsp://127.0.0.1/live");
        return id;
    }

    private IReadOnlyList<RecordingImportFolder> Scan() =>
        new RecordingDiskImporter(new SegmentRepository(_store))
            .Scan([_root], new ChannelRepository(_store).List());

    private RecordingImportReport Import(RecordingImportFolder folder, int channelId) =>
        new RecordingDiskImporter(new SegmentRepository(_store))
            .Import([(folder.FolderPath, channelId)]);

    /// <summary>依錄影端的命名規則寫一個段檔，並把收尾時間設成開始後 <paramref name="durationSeconds"/> 秒。</summary>
    private string WriteSegment(
        string folder,
        DateTime startUtc,
        int size,
        int durationSeconds = 20,
        DateTime? lastWriteUtc = null)
    {
        var dir = Path.Combine(_root, folder, startUtc.ToString("yyyyMMdd"), startUtc.ToString("HH"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"seg-{startUtc:HHmmssfff}.mp4");
        File.WriteAllBytes(path, new byte[size]);
        File.SetLastWriteTimeUtc(path, lastWriteUtc ?? startUtc.AddSeconds(durationSeconds));
        return path;
    }

    /// <summary>
    /// 寫一個「開頭真的是 MP4」的段檔（第一個 box 型別是 <c>ftyp</c>）。
    /// tmp／corrupt 的復活會驗簽章，用全零檔案測不出真實情境。
    /// </summary>
    private string WriteMp4Segment(string folder, DateTime startUtc, int durationSeconds = 20)
    {
        var dir = Path.Combine(_root, folder, startUtc.ToString("yyyyMMdd"), startUtc.ToString("HH"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"seg-{startUtc:HHmmssfff}.mp4");
        var bytes = new byte[256];
        bytes[3] = 0x18;
        System.Text.Encoding.ASCII.GetBytes("ftyp").CopyTo(bytes, 4);
        System.Text.Encoding.ASCII.GetBytes("isom").CopyTo(bytes, 8);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, startUtc.AddSeconds(durationSeconds));
        return path;
    }

    [Fact]
    public void 小時合併檔也會被掃描認得並以探測的時長建列()
    {
        var id = AddChannel("攝影機1");
        var start = new DateTime(2026, 10, 9, 14, 0, 0, DateTimeKind.Utc);
        var dir = Path.Combine(_root, "攝影機1", "20261009", "14");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "merged-140000000.mp4");
        File.WriteAllBytes(path, MakeMp4Bytes());
        // 寫入時刻＝remux 完成的當下（這裡刻意設成 2 小時後）：它不代表內容結尾，
        // 一般的 LastWriteTime 推斷對合併檔不成立，必須走探測。
        File.SetLastWriteTimeUtc(path, start.AddHours(2));

        var probed = new List<string>();
        var importer = new RecordingDiskImporter(
            new SegmentRepository(_store),
            probeDuration: p => { probed.Add(p); return 3600; });

        var folder = Assert.Single(importer.Scan([_root], new ChannelRepository(_store).List()));
        Assert.Equal(1, folder.FileCount);
        Assert.Equal(start, folder.FromUtc);

        importer.Import([(folder.FolderPath, id)]);

        var row = Assert.Single(new SegmentRepository(_store).ListByRange(id, "main", start, start.AddHours(2)));
        Assert.Equal(start, row.StartUtc);
        Assert.Equal(3600, row.DurationSec ?? 0, 1);
        Assert.Contains(probed, p => p.EndsWith("merged-140000000.mp4"));
    }

    /// <summary>
    /// 連續錄影的檔名只有秒級（<c>seg-HHMMSS</c>），毫秒要靠檔案建立時刻補齊——那正是 muxer
    /// 開檔、第一張影格寫入的時刻（與 <c>ContinuousSegmentRecorder.StartOfLiveFile</c> 同一條規則）。
    /// 不補的話，匯入後的起點只有秒級精度，與錄影端即時錨定的值差最多一秒。
    /// </summary>
    [Fact]
    public void 檔名只有秒級時以建立時刻補上毫秒()
    {
        var id = AddChannel("攝影機1");
        var start = new DateTime(2026, 10, 9, 14, 0, 5, DateTimeKind.Utc);
        var created = start.AddMilliseconds(437);

        var dir = Path.Combine(_root, "攝影機1", "20261009", "14");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "seg-140005.mp4");
        File.WriteAllBytes(path, new byte[4096]);
        File.SetCreationTimeUtc(path, created);
        File.SetLastWriteTimeUtc(path, start.AddSeconds(20));

        var importer = new RecordingDiskImporter(new SegmentRepository(_store), probeDuration: _ => 20);
        var folder = Assert.Single(importer.Scan([_root], new ChannelRepository(_store).List()));
        importer.Import([(folder.FolderPath, id)]);

        var row = Assert.Single(new SegmentRepository(_store).ListByRange(id, "main", start.AddMinutes(-1), start.AddMinutes(1)));
        Assert.Equal(created, row.StartUtc);
    }

    /// <summary>
    /// 建立時刻與檔名時間相差很遠時（複製到別台機器的檔案、從 FAT／網路磁碟搬來的檔案，
    /// 建立時刻是複製時間）不能採用建立時刻：那會把整段搬到未來或過去，時間軸上就多出
    /// 一段不存在的錄影。維持檔名推得的時間。
    /// </summary>
    [Fact]
    public void 建立時刻與檔名差很遠時維持檔名時間()
    {
        var id = AddChannel("攝影機1");
        var start = new DateTime(2026, 10, 9, 14, 0, 5, DateTimeKind.Utc);

        var dir = Path.Combine(_root, "攝影機1", "20261009", "14");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "seg-140005.mp4");
        File.WriteAllBytes(path, new byte[4096]);
        File.SetCreationTimeUtc(path, start.AddDays(1)); // 複製時間：隔天
        File.SetLastWriteTimeUtc(path, start.AddSeconds(20));

        var importer = new RecordingDiskImporter(new SegmentRepository(_store), probeDuration: _ => 20);
        var folder = Assert.Single(importer.Scan([_root], new ChannelRepository(_store).List()));
        importer.Import([(folder.FolderPath, id)]);

        var row = Assert.Single(new SegmentRepository(_store).ListByRange(id, "main", start.AddMinutes(-1), start.AddMinutes(1)));
        Assert.Equal(start, row.StartUtc);
    }

    /// <summary>
    /// 匯入時以<b>檔案自己的長度</b>建列，而不是 <c>LastWriteTimeUtc</c> 的差值。
    ///
    /// <para>
    /// 寫入時刻是牆鐘：ffmpeg 收尾的那一刻，攝影機中途卡住多久它就晚多久。實測
    /// <c>seg-005201944.mp4</c> 由寫入時刻推得 74.77 秒、檔案其實只有 35.91 秒（卡了 39 秒），
    /// Windows 睡眠或校時更是整段膨脹成幾千秒（716 段裡 15 段差超過 60 秒，最壞兩段
    /// 7105／7102 秒對 260／250 秒的檔案）。匯入是「把磁碟上的檔案補回索引」——索引記的該是
    /// 影片真的有幾秒，否則時間軸多出幾小時的色塊、方向鍵跳到沒有影像的地方、多路回放每一格
    /// 都在等一個不存在的時刻。
    /// </para>
    /// </summary>
    [Fact]
    public void 匯入時以檔案自身長度建列而不是寫入時間()
    {
        var id = AddChannel("攝影機01");
        // 收尾時間比內容晚 39 秒（攝影機中途卡住），探測到的是真正的 35.91 秒。
        WriteSegment("攝影機01", Start, size: 4096, durationSeconds: 75);
        var folder = Assert.Single(Scan());

        var importer = new RecordingDiskImporter(
            new SegmentRepository(_store),
            probeDuration: _ => 35.91);
        importer.Import([(folder.FolderPath, id)]);

        var row = Assert.Single(new SegmentRepository(_store).ListByRange(
            id, "main", Start.AddMinutes(-1), Start.AddMinutes(2)));

        Assert.Equal(35.91, row.DurationSec!.Value, 3);
        Assert.Equal(35.91, (row.EndUtc!.Value - row.StartUtc).TotalSeconds, 2);
    }

    /// <summary>
    /// 探測不到時退回寫入時刻的推斷，而不是記成零或直接放棄匯入。
    ///
    /// <para>
    /// ffprobe 不在 <c>PATH</c>、檔案被別的程序鎖住、網路磁碟掉線都會讓探測失敗；那時
    /// 「匯入了但時間軸畫不出來」和「沒有匯入」對操作員是同一件事，所以一定要留下一個正值。
    /// </para>
    /// </summary>
    [Fact]
    public void 探測不到的檔案退回寫入時間推斷()
    {
        var id = AddChannel("攝影機01");
        WriteSegment("攝影機01", Start, size: 4096, durationSeconds: 20);
        var folder = Assert.Single(Scan());

        var importer = new RecordingDiskImporter(
            new SegmentRepository(_store),
            probeDuration: _ => null);
        importer.Import([(folder.FolderPath, id)]);

        var row = Assert.Single(new SegmentRepository(_store).ListByRange(
            id, "main", Start.AddMinutes(-1), Start.AddMinutes(1)));

        Assert.Equal(20, row.DurationSec!.Value, 3);
    }

    /// <summary>
    /// 掃描（選資料夾那一步）不會為每一個檔案啟動探測。
    ///
    /// <para>
    /// 掃描只需要檔數與起訖時間，時長是匯入時才算的。實測每段約 90 ms，一個月、十幾台攝影機
    /// 就是幾千次 ffprobe＝好幾分鐘；而操作員只是剛選了一個資料夾，畫面看起來像當掉。
    /// 小時合併檔是例外（它的寫入時刻是 remux 完成當下，推斷一定錯），仍要探測。
    /// </para>
    /// </summary>
    [Fact]
    public void 掃描時不會為每一個檔案啟動探測()
    {
        AddChannel("攝影機01");
        WriteSegment("攝影機01", Start, size: 4096);
        WriteSegment("攝影機01", Start.AddMinutes(1), size: 4096);

        var probed = new List<string>();
        var importer = new RecordingDiskImporter(
            new SegmentRepository(_store),
            probeDuration: p => { probed.Add(p); return 20; });

        var folder = Assert.Single(importer.Scan([_root], new ChannelRepository(_store).List()));

        Assert.Equal(2, folder.FileCount);
        Assert.Empty(probed);
    }

    /// <summary>
    /// 探測拋出例外時只跳過那個檔案，不能讓整批匯入停擺。
    ///
    /// <para>
    /// 真實世界的探測失敗不是「回 null」而是「丟例外」：檔案被獨佔鎖住、路徑超過 MAX_PATH、
    /// 網路磁碟掉線、ffprobe 被防毒軟體攔下。若例外一路往上冒，幾千段的匯入會停在第一段，
    /// 操作員看到的是一個沒有結果的畫面——而且已經寫進索引的那幾段與沒寫的混在一起，重跑也
    /// 分不出來。
    /// </para>
    /// </summary>
    [Fact]
    public void 探測拋出例外不會中斷整批匯入()
    {
        var id = AddChannel("攝影機01");
        var first = WriteSegment("攝影機01", Start, size: 4096, durationSeconds: 20);
        WriteSegment("攝影機01", Start.AddMinutes(1), size: 4096, durationSeconds: 20);
        var folder = Assert.Single(Scan());

        var importer = new RecordingDiskImporter(
            new SegmentRepository(_store),
            probeDuration: p => p == first ? throw new IOException("locked") : 30);
        var report = importer.Import([(folder.FolderPath, id)]);

        Assert.Equal(2, report.Imported);

        var rows = new SegmentRepository(_store)
            .ListByRange(id, "main", Start.AddMinutes(-1), Start.AddMinutes(2))
            .OrderBy(r => r.StartUtc)
            .ToList();
        Assert.Equal(2, rows.Count);
        // 探測失敗那一段退回寫入時刻推斷，仍然要有正的時長。
        Assert.Equal(20, rows[0].DurationSec!.Value, 3);
        Assert.Equal(30, rows[1].DurationSec!.Value, 3);
    }

    /// <summary>開頭真的是 MP4 的最小檔（ftyp box）。</summary>
    private static byte[] MakeMp4Bytes()
    {
        var bytes = new byte[256];
        bytes[3] = 0x18;
        System.Text.Encoding.ASCII.GetBytes("ftyp").CopyTo(bytes, 4);
        System.Text.Encoding.ASCII.GetBytes("isom").CopyTo(bytes, 8);
        return bytes;
    }
}
