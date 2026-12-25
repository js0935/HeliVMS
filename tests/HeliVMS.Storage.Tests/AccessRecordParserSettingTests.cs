namespace HeliVMS.Storage.Tests;

/// <summary>
/// 刷卡記錄解析器設定（§108）：只認 structured（大小寫不拘），其餘一律 raw——打錯字不能讓行為變。
/// </summary>
public class AccessRecordParserSettingTests
{
    [Fact]
    public void 未設定或空字串時預設為raw()
    {
        Assert.Equal(AccessRecordParserSetting.Raw, AccessRecordParserSetting.Normalize(null));
        Assert.Equal(AccessRecordParserSetting.Raw, AccessRecordParserSetting.Normalize(""));
        Assert.Equal(AccessRecordParserSetting.Raw, AccessRecordParserSetting.Normalize("   "));
        Assert.False(AccessRecordParserSetting.IsStructured(null));
    }

    [Fact]
    public void 不認得的值退回raw()
    {
        Assert.Equal(AccessRecordParserSetting.Raw, AccessRecordParserSetting.Normalize("xml"));
        Assert.False(AccessRecordParserSetting.IsStructured("structured2"));
    }

    [Fact]
    public void structured大小寫不拘都算structured()
    {
        Assert.Equal(AccessRecordParserSetting.Structured, AccessRecordParserSetting.Normalize("structured"));
        Assert.Equal(AccessRecordParserSetting.Structured, AccessRecordParserSetting.Normalize(" Structured "));
        Assert.True(AccessRecordParserSetting.IsStructured("STRUCTURED"));
    }
}
