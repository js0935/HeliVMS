using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §52 對照快照保留規則：留最近 N 張、其餘列為待刪；邊界（空、剛好等於、負數）都要對。
/// </summary>
public class ImagingSnapshotRetentionTests
{
    private static readonly DateTime Base = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void 只留最新的N張其餘列為待刪()
    {
        var files = Enumerable.Range(0, 5)
            .Select(i => ($"f{i}.jpg", Base.AddMinutes(i)))
            .ToList();

        var obsolete = ImagingSnapshotRetention.SelectObsolete(files, keepFiles: 2);

        Assert.Equal(["f2.jpg", "f1.jpg", "f0.jpg"], obsolete);
        Assert.Equal(20, ImagingSnapshotRetention.KeepFiles);
        Assert.Equal("helivms-imaging", ImagingSnapshotRetention.FolderName);
    }

    [Fact]
    public void 邊界情況不多刪也不少刪()
    {
        Assert.Empty(ImagingSnapshotRetention.SelectObsolete([], keepFiles: 3));
        Assert.Empty(ImagingSnapshotRetention.SelectObsolete([("a.jpg", Base)], keepFiles: 1));

        // 超過保留數：全列為待刪。
        var all = ImagingSnapshotRetention.SelectObsolete([("a.jpg", Base), ("b.jpg", Base.AddSeconds(1))], keepFiles: 0);
        Assert.Equal(["b.jpg", "a.jpg"], all);

        // 同一時間：依路徑降冪決定保留順序（結果穩定，不隨列舉順序漂移）。
        var tie = ImagingSnapshotRetention.SelectObsolete(
            [("x-1.jpg", Base), ("x-2.jpg", Base), ("x-3.jpg", Base)],
            keepFiles: 1);
        Assert.Equal(["x-2.jpg", "x-1.jpg"], tie);
    }
}
