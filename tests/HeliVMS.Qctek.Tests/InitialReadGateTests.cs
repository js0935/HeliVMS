using System.Net;
using System.Net.Sockets;
using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 連線「第一包」的讀取（<see cref="InitialReadGate"/>，§232）。
///
/// <para>
/// 多工器與獨立 NEMO 埠都在這個階段等對端送第一個位元組；沉默沒有上限時連線物件永遠活著、
/// 專用執行緒被佔住，而日誌什麼都沒有。三個結果（有資料／對端關線／沉默逾時）要分得出來，
/// 而且<b>逾時只屬於第一包</b>：離開這裡時 <c>ReceiveTimeout</c> 必須還原成呼叫前的值，
/// 否則 NEMO 長連線（警報每 20 秒才一條）會在閒置時被砍，症狀是「畫面每隔幾十秒黑一次」。
/// </para>
/// </summary>
public sealed class InitialReadGateTests
{
    private static (TcpListener Listener, TcpClient Client, TcpClient Server) ConnectPair()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var connect = client.ConnectAsync(IPAddress.Loopback, port);
        var server = listener.AcceptTcpClient();
        connect.Wait(TimeSpan.FromSeconds(5));
        return (listener, client, server);
    }

    [Fact]
    public void 預設上限的重載讀到資料時回報Data與位元組數()
    {
        var (listener, client, server) = ConnectPair();
        try
        {
            var payload = "GET_LIVE_START"u8.ToArray();
            server.GetStream().Write(payload);
            server.GetStream().Flush();

            var buffer = new byte[64];
            var status = InitialReadGate.Read(client, client.GetStream(), buffer, out var count);

            Assert.Equal(InitialReadStatus.Data, status);
            Assert.Equal(payload.Length, count);
        }
        finally
        {
            client.Dispose();
            server.Dispose();
            listener.Stop();
        }
    }

    [Fact]
    public void 對端在第一包之前關線時回報Closed()
    {
        var (listener, client, server) = ConnectPair();
        try
        {
            server.Dispose();
            Thread.Sleep(100);

            var buffer = new byte[64];
            var status = InitialReadGate.Read(client, client.GetStream(), buffer, TimeSpan.FromSeconds(5), out var count);

            Assert.Equal(InitialReadStatus.Closed, status);
            Assert.Equal(0, count);
        }
        finally
        {
            client.Dispose();
            listener.Stop();
        }
    }

    [Fact]
    public void 沉默超過上限時回報TimedOut並還原原本的逾時設定()
    {
        var (listener, client, server) = ConnectPair();
        try
        {
            client.ReceiveTimeout = 1234;

            var buffer = new byte[64];
            var status = InitialReadGate.Read(client, client.GetStream(), buffer, TimeSpan.FromMilliseconds(100), out var count);

            Assert.Equal(InitialReadStatus.TimedOut, status);
            Assert.Equal(0, count);
            Assert.Equal(1234, client.ReceiveTimeout);
        }
        finally
        {
            client.Dispose();
            server.Dispose();
            listener.Stop();
        }
    }

    /// <summary>
    /// 已釋放的連線（StopAsync 或對端重設之後）讀寫逾時會拋例外：閘門要吞掉它並照常讀流，
    /// 不能讓收尾路徑多一個沒人接的例外（§232）。
    /// </summary>
    [Fact]
    public void 已釋放的連線不會讓逾時設定拋例外()
    {
        var client = new TcpClient();
        client.Dispose();
        using var stream = new MemoryStream("hello"u8.ToArray());
        var buffer = new byte[16];

        var status = InitialReadGate.Read(client, stream, buffer, TimeSpan.FromSeconds(1), out var count);

        Assert.Equal(InitialReadStatus.Data, status);
        Assert.Equal(5, count);
    }
}
