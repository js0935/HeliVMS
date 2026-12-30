using System.Net.Http.Headers;
using System.Security.Cryptography;
using BenchmarkDotNet.Attributes;
using HeliVMS.Licensing;
using HeliVMS.Licensing.Crypto;
using HeliVMS.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Benchmarks;

/// <summary>WebApi 端點基準（§342；§350 加 GET /api/health）：以測試主機跑端點（不需硬體）。</summary>
[MemoryDiagnoser]
[ShortRunJob]
public class WebApiEndpointBenchmarks
{
    private BenchApiFactory _factory = null!;
    private HttpClient _client = null!;

    [GlobalSetup]
    public void Setup()
    {
        _factory = new BenchApiFactory();
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "helivms-dev-key");
        var warm = _client.GetAsync("/api/access/models").GetAwaiter().GetResult();
        warm.EnsureSuccessStatusCode();
        var warmHealth = _client.GetAsync("/api/health").GetAwaiter().GetResult();
        warmHealth.EnsureSuccessStatusCode();
    }

    [Benchmark]
    public int GetAccessModels()
    {
        var resp = _client.GetAsync("/api/access/models").GetAwaiter().GetResult();
        resp.EnsureSuccessStatusCode();
        return resp.Content.ReadAsStringAsync().GetAwaiter().GetResult().Length;
    }

    [Benchmark]
    public int GetHealth()
    {
        var resp = _client.GetAsync("/api/health").GetAwaiter().GetResult();
        resp.EnsureSuccessStatusCode();
        return resp.Content.ReadAsStringAsync().GetAwaiter().GetResult().Length;
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _client.Dispose();
        _factory.Dispose();
    }
}

/// <summary>基準專用的 WebApi 測試主機（§342）：暫存 DB＋測試金鑰授權，結束即刪檔。</summary>
public sealed class BenchApiFactory : WebApplicationFactory<Program>
{
    private static readonly RSA TestKey = RSA.Create(2048);
    private static string PublicPem => RsaPem.ToPublicPem(TestKey);

    public string DbPath { get; } = Path.Combine(Path.GetTempPath(), $"helivms-bench-api-{Guid.NewGuid():N}.db");
    public string LicensePath { get; } = Path.Combine(Path.GetTempPath(), $"helivms-bench-lic-{Guid.NewGuid():N}.lic");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseContentRoot(WebApiContentRoot());
        builder.UseSetting("HELIVMS_DB", DbPath);
        builder.UseSetting("HELIVMS_LICENSE_PUBLIC_KEY", PublicPem);
        builder.UseSetting("HELIVMS_LICENSE", LicensePath);
        using var store = new SqliteStore(DbPath);
        store.Initialize();
        new LicenseService(store, new LicenseManager(PublicPem)).Apply(
            LicenseSerializer.Sign(
                new LicensePayload
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Machine = string.Empty,
                    IssuedUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                    ExpiresUtc = null,
                    Cameras = 4,
                    Features = LicenseFeatures.All.ToArray(),
                    Issuer = "bench",
                },
                TestKey),
            "bench",
            new DateTime(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc));
    }

    private static string WebApiContentRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HeliVMS.slnx")))
        {
            dir = dir.Parent;
        }

        var root = dir?.FullName ?? AppContext.BaseDirectory;
        return Path.Combine(root, "src", "HeliVMS.WebApi");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
        {
            return;
        }

        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(DbPath + suffix); } catch (IOException) { }
        }

        try { File.Delete(LicensePath); } catch (IOException) { }
    }
}
