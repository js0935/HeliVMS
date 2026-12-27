using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 控制器管理命令下發的開關（§259）。
/// <para>
/// §251 的封包建構器已把欄位順序與寬度組好，但欄位語意與實機接受度仍待硬體確認；
/// 專案規則是「標需實機封包者，確認前不得下發」，所以 API 端點預設關閉，
/// 只有把設定鍵 <see cref="SettingKey"/> 設成 <c>1</c>／<c>true</c> 才放行。
/// 設定值解析集中在這裡，測試與端點共用同一套判斷。
/// </para>
/// </summary>
public static class AccessCommandDispatchPolicy
{
    /// <summary>設定鍵：<c>access.command_dispatch</c>（預設未設＝關）。</summary>
    public const string SettingKey = "access.command_dispatch";

    /// <summary>由資料庫設定判斷是否已啟用命令下發。</summary>
    public static bool IsEnabled(SqliteStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return IsEnabledValue(new SettingsRepository(store).Get(SettingKey));
    }

    /// <summary>由既有的設定倉儲判斷是否已啟用命令下發（API 的 /api/config 用）。</summary>
    public static bool IsEnabled(SettingsRepository settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return IsEnabledValue(settings.Get(SettingKey));
    }

    /// <summary>設定值的解析：<c>1</c>／<c>true</c>（不分大小寫、去空白）才是開。</summary>
    public static bool IsEnabledValue(string? raw)
        => raw?.Trim().ToLowerInvariant() is "1" or "true";
}
