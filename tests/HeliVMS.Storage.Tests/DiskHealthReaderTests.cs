using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 磁碟健康取樣來源（<see cref="WmiDiskHealthSource"/>，§255）。
///
/// <para>
/// WMI 讀到的型號／S.M.A.R.T. 需要實機與管理員權限，CI 上無法釘住；但這支的契約是
/// <b>fail-open</b>：任何一段讀不到（不是管理員、控制器不外露 S.M.A.R.T.、USB／RAID 橋接、
/// WMI 忙碌）都只讓該欄位變 <c>null</c>，不可以丟例外，而且每個固定磁碟區都要有一筆。
/// 這裡就釘這個契約與 <see cref="VolumeDiskHealth.Level"/> 的換算。
/// </para>
/// </summary>
public sealed class DiskHealthReaderTests
{
    [Fact]
    public void Wmi來源對每個磁碟區都回一筆且不丟例外()
    {
        var source = new WmiDiskHealthSource();

        var volumes = source.Read();

        Assert.NotNull(volumes);
        Assert.All(volumes, v =>
        {
            Assert.False(string.IsNullOrWhiteSpace(v.Root));
            // 讀不到就是 null（未知），不該是空字串。
            Assert.True(v.Model is null || v.Model.Length > 0);
            Assert.True(v.Serial is null || v.Serial.Length > 0);
        });
    }

    [Fact]
    public void 磁碟區健康等級依SMART取樣換算()
    {
        var failing = new VolumeDiskHealth("D:\\", "WD Purple", "SN1", new SmartAttributes(true, 10, 5, 30, 100));
        var healthy = new VolumeDiskHealth("E:\\", "WD Purple", "SN2", new SmartAttributes(false, 0, 0, 35, 100));
        var unknown = new VolumeDiskHealth("F:\\", null, null, null);

        Assert.Equal(DiskHealthLevel.Failing, failing.Level);
        Assert.Equal(DiskHealthLevel.Healthy, healthy.Level);
        Assert.Equal(DiskHealthLevel.Unknown, unknown.Level);
    }
}
