using System;
using System.Collections.Generic;

namespace HeliVMS.Shared;

/// <summary>
/// 讓同一個識別號在診斷日誌裡只留一筆的輕量閘門。
/// </summary>
/// <remarks>
/// <para>
/// QCC 的 CATALOG／OPENSECOND 會反覆查到同一筆缺檔暫存段；每查一次就寫一行，
/// 512 KB 的診斷日誌很快就會被同一個錯誤填滿，真正解釋失敗的 FRAM／命令行反而被沖掉。
/// 與 <c>camera.di.failed</c> 的頻率限制同一個道理：第一次一定要留痕，之後只留週期性心跳
/// 或完全不記，不能讓重試本身變成噪音。
/// </para>
/// <para>
/// 容量是行程層面的上限，不是語意的一部分：清掉舊鍵後同一段可能再報一次，可接受
/// （長時間運轉下比讓集合無限長大好）。
/// </para>
/// </remarks>
public sealed class DiagnosticKeyGate<TKey> where TKey : notnull
{
    private readonly object _sync = new();
    private readonly HashSet<TKey> _seen = new();
    private readonly int _capacity;

    public DiagnosticKeyGate(int capacity = 512)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _capacity = capacity;
    }

    /// <summary>這個鍵是否第一次通過（通過後同一鍵回 <see langword="false"/>）。</summary>
    public bool TryEnter(TKey key)
    {
        lock (_sync)
        {
            if (_seen.Contains(key))
            {
                return false;
            }

            if (_seen.Count >= _capacity)
            {
                _seen.Clear();
            }

            return _seen.Add(key);
        }
    }

    /// <summary>測試用：清掉記錄，讓下一輪重新開始。</summary>
    public void Reset()
    {
        lock (_sync)
        {
            _seen.Clear();
        }
    }
}
