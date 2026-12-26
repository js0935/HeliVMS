using System.Globalization;

namespace HeliVMS.WebApi;

/// <summary>
/// 網頁 API 的角色閘門（RBAC）：<c>viewer</c> 只能讀，寫入需要 <c>admin</c>。
/// </summary>
/// <remarks>
/// <para>
/// 存在的理由：<c>AccountSession.Role</c> 從 M306 起就存在，但後端從來沒讀過它——viewer 的
/// token 與 admin 的 token 同權。網頁上雖然顯示「viewer」，按鈕也都按得下去，等於整個角色
/// 設計只是文字。這裡把「誰可以改東西」變成後端規則，而不是靠前端藏按鈕（藏按鈕擋不住
/// 直接打 API 的人）。
/// </para>
/// <para>
/// 判定刻意<b>預設拒絕</b>：只要不是 <c>admin</c>（含未知角色、空白角色），寫入一律擋；
/// 例外必須逐條列在 <see cref="ViewerPostPaths"/> 與 WHEP 會話端點——那些是「用 POST 表達
/// 的讀取或觀看行為」，擋掉會讓 viewer 連即時畫面都看不到。新增端點時若它是唯讀查詢，
/// 忘了列進來會得到 403（看得到訊息，容易發現）；反過來若把寫入端點列進來，
/// 就是靜默的權限漏洞。
/// </para>
/// </remarks>
public static class WebRbac
{
    public const string AdminRole = "admin";

    public const string ViewerRole = "viewer";

    /// <summary><see cref="HttpContext.Items"/> 的鍵：已認可的帳號工作階段（API 金鑰不會設定）。</summary>
    public const string SessionItemKey = "HeliVMS.WebApi.AccountSession";

    /// <summary>唯讀角色也允許的 POST 端點（用 POST 表達的查詢／驗證，不寫資料庫）。</summary>
    private static readonly string[] ViewerPostPaths =
    [
        "/api/events/search/semantic",
        "/api/clip/search",
        "/api/search/fuse",
        "/api/image-search",
        "/api/evidence/verify",
        "/api/access/evaluate",
        "/api/access/decode-preview",
    ];

    /// <summary>角色是否為管理員（不分大小寫）；空白或未知角色一律不是。</summary>
    public static bool IsAdmin(string? role)
        => string.Equals(role, AdminRole, StringComparison.OrdinalIgnoreCase);

    /// <summary>這個 HTTP 方法是否會改動狀態（POST／PUT／PATCH／DELETE）。</summary>
    public static bool IsMutating(string method)
        => HttpMethods.IsPost(method)
           || HttpMethods.IsPut(method)
           || HttpMethods.IsPatch(method)
           || HttpMethods.IsDelete(method);

    /// <summary>
    /// 角色可否執行這個方法＋路徑。<c>null</c> 的 <paramref name="role"/> 代表「沒有工作階段」
    /// （API 金鑰呼叫端），維持原本的完全權限。
    /// </summary>
    public static bool Allows(string? role, string method, string path)
    {
        if (role is null || IsAdmin(role))
        {
            return true;
        }

        if (!IsMutating(method))
        {
            return true;
        }

        return IsViewerSafeMutation(method, path);
    }

    /// <summary>唯讀角色允許的寫入方法例外（僅限「用 POST 表達的讀取」與 WHEP 會話）。</summary>
    public static bool IsViewerSafeMutation(string method, string path)
    {
        var normalized = Normalize(path);
        if (HttpMethods.IsPost(method))
        {
            foreach (var allowed in ViewerPostPaths)
            {
                if (string.Equals(allowed, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return IsWhepCreate(normalized);
        }

        if (HttpMethods.IsDelete(method))
        {
            // 關閉自己的 WHEP 會話：不擋的話，viewer 一關分頁就送出 DELETE 得到 403，
            // publisher 只能等逾時回收，觀看名額被佔住（其他觀看者拿到 429）。
            return IsWhepSession(normalized);
        }

        return false;
    }

    /// <summary>路徑是否屬於 <c>/api/*</c>。</summary>
    public static bool IsApiPath(string path)
        => path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
           || path.Equals("/api", StringComparison.OrdinalIgnoreCase);

    /// <summary>去掉結尾斜線，避免 <c>/api/config/</c> 與 <c>/api/config</c> 被當成兩條規則。</summary>
    private static string Normalize(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        return path.Length > 1 ? path.TrimEnd('/') : path;
    }

    /// <summary><c>POST /api/stream/{channelId}/whep</c>（建立觀看會話）。</summary>
    private static bool IsWhepCreate(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 4
               && Segment(segments, 0, "api")
               && Segment(segments, 1, "stream")
               && int.TryParse(segments[2], NumberStyles.None, CultureInfo.InvariantCulture, out var channelId)
               && channelId > 0
               && Segment(segments, 3, "whep");
    }

    /// <summary><c>DELETE /api/stream/whep/{sessionId}</c>（關閉觀看會話）。</summary>
    private static bool IsWhepSession(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 4
               && Segment(segments, 0, "api")
               && Segment(segments, 1, "stream")
               && Segment(segments, 2, "whep")
               && segments[3].Length > 0;
    }

    private static bool Segment(string[] segments, int index, string expected)
        => string.Equals(segments[index], expected, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 在 <see cref="ApiKeyAuthMiddleware"/> 之後執行：帳號工作階段若角色不是 admin，
/// 寫入類請求（POST／PUT／PATCH／DELETE）回 403，讀取照常。
/// </summary>
/// <remarks>
/// 只看 <see cref="WebRbac.SessionItemKey"/>：沒有工作階段（API 金鑰、或
/// <c>HELIVMS_API_KEY_DISABLED=1</c> 的逃生門）就完全放行，與過去行為一致——那兩條路本來
/// 就是「整台機器」等級的憑證，不是瀏覽器裡某個操作員的登入。
/// </remarks>
public sealed class WebRbacMiddleware
{
    private readonly RequestDelegate _next;

    public WebRbacMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (!WebRbac.IsApiPath(path))
        {
            await _next(context);
            return;
        }

        if (context.Items.TryGetValue(WebRbac.SessionItemKey, out var value)
            && value is AccountSession session
            && !WebRbac.Allows(session.Role, context.Request.Method, path))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                error = "forbidden",
                // §149：除了機器可讀的 error 代碼，另給一句人看得懂的訊息——前端可直接顯示，
                // 不必再把 403 翻譯成「載入失敗：403」。
                message = "權限不足：此操作需要管理員（admin）角色。",
                role = session.Role,
                requiredRole = WebRbac.AdminRole,
            });
            return;
        }

        await _next(context);
    }
}
