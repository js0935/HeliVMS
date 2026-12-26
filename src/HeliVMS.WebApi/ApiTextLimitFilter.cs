using System.Reflection;

namespace HeliVMS.WebApi;

/// <summary>
/// API 請求字串欄位的長度上限（§140）：所有掛在 <c>/api</c> 群組下的端點共用一個過濾器，
/// 請求物件（record）的 <c>string</c> 欄位超過上限就回 400。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼放在端點過濾器而不是每個端點各自驗：字串欄位散在 39 個請求 record 裡，逐個補會漏，
/// 新端點也會忘。過濾器看的是「已繫結的參數」，所以任何新請求 record 自動受管。
/// </para>
/// <para>
/// 只檢查<b>純量 string</b> 欄位：集合類欄位（例如 decode-preview 的 <c>Raws</c>、證據包的
/// <c>Files</c>）有各自的逐筆上限與語意，交給端點自己驗（§109 的 4096 字元上限）。
/// 非 <c>HeliVMS.WebApi</c> 命名空間的參數（DI 服務、HttpContext、CancellationToken）不看。
/// </para>
/// </remarks>
/// <summary>
/// 請求 record 單一 string 欄位的長度上限覆寫（§171）：預設上限不適合的欄位（例如批次匯入的 CSV）
/// 在屬性上標 <c>[property: ApiTextLimit(…)]</c> 即可；沒標的欄位照 <see cref="ApiTextLimitFilter.LimitFor"/>。
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ApiTextLimitAttribute : Attribute
{
    public ApiTextLimitAttribute(int maxLength) => MaxLength = maxLength;

    /// <summary>此欄位允許的最大字元數。</summary>
    public int MaxLength { get; }
}

public sealed class ApiTextLimitFilter : IEndpointFilter
{
    public static readonly ApiTextLimitFilter Instance = new();

    /// <summary>名稱類（名稱／標題／標籤／帳號…）。</summary>
    public const int MaxName = 200;

    /// <summary>網址與路徑類。</summary>
    public const int MaxUrl = 2048;

    /// <summary>密碼／金鑰類（實際長度由各倉儲再驗，這裡只擋離譜的大字串）。</summary>
    public const int MaxSecret = 512;

    /// <summary>備註／說明類。</summary>
    public const int MaxText = 2000;

    /// <summary>其他字串欄位的預設上限。</summary>
    public const int MaxDefault = 1000;

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        foreach (var argument in context.Arguments)
        {
            var error = Validate(argument);
            if (error is not null)
            {
                return Results.BadRequest(new { error });
            }
        }

        return await next(context);
    }

    /// <summary>檢查一個請求物件；超長回傳錯誤訊息，否則回 <c>null</c>。</summary>
    public static string? Validate(object? body)
    {
        if (body is null || body is string)
        {
            return null;
        }

        var type = body.GetType();
        if (type.Namespace?.StartsWith("HeliVMS.WebApi", StringComparison.Ordinal) != true)
        {
            return null;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.PropertyType != typeof(string))
            {
                continue;
            }

            if (property.GetValue(body) is not string value)
            {
                continue;
            }

            var limit = property.GetCustomAttribute<ApiTextLimitAttribute>()?.MaxLength ?? LimitFor(property.Name);
            if (value.Length > limit)
            {
                return $"{property.Name} 長度不可超過 {limit} 個字元。";
            }
        }

        return null;
    }

    /// <summary>依欄位名稱決定上限（寬鬆、可預期；不是安全邊界，只是擋離譜的大字串）。</summary>
    public static int LimitFor(string propertyName)
    {
        if (Contains(propertyName, "url") || Contains(propertyName, "path") || Contains(propertyName, "uri"))
        {
            return MaxUrl;
        }

        // 注意：「Keyword」也含 "key"——所以只認明確的密鑰欄位名，不要用 "key" 子字串。
        if (Contains(propertyName, "password") || Contains(propertyName, "apikey")
            || Contains(propertyName, "secret") || Contains(propertyName, "token")
            || Contains(propertyName, "privatekey") || Contains(propertyName, "signingkey")
            || propertyName.Equals("key", StringComparison.OrdinalIgnoreCase))
        {
            return MaxSecret;
        }

        if (Contains(propertyName, "note") || Contains(propertyName, "detail")
            || Contains(propertyName, "description") || Contains(propertyName, "reason")
            || Contains(propertyName, "message") || Contains(propertyName, "comment"))
        {
            return MaxText;
        }

        if (Contains(propertyName, "name") || Contains(propertyName, "title") || Contains(propertyName, "label")
            || Contains(propertyName, "owner") || Contains(propertyName, "username") || Contains(propertyName, "recipient"))
        {
            return MaxName;
        }

        return MaxDefault;
    }

    private static bool Contains(string propertyName, string part)
        => propertyName.Contains(part, StringComparison.OrdinalIgnoreCase);
}
