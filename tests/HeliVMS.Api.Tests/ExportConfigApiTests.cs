using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace HeliVMS.Api.Tests;

/// <summary>
/// <c>/api/config</c> 的匯出偏好（§316）：<c>exportCommentHeader</c> 與 <c>exportFilenameTimestamp</c>
/// 預設 true、PUT 可部分切換、GET 讀回持久化值；設定鍵是 <c>export.comment_header</c>／<c>export.filename_timestamp</c>。
/// </summary>
public sealed class ExportConfigApiTests : IClassFixture<ApiFactory>
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public ExportConfigApiTests(ApiFactory factory) => _factory = factory;

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private sealed record ConfigBody(bool ExportCommentHeader, bool ExportFilenameTimestamp);

    [Fact]
    public async Task 匯出偏好預設開啟並可透過config部分切換()
    {
        using var client = Client();
        try
        {
            var initial = await client.GetFromJsonAsync<ConfigBody>("/api/config");
            Assert.True(initial!.ExportCommentHeader);
            Assert.True(initial.ExportFilenameTimestamp);

            var off = await client.PutAsJsonAsync(
                "/api/config",
                new { exportCommentHeader = false, exportFilenameTimestamp = false });
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
            var offBody = await off.Content.ReadFromJsonAsync<ConfigBody>();
            Assert.False(offBody!.ExportCommentHeader);
            Assert.False(offBody.ExportFilenameTimestamp);

            var stored = await client.GetFromJsonAsync<ConfigBody>("/api/config");
            Assert.False(stored!.ExportCommentHeader);
            Assert.False(stored.ExportFilenameTimestamp);

            // 只送一個欄位：另一個維持原值（ConfigRequest 其餘欄位皆為 null＝不改）。
            var partial = await client.PutAsJsonAsync("/api/config", new { exportCommentHeader = true });
            Assert.Equal(HttpStatusCode.OK, partial.StatusCode);
            var partialBody = await partial.Content.ReadFromJsonAsync<ConfigBody>();
            Assert.True(partialBody!.ExportCommentHeader);
            Assert.False(partialBody.ExportFilenameTimestamp);
        }
        finally
        {
            await client.PutAsJsonAsync(
                "/api/config",
                new { exportCommentHeader = true, exportFilenameTimestamp = true });
        }
    }

    [Fact]
    public async Task 匯出偏好設定鍵寫入app_settings()
    {
        using var client = Client();
        try
        {
            var put = await client.PutAsJsonAsync(
                "/api/config",
                new { exportCommentHeader = false, exportFilenameTimestamp = false });
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);

            var settings = new SettingsRepository(_factory.Services.GetRequiredService<SqliteStore>());
            Assert.Equal("0", settings.Get("export.comment_header"));
            Assert.Equal("0", settings.Get("export.filename_timestamp"));
        }
        finally
        {
            await client.PutAsJsonAsync(
                "/api/config",
                new { exportCommentHeader = true, exportFilenameTimestamp = true });
        }
    }
}
