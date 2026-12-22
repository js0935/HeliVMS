using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §36「最新影格優先」信箱：連放多張只會排一次繪製、永遠取到最新那張、
/// 畫完期間又來新影格時要再排一次。
/// </summary>
public class LatestFrameMailboxTests
{
    [Fact]
    public void 連續放入只排一次繪製並取到最新一張()
    {
        var mailbox = new LatestFrameMailbox<string>();

        Assert.True(mailbox.Post("f1"));
        Assert.False(mailbox.Post("f2"));
        Assert.False(mailbox.Post("f3"));

        Assert.Equal("f3", mailbox.Take());
        Assert.Null(mailbox.Take());
    }

    [Fact]
    public void 畫完沒新影格就不用再排()
    {
        var mailbox = new LatestFrameMailbox<string>();
        Assert.True(mailbox.Post("f1"));
        Assert.Equal("f1", mailbox.Take());

        Assert.False(mailbox.Complete());
        Assert.True(mailbox.Post("f2"));
    }

    [Fact]
    public void 畫完期間又來新影格就要再排一次()
    {
        var mailbox = new LatestFrameMailbox<string>();
        Assert.True(mailbox.Post("f1"));
        Assert.Equal("f1", mailbox.Take());
        Assert.False(mailbox.Post("f2")); // 還沒畫完：不再排

        Assert.True(mailbox.Complete());
        Assert.Equal("f2", mailbox.Take());
    }
}
