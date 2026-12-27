using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 網頁帳號登入的伺服器端工作階段（<see cref="AccountSessionStore"/>，§256）。
///
/// <para>
/// 這個暫存區是「WEB 登入使用 WPF 身分帳號」的憑證來源：簽發的 token 會被當成與 API 金鑰同級的
/// Bearer 憑證。守的是簽發後可讀回、不存在的 token 回 false、登出立即失效、過期後回 false 並移除、
/// 新增累積到門檻時順手清過期項目，以及 token 是高強度亂數的 base64url（無填充）。
/// 時鐘用 <see cref="TimeProvider"/> 注入，不靠真的等 12 小時。
/// </para>
/// </summary>
public sealed class AccountSessionStoreTests
{
    private sealed class FakeClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 28, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void 簽發後可以取回且帶出帳號角色顯示名稱與到期時間()
    {
        var clock = new FakeClock();
        var store = new AccountSessionStore(clock);

        var token = store.Create("alice", "admin", "Alice");

        Assert.False(string.IsNullOrEmpty(token));
        Assert.True(store.TryGet(token, out var session));
        Assert.Equal("alice", session.Username);
        Assert.Equal("admin", session.Role);
        Assert.Equal("Alice", session.DisplayName);
        Assert.Equal(clock.Now.UtcDateTime + AccountSessionStore.SessionTtl, session.ExpiresUtc);
    }

    [Fact]
    public void 不存在的token與空字串都回false()
    {
        var store = new AccountSessionStore(new FakeClock());

        Assert.False(store.TryGet(string.Empty, out _));
        Assert.False(store.TryGet("no-such-token", out _));
    }

    [Fact]
    public void 登出後token立即失效()
    {
        var store = new AccountSessionStore(new FakeClock());
        var token = store.Create("bob", "viewer", null);

        store.Revoke(token);

        Assert.False(store.TryGet(token, out _));
    }

    [Fact]
    public void 登出空字串或null不會丟例外()
    {
        var store = new AccountSessionStore(new FakeClock());

        store.Revoke(string.Empty);
        store.Revoke(null!);
    }

    [Fact]
    public void 過期後取回回false並移除該工作階段()
    {
        var clock = new FakeClock();
        var store = new AccountSessionStore(clock);
        var token = store.Create("carol", "viewer", "Carol");

        // 到期前一刻仍有效。
        clock.Now = clock.Now + AccountSessionStore.SessionTtl - TimeSpan.FromSeconds(1);
        Assert.True(store.TryGet(token, out _));

        // 剛好到期即失效（<= 判定），且第二次查詢也回 false（已被移除）。
        clock.Now = clock.Now + TimeSpan.FromSeconds(1);
        Assert.False(store.TryGet(token, out _));
        Assert.False(store.TryGet(token, out _));
    }

    [Fact]
    public void 新增累積到門檻時會順手清掉過期項目()
    {
        var clock = new FakeClock();
        var store = new AccountSessionStore(clock);
        var oldToken = store.Create("old", "viewer", null);
        clock.Now = clock.Now + AccountSessionStore.SessionTtl + TimeSpan.FromMinutes(1);

        // 再簽發 63 筆（含第 64 筆時觸發 PurgeExpired），舊 token 應已被清掉。
        var newest = oldToken;
        for (var i = 0; i < 63; i++)
        {
            newest = store.Create($"user{i}", "viewer", null);
        }

        Assert.False(store.TryGet(oldToken, out _));
        Assert.True(store.TryGet(newest, out _));
    }

    [Fact]
    public void token是base64url無填充且每次不同()
    {
        var store = new AccountSessionStore(new FakeClock());

        var first = store.Create("u1", "viewer", null);
        var second = store.Create("u2", "viewer", null);

        Assert.NotEqual(first, second);
        // 32 bytes 的 base64url 無填充長度是 43，且不含 +／/／=。
        Assert.Equal(43, first.Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", first);
    }
}
