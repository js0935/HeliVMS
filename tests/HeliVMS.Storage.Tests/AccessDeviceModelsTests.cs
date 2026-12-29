namespace HeliVMS.Storage.Tests;

/// <summary>
/// 卡機型號能力表（§330 門禁重設計）：對齊原 Pongee／Pegasus 軟體的卡機類型選單與能力欄位。
/// </summary>
public sealed class AccessDeviceModelsTests
{
    [Fact]
    public void 型號能力表含原軟體選單型號且欄位齊備()
    {
        var all = AccessDeviceModels.All;

        Assert.NotEmpty(all);
        foreach (var model in new[] { "PP3702", "PP6750V", "PP36", "PC6750", "PP85", "PP1074", "PP370", "PP3790" })
        {
            var info = AccessDeviceModels.Find(model);
            Assert.NotNull(info);
            Assert.Equal(model, info!.Model);
            Assert.False(string.IsNullOrWhiteSpace(info.Family));
            Assert.True(info.CardDigits is >= 8 and <= 10);
            Assert.Contains(AccessDeviceModels.CompareDevice, info.CompareModes);
            Assert.Contains(AccessDeviceModels.CompareComputer, info.CompareModes);
            Assert.Contains(AccessDeviceModels.ZoneAccess, info.TimeZoneTypes);
            Assert.Contains(AccessDeviceModels.ZoneAutoSwitch, info.TimeZoneTypes);
            Assert.Contains(AccessDeviceModels.ZoneChime, info.TimeZoneTypes);
            Assert.Contains(AccessDeviceModels.ZoneFree, info.TimeZoneTypes);
            Assert.Contains(AccessDeviceModels.DirectionCardInReaderExit, info.DirectionModes);
            Assert.Contains(AccessDeviceModels.DirectionReaderInCardExit, info.DirectionModes);
            Assert.False(string.IsNullOrWhiteSpace(info.Notes));
        }
    }

    [Fact]
    public void 型號查詢不分大小寫且未知型號回null()
    {
        Assert.Equal("PP6750V", AccessDeviceModels.Find("pp6750v")!.Model);
        Assert.Null(AccessDeviceModels.Find("NO-SUCH-MODEL"));
        Assert.Null(AccessDeviceModels.Find(" "));
        Assert.Null(AccessDeviceModels.Find(null));
        Assert.Equal(AccessDeviceModels.All.Count, AccessDeviceModels.All.Select(m => m.Model).Distinct().Count());
    }
}
