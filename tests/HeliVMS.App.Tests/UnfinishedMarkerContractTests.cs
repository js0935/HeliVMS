using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// §134 未完成標記棘輪：<c>src/</c> 底下不准出現沒列管的 TODO／FIXME／HACK／XXX 或
/// <c>throw new NotImplementedException</c>。要留標記就得在 <see cref="Allowed"/> 寫下檔案與理由
/// （例如「等實機封包」），否則測試紅——避免「以後再補」變成沒人記得的洞。
/// </summary>
public sealed class UnfinishedMarkerContractTests
{
    /// <summary>
    /// 已列管的標記（key＝<c>相對路徑::種類</c>）。每條都要有理由與阻塞來源。
    /// </summary>
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        ["src/HeliVMS.Devices/Pongee/PongeeRecord.cs::TODO"] =
            "TODO(D1–D4)：刷卡記錄的卡號／時間／門號／放行位移待實機封包確認（硬體阻塞，見 docs/PONGEE-DECODE-PLAYBOOK.md）。",
    };

    private static readonly Regex Marker = new(@"\b(TODO|FIXME|HACK|XXX)\b", RegexOptions.Compiled);

    private static readonly Regex NotImplemented = new(@"throw\s+new\s+NotImplementedException", RegexOptions.Compiled);

    [Fact]
    public void 原始碼沒有未列管的未完成標記()
    {
        var offenders = Scan().Where(f => !Allowed.ContainsKey(f.Key)).Select(f => f.Key + " → " + f.Line).ToList();

        Assert.True(
            offenders.Count == 0,
            "src/ 出現未列管的未完成標記（要留請加進 Allowed 並寫理由）：\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void 已列管的未完成標記仍然存在()
    {
        // 白名單條目對不上（標記被修掉了）就要刪掉，否則例外清單會變成萬用鑰匙。
        var found = Scan().Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        var stale = Allowed.Keys.Where(k => !found.Contains(k)).ToList();

        Assert.True(
            stale.Count == 0,
            "Allowed 裡的條目在原始碼已找不到（請從清單移除）：\n" + string.Join("\n", stale));
    }

    [Fact]
    public void 掃描器本身看得到原始碼()
    {
        // 掃描器若因路徑或副檔名寫錯而掃不到檔案，前兩條會靜默通過。
        Assert.True(Scan().Count > 0, "掃描器一個標記都沒掃到，先確認掃描範圍（src/**/*.cs、*.js、*.xaml）");
        Assert.True(Directory.Exists(Path.Combine(SourceContract.RepoRoot(), "src", "HeliVMS.Web")), "找不到 src/HeliVMS.Web");
    }

    private static List<(string Key, string Line)> Scan()
    {
        var root = SourceContract.RepoRoot();
        var results = new List<(string Key, string Line)>();
        foreach (var file in EnumerateSourceFiles(Path.Combine(root, "src")))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var marker = Marker.Match(line);
                if (marker.Success)
                {
                    results.Add(($"{relative}::{marker.Groups[1].Value}", $"L{i + 1} {line.Trim()}"));
                }
                else if (NotImplemented.IsMatch(line))
                {
                    results.Add(($"{relative}::NotImplementedException", $"L{i + 1} {line.Trim()}"));
                }
            }
        }

        return results;
    }

    private static IEnumerable<string> EnumerateSourceFiles(string dir)
    {
        foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
        {
            var relative = file.Replace('\\', '/');
            if (relative.Contains("/obj/", StringComparison.Ordinal)
                || relative.Contains("/bin/", StringComparison.Ordinal)
                || relative.Contains("/node_modules/", StringComparison.Ordinal)
                || relative.Contains("/.vs/", StringComparison.Ordinal))
            {
                continue;
            }

            var ext = Path.GetExtension(file);
            if (ext is ".cs" or ".js" or ".xaml")
            {
                yield return file;
            }
        }
    }
}
