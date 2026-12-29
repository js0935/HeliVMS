namespace HeliVMS.Storage;

/// <summary>
/// 卡機型號能力表的一列（門禁重設計 §330）：描述一個型號支援的卡號位數、比對模式、
/// 時間區類型與讀頭進出設定，供新 UI 顯示與下發前驗證；不代表已對該型號實機驗證。
/// </summary>
public sealed record AccessDeviceModelInfo(
    string Model,
    string Family,
    int CardDigits,
    IReadOnlyList<string> CompareModes,
    IReadOnlyList<string> TimeZoneTypes,
    IReadOnlyList<string> DirectionModes,
    string Notes);

/// <summary>
/// 卡機型號能力表（§330）：對齊原 Pongee／Pegasus 軟體「卡機類型」選單與 OGSystem 的型號族。
/// 只是資料表與查詢，不送任何封包；個別型號的 F4 碼與支援度仍待真機封包確認。
/// </summary>
public static class AccessDeviceModels
{
    public const string CompareDevice = "device";
    public const string CompareComputer = "computer";

    public const string ZoneAccess = "access";
    public const string ZoneAutoSwitch = "auto_switch";
    public const string ZoneChime = "chime";
    public const string ZoneFree = "free";

    public const string DirectionCardInReaderExit = "card_in_reader_exit";
    public const string DirectionReaderInCardExit = "reader_in_card_exit";
    public const string DirectionBothIn = "both_in";

    private static readonly string[] StandardCompare = [CompareDevice, CompareComputer];
    private static readonly string[] StandardZones = [ZoneAccess, ZoneAutoSwitch, ZoneChime, ZoneFree];
    private static readonly string[] StandardDirections = [DirectionCardInReaderExit, DirectionReaderInCardExit, DirectionBothIn];

    /// <summary>全部型號（順序固定，供下拉選單使用）。</summary>
    public static IReadOnlyList<AccessDeviceModelInfo> All { get; } =
    [
        new("PP3702", "PP3702 系列", 8, StandardCompare, StandardZones, StandardDirections, "單門控制器；卡號格式／解碼待真機確認"),
        new("PP3702_RLY", "PP3702 系列", 8, StandardCompare, StandardZones, StandardDirections, "PP3702 + 繼電器輸出"),
        new("PP6750V", "PP6750V 系列", 8, StandardCompare, StandardZones, StandardDirections, "讀卡＋密碼；可選卡號進出方向"),
        new("PP6750V_RLY", "PP6750V 系列", 8, StandardCompare, StandardZones, StandardDirections, "PP6750V + 繼電器輸出"),
        new("PP36", "PP36 系列", 8, StandardCompare, StandardZones, StandardDirections, "6 功能鍵；鍵盤鎖定預設開啟"),
        new("PC6750", "PC6750 系列", 8, StandardCompare, StandardZones, StandardDirections, "讀卡機型；卡號解碼 PN34／格式 ABA8 預設"),
        new("PP85", "85 系列", 8, StandardCompare, StandardZones, StandardDirections, "舊款 85 系列；支援度待實機確認"),
        new("PP1074", "1074 系列", 8, StandardCompare, StandardZones, StandardDirections, "1074 系列；支援度待實機確認"),
        new("PP370", "370/377 系列", 8, StandardCompare, StandardZones, StandardDirections, "370／377 系列；支援度待實機確認"),
        new("PP377", "370/377 系列", 8, StandardCompare, StandardZones, StandardDirections, "370／377 系列；支援度待實機確認"),
        new("PP3790", "3790 系列", 10, StandardCompare, StandardZones, StandardDirections, "3790 系列；卡號位數預設 10 位"),
    ];

    /// <summary>依型號代碼查能力表；找不到回 null。</summary>
    public static AccessDeviceModelInfo? Find(string? model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return null;
        }

        var key = model.Trim();
        foreach (var item in All)
        {
            if (string.Equals(item.Model, key, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }

        return null;
    }
}
