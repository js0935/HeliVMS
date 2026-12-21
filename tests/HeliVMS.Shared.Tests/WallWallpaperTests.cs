using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 監看牆桌布（<see cref="WallWallpaper"/>）：只有存在且是認得的圖檔才算數，
/// 其他一律回 null（桌面端退回原本的深色底）。
/// </summary>
public class WallWallpaperTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"helivms-wallpaper-{Guid.NewGuid():N}");

    public WallWallpaperTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void 鏡像牆可每面覆寫桌布否則沿用主牆()
    {
        Assert.Equal("wall.wallpaper", WallWallpaper.SettingKey);
        Assert.Equal("wall.wallpaper.0", WallWallpaper.MirrorKey(0));
        Assert.Equal("wall.wallpaper.2", WallWallpaper.MirrorKey(2));

        // 有覆寫用覆寫，空白（沒設）沿用主牆。
        Assert.Equal("b.png", WallWallpaper.Choose("b.png", "a.png"));
        Assert.Equal("a.png", WallWallpaper.Choose(null, "a.png"));
        Assert.Equal("a.png", WallWallpaper.Choose("   ", "a.png"));
        Assert.Null(WallWallpaper.Choose(null, null));
    }

    [Fact]
    public void 空白設定沒有桌布()
    {
        Assert.Null(WallWallpaper.Resolve(null));
        Assert.Null(WallWallpaper.Resolve(string.Empty));
        Assert.Null(WallWallpaper.Resolve("   "));
    }

    [Fact]
    public void 存在的圖檔會被正規化成絕對路徑()
    {
        var file = Path.Combine(_dir, "wall.PNG");
        File.WriteAllBytes(file, [0x89, 0x50, 0x4E, 0x47]);

        var resolved = WallWallpaper.Resolve(file);

        Assert.Equal(Path.GetFullPath(file), resolved);
        Assert.True(Path.IsPathRooted(resolved));
    }

    [Fact]
    public void 不存在的檔案或不是圖檔一律沒有桌布()
    {
        var missing = Path.Combine(_dir, "missing.png");
        var text = Path.Combine(_dir, "note.txt");
        File.WriteAllText(text, "x");

        Assert.Null(WallWallpaper.Resolve(missing));
        Assert.Null(WallWallpaper.Resolve(text));
        Assert.Null(WallWallpaper.Resolve("\0bad"));
    }
}
