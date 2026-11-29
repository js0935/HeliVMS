using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace HeliVMS.Qctek.Nemo;

/// <summary>
/// QCC 的「裝置模組」端點：<c>/QCSystemStatus.bin</c>／<c>/QCCameraStatus.bin</c>／
/// <c>/QCBackupSystem.bin</c>（狀態與設定備份）＋ <c>/QCCamList.bin</c>／
/// <c>/QCUserList.bin</c>（遠端設定頁的相機／帳號清單，payload 由
/// <see cref="QctekRemoteList"/> 產生）。QCC 連上裝置後會輪詢這些路徑，404 會讓 QCC
/// 無限重試（實測 3 秒一次）並把對應的裝置功能停在「未就緒」；遠端設定頁則是
/// <b>兩份清單任一壞掉就整頁空白</b>（見 <see cref="QctekRemoteList"/>）。
/// </summary>
/// <remarks>
/// <para>
/// 版型由 QCC 端的回應解析器（<c>qc_center_decompiled</c>）還原：
/// </para>
/// <list type="bullet">
/// <item><c>QCSystemStatus</c>（<c>0x180004500</c>）：HTTP 200、body 開頭
/// <c>"NSSB"</c>＋u32 0、且<b>回應長度恰為 0x400（1024）bytes</b>——兩個條件都過了，
/// QCC 才會接著抓 <c>/QCBackupSystem.bin</c>。</item>
/// <item><c>QCCameraStatus</c>（<c>0x18000f740</c>）：body 開頭 <c>"NCSB"</c>＋u32 0＋
/// u32 列數；其後為每列 412 bytes 的相機狀態（名稱／IP／埠／連線旗標——欄位位移由
/// 解析器還原，但真機抓包缺跨欄位的對照，先回 0 列：QCC 收到「0 台」是合法狀態，
/// 不會重試；回錯誤的列反而可能讓解析器吃進垃圾）。</item>
/// <item><c>QCBackupSystem</c>（真機 <c>qc_web_server/support_bin.cpp</c>）：回應
/// <c>application/octet-stream</c> 的設定檔（真機是 <c>QC_Config::Export</c> 的 .cfg）；
/// QCC 的 BackupSystem 模組拿它做設定備份。HeliVMS 以自身的設定快照（JSON）替代——
/// 內容不同但「可下載的設定檔」語意相同，模組不再卡在重試。</item>
/// </list>
/// </remarks>
public static class QctekSupportBin
{
    /// <summary>SystemStatus 回應的固定長度（QCC 檢查 0x400）。</summary>
    public const int SystemStatusLength = 0x400;

    /// <summary>裝置 是否可辨識為支援 bin 端點的路徑。</summary>
    public static bool IsSupportBinPath(string path)
        => path.Equals("/QCSystemStatus.bin", StringComparison.OrdinalIgnoreCase) ||
           path.Equals("/QCCameraStatus.bin", StringComparison.OrdinalIgnoreCase) ||
           path.Equals("/QCBackupSystem.bin", StringComparison.OrdinalIgnoreCase) ||
           path.Equals("/QCCamList.bin", StringComparison.OrdinalIgnoreCase) ||
           path.Equals("/QCUserList.bin", StringComparison.OrdinalIgnoreCase);

    /// <summary>組出 SystemStatus 的 1024-byte NSSB payload。</summary>
    public static byte[] SystemStatus()
    {
        var buffer = new byte[SystemStatusLength];
        "NSSB"u8.CopyTo(buffer);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), 0);
        // 其餘位元組維持 0：解析器只驗魔術與長度；未知欄位照「未提供」的零值語意。
        return buffer;
    }

    /// <summary>組出 CameraStatus 的 NCSB payload（0 列——目前碼流狀態未對接）。</summary>
    public static byte[] CameraStatus()
    {
        var buffer = new byte[12];
        "NCSB"u8.CopyTo(buffer);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8), 0);
        return buffer;
    }

    /// <summary>
    /// 組出 BackupSystem 的設定檔內容（QCC 的設定備份下載）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 真機 <c>GET /QCBackupSystem.bin</c>（Basic admin）回 200、<c>application/octet-stream</c>、
    /// <c>NIBS</c> 魔術的 0x40-byte 標頭，後接 FNAM/FCON TLV（UTF-16LE 檔名、檔案內容分段）；
    /// 內容包含 <c>setting/user.bin</c> 等敏感設定（見
    /// <c>D:\sdk\rea\QCV8001\DYNAMIC-VERIFY.md</c> §4、<c>SECURITY-FINDINGS.md</c>）。
    /// NIBS 與 QCTekFCG 同屬 FNAM/FCON TLV 家族，但標頭不同；QCC 接受格式以實機證據為準。
    /// </para>
    /// <para>
    /// HeliVMS 只放<b>非敏感</b>的相容資訊（產品名、公開埠、頻道數），不包含帳號雜湊、
    /// 密碼、授權、登入/稽核資料或完整設定匯出。這保留 QCC 備份下載的線路相容性，
    /// 同時避免把敏感資料暴露給遠端用戶端。
    /// </para>
    /// </remarks>
    public static byte[] BackupSystem(string remoteConsolePort, int totalChannels)
    {
        var info = new StringBuilder();
        info.AppendLine("[HeliVMS]");
        info.AppendLine(CultureInfo.InvariantCulture, $"Product={QctekHttpResponder.ProductName}");
        info.AppendLine(CultureInfo.InvariantCulture, $"RemoteConsolePort={remoteConsolePort}");
        info.AppendLine(CultureInfo.InvariantCulture, $"TotalChannel={totalChannels}");
        info.AppendLine("Format=NIBS-compatible");
        info.AppendLine("SensitiveData=omitted");

        var fileName = "setting/helivms_backup_info.txt";
        var fileContent = Encoding.UTF8.GetBytes(info.ToString());
        return BuildNibsContainer((fileName, fileContent));
    }

    /// <summary>
    /// 建立最小 NIBS 相容容器。標頭 0x40 bytes：<c>"NIBS"</c> + u32 0 + u32 Unix 秒 + u32 1，
    /// 其餘填 0；之後是 FNAM/FCON TLV（FNAM: UTF-16LE 檔名含 NUL；FCON: 內容）。
    /// 欄位依 DYNAMIC-VERIFY.md §4 觀察的 NIBS 標頭描述。
    /// </summary>
    internal static byte[] BuildNibsContainer(params (string Name, byte[] Content)[] files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var payloadSize = 0;
        foreach (var (name, content) in files)
        {
            var nameBytes = Encoding.Unicode.GetBytes((name ?? string.Empty) + "\0");
            payloadSize += 4 + 4 + nameBytes.Length;
            payloadSize += 4 + 4 + (content?.Length ?? 0);
        }

        const int headerLength = 0x40;
        var buffer = new byte[headerLength + payloadSize];
        "NIBS"u8.CopyTo(buffer);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8), (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(12), 1);

        var offset = headerLength;
        foreach (var (name, content) in files)
        {
            var nameBytes = Encoding.Unicode.GetBytes((name ?? string.Empty) + "\0");
            "FNAM"u8.CopyTo(buffer.AsSpan(offset));
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset + 4), (uint)nameBytes.Length);
            nameBytes.CopyTo(buffer, offset + 8);
            offset += 8 + nameBytes.Length;

            var data = content ?? [];
            "FCON"u8.CopyTo(buffer.AsSpan(offset));
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset + 4), (uint)data.Length);
            data.CopyTo(buffer, offset + 8);
            offset += 8 + data.Length;
        }

        return buffer;
    }
}
