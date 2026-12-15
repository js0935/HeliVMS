using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 行程身分（版本／建置時刻／啟動時刻）。
/// </summary>
/// <remarks>
/// 這個型別存在的理由是一個已經發生過的故障：磁碟上的發行檔落後 main 十一輪，而它執行
/// 起來與最新版一模一樣——同一個版本號、同樣的行為。所以這裡釘的兩件事缺一不可：
/// <b>版本</b>回答「是不是同一個產品線」，<b>建置時刻</b>回答「是不是同一輪建置」，
/// 而讀不到時間時必須誠實寫成「-」，不能拿現在的時間冒充建置時刻。
/// </remarks>
public class BuildIdentityTests
{
    [Fact]
    public void 版本是三個數字的產品版本()
    {
        // Directory.Build.props 的 <Version>0.1.0</Version>；不帶第四段（那是組譯細節，
        // 每一顆都會是 0）。
        Assert.Matches(@"^\d+\.\d+\.\d+$", BuildIdentity.Version);
        Assert.Equal("0.1.0", BuildIdentity.Version);
    }

    [Fact]
    public void 身分字串是版本建置啟動三個欄位()
    {
        // 線路（HELIVMS_BUILD）與日誌共用這一份格式：三個以空白分隔的欄位，
        // 其中時間是 UTC 的 ISO 8601（含 Z），讀不到就是 "-"。
        var parts = BuildIdentity.Describe().Split(' ');
        Assert.Equal(3, parts.Length);
        Assert.Equal(BuildIdentity.Version, parts[0]);
        Assert.Matches(@"^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z|-)$", parts[1]);
        Assert.Matches(@"^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z|-)$", parts[2]);

        // 測試宿主是一個真實存在的檔案，所以建置時刻讀得到；讀不到時 Execute 會是
        // "-"，那也是合法答案——所以這裡只要求在這一種宿主下拿得到數字，
        // 真正要釘住的是「不是空的、也不是現在」。
        Assert.NotNull(BuildIdentity.BuiltUtc);
        Assert.True(BuildIdentity.BuiltUtc < DateTime.UtcNow.AddMinutes(1));
    }

    [Fact]
    public void 讀不到時間時寫成減號而不是現在()
    {
        // 曾經的引誘是「拿不到就填現在」——那會讓一個 11 輪前的建置看起來是剛建的，
        // 正好抹掉這個型別唯一的用途。
        Assert.Equal("-", BuildIdentity.FormatUtc(null));
        var instant = new DateTime(2026, 12, 15, 2, 21, 25, DateTimeKind.Utc);
        Assert.Equal("2026-12-15T02:21:25Z", BuildIdentity.FormatUtc(instant));
        // 本地時間進來的也換成 UTC 再寫（現場機器是 UTC+8）。
        Assert.Equal(
            "2026-12-15T02:21:25Z",
            BuildIdentity.FormatUtc(instant.ToLocalTime()));
    }

    [Fact]
    public void 系統匣標籤用在地時間顯示建置時刻()
    {
        // 系統匣提示是操作員每天看到的那一行：短、在地時間。它與 NEMO 握手的 ISO 格式
        // 不同，但來源必須是同一個 BuiltUtc——顯示成 ISO（或空字串）等於把線路格式
        // 塞進 63 字元的提示裡。
        var label = BuildIdentity.BuiltLabel;
        Assert.Matches(@"^\d{2}-\d{2} \d{2}:\d{2}$", label);
        Assert.DoesNotContain("T", label);
        Assert.DoesNotContain("Z", label);
    }

    [Fact]
    public void 啟動時刻不晚於現在()
    {
        // 啟動時刻回答的是另一個問題（「這個記憶體裡的行程是不是剛啟動的那一個」），
        // 所以它必須是真的行程啟動時刻，不是型別第一次被讀到的時刻。
        Assert.NotNull(BuildIdentity.StartedUtc);
        Assert.True(BuildIdentity.StartedUtc <= DateTime.UtcNow.AddSeconds(1));
        Assert.True(BuildIdentity.StartedUtc > DateTime.UtcNow.AddDays(-2));
    }
}
