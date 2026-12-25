using System.Text;

namespace HeliVMS.Devices.Pongee;

/// <summary>
/// 把 TCP／序列埠讀到的位元組拼成一行行回應。
/// Pongee 回應以 CR LF 結尾（<c>T&lt;cc&gt;AA&lt;CR&gt;&lt;LF&gt;</c>），但 TCP 會分段送達，
/// 所以不能假設一次讀取就是一個完整回應；沒有換行就一直留在緩衝。
/// 超過上限的雜訊整批丟棄並忽略到下一行結尾，避免沒有換行的雜訊讓緩衝無限成長。
/// </summary>
public sealed class PongeeResponseReader
{
    /// <summary>單行上限（位元組）。刷卡記錄最長也只到數十個字元，4096 留給雜訊容忍。</summary>
    public const int DefaultMaxLineLength = 4096;

    private readonly List<byte> _buffer = [];
    private readonly int _maxLineLength;
    private bool _discarding;

    public PongeeResponseReader(int maxLineLength = DefaultMaxLineLength)
    {
        if (maxLineLength <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLineLength), maxLineLength, "單行上限必須大於 0。");
        }

        _maxLineLength = maxLineLength;
    }

    /// <summary>目前緩衝中尚未成行的位元組數（診斷／測試用）。</summary>
    public int BufferedLength => _buffer.Count;

    /// <summary>餵入位元組，回傳這次湊出的完整行（已去掉結尾的 CR LF）。</summary>
    public IReadOnlyList<string> Append(ReadOnlySpan<byte> data)
    {
        var lines = new List<string>();
        foreach (var b in data)
        {
            if (b == (byte)'\n')
            {
                if (_discarding)
                {
                    _discarding = false;
                    _buffer.Clear();
                    continue;
                }

                if (_buffer.Count > 0 && _buffer[^1] == (byte)'\r')
                {
                    _buffer.RemoveAt(_buffer.Count - 1);
                }

                if (_buffer.Count > 0)
                {
                    lines.Add(Encoding.ASCII.GetString(_buffer.ToArray()));
                }

                _buffer.Clear();
                continue;
            }

            if (_discarding)
            {
                continue;
            }

            _buffer.Add(b);
            if (_buffer.Count > _maxLineLength)
            {
                _buffer.Clear();
                _discarding = true;
            }
        }

        return lines;
    }
}
