namespace HeliVMS.Shared.Models;

/// <summary>串流種類。</summary>
public enum StreamKind
{
    /// <summary>主流（高解析）。</summary>
    Main,

    /// <summary>次流（低解析、省頻寬）。</summary>
    Sub,
}

/// <summary>錄影模式（§15.1 依觸發模式）。</summary>
public enum RecordingMode
{
    /// <summary>全時錄影。</summary>
    Always,

    /// <summary>依排程錄影。</summary>
    Scheduled,

    /// <summary>事件觸發錄影。</summary>
    Event,

    /// <summary>手動錄影。</summary>
    Manual,
}

/// <summary>錄影區段狀態（§4：final／tmp／corrupt／missing）。</summary>
public enum SegmentStatus
{
    /// <summary>錄製中（暫存檔）。</summary>
    Temporary,

    /// <summary>已完成（正式檔）。</summary>
    Final,

    /// <summary>異常（檔案損壞／未正常收尾）。</summary>
    Corrupt,

    /// <summary>
    /// 索引有列、磁碟上的檔案已不存在（外部刪除、磁碟換掉等）。
    /// <para>
    /// 與 <see cref="Corrupt"/> 分開，是為了讓回放能說清楚「東西不見了」而不是「東西壞了」，
    /// 也讓用量統計與汰除候選自動排除它——它不佔任何磁碟空間，繼續算成用量只會讓操作員
    /// 看著「磁碟滿了」卻找不到東西刪。
    /// </para>
    /// </summary>
    Missing,

    /// <summary>已汰除（配額清理）。</summary>
    Retired,
}

/// <summary>頻道資訊（§4 channels 表）。</summary>
public sealed class ChannelInfo
{
    public int Id { get; init; }

    public int? DeviceId { get; init; }

    public string Name { get; init; } = string.Empty;

    /// <summary>主流位址（RTSP URL）。</summary>
    public string MainStreamUrl { get; init; } = string.Empty;

    /// <summary>次流位址。</summary>
    public string SubStreamUrl { get; init; } = string.Empty;

    /// <summary>視訊編碼（h264／h265）。</summary>
    public string Codec { get; init; } = "h264";

    public bool AudioEnabled { get; init; } = true;

    /// <summary>音訊錄製方式（aac 轉碼／copy／none）。</summary>
    public string AudioEncoder { get; init; } = "copy";

    /// <summary>
    /// 這台攝影機允許現場收音（監看牆與回放出現喇叭圖示、可點開聲音）。
    /// </summary>
    /// <remarks>
    /// 預設<b>關閉</b>：現場收音是「這台有麥克風、而且操作員要聽」的明確宣告，不是每台
    /// 攝影機的預設能力。它不影響錄影——錄影仍依碼流本身有沒有音訊軌決定（<see cref="AudioEnabled"/>
    /// 是聲音事件感測器用的，兩件事不能混在一起）。
    /// </remarks>
    public bool ListenEnabled { get; init; }

    /// <summary>
    /// 現場收音的音量（0–100，預設 100）。QC_Live 的 <c>CameraVolume</c> 對齊：
    /// 每台攝影機各記各的，點喇叭時套用；0＝這台靜音但不等於關閉收音
    /// （<see cref="ListenEnabled"/> 才是收音開關）。
    /// </summary>
    public int ListenVolume { get; init; } = 100;

    /// <summary>
    /// 這台攝影機支援對講（有喇叭）：主機可以把麥克風的聲音送過去，畫面右下角出現麥克風圖示。
    /// </summary>
    /// <remarks>
    /// 與 <see cref="ListenEnabled"/>（聽攝影機）是兩個方向、兩個開關。預設關閉：對講通道的位址
    /// 各廠牌不同，貿然對不支援的攝影機開回傳通道只會「連上了卻沒聲音」。
    /// </remarks>
    public bool TalkEnabled { get; init; }

    public bool MotionEnabled { get; init; }

    public double MotionSensitivity { get; init; } = 0.5;

    /// <summary>
    /// 移動偵測區域遮罩（§41）：64 個 hex 字元的 16×16 網格（見 <c>MotionMask</c>）；
    /// <c>null</c>／空白＝全幅偵測（與原本相同）。
    /// </summary>
    public string? MotionMask { get; init; }

    public RecordingMode RecordingMode { get; init; } = RecordingMode.Always;

    public bool Enabled { get; init; } = true;

    /// <summary>
    /// 指定此頻道固定顯示在監看區第幾格（0 基；null＝未指定，依建立順序自動排）。
    /// </summary>
    /// <remarks>
    /// 只影響監看格位，不影響錄影或查詢。使用者介面以 1 基顯示（第 1 格＝0）。
    /// </remarks>
    public int? DisplayCell { get; init; }
}

/// <summary>錄影區段索引記錄（§4 segments 表）。</summary>
public sealed class SegmentRecord
{
    public long Id { get; init; }

    public int ChannelId { get; init; }

    /// <summary>來源串流（main／sub）。</summary>
    public string Stream { get; init; } = "main";

    public DateTime StartUtc { get; init; }

    public DateTime? EndUtc { get; init; }

    public string FilePath { get; init; } = string.Empty;

    public long SizeBytes { get; init; }

    public double? DurationSec { get; init; }

    /// <summary>容器格式。</summary>
    public string Format { get; init; } = "mp4";

    public SegmentStatus Status { get; init; } = SegmentStatus.Final;

    /// <summary>檔案 SHA-256（§11.5 防竄改）。</summary>
    public string? Sha256 { get; init; }

    public string Tier { get; init; } = "hot";

    public string? OriginPath { get; init; }

    /// <summary>
    /// 損壞段的失敗原因（<c>status='corrupt'</c> 時由錄影端寫入；已遮掉帳密、單行、最長 200 字）。
    /// 收尾成功或復活成 final 時會清掉——final 段是能播的檔案，留著舊原因等於指控好檔案。
    /// </summary>
    public string? FailureReason { get; init; }
}