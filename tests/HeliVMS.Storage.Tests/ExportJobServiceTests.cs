using System.Security.Cryptography;
using HeliVMS.Recording;
using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

public sealed class ExportJobServiceTests : IDisposable
{
    private readonly SqliteStore _store;
    private readonly string _dbPath;
    private readonly string _dir;

    public ExportJobServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-ej-{Guid.NewGuid():N}.db");
        _dir = Path.Combine(Path.GetTempPath(), $"helivms-ej-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        new ChannelRepository(_store).EnsureSeedChannels();
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { }
        try { File.Delete(_dbPath); } catch { }
        try { File.Delete(_dbPath + "-wal"); } catch { }
        try { File.Delete(_dbPath + "-shm"); } catch { }
    }

    private static readonly DateTime Base = new(2026, 9, 1, 1, 0, 0, DateTimeKind.Utc);

    /// <summary>Fake 執行器：core 判定失敗時拋錯，否則寫「輸出檔」並回傳實測 SHA。</summary>
    private static Func<ExportRequest, CancellationToken, Task<ExportResult>> FakeExecutor(
        Func<ExportRequest, bool>? failWhen = null,
        string failMessage = "無錄影段落（模擬）")
    {
        return (request, ct) =>
        {
            if (failWhen?.Invoke(request) == true)
            {
                throw new InvalidOperationException(failMessage);
            }

            var payload = new byte[] { 1, 2, 3, (byte)(request.ChannelId % 256) };
            File.WriteAllBytes(request.OutputPath, payload);
            var sha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
            return Task.FromResult(new ExportResult(request.OutputPath, sha, payload.Length, 1.0));
        };
    }

    /// <summary>
    /// 單參數建構子（正式路徑：用真的 <see cref="ExportService"/>）在沒有佇列工作時是無操作，
    /// 不能因為它去建 ExportService 就順便叫 ffmpeg 或拋例外（§230）。
    /// </summary>
    [Fact]
    public async Task ProcessQueued_空佇列時單參數建構子不碰ffmpeg()
    {
        var svc = new ExportJobService(_store);

        var result = await svc.ProcessQueuedAsync(_dir);

        Assert.Equal(new ExportJobBatchResult(0, 0, 0), result);
    }

    [Fact]
    public async Task ProcessQueued_Empty_Noop()
    {
        var svc = new ExportJobService(_store, FakeExecutor());
        var result = await svc.ProcessQueuedAsync(_dir);

        Assert.Equal(0, result.Processed);
        Assert.Equal(0, result.Succeeded);
    }

    [Fact]
    public async Task ProcessQueued_TwoJobs_BothDoneWithVerifiableOutput()
    {
        var jobs = new ExportJobRepository(_store);
        var j1 = jobs.Enqueue(1, "main", Base.AddMinutes(-2), Base.AddMinutes(2));
        var j2 = jobs.Enqueue(2, "main", Base.AddMinutes(-2), Base.AddMinutes(2));

        var svc = new ExportJobService(_store, FakeExecutor());
        var result = await svc.ProcessQueuedAsync(_dir);

        Assert.Equal(2, result.Processed);
        Assert.Equal(2, result.Succeeded);

        var done1 = jobs.Get(j1)!;
        var done2 = jobs.Get(j2)!;
        Assert.Equal("done", done1.Status);
        Assert.Equal("done", done2.Status);
        Assert.NotNull(done1.OutputPath);
        Assert.NotNull(done2.OutputPath);
        Assert.True(File.Exists(done1.OutputPath));
        Assert.True(File.Exists(done2.OutputPath));

        var report = ExportVerifier.Verify(done1.OutputPath, done1.Sha256);
        Assert.True(report.Valid);
        Assert.Equal(done1.Sha256, report.Sha256);
    }

    [Fact]
    public async Task ProcessQueued_OneBadJob_FailedBehindContinues()
    {
        var jobs = new ExportJobRepository(_store);
        var bad = jobs.Enqueue(1, "main", Base.AddMinutes(-2), Base.AddMinutes(2));
        var good = jobs.Enqueue(2, "main", Base.AddMinutes(-2), Base.AddMinutes(2));

        var svc = new ExportJobService(_store, FakeExecutor(
            failWhen: r => r.ChannelId == 1));
        var result = await svc.ProcessQueuedAsync(_dir);

        Assert.Equal(2, result.Processed);
        Assert.Equal(1, result.Succeeded);
        Assert.Equal("failed", jobs.Get(bad)!.Status);
        Assert.Equal("done", jobs.Get(good)!.Status);
        Assert.Equal("無錄影段落（模擬）", jobs.Get(bad)!.Error);
    }

    [Fact]
    public async Task ProcessQueued_OutputsUseJobIdInName()
    {
        var jobs = new ExportJobRepository(_store);
        var j1 = jobs.Enqueue(1, "main", Base.AddMinutes(-2), Base.AddMinutes(2));

        var svc = new ExportJobService(_store, FakeExecutor());
        await svc.ProcessQueuedAsync(_dir);

        var done = jobs.Get(j1)!;
        Assert.Contains($"export-job{j1}", done.OutputPath);
    }

    [Fact]
    public async Task ProcessQueued_AutoAppliesStoredRedactionRegions()
    {
        new RedactionRepository(_store).Add(
            RedactionSources.Clip, 100, 1, Base, 10, 20, 30, 40, filled: true, Base);
        var jobs = new ExportJobRepository(_store);
        jobs.Enqueue(1, "main", Base.AddMinutes(-2), Base.AddMinutes(2));

        ExportRequest? captured = null;
        var svc = new ExportJobService(_store, (request, ct) =>
        {
            captured = request;
            File.WriteAllBytes(request.OutputPath, new byte[] { 9 });
            return Task.FromResult(new ExportResult(request.OutputPath, "abc", 1, 1.0));
        });

        await svc.ProcessQueuedAsync(_dir);

        Assert.NotNull(captured);
        var roi = Assert.Single(captured!.RedactionRois!);
        Assert.Equal(new RedactionRoi(10, 20, 30, 40, true), roi);
    }

    [Fact]
    public async Task ProcessQueued_NoStoredRegions_LeavesRedactionNull()
    {
        var jobs = new ExportJobRepository(_store);
        jobs.Enqueue(1, "main", Base.AddMinutes(-2), Base.AddMinutes(2));

        ExportRequest? captured = null;
        var svc = new ExportJobService(_store, (request, ct) =>
        {
            captured = request;
            File.WriteAllBytes(request.OutputPath, new byte[] { 9 });
            return Task.FromResult(new ExportResult(request.OutputPath, "abc", 1, 1.0));
        });

        await svc.ProcessQueuedAsync(_dir);

        Assert.NotNull(captured);
        Assert.Empty(captured!.RedactionRois!);
    }

    /// <summary>
    /// TOCTOU：工作在 ListQueued <b>之後</b>、輪到它執行之前被取消——
    /// 執行器跑第一筆的途中取消第二筆（正是操作員在清單旁按取消的時序）。
    /// 沒有重查狀態就 MarkRunning 會把已取消的工作照跑（症狀：取消沒用，檔案還是生出來）。
    /// </summary>
    [Fact]
    public async Task ProcessQueued_執行途中被取消的後筆不會照跑()
    {
        var jobs = new ExportJobRepository(_store);
        _ = jobs.Enqueue(1, "main", Base.AddMinutes(-2), Base.AddMinutes(2));
        var second = jobs.Enqueue(2, "main", Base.AddMinutes(-2), Base.AddMinutes(2));

        var executed = new List<int>();
        var svc = new ExportJobService(_store, (request, ct) =>
        {
            executed.Add(request.ChannelId);
            if (request.ChannelId == 1)
            {
                // 第一筆在跑的同時取消第二筆：此時 ListQueued 已經取過清單。
                Assert.True(jobs.Cancel(second));
            }

            File.WriteAllBytes(request.OutputPath, new byte[] { 1 });
            return Task.FromResult(new ExportResult(request.OutputPath, "abc", 1, 1.0));
        });

        var result = await svc.ProcessQueuedAsync(_dir);

        // 第二筆雖然在清單裡，但輪到它之前已被取消：不執行、不算失敗。
        Assert.Equal([1], executed);
        Assert.Equal("cancelled", jobs.Get(second)!.Status);
        Assert.Equal(1, result.Processed);
        Assert.Equal(1, result.Succeeded);
        Assert.Equal(0, result.Failed);
    }
}