using System.Globalization;

namespace HeliVMS.Shared;

/// <summary>
/// 移動偵測區域遮罩（§41）：16×16 網格，每個 bit＝1 表示該格納入偵測。
/// </summary>
/// <remarks>
/// <para>
/// 儲存格式是 64 個 hex 字元（256 bit，MSB 先、逐格）：第 i 格的 bit 是
/// <c>hex[i / 4]</c> 的第 <c>3 - (i % 4)</c> 位。空白、長度不對、非 hex 字元一律視為
/// 「沒有遮罩」（全幅偵測）——設定是使用者可改的文字，讀不懂不能讓偵測整個停掉。
/// </para>
/// <para>
/// 純函式放在 Shared：桌面與 Agent 的偵測引擎都用同一份解析，UI 的網格也用同一份格式化。
/// </para>
/// </remarks>
public static class MotionMask
{
    public const int GridWidth = 16;

    public const int GridHeight = 16;

    /// <summary>網格格數（256）。</summary>
    public const int Cells = GridWidth * GridHeight;

    /// <summary>hex 字元數（64）。</summary>
    public const int HexLength = Cells / 4;

    /// <summary>全開（沒有遮罩）：64 個 <c>f</c>。</summary>
    public static string AllOn { get; } = new('f', HexLength);

    /// <summary>
    /// 解析 64 個 hex 字元的遮罩；空白／格式不對回 <c>null</c>（＝不遮罩、全幅偵測）。
    /// </summary>
    public static bool[]? Parse(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return null;
        }

        var trimmed = hex.Trim();
        if (trimmed.Length != HexLength)
        {
            return null;
        }

        var cells = new bool[Cells];
        for (var i = 0; i < Cells; i++)
        {
            var value = HexValue(trimmed[i / 4]);
            if (value < 0)
            {
                return null;
            }

            cells[i] = ((value >> (3 - (i % 4))) & 1) == 1;
        }

        return cells;
    }

    /// <summary>把 256 格格式化成 64 個 hex 字元（長度不對時補 <c>false</c>）。</summary>
    public static string Format(IReadOnlyList<bool> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);

        var chars = new char[HexLength];
        for (var nibble = 0; nibble < HexLength; nibble++)
        {
            var value = 0;
            for (var bit = 0; bit < 4; bit++)
            {
                var index = nibble * 4 + bit;
                if (index < cells.Count && cells[index])
                {
                    value |= 1 << (3 - bit);
                }
            }

            chars[nibble] = value.ToString("x", CultureInfo.InvariantCulture)[0];
        }

        return new string(chars);
    }

    /// <summary>這個遮罩是不是全開（<c>null</c> 或全部為 true）。</summary>
    public static bool IsAllOn(bool[]? cells)
    {
        if (cells is null)
        {
            return true;
        }

        foreach (var on in cells)
        {
            if (!on)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>納入偵測的格數（<c>null</c>＝全幅＝<see cref="Cells"/>）。</summary>
    public static int CountOn(bool[]? cells)
    {
        if (cells is null)
        {
            return Cells;
        }

        var count = 0;
        foreach (var on in cells)
        {
            if (on)
            {
                count++;
            }
        }

        return count;
    }

    private static int HexValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1,
    };
}
