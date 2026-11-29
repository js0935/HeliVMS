using System;
using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 缺檔暫存段的診斷只能留一筆：同一格被 QCC 查詢幾十次不該把日誌沖掉。
/// </summary>
public class DiagnosticKeyGateTests
{
    [Fact]
    public void 同一個鍵只會通過一次()
    {
        var gate = new DiagnosticKeyGate<long>();

        Assert.True(gate.TryEnter(41228));
        Assert.False(gate.TryEnter(41228));
        Assert.False(gate.TryEnter(41228));

        // 不同段仍要各自留一筆，否則第一筆會把後面的故障一起吞掉。
        Assert.True(gate.TryEnter(41229));
    }

    [Fact]
    public void 超過上限會清掉舊鍵讓新的鍵可以再報一次()
    {
        var gate = new DiagnosticKeyGate<int>(capacity: 2);

        Assert.True(gate.TryEnter(1));
        Assert.True(gate.TryEnter(2));
        Assert.True(gate.TryEnter(3));

        // 1 曾經報過，但容量已滿後清掉舊鍵；長時間運轉下寧可少許重複，
        // 也不能讓這個集合無限長大。
        Assert.True(gate.TryEnter(1));
    }

    [Fact]
    public void 重設後同一個鍵可以重新通過()
    {
        var gate = new DiagnosticKeyGate<string>();

        Assert.True(gate.TryEnter("seg-005554887.mp4"));
        Assert.False(gate.TryEnter("seg-005554887.mp4"));

        gate.Reset();

        Assert.True(gate.TryEnter("seg-005554887.mp4"));
    }

    [Fact]
    public void 上限必須大於零()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DiagnosticKeyGate<long>(capacity: 0));
    }
}
