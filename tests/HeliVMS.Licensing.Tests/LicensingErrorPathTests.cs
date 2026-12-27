using System.Security.Cryptography;
using System.Text;
using HeliVMS.Licensing.Crypto;

namespace HeliVMS.Licensing.Tests;

/// <summary>
/// 授權金鑰與授權字串的錯誤路徑（§220）。
///
/// <para>
/// 這些分支平常不會被走到，但它們是使用者「貼錯字／拿到壞檔」時唯一的回饋：解碼失敗要說得出
/// 是長度不對、含非十六進位字元，還是 Base64Url 壞掉；PEM 解析失敗要說得出是沒有內容還是
/// base64 壞掉。全部是純字串／純密碼學運算，不碰硬體與機器碼。
/// </para>
/// </summary>
public class LicensingErrorPathTests
{
    private static RSA PrivateKey => RsaPem.ParsePrivateKey(TestKeys.PrivateKeyPem);

    private static RSA PublicKey => RsaPem.ParsePublicKey(EmbeddedPublicKey.Value);

    // ── LicenseSerializer.TryVerify ──────────────────────────────────────────

    [Fact]
    public void 授權字串的Base64Url壞掉時回報解碼失敗()
    {
        var ok = LicenseSerializer.TryVerify("HELVMS-v2.@@@.@@@", PublicKey, out var payload, out var error);

        Assert.False(ok);
        Assert.Null(payload);
        Assert.Equal("Base64Url 解碼失敗", error);
    }

    /// <summary>
    /// 簽章是對的、但內容不是 JSON：這代表簽發端產出了壞 payload（或有人用私鑰簽了垃圾），
    /// 必須回「剖析失敗」而不是「簽章驗證失敗」——後者會讓追查方向整個歪掉。
    /// </summary>
    [Fact]
    public void 簽章有效但payload不是JSON時回報剖析失敗()
    {
        using var key = PrivateKey;
        var payloadBytes = Encoding.UTF8.GetBytes("{not-json");
        var signature = key.SignData(payloadBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var token = $"{LicenseSerializer.Prefix}.{Base64Url.Encode(payloadBytes)}.{Base64Url.Encode(signature)}";

        var ok = LicenseSerializer.TryVerify(token, PublicKey, out var payload, out var error);

        Assert.False(ok);
        Assert.Null(payload);
        Assert.StartsWith("payload 剖析失敗：", error);
    }

    // ── RsaPem ───────────────────────────────────────────────────────────────

    [Fact]
    public void PEM只有標頭沒有內容時明確拒絕()
    {
        var ex = Assert.Throws<ArgumentException>(() => RsaPem.ParsePublicKey(
            "-----BEGIN PUBLIC KEY-----\n-----END PUBLIC KEY-----"));

        Assert.Contains("PEM 不含 [PUBLIC KEY] 內容", ex.Message);
        Assert.Equal("pem", ex.ParamName);
    }

    [Fact]
    public void PEM內容不是合法base64時明確拒絕()
    {
        var ex = Assert.Throws<ArgumentException>(() => RsaPem.ParsePublicKey(
            "-----BEGIN PUBLIC KEY-----\n@@@@\n-----END PUBLIC KEY-----"));

        Assert.Contains("PEM [PUBLIC KEY] base64 解碼失敗", ex.Message);
        Assert.Equal("pem", ex.ParamName);
    }

    [Fact]
    public void 私鑰PEM匯出後可再解析回同一把金鑰()
    {
        using var original = PrivateKey;

        var pem = RsaPem.ToPrivatePem(original);

        Assert.StartsWith("-----BEGIN PRIVATE KEY-----", pem);
        Assert.EndsWith("-----END PRIVATE KEY-----\n", pem.Replace("\r\n", "\n"));
        using var parsed = RsaPem.ParsePrivateKey(pem);
        var a = original.ExportParameters(includePrivateParameters: true);
        var b = parsed.ExportParameters(includePrivateParameters: true);
        Assert.Equal(a.Modulus, b.Modulus);
        Assert.Equal(a.D, b.D);
    }

    // ── HmacLicenseKey ───────────────────────────────────────────────────────

    [Fact]
    public void 空白或null字串不是HMAC金鑰格式()
    {
        Assert.False(HmacLicenseKey.IsKeyFormat(null));
        Assert.False(HmacLicenseKey.IsKeyFormat("   "));
    }

    [Fact]
    public void 解碼空白金鑰時回報未提供金鑰()
    {
        Assert.False(HmacLicenseKey.TryDecode(null, out var bytes, out var error));
        Assert.Empty(bytes);
        Assert.Equal("未提供授權金鑰", error);

        Assert.False(HmacLicenseKey.TryDecode("   ", out _, out var blankError));
        Assert.Equal("未提供授權金鑰", blankError);
    }

    [Fact]
    public void 解碼長度不符的金鑰時回報實際收到的字元數()
    {
        var ok = HmacLicenseKey.TryDecode("AAAA-BBBB", out var bytes, out var error);

        Assert.False(ok);
        Assert.Empty(bytes);
        Assert.Contains("16 個 16 進位字元", error);
        Assert.Contains("實際收到 8 個", error);
    }

    [Fact]
    public void 解碼含非十六進位字元的金鑰時明確拒絕()
    {
        var ok = HmacLicenseKey.TryDecode("ZZZZ-BBBB-CCCC-DDDD", out var bytes, out var error);

        Assert.False(ok);
        Assert.Empty(bytes);
        Assert.Equal("授權金鑰含有非 16 進位字元", error);
    }

    [Fact]
    public void 格式化長度不對的位元組時拒絕()
    {
        var ex = Assert.Throws<ArgumentException>(() => HmacLicenseKey.Format(new byte[7]));

        Assert.Equal("bytes", ex.ParamName);
        Assert.Contains("8 個位元組", ex.Message);
    }

    [Fact]
    public void 簽發時拒絕超出範圍的授權對象索引()
    {
        Assert.False(HmacLicenseKey.TryCreate(8, 0, 16, null, "A1B2C3D4", out _, out var high));
        Assert.Contains("授權對象索引必須介於 0 ~ 15", high);

        Assert.False(HmacLicenseKey.TryCreate(8, 0, -1, null, "A1B2C3D4", out _, out var low));
        Assert.Contains("授權對象索引必須介於 0 ~ 15", low);
    }

    [Fact]
    public void 簽發時機器碼無效會直接拒絕()
    {
        Assert.False(HmacLicenseKey.TryCreate(8, 0, 0, null, "", out _, out var empty));
        Assert.Contains("無法取得本機機器碼", empty);

        Assert.False(HmacLicenseKey.TryCreate(8, 0, 0, null, "ZZZZ", out _, out var nonHex));
        Assert.Contains("不是有效的 16 進位字串", nonHex);
    }

    /// <summary>
    /// 驗證時把「解碼失敗」的原因原封不動帶出來：使用者要看得到是長度不對還是字元不對，
    /// 而不是一律「授權無效」。
    /// </summary>
    [Fact]
    public void 驗證格式不對的金鑰時回報解碼失敗原因()
    {
        var state = HmacLicenseKey.Validate(
            "ZZZZ-BBBB-CCCC-DDDD",
            "A1B2C3D4E5F6",
            new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(LicenseStatus.Invalid, state.Status);
        Assert.Null(state.Payload);
        Assert.Equal("授權金鑰含有非 16 進位字元", state.Message);
    }
}
