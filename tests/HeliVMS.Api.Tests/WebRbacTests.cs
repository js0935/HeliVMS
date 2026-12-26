using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using HeliVMS.WebApi;
using Microsoft.Extensions.DependencyInjection;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 網頁 API 的角色閘門（<see cref="WebRbac"/>、<see cref="WebRbacMiddleware"/>）。
///
/// <para>
/// 守的失效是「viewer 的 token 與 admin 同權」：登入後畫面顯示「viewer」，按鈕也都按得下去，
/// 而後端從來沒讀過 <see cref="AccountSession.Role"/>——角色只是文字。這裡釘住兩件事：
/// viewer 的寫入回 403，以及 viewer 仍然看得到即時畫面（WHEP 建立／關閉與查詢類 POST 不能被
/// 一起擋掉，擋掉的話 viewer 連監看都打不開，而 403 只會出現在瀏覽器 console）。
/// </para>
/// </summary>
public sealed class WebRbacTests : IClassFixture<ApiFactory>
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public WebRbacTests(ApiFactory factory) => _factory = factory;

    // ── 政策（純函式） ──────────────────────────────────────────────────────────

    /// <summary>viewer 的寫入一律拒絕：設定、帳號、排程、裝置、巡邏、分享、保留清理。</summary>
    [Theory]
    [InlineData("PUT", "/api/config")]
    [InlineData("POST", "/api/config")]
    [InlineData("POST", "/api/devices")]
    [InlineData("DELETE", "/api/devices/1")]
    [InlineData("POST", "/api/accounts")]
    [InlineData("PATCH", "/api/accounts/2")]
    [InlineData("DELETE", "/api/accounts/2")]
    [InlineData("POST", "/api/recording/schedules")]
    [InlineData("DELETE", "/api/recording/schedules/1")]
    [InlineData("PUT", "/api/patrols/1")]
    [InlineData("DELETE", "/api/patrols/1")]
    [InlineData("POST", "/api/retention/run")]
    [InlineData("POST", "/api/exports")]
    [InlineData("POST", "/api/shares")]
    [InlineData("POST", "/api/backup/run")]
    [InlineData("POST", "/api/legal-holds")]
    [InlineData("POST", "/api/alert-rules")]
    [InlineData("PUT", "/api/alert-rules/1/enabled")]
    [InlineData("POST", "/api/evidence/package")]
    [InlineData("POST", "/api/clip/index")]
    [InlineData("POST", "/api/events/7/ack")]
    [InlineData("POST", "/api/pos")]
    [InlineData("POST", "/api/door/events")]
    public void viewer的寫入一律拒絕(string method, string path)
    {
        Assert.False(WebRbac.Allows(WebRbac.ViewerRole, method, path), $"{method} {path} 不應允許 viewer");
    }

    /// <summary>讀取不分角色：GET 是 viewer 存在的理由。</summary>
    [Theory]
    [InlineData("GET", "/api/channels")]
    [InlineData("GET", "/api/config")]
    [InlineData("GET", "/api/events")]
    [InlineData("GET", "/api/recording/timeline")]
    [InlineData("GET", "/api/stream/1/whep")]
    [InlineData("HEAD", "/api/health")]
    public void viewer可以讀(string method, string path)
    {
        Assert.True(WebRbac.Allows(WebRbac.ViewerRole, method, path));
    }

    /// <summary>
    /// 用 POST 表達的查詢要放行，否則 viewer 的搜尋、以圖搜圖、融合排序與證據驗證全部壞掉。
    /// 這些端點都不寫資料庫（<c>/api/clip/index</c> 才是寫入，見上面那條）。
    /// </summary>
    [Theory]
    [InlineData("POST", "/api/events/search/semantic")]
    [InlineData("POST", "/api/clip/search")]
    [InlineData("POST", "/api/search/fuse")]
    [InlineData("POST", "/api/image-search")]
    [InlineData("POST", "/api/evidence/verify")]
    public void viewer可以用POST查詢(string method, string path)
    {
        Assert.True(WebRbac.Allows(WebRbac.ViewerRole, method, path), $"{method} {path} 應允許 viewer");
    }

    /// <summary>viewer 必須能開與關自己的觀看會話（即時監看）。</summary>
    [Theory]
    [InlineData("POST", "/api/stream/1/whep")]
    [InlineData("POST", "/api/stream/12/whep/")]
    [InlineData("DELETE", "/api/stream/whep/session-abc")]
    [InlineData("DELETE", "/api/stream/whep/session-abc/")]
    public void viewer可以開關觀看會話(string method, string path)
    {
        Assert.True(WebRbac.Allows(WebRbac.ViewerRole, method, path), $"{method} {path} 應允許 viewer");
    }

    /// <summary>
    /// WHEP 的例外不能外溢到其他 stream 端點或反向的方法：只有
    /// 「POST /api/stream/{整數}/whep」與「DELETE /api/stream/whep/{id}」兩種形狀。
    /// </summary>
    [Theory]
    [InlineData("DELETE", "/api/stream/1/whep")]
    [InlineData("POST", "/api/stream/whep/session-abc")]
    [InlineData("POST", "/api/stream/abc/whep")]
    [InlineData("POST", "/api/stream/0/whep")]
    [InlineData("POST", "/api/stream/1/whep/extra")]
    [InlineData("POST", "/api/stream/1/other")]
    [InlineData("PUT", "/api/stream/whep/session-abc")]
    public void WHEP例外不會外溢(string method, string path)
    {
        Assert.False(WebRbac.Allows(WebRbac.ViewerRole, method, path), $"{method} {path} 不應允許 viewer");
    }

    /// <summary>admin 不受閘門影響（含前面列出的所有寫入）。</summary>
    [Theory]
    [InlineData("PUT", "/api/config")]
    [InlineData("POST", "/api/devices")]
    [InlineData("DELETE", "/api/accounts/2")]
    [InlineData("POST", "/api/retention/run")]
    public void admin可以寫(string method, string path)
    {
        Assert.True(WebRbac.Allows(WebRbac.AdminRole, method, path));
    }

    /// <summary>未知或空白角色一律視為唯讀（fail-closed），不能因為名字不認識就放行。</summary>
    [Theory]
    [InlineData("operator")]
    [InlineData("")]
    [InlineData("ADMINISTRATOR")]
    public void 未知角色視為唯讀(string role)
    {
        Assert.False(WebRbac.Allows(role, "PUT", "/api/config"));
    }

    /// <summary>沒有工作階段（API 金鑰呼叫端）維持完全權限：腳本與維運不受角色閘門影響。</summary>
    [Fact]
    public void 沒有工作階段代表API金鑰不受限()
    {
        Assert.True(WebRbac.Allows(null, "PUT", "/api/config"));
        Assert.True(WebRbac.Allows(null, "DELETE", "/api/accounts/2"));
    }

    /// <summary>角色比較不分大小寫：Admin／ADMIN 也是管理員。</summary>
    [Theory]
    [InlineData("Admin")]
    [InlineData("ADMIN")]
    public void 角色比較不分大小寫(string role)
    {
        Assert.True(WebRbac.Allows(role, "PUT", "/api/config"));
    }

    // ── 端到端（真的經過 middleware） ──────────────────────────────────────────

    private HttpClient Client(string bearer)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return client;
    }

    private string SessionToken(string role)
        => _factory.Services.GetRequiredService<AccountSessionStore>()
            .Create($"rbac-{role}-{Guid.NewGuid():N}", role, displayName: null);

    /// <summary>
    /// viewer 的 PUT /api/config 回 403，且回應說得出「缺什麼」——只回一個空 403 時，
    /// 前端只能顯示「失敗」，操作員分不出是權限還是設定值不合法。
    /// </summary>
    [Fact]
    public async Task viewer改設定會回403並說明需要管理員()
    {
        using var client = Client(SessionToken(WebRbac.ViewerRole));
        using var response = await client.PutAsJsonAsync("/api/config", new { lockoutThreshold = 5 });
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("\"error\":\"forbidden\"", body);
        Assert.Contains("\"role\":\"viewer\"", body);
        Assert.Contains("\"requiredRole\":\"admin\"", body);
        // §149：另給一句人看得懂的訊息（前端不必把 403 翻譯成「載入失敗：403」）。
        Assert.Contains("\"message\"", body);
        Assert.Contains("權限不足", body);
    }

    /// <summary>viewer 的 POST 與 DELETE 都回 403（不是只有 PUT）。</summary>
    [Fact]
    public async Task viewer的POST與DELETE都會回403()
    {
        using var client = Client(SessionToken(WebRbac.ViewerRole));
        using var post = await client.PostAsJsonAsync("/api/devices", new { name = "x", ip = "10.0.0.9" });
        using var delete = await client.DeleteAsync("/api/patrols/1");

        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
    }

    /// <summary>viewer 的讀取完全不受影響（GET 不是寫入）。</summary>
    [Fact]
    public async Task viewer仍然可以讀()
    {
        using var client = Client(SessionToken(WebRbac.ViewerRole));
        using var config = await client.GetAsync("/api/config");
        using var channels = await client.GetAsync("/api/channels");

        Assert.Equal(HttpStatusCode.OK, config.StatusCode);
        Assert.Equal(HttpStatusCode.OK, channels.StatusCode);
    }

    /// <summary>
    /// viewer 的查詢類 POST 與 WHEP 會話照常可用：這條紅了代表閘門把「看」也擋掉了，
    /// 而症狀只會是「viewer 一登入畫面全黑」。
    /// </summary>
    [Fact]
    public async Task viewer仍然可以查詢與建立觀看會話()
    {
        using var client = Client(SessionToken(WebRbac.ViewerRole));

        using var fuse = await client.PostAsJsonAsync("/api/search/fuse", new
        {
            items = new[] { new { key = "a", textScore = 0.5, vectorScore = 0.5 } },
        });
        Assert.Equal(HttpStatusCode.OK, fuse.StatusCode);

        // 不存在的頻道：回 404 代表請求穿過了閘門（被擋會是 403）。
        using var whep = new HttpRequestMessage(HttpMethod.Post, "/api/stream/9999/whep")
        {
            Content = new StringContent("v=0\r\n", Encoding.UTF8, "application/sdp"),
        };
        using var whepResponse = await client.SendAsync(whep);
        Assert.Equal(HttpStatusCode.NotFound, whepResponse.StatusCode);

        // 關閉不存在的會話是冪等的 204（被擋會是 403）。
        using var close = await client.DeleteAsync("/api/stream/whep/no-such-session");
        Assert.Equal(HttpStatusCode.NoContent, close.StatusCode);
    }

    /// <summary>admin 的 token 與 API 金鑰都不受閘門影響，寫入照常成功。</summary>
    [Fact]
    public async Task admin與API金鑰的寫入不受影響()
    {
        using var admin = Client(SessionToken(WebRbac.AdminRole));
        using var adminResponse = await admin.PutAsJsonAsync("/api/config", new { lockoutThreshold = 5 });
        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);

        using var keyed = Client(Key);
        using var keyedResponse = await keyed.PutAsJsonAsync("/api/config", new { lockoutThreshold = 5 });
        Assert.Equal(HttpStatusCode.OK, keyedResponse.StatusCode);
    }

    /// <summary>
    /// 登出之後 token 立刻失效（401，不是 403）：閘門不能把「已撤銷」變成「權限不足」，
    /// 否則前端會以為是角色問題而叫操作員去找管理員。
    /// </summary>
    [Fact]
    public async Task 登出後的token回401而不是403()
    {
        var token = SessionToken(WebRbac.ViewerRole);
        using var client = Client(token);

        using var logout = await client.PostAsync("/api/accounts/logout", content: null);
        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);

        using var after = await client.PutAsJsonAsync("/api/config", new { lockoutThreshold = 5 });
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    /// <summary>登入端點本身是開放路徑：壞憑證回 401，不會被角色閘門提前擋成 403。</summary>
    [Fact]
    public async Task 登入端點不受角色閘門影響()
    {
        using var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/accounts/authenticate", new
        {
            username = "nobody",
            password = "wrong-password",
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
