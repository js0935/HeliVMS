using System.Security.Cryptography;
using System.Text;
using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 舊版 DPAPI <c>CurrentUser</c> 範圍的裝置密碼改寫成 <c>LocalMachine</c>（背景服務 LocalSystem 才解得出）。
/// </summary>
/// <remarks>
/// 2026-12-16 現場：服務以 LocalSystem 重啟後 12 路全 401——舊密文是桌面使用者 CurrentUser 範圍加密的，
/// 服務解不開 → <see cref="DeviceRepository.SafeUnprotect"/> 退回原密文（Base64）當密碼送給攝影機。
/// 這裡釘住：能解就重新以 LocalMachine 封裝、改寫後仍解得出原密碼、解不開的列原樣不動。
/// </remarks>
public class DeviceSecretMigrationTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-secret-{Guid.NewGuid():N}.db");
    private readonly SqliteStore _store;
    private readonly DeviceRepository _repo;

    public DeviceSecretMigrationTests()
    {
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _repo = new DeviceRepository(_store, new AuditLogRepository(_store));
    }

    [Fact]
    public void 舊版CurrentUser密文會被改寫成LocalMachine且解得出原密碼()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        const string plain = "root1234";
        var legacy = Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser));
        var id = InsertDevice("125.227.64.37", legacy);

        var updated = _repo.ReencryptSecretsToLocalMachine();

        Assert.Equal(1, updated);
        var stored = StoredSecret(id);
        Assert.NotEqual(legacy, stored);
        Assert.Equal(plain, DeviceRepository.Unprotect(stored!));
        Assert.Equal(
            plain,
            Encoding.UTF8.GetString(ProtectedData.Unprotect(
                Convert.FromBase64String(stored!), null, DataProtectionScope.LocalMachine)));
    }

    [Fact]
    public void 解不開的密文原樣保留且不計入改寫()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var broken = Convert.ToBase64String(Encoding.UTF8.GetBytes("not-a-dpapi-blob"));
        var id = InsertDevice("10.0.0.9", broken);

        var updated = _repo.ReencryptSecretsToLocalMachine();

        Assert.Equal(0, updated);
        Assert.Equal(broken, StoredSecret(id));
    }

    [Fact]
    public void 沒有密碼的裝置不會被改寫()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var id = InsertDevice("10.0.0.10", null);

        var updated = _repo.ReencryptSecretsToLocalMachine();

        Assert.Equal(0, updated);
        Assert.Null(StoredSecret(id));
    }

    /// <summary>解不開的 DPAPI 密文不能被當成密碼回傳（否則攝影機收到 Base64 亂碼只回 401）。</summary>
    [Fact]
    public void 解不開的DPAPI密文不會被當成密碼回傳()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var brokenBlob = "AQAAANCMnd8BFdERjHoAwE/Cl+sBAAAA" + Convert.ToBase64String(Encoding.UTF8.GetBytes("broken"));

        Assert.Equal(string.Empty, DeviceRepository.SafeUnprotect(brokenBlob));
    }

    /// <summary>舊版明文密碼（不是 DPAPI blob）仍原樣回傳，維持相容。</summary>
    [Fact]
    public void 舊版明文密碼仍原樣回傳()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal("root1234", DeviceRepository.SafeUnprotect("root1234"));
    }

    private int InsertDevice(string ip, string? secret)
    {
        return _store.Query(
            """
            INSERT INTO devices (name, ip, port, username, password_encrypted, vendor)
            VALUES ('cam', $ip, 80, 'root', $pw, 'generic');
            SELECT last_insert_rowid();
            """,
            static r =>
            {
                r.Read();
                return (int)r.GetInt64(0);
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$ip", ip);
                cmd.Parameters.AddWithValue("$pw", (object?)secret ?? DBNull.Value);
            });
    }

    private string? StoredSecret(int id)
    {
        return _store.Query(
            "SELECT password_encrypted FROM devices WHERE id = $id;",
            static r => r.Read() && !r.IsDBNull(0) ? r.GetString(0) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));
    }

    public void Dispose()
    {
        _store.Dispose();
        try
        {
            File.Delete(_dbPath);
            File.Delete(_dbPath + "-wal");
            File.Delete(_dbPath + "-shm");
        }
        catch (IOException)
        {
            // 測試收尾，檔案被鎖不影響結果。
        }
    }
}
