# 回放來源抽象 `IPlaybackSource`（2-1）設計

> 2026-12-15。本檔是 2-1 的「事實 → 設計 → 守門」三塊；動工順序與其他待辦見
> `docs/REMAINING-WORK.md`。這一步**只寫設計，不改任何產品行為**。

## 1. 事實：現在有三條互不相干的路

| 路 | 入口 | 列段（有哪些段） | 開流（怎麼播） | 收檔（怎麼收尾） |
|---|---|---|---|---|
| 本機桌面 | `HeliVMS.App.PlaybackWindow`（約 210 KB） | `SegmentRepository.ListByRange`（`segments` 表；`SegmentIndexReconciler` 於查詢當下驗檔案在不在） | `PlaybackSession`（`HeliVMS.Recording`）以 ffmpeg 解本機檔案；`-progress` 錨定／seek 由 `PlaybackSeekPlanner`、`PlaybackSegmentTiming` 等純函式決定 | ffmpeg 行程收尾、`PlaybackRecordingFinalizer` |
| 遠端 Web（HLS） | `HeliVMS.WebApi` 的 `/api/recording/timeline`、`/api/recording/segments`、`/api/stream/{channelId}/playlist.m3u8`、`/api/stream/segment/{id}/init.mp4|media.m4s`；跨機代理 `/api/central/playback/{nodeId}/…`（`CentralPlayback.Rewrite`、`ICentralNodeClient.FetchResourceAsync`） | 同一份 `SegmentRepository`（伺服器端），但以 HLS playlist 呈現 | 瀏覽器 MSE 播 fMP4；伺服器只切 segment 檔（`Mp4BoxReader`／`HlsPlaylist`） | HTTP 連線結束；無狀態 |
| QCC NEMO | `HeliVMS.Qctek.Live.QctekPlaybackSession`（約 62 KB）、`QctekPlaybackRequest`／`QctekPlaybackSegment`／`QctekPlaybackWindow`；經 `NemoSessionLoop` 說 `SEARCH`／`READFILE`／`CLOSEFILE` | QCC 端的 `SEARCH_EVENT`／時間查詢，索引在 QCC 那台 | 以 `READFILE` 逐段拉，`CLOSEFILE` 射後不理（A7 定案） | 同一連線回到 NEMO 命令迴圈 |

**共同的形狀**：三條路都在回答同一組問題——
① 這個頻道在 `[from, to)` 有哪些可播的段（含起點、長度、可否播）？
② 怎麼把某一段打開成「可解碼的位元組來源」？
③ 播完／換段／關閉時怎麼收？

差別只在「答案從哪裡來」：資料庫＋磁碟（本機）、伺服器上的同一份資料庫＋HTTP（HLS）、
QCC 的 NEMO 協定（`SEARCH`／`READFILE`／`CLOSEFILE`）。新增一個回放功能（例如書籤、
事件跳轉、匯出、多路同步）現在要改三處，而三處的「起訖時間」口徑只能靠人工保持一致——
這正是 1-1（段起點錨定）與 `PlaybackSegmentTiming` 已經踩過的坑。

## 2. 設計：一個介面、三個轉接器、一個引擎

```csharp
// HeliVMS.Shared（純值＋介面，不依賴 Storage／Recording／Qctek）
public interface IPlaybackSource
{
    /// <summary>"local"／"hls"／"qcc"，只供診斷與測試斷言。</summary>
    string Kind { get; }

    /// <summary>列段：回傳 [from, to) 內可播的段，依 StartUtc 排序。</summary>
    Task<IReadOnlyList<PlaybackSegmentInfo>> ListAsync(PlaybackRangeRequest request, CancellationToken token);

    /// <summary>開流：把一段打開成可解碼的位元組來源（本機檔案、HTTP URL、或 QCC 會話）。</summary>
    Task<PlaybackStream> OpenAsync(PlaybackSegmentInfo segment, CancellationToken token);

    /// <summary>收檔：釋放 OpenAsync 拿到的資源（QCC 送 CLOSEFILE、HLS 不需動作、本機關檔）。</summary>
    Task CloseAsync(PlaybackStream stream, CancellationToken token);
}

public sealed record PlaybackRangeRequest(int ChannelId, string Stream, DateTime FromUtc, DateTime ToUtc);

/// <summary>Location 的意義由 Kind 決定：local＝檔案路徑、hls＝URL、qcc＝QCC 端識別碼。</summary>
public sealed record PlaybackSegmentInfo(
    long Id, int ChannelId, string Stream, DateTime StartUtc, double DurationSeconds, string Location);

/// <summary>解碼器吃的那一端：LocalPath 與 Url 二選一，另帶一段可放任意狀態的 Context。</summary>
public sealed record PlaybackStream(string Kind, string? LocalPath, Uri? Url, long SegmentId, object? Context = null);
```

**轉接器**（各自留在原本的專案，不動既有類別的行為）：

| 轉接器 | 位置 | 對應現有程式 | 備註 |
|---|---|---|---|
| `LocalPlaybackSource` | `HeliVMS.Recording`（或 Storage 之上） | `SegmentRepository.ListByRange` ＋ `SegmentIndexReconciler` | `OpenAsync` 只回檔案路徑；解碼仍由 `PlaybackSession` 做（引擎不碰 ffmpeg 細節） |
| `HlsPlaybackSource` | `HeliVMS.WebApi` | 現有 `/api/recording/*`、`/api/stream/*`、`CentralPlayback` | `Location` 是 playlist／segment URL；`OpenAsync` 不做事，收檔不做事 |
| `QccNemoPlaybackSource` | `HeliVMS.Qctek` | `QctekPlaybackSession` | `OpenAsync` 送 `READFILE` 並把會話放進 `Context`；`CloseAsync` 送 `CLOSEFILE`（射後不理，A7） |

**引擎**（本機與遠端共用）：以 `IPlaybackSource` 為唯一入口的「列段 → 排序／拼接 → 開流 →
換段／seek 計畫 → 收檔」流程。既有的純函式（`PlaybackSeekPlanner`、`PlaybackSegmentTiming`、
`PlaybackClock`、`PlaybackReversePump`、`PlaybackEventNavigation`）不改，只是改由引擎呼叫，
不再各自去問 `SegmentRepository` 或 NEMO。

**不做的事（刻意）**：
- 不改 `PlaybackWindow` 的畫面與解碼管線（`PlaybackSession` 仍是唯一的解碼器）。
- 不改 HLS 的對外 URL 與回應格式（SPA 零變化）。
- 不改 QCC NEMO 的封包格式與 A7 定案。
- 不引入 DI 容器到桌面端：轉接器由呼叫端 `new` 出來（`PlaybackWindow` 在建立時決定用哪一個）。

## 3. 施工步驟（每步獨立提交＋獨立守門）

| 步 | 內容 | 守門 |
|---|---|---|
| 2-1a | `HeliVMS.Shared`：`IPlaybackSource`／`PlaybackRangeRequest`／`PlaybackSegmentInfo`／`PlaybackStream`（純值＋介面，零行為） | `PlaybackSourceContractTests`：形狀與不變量（`DurationSeconds >= 0`、`Location` 非空、`Kind` 限三值） |
| 2-1b | `LocalPlaybackSource`：包 `SegmentRepository`＋`SegmentIndexReconciler`，`ListAsync` 與現有 `ListByRange` 結果逐筆相同 | `LocalPlaybackSourceTests`：範圍過濾、排序、缺失檔剔除、空範圍；**突變**：把範圍過濾改 `>= from` → 紅 |
| 2-1c | `HlsPlaybackSource`：包現有 playlist 建構與 `CentralPlayback` 改寫；`ListAsync` 只列段、`Location` 為 `/api/stream/segment/{id}/…`（跨機為 `/api/central/playback/{nodeId}/…`） | `HlsPlaybackSourceTests`（7 條；突變：跨機也走本機路徑 → 紅） |
| 2-1d | `QccNemoPlaybackSource`：包 `QctekPlaybackSession`；`OpenAsync`→`READFILE`、`CloseAsync`→`CLOSEFILE` 射後不理 | ✅ 2026-12-15（見 §3a 末「守門」） |
| 2-1d 備註 | `QctekPlaybackSession` 是**靜態**類別、入口是 `RunSync(...)`（把整段 NEMO 命令迴圈跑完才回傳 `QctekPlaybackResult`），不是「開一個會話物件、之後逐次讀寫」的形狀；`QctekPlaybackSegment` 帶 `ChannelIndex`／`StartUtc`／`FilePath`／`SizeBytes`／`DurationSeconds`／`FrameTimes`／`KeyframeTimes`／`IsTemporary`。所以 2-1d 的轉接器需要先把「一個 `RunSync` 的執行期」包成可 `OpenAsync`／`CloseAsync` 的物件（或把 `RunSync` 拆出可暫停的驅動器），不是薄包一層——動工前先確認不改變 A7（`CLOSEFILE` 射後不理）與 1-1 錨定的時序 | 同上 |
| 2-1e | 引擎接線：`PlaybackWindow` 只認 `IPlaybackSource`；三條路各自注入 | ✅ 2026-12-15（見 §3b） |

**驗收（2-1 整項）**：本機與遠端同一介面；既有回放行為零變化（上述三套回歸全綠）；
`IPlaybackSource` 之外沒有任何新程式碼直接呼叫 `SegmentRepository.ListByRange` 或
`QctekPlaybackSession`（以原始碼契約測試釘住）。
> 收口守門：`PlaybackSourceSingleEntryContractTests`（App.Tests，2026-12-15）——
> `SegmentRepository.ListByRange` 只由 `LocalPlaybackSource`／`HlsPlaybackSource` 呼叫，
> `QctekPlaybackSession.RunSync` 只由 `NemoSessionLoop` 啟動（掃 `src/**/*.cs`，排除 `bin`／`obj`；
> 突變：把 `HlsPlaybackSource.cs` 從白名單拿掉 → 紅）。

## 3a. 2-1d 的設計決定（QCC 路徑的粒度不同）

讀完 `QctekPlaybackSession` 後的事實：`RunSync(Stream stream, QctekPlaybackSegment first,
IQctekDeviceContext context, Action<string>? log, DateTime? seekBaseUtc = null,
int liveEdgeHoldMs = 30_000, Func<DateTime>? clock = null, byte[]? initial = null)` 是
**伺服端**的整段命令迴圈：它從 `NetworkStream` 讀 QCC 的命令（`OPENSECOND`／`SEEKFILE`／
`READFILE`／`CLOSEFILE`），一直跑到 QCC 端關閉或 `CLOSEFILE` 才回傳 `QctekPlaybackResult`
（`End`＋`Leftover`）。它**沒有** `CancellationToken`，也不是「一段一開一收」。

因此 QCC 路徑的粒度是**連線會話**，不是段：

| 介面方法 | QCC 轉接器的對應 |
|---|---|
| `ListAsync` | 由裝置端以同一份索引組 `QctekPlaybackSegment` 清單（`ChannelIndex` 是 0-based，`ChannelId` 1-based 要換算；`DurationSeconds == 0` 表示未知，回 0 不要編 300 秒） |
| `OpenAsync` | 不啟動 `RunSync`：回一個 `PlaybackStream`，`Kind = qcc`、`Url = qcc://{channelIndex}/{startUtc:O}`、`Context = QccPlaybackHandle`（承載 socket 與背景執行的 `RunSync` Task） |
| `CloseAsync` | 關閉該會話的 socket（`RunSync` 讀到 stream 結束即退出）；**不等待**回應（A7：`CLOSEFILE` 射後不理） |

實作要點（2-1d 動工時照這三條）：
1. `RunSync` 不帶 `CancellationToken`：關閉只能靠關 socket（`NetworkStream` 端），轉接器不得
   為了加取消而改 `RunSync` 的簽章（那會動到 A7 與 1-1 的時序）。
2. `PlaybackStream.Context` 放的是 handle（socket＋Task），引擎不讀它，只在 `CloseAsync` 原樣交回。
3. `ListAsync` 的 `Location` 用 QCC 端識別碼（`{channelIndex}@{startUtc:O}`），不是檔案路徑——
   QCC 的檔案路徑是伺服器端的實作細節，不該出現在介面上。
4. 守門（`QccNemoPlaybackSourceTests`）：`ListAsync` 的頻道換算與 `Location` 格式；
   `CloseAsync` 之後 `RunSync` 的 Task 在有限時間內結束；**突變**：`CloseAsync` 改成等待回應 → 紅（A7 回歸）。

### 3a 實作（2026-12-15 完成）

- `src/HeliVMS.Qctek/Live/QccNemoPlaybackSource.cs`：`QccNemoPlaybackSource`（`Kind = qcc`）＋
  `QccPlaybackHandle`（`Socket`＋背景 `Run` Task＋`Close()`）。`HeliVMS.Qctek` 加一條
  `ProjectReference` 到 `HeliVMS.Shared`（介面就在那裡，三個轉接器共用）。
- `ListAsync`：`ChannelId`（1-based）→ `channelIndex = ChannelId - 1` 問注入的 `SegmentLister`；
  只留同頻道、起點落在 `[from, to)` 的段，依 `StartUtc` 排序；`Location = {channelIndex}@{startUtc:O}`、
  `Id = startUtc.Ticks`（QCC 沒有段編號，起點就是它的識別）；`DurationSeconds <= 0` 照實回 0。
- `OpenAsync`：**不啟動 `RunSync`**，只向注入的 `SessionOpener` 取回已建立好的會話把手，
  回 `PlaybackStream{ Kind=qcc, Url=qcc://{channelIndex}/{startUtc:O}, Context=handle }`；
  opener 回 null 丟 `InvalidOperationException`（不回一個沒有 context 的串流）。
- `CloseAsync`：只呼叫 `handle.Close()`（關 socket；阻塞在 `ReadCommand` 的 `RunSync` 立刻以
  `PeerClosed` 結束）。**不寫任何位元組、不等對端回應**——A7：`CLOSEFILE` 射後不理。
- 守門：`tests/HeliVMS.Qctek.Tests/QccNemoPlaybackSourceTests.cs`（5 條）——
  列段的 1-based→0-based 換算／`Location` 格式／未知長度回 0／範圍與頻道過濾／排序；
  開流回 `qcc://…` 與同一個把手、且**不啟動** RunSync（Task 仍 `Created`、socket 沒有位元組）；
  收檔在沉默的對端前 2 秒內完成、`RunSync` Task 5 秒內結束、對端讀到 EOF（0 bytes）；
  取消權杖在列段前生效；opener 回 null 時開流失敗。
  突變驗證：`CloseAsync` 改成「寫 `CLOSEFILE` 並 `ReadExactly` 等回應」→
  `收檔只關socket不送CLOSEFILE也不等對端回應` 紅（2 秒 `TimeoutException`）；還原後 5/5 綠。
  另一條突變：`ListAsync` 的 `ChannelId - 1` 改成 `ChannelId` → 4 條紅（清單是空的）；還原後全綠。
  `HeliVMS.Qctek.Tests` 409/409。

### 3b 實作（2-1e，2026-12-15 完成）

- `PlaybackWindow` 建構式新增 `IPlaybackSource? playbackSource = null`，欄位 `_source`；
  沒給時注入 `new LocalPlaybackSource(_segments)`（**刻意不帶對帳器**：`LoadSegments` 的
  `ReconcileSegments` 需要 `Missing`／`Unverified` 兩個計數來說明提示列，轉接器只回「可播的段」，
  不會把這兩個數字帶回來）。
- 三條列段路徑（`LoadSegments`、`SegmentsForDay`、`LoadPaneSegments`）都改走同一個入口
  `ListSourceSegments` → `_source.ListAsync`，再由 `ToSegmentRecord` 轉回視窗內部的
  `SegmentRecord`（`PlaybackSession` 與既有純函式都吃這個型別；長度未知時 `DurationSec`／`EndUtc`
  保持 null，讓 `PlaybackSegmentTiming` 的 10 秒 fallback 與之前一致）。
- 開流：`CreateSession` → `OpenSourceStream` → `_source.OpenAsync`；收檔：`DisposeQuietly`
  → `_source.CloseAsync`（不 await：UI 執行緒的收尾路徑）。`CreateSession` 是主畫面與次畫面
  唯一的建立點，`DisposeQuietly` 是所有 session 唯一的收尾漏斗，所以開／收各只有一個入口。
- **corrupt 段不是「可播的段」**：`LoadSegments` 的失敗提示（`Playback.FailedSegments` 與
  `LoadHint.ToolTip` 的原因）改問 `SegmentRepository.ListCorruptByRange`（只回 `corrupt` 列、
  同時帶回索引讀取失敗的原因）。`PlaybackWindow` 自此**不再呼叫 `_segments.ListByRange`**；
  仍留在索引端的是索引健康診斷（corrupt 列、`HasSegmentsInWindows`、`CountByStatusInRange`、
  `ListFinalFoldersInRange`），它們不是「有哪些可播的段」。
- 守門：`tests/HeliVMS.App.Tests/PlaybackSourceWiringContractTests.cs`（2 條）——
  注入點與預設本機轉接器、三條列段路徑走 `ListSourceSegments`（內含 `_source.ListAsync`）、
  `CreateSession`→`OpenSourceStream`→`_source.OpenAsync`、`DisposeQuietly`→`_source.CloseAsync`、
  `PlaybackWindow` 不含 `_segments.ListByRange(`、三條路各有一個實作 `IPlaybackSource` 的轉接器；
  `SegmentRepositoryTests.ListCorruptByRange只回corrupt段並帶回失敗原因`。
  突變驗證：`LoadSegments` 的 `ListSourceSegments(` 改回 `_segments.ListByRange(` →
  `回放視窗只透過IPlaybackSource列段開流收檔` 紅（找不到 `ListSourceSegments(`）；還原後綠。
  `HeliVMS.App.Tests` 964/964（2026-12-15 當時；2026-12-24 再測為排除 `SolutionCoverageTests` 後
  1090/1090，該測試在本機因未入版控的 `Tools/` 目錄而紅，與本次改動無關）、`HeliVMS.Storage.Tests` 相關 53/53。

### 3c 宿主接線：Web 端點（2026-12-15 完成）

- `ApiEndpoints` 的三個回放端點改走 `HlsPlaybackSource`（不再自己呼叫 `segments.ListPlayableByRange` ＋
  `reconciler.VerifyExisting`）：
  - `/api/stream/{channelId}/playlist.m3u8` → `ListAsync` → `HlsPlaylist.BuildFromSource`；
  - `/api/recording/segments`（原始帳本，要看 `SizeBytes`／`Sha256`／`Format`）→ `ListRecordsAsync`；
  - `/api/recording/timeline`（要看 `EndUtc`）→ `ListRecordsAsync`。
- `HlsPlaybackSource` 內部抽 `ListRows`（查詢 → 對帳 → 只留 final），`ListAsync` 與 `ListRecordsAsync`
  共用同一份口徑；`HlsPlaylist.BuildFromSource(IReadOnlyList<PlaybackSegmentInfo>)` 與 `Build(rows)`
  共用同一個寫入器（**不叫 `Build` 多載**：`HlsPlaylist.Build([])` 會 CS0121 無法推斷型別）。
- 守門：`HlsPlaylistTests.由來源段資訊建清單與索引列逐字相同`（突變：`BuildFromSource` 一律用 10 秒
  fallback → 紅）、`HlsPlaybackSourceTests.列段紀錄保留帳本欄位且與清單同一份對帳`、
  `PlaybackSourceSingleEntryContractTests.Web回放端點只透過HlsPlaybackSource列段`（突變：時間軸端點改回
  `ListPlayableByRange(` → 紅）。`Api.Tests` 380/380。

## 4. 已知風險

- `PlaybackWindow.xaml.cs` 約 210 KB，建構式巨大；`SourceContract.BodyOf` 在這種檔案上
  會在第一個 `}` 截斷（見 `AGENTS.md`），所以接線步驟的契約測試要用「整份原始碼比對」
  而不是 `BodyOf`。
- QCC 的 `READFILE`／`CLOSEFILE` 有既有的射後不理定案（A7）與 1-1 錨定；轉接器只能
  搬運，不能改變時序。
- 三條路的「段起點」語意必須一致：本機／HLS 用 `segments.start_time`（1-1 錨定後的 UTC），
  QCC 用 QCC 回報的時刻。轉接器不回傳「起點未知」的段（寧可漏一段，不要錯一段）。
