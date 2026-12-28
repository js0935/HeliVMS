using System.Diagnostics;

namespace HeliVMS.Media;

/// <summary>
/// 媒體探測／取影用的行程抽象（§293）：與 <c>HeliVMS.Recording.IProcessFactory</c> 同型，
/// 但 Media 不參考 Recording，所以各自留一條最小縫；正式路徑仍是真實 <see cref="Process"/>。
/// </summary>
internal interface IMediaProcess : IDisposable
{
    StreamReader StandardOutput { get; }

    StreamReader StandardError { get; }

    bool HasExited { get; }

    int ExitCode { get; }

    bool WaitForExit(int milliseconds);

    void Kill();
}

internal interface IMediaProcessFactory
{
    IMediaProcess Start(ProcessStartInfo startInfo);
}

internal sealed class DefaultMediaProcessFactory : IMediaProcessFactory
{
    public static DefaultMediaProcessFactory Instance { get; } = new();

    public IMediaProcess Start(ProcessStartInfo startInfo)
        => new SystemMediaProcess(Process.Start(startInfo) ?? throw new InvalidOperationException("無法啟動外部程序。"));

    private sealed class SystemMediaProcess(Process process) : IMediaProcess
    {
        public StreamReader StandardOutput => process.StandardOutput;

        public StreamReader StandardError => process.StandardError;

        public bool HasExited => process.HasExited;

        public int ExitCode => process.ExitCode;

        public bool WaitForExit(int milliseconds) => process.WaitForExit(milliseconds);

        public void Kill()
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception)
            {
                // 已經結束或無權限：與原 TryKill 相同，不往上拋。
            }
        }

        public void Dispose() => process.Dispose();
    }
}
