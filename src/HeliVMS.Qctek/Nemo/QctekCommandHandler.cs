using HeliVMS.Qctek.Live;

namespace HeliVMS.Qctek.Nemo;

/// <summary>QCTek 相容層回應 NEMO 命令所需的裝置資訊與能力。</summary>
public interface IQctekDeviceContext
{
    /// <summary>對 CMS 宣告的產品名（QCV8001 回報 <c>QCV8001</c>）。</summary>
    string ServerVersion { get; }

    /// <summary>頻道數（<c>GET_NCHANNEL</c>；<c>GET_AUTH_USER</c> 的權限筆數）。</summary>
    int ChannelCount { get; }

    /// <summary>頻道名稱（依頻道順序；<c>GET_CONFIG_QCTEK</c> 的每筆記錄用）。</summary>
    IReadOnlyList<string> ChannelNames { get; }

    /// <summary>每頻道最大串流數（<c>GET_MAX_STREAM_NUM</c>；QCV8001 慣例為 2）。</summary>
    int MaxStreams { get; }

    /// <summary>是否提供 VNC（<c>CHECK_VNC_VERSION</c>；QCV8001 內建 TightVNC）。</summary>
    bool HasVnc { get; }

    /// <summary>
    /// 驗證 CMS 的登入（<c>CONNECT</c>／<c>ALARM_REQUEST</c> 內含的 user＋密碼原文）。
    /// 密碼已由 <see cref="QctekPassword.Decode"/> 解出；<c>guest</c>／<c>test</c>
    /// 字面預設也走這裡（由實作決定是否接受）。
    /// </summary>
    bool TryAuthenticate(string user, string password);

    /// <summary>
    /// 使用者是否存在且可用（<c>QCV8001_AUTH</c> 挑戰交換後唯一的驗證）。
    /// <para>
    /// QCTek 的 digest 無法驗證（見 <see cref="QctekSession"/> 的安全說明），所以這裡
    /// <b>不是</b>密碼驗證；本機未啟用登入驗證時應回 <c>true</c>（與
    /// <see cref="TryAuthenticate"/> 的政策一致）。
    /// </para>
    /// </summary>
    bool IsKnownUser(string user);

    /// <summary>
    /// 開一路即時影像的 H.264 來源（Annex-B 基本流；<see cref="QctekLiveSession"/> 消費）。
    /// <para>
    /// <paramref name="channelIndex"/> 是 QCV8001 的 0-based 頻道號（keepalive 位圖的
    /// bit i）；<paramref name="subStream"/>：0＝主碼流、1＝子碼流（QCC keepalive 的
    /// stream type 欄位；子碼流未設定時實作應退回主碼流）。頻道不存在或無法建立
    /// （ffmpeg 不在、攝影機離線）時回 <c>null</c>——live 迴圈對該頻道每秒回狀態幀
    /// 0x8002，不會再對同一頻道立刻重試。
    /// </para>
    /// </summary>
    IQctekLiveSource? CreateLiveSource(int channelIndex, int subStream);

    /// <summary>查詢某頻道在某月的「每天有無錄影」：31 個元素（索引 0 對應 1 日）。</summary>
    IReadOnlyList<bool> GetRecordingMonthDays(int channelIndex, int year, int month);

    /// <summary>
    /// 查詢「本地某一天、所有頻道」的小時遮罩：索引 = channel×24 + hour（32 頻道），
    /// 每 byte 非 0 即該頻道在該小時有錄影。CATALOG 一次請求就是整個矩陣
    /// （QCC 只送頻道 0＝32 頻道群組，用一次回應填滿頻道 × 小時矩陣，
    /// 見 <see cref="QctekPlaybackPayloads.Catalog"/> 的證據註記）。
    /// </summary>
    IReadOnlyList<byte> GetRecordingDayHourMatrix(int year, int month, int day);

    /// <summary>找「fromUtc 之後（含）」的第一個錄影段；找不到回 null。</summary>
    QctekPlaybackSegment? FindSegmentFrom(int channelIndex, DateTime fromUtc);

    /// <summary>找「含 fromUtc」的錄影段（從段開頭播）——回放跳轉/續播用。</summary>
    QctekPlaybackSegment? FindSegmentCovering(int channelIndex, DateTime fromUtc);

    /// <summary>
    /// 找「本小時真的還有畫面」的第一段（<c>OPENFILE/OPENSECOND</c> 的可播範圍起點）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 不能只用 <see cref="FindSegmentCovering"/>：索引的段尾是「起點＋探測長度」，
    /// 檔案最後一格可能早幾十毫秒，於是<b>上一小時的段</b>看起來覆蓋整點、內容卻在
    /// 整點前就播完（實測 攝影機10 2026-12-04 04:00Z：索引 end 04:00:00.056、
    /// 檔案最後一格 03:59:59.989）。只問那一種查詢就會把<b>這一小時有錄影</b>判成
    /// <c>FAIL</c>——QCC 的目錄照樣是藍色方格，點下去卻永遠沒有畫面，兩邊日誌乾淨。
    /// </para>
    /// <para>
    /// 判定規則只有 <see cref="QctekPlaybackWindow.FirstInHour"/> 一份：實作要列出與整點
    /// 相交的候選段（含<b>起點在整點之前</b>的那一段），交給它逐一以檔案的內容終點判定，
    /// 回第一個命中的段；這一小時真的沒有錄影才回 <c>null</c>。
    /// </para>
    /// </remarks>
    QctekPlaybackSegment? FindSegmentInHour(int channelIndex, DateTime hourStartUtc);

    /// <summary>
    /// 該頻道<b>最新</b>一段錄影的起點（UTC）；這個頻道沒有任何錄影時回 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 給 <c>OPENSECOND</c> 的 epoch 日期救援用：QCC 在「沒有選日期」的狀態下會送
    /// <c>1970 1 1 &lt;hour&gt;</c>（2026-12-05 00:23 遠端實測：每 3 秒一輪、輪流頻道
    /// 0–6、時 9→8），照實回 <c>FAIL</c> 的話操作員看到的是永遠播不了的畫面。
    /// </para>
    /// </remarks>
    DateTime? LatestRecordingUtc(int channelIndex);

    /// <summary>
    /// 事件查詢（<c>SEARCH_EVENT</c>）：回第 <paramref name="offset"/> 筆起、最多
    /// <paramref name="limit"/> 筆，並附「符合條件的總筆數」——CMS 用總筆數算頁數，
    /// 不是用本頁筆數。
    /// <para>
    /// <see cref="QctekEventSearchRequest.FromLocal"/>／<see cref="QctekEventSearchRequest.ToLocal"/>
    /// 是<b>本地</b>時間（CMS 端就是本地時間），實作負責換成 UTC 查詢；
    /// <see cref="QctekEventSearchRequest.ChannelIndex"/> 負值＝全部頻道。
    /// </para>
    /// </summary>
    QctekEventPage SearchEvents(QctekEventSearchRequest query, int offset, int limit);

    /// <summary>
    /// 開一路「錄影檔回放」的 H.264 來源（Annex-B；回放幀流用）。路徑無效或
    /// ffmpeg 不可用時回 null。<paramref name="seekSeconds"/> 是段內起始偏移
    /// （SEEKFILE 落點）：0＝從段頭播；大於 0 時實作應交給 ffmpeg 的 <c>-ss</c>
    /// （輸入端索引快轉）——上層的 frame-time 快轉只處理不到一個 GOP 的殘餘。
    /// </summary>
    IQctekLiveSource? CreatePlaybackSource(string filePath, double seekSeconds);

    /// <summary>
    /// PTZ 控制器（<c>PTZ_Connect</c> 與其後的 raw 命令迴圈用）。
    /// <para>
    /// 預設 <c>null</c>＝這個部署沒有接 ONVIF PTZ，<c>PTZ_Connect</c> 一律回
    /// <c>FAILED</c>（QCC 的 PTZ 面板顯示不支援）。用 default interface member
    /// 是為了不讓每一份測試假物件都被迫實作它——那些假物件測的是別的命令。
    /// </para>
    /// </summary>
    QctekPtzController? Ptz => null;

    /// <summary>
    /// 版本握手（<c>HELIVMS_BUILD</c>，HeliVMS 專用、不是 QCV8001 的命令）要回答的身分：
    /// 版本、建置時刻、啟動時刻，空白分隔。預設 <c>null</c>＝這個部署沒有接上身分，命令回
    /// <c>FAIL</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 為什麼需要一條線路命令：遠端主機只開 5170（NEMO 與 HTTP 共用同一個埠），沒有系統匣、
    /// 也沒有檔案通道，於是「遠端跑的是哪一輪建置」只能從行為推——而那個推論在有 bug 的
    /// 版本上永遠是錯的（發布目錄裡那一份實測落後 main 十一輪，行為與最新版一模一樣）。
    /// 桌面版把建置時刻寫進系統匣提示；這裡給遠端一個同樣的答案。
    /// </para>
    /// <para>
    /// QCC 從不送這條命令，所以它不影響任何既有流程。三種結果各自有意義：
    /// <b>沒有回應</b>＝這個版本還沒有這條命令（就是舊版）；
    /// <c>FAIL</c>＝新版但主機沒接上身分（接線漏了）；
    /// <c>OK &lt;版本&gt; &lt;建置&gt; &lt;啟動&gt;</c>＝完整答案。時間是 UTC 的
    /// <c>yyyy-MM-ddTHH:mm:ssZ</c>，讀不到就是 <c>-</c>（不猜）。
    /// </para>
    /// </remarks>
    string? BuildInfo => null;
}

/// <summary>
/// NEMO 命令 → 線路回應位元組的純函式派送器（不含任何網路 I/O 與認證狀態）。
/// </summary>
/// <remarks>
/// <para>
/// 命令集、回應文字與<b>每條命令各自的框法</b>由 QCTek QCV8001 的 <c>QC_Server</c>
/// NEMO 派送器、以及 QCC ↔ 真機的黃金抓包（<c>golden.pcapng</c>）雙向還原。
/// 框法的四種型式見 <see cref="QctekReply"/>；不要把它們統一成一種——真機不是統一的。
/// </para>
/// <para>
/// 認證挑戰不由這裡產生：<see cref="QctekSession"/> 先攔下需要授權的命令、完成
/// <c>QCV8001_AUTH_SENDCODE</c> 交換後，才把原本的命令送進來。所以本類別對
/// <c>GET_CONFIG_QCTEK</c> 等命令永遠回「已授權」的 payload。
/// </para>
/// </remarks>
public static class QctekCommandHandler
{
    /// <summary>回傳完整線路回應；<c>null</c>＝未知命令，不回應。</summary>
    public static byte[]? Handle(QctekRequest request, IQctekDeviceContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var command = request.Command;
        var framed = request.IsFramed;

        if (command.StartsWith("CHECK_SERVER_VERSION", StringComparison.Ordinal))
        {
            return Text(request, $"OK {context.ServerVersion} ", withNul: true);
        }

        // HeliVMS 的版本握手：QCV8001 沒有這條命令，QCC 也從不送它——它存在只為了回答
        // 「遠端跑的是哪一輪建置」。三種結果的語意見 IQctekDeviceContext.BuildInfo：
        // 不回＝舊版（還不認識這條命令）、FAIL＝新版但沒接上身分。
        if (command.StartsWith("HELIVMS_BUILD", StringComparison.Ordinal))
        {
            var identity = context.BuildInfo;
            return Text(request, identity is null ? "FAIL " : $"OK {identity} ", withNul: true);
        }

        if (command.StartsWith("CONNECT ", StringComparison.Ordinal))
        {
            return HandleConnect(request, context);
        }

        if (command.StartsWith("ALARM_REQUEST ", StringComparison.Ordinal))
        {
            return HandleAlarmRequest(request, context);
        }

        if (command.StartsWith("CHECK_VNC_VERSION", StringComparison.Ordinal))
        {
            // VNC 未提供時回 FAIL：CMS 才不會後續去連一個不存在的 RFB 埠。
            var text = context.HasVnc ? "OK TVNC_2.7.10 " : "FAIL ";
            return framed ? QctekReply.FramedWithNul(text) : QctekReply.Raw(text);
        }

        if (command.StartsWith("GET_NCHANNEL", StringComparison.Ordinal))
        {
            return Text(request, $"OK {context.ChannelCount} ", withNul: false);
        }

        if (command.StartsWith("GET_MAX_STREAM_NUM", StringComparison.Ordinal))
        {
            // 真機的 framed 回應只寫 strlen("OK %d ") 個位元組，沒有結尾 NUL。
            return Text(request, $"OK {context.MaxStreams} ", withNul: false);
        }

        if (command.StartsWith("ALARM_ISALIVE", StringComparison.Ordinal))
        {
            // 真機依「該 CMS IP 是否還有警報訂閱」回答；HeliVMS 一律接受訂閱，
            // 所以一律 ALIVE（QCC 只用它決定要不要重送 ALARM_REQUEST）。
            return Text(request, "ALIVE ", withNul: true);
        }

        if (command.StartsWith("ALARM_CANCEL", StringComparison.Ordinal))
        {
            return Text(request, "OK ", withNul: true);
        }

        if (IsSilentHeartbeat(command))
        {
            // 真機 QC_RM_Alarm（FUN_180004830 → FUN_180005f10）收到 ALARM_HELLO 時只把
            // 回應緩衝區首位寫 0（空字串），線路上等於 0 bytes；QCC 端（qc_alarm
            // FUN_180015620）送出後只累加計數，**從不讀回應**。
            // 所以這裡必須回 null（不送位元組），不能回一個空的 NEMO 框——多送一框會被
            // 客戶端當成「下一條命令的回應」，之後每一條命令的回應就全部錯位一格，
            // 症狀是「連得上、命令都送得出去、但畫面與清單全空」，兩邊日誌都乾淨。
            return null;
        }

        if (command.StartsWith("GET_LIVE_START", StringComparison.Ordinal))
        {
            // 即時影像交棒：用戶端（dvrProxy_live::AfterAuthorization）只檢查前兩個字元
            // "OK"，但之後立刻在「同一條連線」上改讀 0x90-byte keepalive 與 FRAM——回應
            // 的長度必須是剛好 4 bytes（"OK "＋NUL，黃金抓包 4f4b2000）。多一個或少一個
            // 位元組，客戶端的 keepalive 解析就會錯位，症狀是「即時影像永遠連不上」。
            return Text(request, "OK ", withNul: true);
        }

        if (command.StartsWith("GET_MONTH_DATE", StringComparison.Ordinal))
        {
            return HandleMonthDate(request, context);
        }

        if (command.StartsWith("CATALOG", StringComparison.Ordinal))
        {
            return HandleCatalog(request, context);
        }

        if (command.StartsWith("OPENFILE", StringComparison.Ordinal) ||
            command.StartsWith("OPENSECOND", StringComparison.Ordinal))
        {
            return HandleOpenFile(request, context);
        }

        if (command.StartsWith("SEEKFILE", StringComparison.Ordinal) ||
            command.StartsWith("CLOSEFILE", StringComparison.Ordinal))
        {
            // 檔案模式命令：交棒到回放通道後由 QctekPlaybackSession 處理（SEEK 重定位、
            // CLOSE 回到命令模式）。留在命令模式時收到（實測：OPENSECOND 回 FAIL 之後
            // QCC 會補送 CLOSEFILE 收尾）正確答案是「0 bytes」。
            // 事證（QC_IPCAM_Aver，五個送出點：~dvrProxy_pb、GetMonthDate、GetCatalog、
            // PlaybackAutuor、CheckFileOpened）：send 之後立刻把 handle 設成 -1，
            // **沒有為它設 pending（+0x28），也沒有任何讀取路徑**——多回一個 OK 會讓
            // 下一道 CATALOG／OPENSECOND 拿到上一道的回應，整條連線錯位一格。
            return null;
        }

        // 二進位回應一律用 NEMO 框（真機如此，與請求是 raw 或 framed 無關）。
        if (command.StartsWith("GET_CONFIG_QCTEK", StringComparison.Ordinal))
        {
            return QctekReply.FramedBinary(QctekPayloads.Config(context.ChannelNames));
        }

        if (command.StartsWith("GET_AUTH_USER", StringComparison.Ordinal))
        {
            // 位移 20 是機種容量常數，不是實際頻道數：真機（黃金 authuser.bin）在
            // 1 個頻道的裝置上也回 36（QCV8001 的路數），QCC 以它初始化權限表——
            // 回實際頻道數會讓 QCC 的即時影像在授權後立刻關線（ReadDVR 視為權限
            // 不完整）。
            return QctekReply.FramedBinary(QctekPayloads.AuthUser(36));
        }

        if (command.StartsWith("GET_IOCONFIG", StringComparison.Ordinal))
        {
            return QctekReply.FramedBinary(QctekPayloads.IoConfig());
        }

        return null;
    }

    /// <summary>
    /// 已知、但真機連一個位元組都不回應的命令（CMS 的週期性心跳）。
    /// <para>
    /// 目前只有 <c>ALARM_HELLO &lt;n&gt; =&lt;server&gt;</c>：QCC 每 5 秒送一次，單一工作階段
    /// 實測 1,341 次。它與「未知命令」在線路上同樣不回覆，但意義完全相反——把心跳當成
    /// 缺命令去補，等於自己製造一個協定錯位。所以要能分辨，見
    /// <c>NemoSessionLoop</c> 的記錄方式。
    /// </para>
    /// </summary>
    public static bool IsSilentHeartbeat(string command)
        => QctekRequest.Raw(command).Verb is "ALARM_HELLO";

    /// <summary>
    /// 已知、但真機<b>不回任何位元組</b>的命令（與心跳同類，但理由不同）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>SEEKFILE</c>／<c>CLOSEFILE</c> 屬於「檔案模式」命令：在回放通道內由
    /// <see cref="Live.QctekPlaybackSession"/> 處理；如果它們出現在命令模式（實測
    /// 2026-12-15 17:01：<c>OPENSECOND</c> 回 FAIL 之後 QCC 同一個封包內補送
    /// <c>CLOSEFILE</c> 收尾），正確答案就是 0 bytes。
    /// </para>
    /// <para>
    /// 事證：<c>QC_IPCAM_Aver</c> 的五個送出點（<c>~dvrProxy_pb</c>、<c>GetMonthDate</c>、
    /// <c>GetCatalog</c>、<c>PlaybackAutuor</c>、<c>CheckFileOpened</c>）都是「送出後立刻把
    /// handle（+0x4c）設成 -1，接著送下一道命令」，沒有任何一處為它設 pending（+0x28）
    /// 或讀取回應。回一個 <c>OK</c> 會被當成下一道 CATALOG／OPENSECOND 的回應，之後
    /// 整條連線的每一道命令都錯位一格——畫面與清單全空，兩邊日誌都乾淨。
    /// </para>
    /// </remarks>
    public static bool IsSilentNoReply(string command)
    {
        var verb = QctekRequest.Raw(command).Verb;
        return verb is "SEEKFILE" or "CLOSEFILE";
    }

    /// <summary>keepalive 交棒時在診斷記錄裡用的命令名（<c>QctekSession</c> 的
    /// live 交棒結果帶這個名字；它不是線路上的文字命令，只出現在日誌）。</summary>
    public const string KeepAliveCommandName = "QCTEK_RM (keepalive)";

    /// <summary>
    /// 這條命令是否必須先完成 <c>QCV8001_AUTH</c> 挑戰交換。
    /// <para>
    /// 只有黃金抓包證明需要的命令才列入。<c>GET_IOCONFIG</c> 在同一次對話中<b>沒有</b>
    /// 挑戰，直接回二進位——把它一併擋下會讓 QCC 卡在等挑戰。
    /// </para>
    /// </summary>
    public static bool RequiresAuthorization(QctekRequest request)
        => request.Verb is "GET_CONFIG_QCTEK" or "GET_AUTH_USER" or "GET_LIVE_START"
            or "OPENFILE" or "OPENSECOND";

    /// <summary>
    /// 這條命令是否為 <c>GET_LIVE_START</c>（即時影像）：成功回覆後，同一條連線
    /// 就交給 <see cref="QctekLiveSession"/> 接手（不再回文字命令）。
    /// </summary>
    public static bool IsLiveStart(QctekRequest request)
        => request.Verb == "GET_LIVE_START";

    /// <summary>這條命令是否為回放開檔（OPENFILE/OPENSECOND）：成功回覆後交棒到回放通道。</summary>
    public static bool IsPlaybackStart(QctekRequest request)
        => request.Verb is "OPENFILE" or "OPENSECOND";

    /// <summary>
    /// 這條命令是否為 <c>PTZ_Connect</c>（開一條 PTZ 連線）。
    /// <para>
    /// 真機的 <c>PTZ_Connect</c> <b>不經</b> <c>QCV8001_AUTH</c> 挑戰：它自己就是
    /// 「開一條新連線」的請求，成功回覆之後同一條連線改成 raw PTZ 命令迴圈。
    /// 把它放進 <see cref="RequiresAuthorization"/> 會讓 QCC 的 PTZ 面板永遠停在
    /// 「連線中」，而兩邊日誌都乾淨。
    /// </para>
    /// </summary>
    public static bool IsPtzConnect(QctekRequest request)
        => request.Framing == QctekFraming.Raw
           && QctekPtzCommand.Parse(request.Command).Action == QctekPtzAction.Connect;

    /// <summary><c>PTZ_Connect</c> 的 0-based 頻道號（<c>atoi</c> 語意；讀不懂＝0）。</summary>
    public static int PtzChannel(QctekRequest request)
        => QctekPtzCommand.Parse(request.Command).Argument;

    /// <summary>
    /// <c>PTZ_Connect &lt;ch&gt;</c> 的回覆：成功是 <c>"OK &lt;autopan&gt; 0 &lt;speed&gt;
    /// &lt;presets&gt; "</c>＋NUL，失敗是 <c>"FAILED"</c> 共 7 bytes、<b>無</b> NUL。
    /// </summary>
    /// <param name="request">原始的 <c>PTZ_Connect</c> 命令（參數是頻道號）。</param>
    /// <param name="context">裝置資訊（提供 <see cref="IQctekDeviceContext.Ptz"/>）。</param>
    /// <param name="accepted">
    /// 是否成功。只有成功才交棒到 <see cref="QctekPtzSession"/>；失敗時客戶端看到回應
    /// 的第一個字元不是 <c>'O'</c> 就自己關線，留在 NEMO 狀態機反而會卡住那條連線。
    /// </param>
    public static byte[] HandlePtzConnect(
        QctekRequest request,
        IQctekDeviceContext context,
        out bool accepted)
    {
        var state = context.Ptz?.Connect(PtzChannel(request));
        if (state is null || !state.Value.Supported)
        {
            accepted = false;
            return QctekReply.RawExact("FAILED");
        }

        accepted = true;
        var s = state.Value;
        // 真機 QC_Server FUN_180007d90：FUN_180001030(local_148, "OK %d 0 %d %d ",
        // AutoPan, Speed+1, GetPresets) 之後寫 strlen+1 bytes——NUL 是回應的一部分。
        return QctekReply.Raw($"OK {(s.AutoPan ? 1 : 0)} 0 {s.Speed} {s.PresetCount} ");
    }

    /// <summary>
    /// OPENFILE/OPENSECOND 的起播時刻（UTC）。OPENSECOND 實捕帶有小時
    /// （<c>OPENSECOND 0 2026 11 22 23 ...</c>），SEEKFILE 的 ms 值加在這個小時的
    /// 00:00:00 上可精確對齊日誌時刻；缺少小時時退回 0。
    /// <para>
    /// CATALOG/MONTH_DATE 的矩陣以本機時區標記（與裝置端 LocalSpan 同口徑），
    /// QCC 從那份矩陣選出的日/時也是本地時間；這裡轉成 UTC 供 segment 查詢與
    /// SEEKFILE 基準使用。
    /// </para>
    /// </summary>
    public static DateTime PlaybackStartUtc(QctekRequest request)
        => QctekPlaybackRequest.Parse(ExtractNumbers(request.Command)) is { } q
            ? TimeZoneInfo.ConvertTimeToUtc(
                new DateTime(q.Year, q.Month, q.Day, q.Hour, 0, 0, DateTimeKind.Unspecified))
            : default;

    /// <summary>OPENFILE 的 0-based 頻道號（參數解析；未解析出時 0）。</summary>
    public static int PlaybackChannel(QctekRequest request)
        => QctekPlaybackRequest.Parse(ExtractNumbers(request.Command))?.ChannelIndex ?? 0;

    private static readonly System.Text.RegularExpressions.Regex NumberRegex =
        new(@"-?\d+", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static int[] ExtractNumbers(string command)
        => NumberRegex.Matches(command)
            .Select(m => int.TryParse(m.Value, out var n) ? n : int.MaxValue)
            .Where(n => n != int.MaxValue)
            .ToArray();

    private static byte[] Text(QctekRequest request, string text, bool withNul)
        => request.IsFramed
            ? (withNul ? QctekReply.FramedWithNul(text) : QctekReply.Framed(text))
            : QctekReply.Raw(text);

    /// <summary>
    /// <c>GET_MONTH_DATE</c>：月曆查詢（哪些天有錄影）。回應為 NEMO 框
    /// （payload 0x40："OK"＋位移 0x10 起 12 個 u32 的 MONTHDAYSTATE 點陣圖）。
    /// </summary>
    private static byte[]? HandleMonthDate(QctekRequest request, IQctekDeviceContext context)
    {
        var query = QctekPlaybackRequest.Parse(ExtractNumbers(request.Command));
        if (query is null)
        {
            return QctekReply.FramedBinary(QctekPlaybackPayloads.MonthDate([]));
        }

        var days = context.GetRecordingMonthDays(query.ChannelIndex, query.Year, query.Month);
        return QctekReply.FramedBinary(QctekPlaybackPayloads.MonthDate(days));
    }

    /// <summary>
    /// <c>CATALOG</c>：某一天「所有頻道 × 24 小時」矩陣查詢。回應為 NEMO 框
    /// （payload 0x314），+0x10 恆為 0x20（32 筆記錄）、+0x14 起每筆 24 byte，
    /// 記錄索引＝頻道（第 4 個參數是 32 頻道群組號；QCC 對 ≤32 頻道的裝置
    /// 恆送 0，群組 &gt; 0 沒有頻道，回全零）。證據見
    /// <see cref="QctekPlaybackPayloads.Catalog"/> 的註記。
    /// </summary>
    private static byte[]? HandleCatalog(QctekRequest request, IQctekDeviceContext context)
    {
        var query = QctekPlaybackRequest.Parse(ExtractNumbers(request.Command));
        if (query is null)
        {
            return QctekReply.FramedBinary(QctekPlaybackPayloads.Catalog([]));
        }

        // 第 4 個參數是「頻道/32」的群組號（參考伺服器以 channel>>5 選群組物件）。
        // 目前裝置頻道數 &lt; 32，只有群組 0 有內容；群組 &gt; 0 的 32 個頻道都不存在。
        var hours = query.ChannelIndex == 0
            ? context.GetRecordingDayHourMatrix(query.Year, query.Month, query.Day)
            : new byte[768];
        return QctekReply.FramedBinary(QctekPlaybackPayloads.Catalog(hours));
    }

    /// <summary>
    /// <c>OPENFILE/OPENSECOND</c>：回放開檔（經挑戰授權）。成功回
    /// <c>"OK ft1_hi ft1_lo ft2_hi ft2_lo \0"</c>（兩個 Windows FILETIME：可播範圍的
    /// 起點＝要求的整點（或第一段錄影所在的**整分鐘**，取較晚者）、終點＝當前小時的
    /// 現在／過去小時的整點後一小時；語意與格式見 <see cref="QctekPlaybackPayloads.OpenFileOk"/>），
    /// 之後同一條連線交棒到回放幀流（QctekSession 以 Playback 標記驅動）。段必須與要求的
    /// 本地小時相交（<see cref="QctekPlaybackWindow.IntersectsHour"/>），且起點不得晚於終點；
    /// 找不到段或範圍矛盾都回 <c>"FAIL "</c>（QCC 端 FailProcessPb(-0xf) 同款失敗路徑）。
    /// </summary>
    private static byte[]? HandleOpenFile(QctekRequest request, IQctekDeviceContext context)
    {
        var query = QctekPlaybackRequest.Parse(ExtractNumbers(request.Command));
        if (query is null)
        {
            return QctekReply.Raw("FAIL ");
        }

        // CATALOG/MONTH_DATE 矩陣以本機時區標記；QCC 回傳的日/時也是本地時間，
        // 轉成 UTC 後才能對齊 segments.start_time/end_time（UTC）。
        var hourStart = TimeZoneInfo.ConvertTimeToUtc(
            new DateTime(query.Year, query.Month, query.Day, query.Hour, 0, 0, 0, DateTimeKind.Unspecified));

        // QCC 在「沒有選日期」的狀態下會送 epoch 日期（1970-01-01，2026-12-05 00:23 遠端
        // 實測：每 3 秒一輪、輪流頻道、時 9→8）。照實回 FAIL 的話，操作員看到的是「這台
        // 永遠播不了」，而 QCC 也不會自己換成真的日期——所以把 epoch 解讀成「我要看最新
        // 的錄影」，改查該頻道最新一段的整點。真日期（>= 2000 年）完全不受影響。
        if (query.Year < 2000)
        {
            var latest = context.LatestRecordingUtc(query.ChannelIndex);
            if (latest is null)
            {
                return QctekReply.Raw("FAIL ");
            }

            hourStart = new DateTime(
                latest.Value.Year, latest.Value.Month, latest.Value.Day, latest.Value.Hour,
                0, 0, DateTimeKind.Utc);
        }

        var segment = context.FindSegmentInHour(query.ChannelIndex, hourStart);
        // 只收「本小時真的有畫面」的段。FindSegmentInHour 以檔案最後一格判定相交，
        // 所以「上一小時的段」即使索引段尾越過整點也會被跳過、改用整點後的第一段；
        // 反過來，FindSegmentFrom 往後找 7 天拿到的別小時段也一律拒絕——CATALOG 沒有
        // 藍色方格的小時若照單全收，會回「ft1 晚於 ft2」的矛盾範圍（實測 2026-11-30
        // ch3 選 08 時拿到 02:36Z 的段），QCC 第一幀就關連線。
        if (segment is null || !QctekPlaybackWindow.IntersectsHour(segment, hourStart))
        {
            return QctekReply.Raw("FAIL ");
        }

        // 可播範圍起點必須是「有錄影的那一分鐘的整分」，不是段的精確起點。
        // QC_RM_Player.dll FUN_180002800 的預捲閘是嚴格 `<`：FRAM 時刻必須晚於
        // OPENSECOND 回報的起點才會啟動。回段起點（含秒/毫秒）時第一格恰好等於
        // 起點，預捲永不啟動，QCC 收十幾格後自己關連線，日志只剩 access_remote.cpp(L:75)。
        // 參考 QC_Server.dll 的公式也是 `整點 + 分鐘偏移×60`，沒有秒/毫秒。
        var minuteStart = new DateTime(
            segment.StartUtc.Year, segment.StartUtc.Month, segment.StartUtc.Day,
            segment.StartUtc.Hour, segment.StartUtc.Minute, 0, DateTimeKind.Utc);
        var rangeStart = minuteStart > hourStart ? minuteStart : hourStart;
        var rangeEnd = hourStart.AddHours(1);
        var nowUtc = DateTime.UtcNow;
        if (rangeEnd > nowUtc)
        {
            rangeEnd = nowUtc;
        }

        // 範圍倒過來時等於告訴 QCC「可播區間是空的」；與其送一組矛盾 FILETIME 讓它
        // 第一幀就關連線，不如直接 FAIL 讓畫面明確停在「沒有錄影」。
        if (rangeStart >= rangeEnd)
        {
            return QctekReply.Raw("FAIL ");
        }

        return QctekPlaybackPayloads.OpenFileOk(
            new DateTimeOffset(rangeStart).ToFileTime(),
            new DateTimeOffset(rangeEnd).ToFileTime());
    }

    /// <summary>
    /// <c>CONNECT &lt;user&gt; &lt;pass&gt; </c>：驗證憑證。
    /// 成功回 QCV8001 同款 <c>"OK -1 -1 -1 "</c>（CMS 只檢查第一個整數 ≠ 0）；
    /// 失敗回 <c>"Login Failed "</c>——CMS 判準是回應中沒有 "OK"，字串沿用參考實作。
    /// 真機的 framed 失敗是 <c>NEMO 13</c>＋13 bytes（無 NUL），raw 是 14 bytes（含 NUL）。
    /// </summary>
    private static byte[] HandleConnect(QctekRequest request, IQctekDeviceContext context)
    {
        var parts = request.Command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var ok = parts.Length >= 3 &&
                 context.TryAuthenticate(parts[1], QctekPassword.Decode(parts[2]));

        if (ok)
        {
            // 真機：raw 是 13 bytes（含 NUL）；framed 是 NEMO 12＋12 bytes（無 NUL）。
            return request.IsFramed
                ? QctekReply.Framed("OK -1 -1 -1 ")
                : QctekReply.Raw("OK -1 -1 -1 ");
        }

        return request.IsFramed
            ? QctekReply.Framed("Login Failed ")   // NEMO 13＋13 bytes，無 NUL
            : QctekReply.Raw("Login Failed ");     // 14 bytes，含 NUL
    }

    /// <summary>
    /// <c>ALARM_REQUEST &lt;n&gt; version7.7 user: &lt;user&gt; &lt;pass&gt; =&lt;serial&gt;</c>：
    /// CMS 訂閱警報。憑證通過時回應真機實測的 <c>OK 0 1 </c>（兩個整數，CMS 原樣存下）；
    /// 訊息沒帶 "user:" 的變體不擋。失敗時 raw 回 <c>FAIL </c>＋NUL，framed 回
    /// <c>NEMO 5</c>＋<c>FAIL </c>＋NUL（真機的兩種框法不同，照抄）。
    /// </summary>
    private static byte[] HandleAlarmRequest(QctekRequest request, IQctekDeviceContext context)
    {
        var marker = request.Command.IndexOf("user:", StringComparison.Ordinal);
        if (marker >= 0)
        {
            var parts = request.Command[(marker + "user:".Length)..]
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                var user = parts[0];
                var password = QctekPassword.Decode(parts[1]);
                if (!context.TryAuthenticate(user, password))
                {
                    return request.IsFramed
                        ? QctekReply.FramedWithNul("FAIL ")
                        : QctekReply.Raw("FAIL ");
                }
            }
        }

        return request.IsFramed
            ? QctekReply.Framed("OK 0 1 ")   // 真機 framed 成功：標頭＋7 bytes，無 NUL
            : QctekReply.Raw("OK 0 1 ");     // raw 成功：8 bytes（含 NUL）
    }
}
