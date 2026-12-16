using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// DXF <c>TEXT</c>／<c>MTEXT</c> 的解析與點陣化（1-3 殘留）。
/// </summary>
/// <remarks>
/// 文字是平面圖上「這間是什麼房間」的唯一來源；之前只計數不畫，匯入後的圖只有牆沒有標註。
/// 這裡釘住：解析出位置／字高／內容、MTEXT 的格式碼清掉、ASCII 畫得出墨點、非 ASCII 略過（不畫成亂碼）。
/// </remarks>
public class MapDxfTextTests
{
    private const int MaxPixels = 256;

    private static string G(int code, string value) => $"{code}\n{value}\n";

    private static string Entity(string type, params (int Code, string Value)[] values)
        => G(0, type) + string.Concat(values.Select(v => G(v.Code, v.Value)));

    private static string Drawing(params string[] entities)
        => G(0, "SECTION") + G(2, "ENTITIES") + string.Concat(entities) + G(0, "ENDSEC") + G(0, "EOF");

    [Fact]
    public void 解析TEXT會變成文字圖形()
    {
        var text = Entity(
            "TEXT",
            (10, "1"), (20, "2"), (40, "10"), (50, "0"), (1, "ROOM 101"));

        var document = MapDxfParser.Parse(Drawing(text));

        var figure = Assert.IsType<MapDxfText>(Assert.Single(document.Figures));
        Assert.Equal(new MapDxfPoint(1, 2), figure.Position);
        Assert.Equal(10, figure.Height, 6);
        Assert.Equal(0, figure.RotationDegrees, 6);
        Assert.Equal("ROOM 101", figure.Text);
        Assert.Equal(0, document.SkippedEntities);
    }

    /// <summary>MTEXT 的前段（群組碼 3）與末段（1）要串起來，<c>\P</c> 換行與 <c>\f…;</c> 這類參數碼要清掉。</summary>
    [Fact]
    public void 解析MTEXT會串接分段並清掉格式碼()
    {
        var text = Entity(
            "MTEXT",
            (10, "0"), (20, "0"), (40, "2.5"),
            (3, "{\\fArial|b0;ROOM}"),
            (1, "\\P101 2F"));

        var document = MapDxfParser.Parse(Drawing(text));

        var figure = Assert.IsType<MapDxfText>(Assert.Single(document.Figures));
        Assert.Equal("ROOM 101 2F", figure.Text);
    }

    /// <summary>沒有文字內容或字高非正的 TEXT 要計入「不支援」而不是畫出空字。</summary>
    [Fact]
    public void 空文字或零字高的TEXT會計入跳過()
    {
        var empty = Entity("TEXT", (10, "0"), (20, "0"), (40, "10"));
        var zeroHeight = Entity("TEXT", (10, "0"), (20, "0"), (40, "0"), (1, "A"));
        var line = Entity("LINE", (10, "0"), (20, "0"), (11, "5"), (21, "0"));

        var document = MapDxfParser.Parse(Drawing(empty, zeroHeight, line));

        Assert.Single(document.Figures);
        Assert.Equal(2, document.SkippedEntities);
    }

    /// <summary>ASCII 文字要真的畫出墨點（不是只有清單裡多一筆）。</summary>
    [Fact]
    public void 點陣化ASCII文字會畫出墨點()
    {
        var text = Entity("TEXT", (10, "0"), (20, "0"), (40, "10"), (1, "AB"));
        var document = MapDxfParser.Parse(Drawing(text));
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);

        var image = MapDxfRasterizer.Render(document, projection);

        var ink = 0;
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                if (image.IsInk(x, y))
                {
                    ink++;
                }
            }
        }

        Assert.True(ink > 0, "ASCII 文字應該畫出墨點");
    }

    /// <summary>非 ASCII（中文）沒有點陣字型 → 略過，不畫成亂碼方框。</summary>
    [Fact]
    public void 非ASCII文字不會畫出墨點()
    {
        var text = Entity("TEXT", (10, "0"), (20, "0"), (40, "10"), (1, "會議室"));
        var document = MapDxfParser.Parse(Drawing(text));
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);

        var image = MapDxfRasterizer.Render(document, projection);

        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                Assert.False(image.IsInk(x, y), $"({x},{y}) 不該有墨點");
            }
        }
    }

    /// <summary>旋轉 90 度的文字要豎起來：墨點的包圍盒高度大於寬度（未旋轉時相反）。</summary>
    [Fact]
    public void 旋轉九十度的文字會豎起來()
    {
        var horizontal = MapDxfParser.Parse(Drawing(
            Entity("TEXT", (10, "0"), (20, "0"), (40, "10"), (50, "0"), (1, "ROOM"))));
        var rotated = MapDxfParser.Parse(Drawing(
            Entity("TEXT", (10, "0"), (20, "0"), (40, "10"), (50, "90"), (1, "ROOM"))));

        var flat = InkBox(horizontal);
        var upright = InkBox(rotated);

        Assert.True(flat.Width > flat.Height, $"未旋轉應為橫向：{flat}");
        Assert.True(upright.Height > upright.Width, $"旋轉 90 度應為豎向：{upright}");
    }

    private static (int Width, int Height) InkBox(MapDxfDocument document)
    {
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);
        var image = MapDxfRasterizer.Render(document, projection);
        var minX = int.MaxValue;
        var minY = int.MaxValue;
        var maxX = int.MinValue;
        var maxY = int.MinValue;
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                if (!image.IsInk(x, y))
                {
                    continue;
                }

                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        }

        return (maxX - minX + 1, maxY - minY + 1);
    }
}
