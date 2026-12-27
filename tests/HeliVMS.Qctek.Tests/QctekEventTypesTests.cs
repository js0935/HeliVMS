using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// HeliVMS 事件 → QCTek CMS 型別碼的邊界（<see cref="QctekEventTypes"/>，§219）。
///
/// <para>
/// 這組常數是對線路的：CMS 只認得事件日誌型別 1–100，200–205 是 VTMS／POS 標籤。
/// 把 AI 事件錯對到 205 會讓「全部事件」的查詢整批消失在清單裡（見類別說明），
/// 所以邊界（100／101、199／200／205／206）與「查詢型別 0 不含 POS 標籤」都要釘住。
/// </para>
/// </summary>
public class QctekEventTypesTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(5, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    [InlineData(200, false)]
    public void 事件日誌型別只收一到一百(int typeCode, bool expected)
    {
        Assert.Equal(expected, QctekEventTypes.IsEventLog(typeCode));
    }

    [Theory]
    [InlineData(199, false)]
    [InlineData(200, true)]
    [InlineData(205, true)]
    [InlineData(206, false)]
    public void POS標籤型別只收兩百到兩百零五(int typeCode, bool expected)
    {
        Assert.Equal(expected, QctekEventTypes.IsPosTag(typeCode));
    }

    [Fact]
    public void 查詢型別不限時只比對事件日誌且不含POS標籤()
    {
        Assert.True(QctekEventTypes.Matches(QctekEventTypes.Any, QctekEventTypes.Event));
        Assert.True(QctekEventTypes.Matches(QctekEventTypes.Any, QctekEventTypes.Alarm));
        Assert.False(QctekEventTypes.Matches(QctekEventTypes.Any, 200));
        Assert.False(QctekEventTypes.Matches(QctekEventTypes.Any, 205));

        // 指定型別時就是精確比對（含 POS 標籤查詢，雖然我們一律回 0 筆）。
        Assert.True(QctekEventTypes.Matches(QctekEventTypes.Alarm, QctekEventTypes.Alarm));
        Assert.False(QctekEventTypes.Matches(QctekEventTypes.Alarm, QctekEventTypes.Event));
    }

    [Theory]
    [InlineData(1, "系統")]
    [InlineData(2, "操作")]
    [InlineData(3, "網路")]
    [InlineData(4, "事件")]
    [InlineData(5, "警報")]
    [InlineData(0, "其他")]
    [InlineData(205, "其他")]
    public void 型別碼的中文說明涵蓋五個已知型別其餘回其他(int typeCode, string expected)
    {
        Assert.Equal(expected, QctekEventTypes.Label(typeCode));
    }
}
