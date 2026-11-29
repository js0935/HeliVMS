using System.Buffers.Binary;
using System.Text;
using HeliVMS.Qctek.Nemo;
using Xunit;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// QCC 的裝置模組端點（/QCSystemStatus.bin 等）的線路格式守衛。
/// QCC 端解析器（qc_center 反編譯）對 SystemStatus 驗「NSSB」魔術＋回應長度
/// 恰 0x400；長度或魔術不對 QCC 會以 3 秒一次無限重試（實測）。
/// </summary>
public class QctekSupportBinTests
{
    [Fact]
    public void 系統狀態回應是NSSB魔術加恰一千零二十四位元組()
    {
        var body = QctekSupportBin.SystemStatus();

        Assert.Equal(QctekSupportBin.SystemStatusLength, body.Length);
        Assert.Equal(QctekSupportBin.SystemStatusLength, 0x400);
        Assert.Equal("NSSB", Encoding.ASCII.GetString(body, 0, 4));
        // 版型欄位（+4 u32）為 0：QCC 只驗魔術與長度，未知欄位零值＝未提供。
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(4)));
    }

    [Fact]
    public void 相機狀態回應是NCSB魔術且零列()
    {
        var body = QctekSupportBin.CameraStatus();

        Assert.Equal(12, body.Length);
        Assert.Equal("NCSB", Encoding.ASCII.GetString(body, 0, 4));
        // 0 列是合法狀態：QCC 收到「0 台」不會重試；回錯誤的列反而會讓解析器吃進垃圾。
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(8)));
    }

    [Fact]
    public void 備份回應是NIBS容器且只含非敏感資訊()
    {
        var body = QctekSupportBin.BackupSystem("80", 7);

        Assert.True(body.Length >= 0x40);
        Assert.Equal("NIBS", Encoding.ASCII.GetString(body, 0, 4));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(4)));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(12)));

        var text = ExtractNibsText(body);
        Assert.Contains("Product=QCV8001", text);
        Assert.Contains("RemoteConsolePort=80", text);
        Assert.Contains("TotalChannel=7", text);
        Assert.Contains("SensitiveData=omitted", text);
        // 真機備份會含 user.bin/帳號雜湊等敏感資料；HeliVMS 相容回應不得外洩。
        Assert.DoesNotContain("user.bin", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PasswordHash", text, StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractNibsText(byte[] body)
    {
        var text = new StringBuilder();
        var offset = 0x40;
        while (offset + 8 <= body.Length)
        {
            var tag = Encoding.ASCII.GetString(body, offset, 4);
            var length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(offset + 4)));
            offset += 8;
            if (length < 0 || offset + length > body.Length) break;

            if (tag == "FNAM")
            {
                var name = Encoding.Unicode.GetString(body, offset, length).TrimEnd('\0');
                text.AppendLine(name);
            }
            else if (tag == "FCON")
            {
                text.AppendLine(Encoding.UTF8.GetString(body, offset, length));
            }

            offset += length;
        }

        return text.ToString();
    }

    [Theory]
    [InlineData("/QCSystemStatus.bin", true)]
    [InlineData("/qccamerastatus.bin", true)]   // 路徑比對不分大小寫（QCV8001 用 _stricmp）
    [InlineData("/QCBackupSystem.bin", true)]
    [InlineData("/QCCamList.bin", true)]
    [InlineData("/qcuserlist.BIN", true)]
    [InlineData("/api/channels", false)]
    [InlineData("/", false)]
    [InlineData("/QCUnknown.bin", false)]
    public void 支援端點路徑的判準與大小寫無關(string path, bool expected)
    {
        Assert.Equal(expected, QctekSupportBin.IsSupportBinPath(path));
    }

    [Fact]
    public void 二進位路由對三端點各回正確內容長度()
    {
        var context = new QctekHttpResponder.Context(RemoteConsolePort: "80", TotalChannels: 3);

        var status = QctekHttpResponder.BuildBinaryBody("/QCSystemStatus.bin", context);
        var camera = QctekHttpResponder.BuildBinaryBody("/QCCameraStatus.bin", context);
        var backup = QctekHttpResponder.BuildBinaryBody("/QCBackupSystem.bin", context);
        var unknown = QctekHttpResponder.BuildBinaryBody("/QCUnknown.bin", context);

        Assert.Equal(0x400, status!.Value.Body.Length);
        Assert.Equal("application/octet-stream", status.Value.ContentType);
        Assert.Equal(12, camera!.Value.Body.Length);
        Assert.NotEmpty(backup!.Value.Body);
        Assert.Null(unknown);
    }

    [Fact]
    public void 遠端設定的兩份清單由同一份路由分派且內容型別對齊真機()
    {
        var context = new QctekHttpResponder.Context(
            RemoteConsolePort: "80",
            TotalChannels: 2,
            Cameras: [new QctekRemoteCamera("前門"), new QctekRemoteCamera("後門")],
            Users:
            [
                new QctekRemoteUser("admin", QctekRemoteList.AdminPermission, 1, IsCurrent: true),
            ]);

        var cameras = QctekHttpResponder.BuildBinaryBody("/QCCamList.bin", context);
        var users = QctekHttpResponder.BuildBinaryBody("/QCUserList.bin", context);

        // 真機對這兩支回 application/octet-stream; charset=utf-8（QC_Server 的路由）。
        Assert.Equal("application/octet-stream; charset=utf-8", cameras!.Value.ContentType);
        Assert.Equal("application/octet-stream; charset=utf-8", users!.Value.ContentType);
        Assert.Equal(0x10 + (2 * 0x11c), cameras.Value.Body.Length);
        Assert.Equal(0x10 + 0x228, users.Value.Body.Length);
        Assert.Equal("RMCL", Encoding.ASCII.GetString(cameras.Value.Body, 0, 4));
        Assert.Equal("RMUL", Encoding.ASCII.GetString(users.Value.Body, 0, 4));
    }

    [Fact]
    public void 沒有提供清單時回零列而不是讓QCC拿到壞掉的標頭()
    {
        // 中介層取不到資料庫（或路徑只是狀態端點）時 Cameras／Users 是 null。
        // 0 列是合法狀態；回 null 讓呼叫端 404 才是 QCC 的無限重試。
        var context = new QctekHttpResponder.Context(RemoteConsolePort: "80", TotalChannels: 0);

        var cameras = QctekHttpResponder.BuildBinaryBody("/QCCamList.bin", context);
        var users = QctekHttpResponder.BuildBinaryBody("/QCUserList.bin", context);

        Assert.NotNull(cameras);
        Assert.NotNull(users);
        Assert.Equal(0x10, cameras!.Value.Body.Length);
        Assert.Equal(0x10, users!.Value.Body.Length);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(cameras.Value.Body.AsSpan(8)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(users.Value.Body.AsSpan(8)));
    }
}
