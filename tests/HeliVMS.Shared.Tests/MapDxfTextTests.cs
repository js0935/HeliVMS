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
        Assert.Equal("ROOM\n101 2F", figure.Text);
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

    /// <summary>TEXT 的 72／73 非 0 時，DXF 規格說真正的錨點在 11／21（10／20 不再用於放置）。</summary>
    [Fact]
    public void TEXT對齊碼非零時會改用對齊點定位()
    {
        var text = Entity(
            "TEXT",
            (10, "0"), (20, "0"), (11, "50"), (21, "60"),
            (40, "10"), (72, "1"), (73, "2"), (1, "ROOM"));

        var figure = Assert.IsType<MapDxfText>(Assert.Single(MapDxfParser.Parse(Drawing(text)).Figures));

        Assert.Equal(new MapDxfPoint(50, 60), figure.Position);
        Assert.Equal(1, figure.HorizontalAlign);
        Assert.Equal(2, figure.VerticalAlign);
    }

    /// <summary>72／73 都是 0 時，即使有 11／21 也以插入點 10／20 為準（舊行為不變）。</summary>
    [Fact]
    public void TEXT對齊碼為零時仍用插入點()
    {
        var text = Entity(
            "TEXT",
            (10, "1"), (20, "2"), (11, "50"), (21, "60"),
            (40, "10"), (72, "0"), (73, "0"), (1, "ROOM"));

        var figure = Assert.IsType<MapDxfText>(Assert.Single(MapDxfParser.Parse(Drawing(text)).Figures));

        Assert.Equal(new MapDxfPoint(1, 2), figure.Position);
        Assert.Equal(0, figure.HorizontalAlign);
        Assert.Equal(0, figure.VerticalAlign);
    }

    /// <summary>置中＋垂直居中（72=1、73=2）的文字要對齊到錨點，不是從錨點往右上長。</summary>
    [Fact]
    public void 置中對齊的文字墨跡會以錨點為中心()
    {
        var line = Entity("LINE", (10, "0"), (20, "0"), (11, "100"), (21, "0"));
        var text = Entity(
            "TEXT",
            (10, "0"), (20, "0"), (11, "50"), (21, "20"),
            (40, "10"), (72, "1"), (73, "2"), (1, "AB"));
        var document = MapDxfParser.Parse(Drawing(line, text));
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);

        var box = InkBounds(document, projection, (int)projection.YToPixel(10));

        var centerX = (box.MinX + box.MaxX) / 2.0;
        var centerY = (box.MinY + box.MaxY) / 2.0;
        Assert.InRange(centerX, projection.XToPixel(50) - 3, projection.XToPixel(50) + 3);
        Assert.InRange(centerY, projection.YToPixel(20) - 3, projection.YToPixel(20) + 3);
    }

    /// <summary>靠右（72=2）的文字墨跡右緣要落在錨點上。</summary>
    [Fact]
    public void 靠右對齊的文字墨跡右緣會落在錨點()
    {
        var line = Entity("LINE", (10, "0"), (20, "0"), (11, "100"), (21, "0"));
        var text = Entity(
            "TEXT",
            (10, "0"), (20, "0"), (11, "50"), (21, "20"),
            (40, "10"), (72, "2"), (1, "AB"));
        var document = MapDxfParser.Parse(Drawing(line, text));
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);

        var box = InkBounds(document, projection, (int)projection.YToPixel(10));

        Assert.InRange(box.MaxX, projection.XToPixel(50) - 3, projection.XToPixel(50) + 3);
    }

    /// <summary>靠左（預設）的文字墨跡左緣要落在錨點上——既有行為不能被對齊改動。</summary>
    [Fact]
    public void 靠左對齊的文字墨跡左緣會落在錨點()
    {
        var line = Entity("LINE", (10, "0"), (20, "0"), (11, "100"), (21, "0"));
        var text = Entity(
            "TEXT",
            (10, "50"), (20, "20"),
            (40, "10"), (1, "AB"));
        var document = MapDxfParser.Parse(Drawing(line, text));
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);

        var box = InkBounds(document, projection, (int)projection.YToPixel(10));

        Assert.InRange(box.MinX, projection.XToPixel(50) - 3, projection.XToPixel(50) + 3);
    }

    /// <summary>MTEXT 的附著點 71 換算成水平／垂直對齊（1 左上 … 9 右下；預設 1 左上）。</summary>
    [Fact]
    public void MTEXT附著點71會換算成水平與垂直對齊()
    {
        var defaultTopLeft = Entity("MTEXT", (10, "0"), (20, "0"), (40, "2.5"), (1, "ROOM"));
        var center = Entity("MTEXT", (10, "0"), (20, "0"), (40, "2.5"), (71, "5"), (1, "ROOM"));
        var bottomRight = Entity("MTEXT", (10, "0"), (20, "0"), (40, "2.5"), (71, "9"), (1, "ROOM"));

        var a = Assert.IsType<MapDxfText>(Assert.Single(MapDxfParser.Parse(Drawing(defaultTopLeft)).Figures));
        var b = Assert.IsType<MapDxfText>(Assert.Single(MapDxfParser.Parse(Drawing(center)).Figures));
        var c = Assert.IsType<MapDxfText>(Assert.Single(MapDxfParser.Parse(Drawing(bottomRight)).Figures));

        Assert.Equal(0, a.HorizontalAlign);
        Assert.Equal(3, a.VerticalAlign);
        Assert.Equal(1, b.HorizontalAlign);
        Assert.Equal(2, b.VerticalAlign);
        Assert.Equal(2, c.HorizontalAlign);
        Assert.Equal(0, c.VerticalAlign);
    }

    /// <summary>MTEXT 預設左上附著：文字要掛在插入點下方（墨跡頂端落在錨點）。</summary>
    [Fact]
    public void MTEXT預設左上附著文字會掛在插入點下方()
    {
        var line = Entity("LINE", (10, "0"), (20, "0"), (11, "100"), (21, "0"));
        var text = Entity("MTEXT", (10, "50"), (20, "20"), (40, "10"), (1, "AB"));
        var document = MapDxfParser.Parse(Drawing(line, text));
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);

        var box = InkBounds(document, projection, (int)projection.YToPixel(10));

        Assert.InRange(box.MinY, projection.YToPixel(20) - 3, projection.YToPixel(20) + 3);
        Assert.InRange(box.MinX, projection.XToPixel(50) - 3, projection.XToPixel(50) + 3);
    }

    /// <summary>MTEXT 的 <c>\P</c> 要畫成兩行（第二行在第一行下方），不是擠成一行。</summary>
    [Fact]
    public void MTEXT的換行會畫成多行()
    {
        var line = Entity("LINE", (10, "0"), (20, "-30"), (11, "100"), (21, "-30"));
        var text = Entity("MTEXT", (10, "50"), (20, "0"), (40, "10"), (1, "A\\PB"));
        var document = MapDxfParser.Parse(Drawing(line, text));
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);

        var figure = Assert.IsType<MapDxfText>(Assert.Single(document.Figures, f => f is MapDxfText));
        Assert.Equal("A\nB", figure.Text);

        var box = InkBounds(document, projection, (int)projection.YToPixel(-29));
        var singleLineHeight = 10 * projection.PixelsPerUnit;

        Assert.True(
            box.MaxY - box.MinY > singleLineHeight * 1.5,
            $"兩行文字的高度應大於單行的 1.5 倍：{box.MaxY - box.MinY} vs {singleLineHeight}");
        Assert.InRange(box.MinY, projection.YToPixel(0) - 3, projection.YToPixel(0) + 3);
    }

    /// <summary>接了文字點陣化器（字型引擎）時，非 ASCII 文字會畫出墨點。</summary>
    [Fact]
    public void 提供文字點陣化器時非ASCII文字會畫出墨點()
    {
        var text = Entity("TEXT", (10, "0"), (20, "0"), (40, "10"), (1, "會議室"));
        var document = MapDxfParser.Parse(Drawing(text));
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);

        var image = MapDxfRasterizer.Render(
            document,
            projection,
            textRenderer: (_, _) => new MapDxfTextBitmap(2, 2, [255, 255, 255, 255], 0, 0));

        Assert.True(CountInk(image) > 0, "接了點陣化器時非 ASCII 文字應該畫出墨點");
    }

    /// <summary>點陣化器回 null（沒有可用字型）時退回舊行為：非 ASCII 不畫。</summary>
    [Fact]
    public void 文字點陣化器回null時非ASCII文字不畫()
    {
        var text = Entity("TEXT", (10, "0"), (20, "0"), (40, "10"), (1, "會議室"));
        var document = MapDxfParser.Parse(Drawing(text));
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);

        var image = MapDxfRasterizer.Render(document, projection, textRenderer: (_, _) => null);

        Assert.Equal(0, CountInk(image));
    }

    /// <summary>字型引擎畫好的橫向點陣，旋轉 90 度後要變成直向（繞錨點旋轉）。</summary>
    [Fact]
    public void 文字點陣會依旋轉角旋轉()
    {
        var line = Entity("LINE", (10, "0"), (20, "0"), (11, "100"), (21, "0"));
        var flat = Entity("TEXT", (10, "50"), (20, "20"), (40, "10"), (50, "0"), (1, "會議室"));
        var upright = Entity("TEXT", (10, "50"), (20, "20"), (40, "10"), (50, "90"), (1, "會議室"));
        MapDxfTextBitmap Mask(MapDxfText text, double heightPixels) =>
            new(20, 2, Enumerable.Repeat((byte)255, 40).ToArray(), 0, 0);

        var flatDoc = MapDxfParser.Parse(Drawing(line, flat));
        var flatProj = MapDxfProjection.Create(flatDoc.Bounds, MaxPixels);
        var flatBox = InkBounds(flatDoc, flatProj, (int)flatProj.YToPixel(10), Mask);

        var uprightDoc = MapDxfParser.Parse(Drawing(line, upright));
        var uprightProj = MapDxfProjection.Create(uprightDoc.Bounds, MaxPixels);
        var uprightBox = InkBounds(uprightDoc, uprightProj, (int)uprightProj.YToPixel(10), Mask);

        Assert.True(flatBox.MaxX - flatBox.MinX > flatBox.MaxY - flatBox.MinY, $"未旋轉應為橫向：{flatBox}");
        Assert.True(uprightBox.MaxY - uprightBox.MinY > uprightBox.MaxX - uprightBox.MinX, $"旋轉 90 度應為直向：{uprightBox}");
    }

    /// <summary>字型引擎的字型框上下有空白：裁到墨跡再對齊，錨點才會真的對到字。</summary>
    [Fact]
    public void 文字點陣會裁掉四周空白並保留墨跡()
    {
        // 4×3 點陣，只有 (2,1) 有墨。
        var coverage = new byte[12];
        coverage[(1 * 4) + 2] = 255;
        var bitmap = new MapDxfTextBitmap(4, 3, coverage, 10, 20);

        var cropped = bitmap.CropToInk();

        Assert.NotNull(cropped);
        Assert.Equal(1, cropped!.Width);
        Assert.Equal(1, cropped.Height);
        Assert.Equal(255, cropped.Coverage[0]);
        Assert.Equal(12, cropped.OffsetX);   // 10 + minX(2)
        Assert.Equal(19, cropped.TopY);      // 20 - minY(1)
    }

    [Fact]
    public void 文字點陣全空白時裁切回null()
    {
        var bitmap = new MapDxfTextBitmap(3, 2, new byte[6], 0, 0);

        Assert.Null(bitmap.CropToInk());
    }

    [Fact]
    public void 文字點陣沒有空白時裁切不變()
    {
        var bitmap = new MapDxfTextBitmap(2, 1, [1, 2], 5, 7);

        var cropped = bitmap.CropToInk();

        Assert.NotNull(cropped);
        Assert.Equal(2, cropped!.Width);
        Assert.Equal(1, cropped.Height);
        Assert.Equal(5, cropped.OffsetX);
        Assert.Equal(7, cropped.TopY);
        Assert.Equal(new byte[] { 1, 2 }, cropped.Coverage);
    }

    private static int CountInk(MapDxfImage image)
    {
        var count = 0;
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                if (image.IsInk(x, y))
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static (int MinX, int MinY, int MaxX, int MaxY) InkBounds(
        MapDxfDocument document,
        MapDxfProjection projection,
        int maxYExclusive = int.MaxValue,
        MapDxfTextRenderer? textRenderer = null)
    {
        var image = MapDxfRasterizer.Render(document, projection, textRenderer: textRenderer);
        var minX = int.MaxValue;
        var minY = int.MaxValue;
        var maxX = int.MinValue;
        var maxY = int.MinValue;
        for (var y = 0; y < Math.Min(image.Height, maxYExclusive); y++)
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

        return (minX, minY, maxX, maxY);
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
