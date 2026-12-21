using HeliVMS.Devices.Ptz;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// §26 軌跡巡航（PTZ 連續移動路徑）：步驟可為「連續移動」＝速度向量持續 Dwell 秒，
/// 與預設點步驟可混排；控制器產出 Move 動作、執行器收到向量與秒數、期滿才進下一點。
/// </summary>
public class PatrolMoveTests
{
    private static readonly DateTime D00 = new(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Ten = TimeSpan.FromSeconds(10);

    private sealed class Clock
    {
        public DateTime Now = D00;
        public DateTime Utc() => Now;
    }

    private sealed class RecordingExecutor : IPtzExecutor
    {
        public List<string> Presets = new();
        public List<(PatrolMove Move, TimeSpan Duration)> Moves = new();

        public Task GotoPresetAsync(string presetName, CancellationToken ct = default)
        {
            Presets.Add(presetName);
            return Task.CompletedTask;
        }

        public Task ContinuousMoveAsync(PatrolMove move, TimeSpan duration, CancellationToken ct = default)
        {
            Moves.Add((move, duration));
            return Task.CompletedTask;
        }
    }

    private static (PatrolRunner Runner, RecordingExecutor Exec, Clock Clock) Setup(IReadOnlyList<PatrolStep> steps)
    {
        var clock = new Clock();
        var plan = new PatrolPlan("p", true, new TimeSpan(8, 0, 0), new TimeSpan(18, 0, 0), steps);
        var exec = new RecordingExecutor();
        return (new PatrolRunner(new PatrolController(plan, clock.Utc), exec), exec, clock);
    }

    [Fact]
    public async Task 軌跡步驟會產生連續移動動作並交給執行器()
    {
        var move = new PatrolMove(0.5, 0, 0);
        var (runner, exec, clock) = Setup([new PatrolStep(string.Empty, Ten, move)]);

        var action = await runner.TickOnceAsync();

        Assert.Equal(PatrolActionKind.Move, action.Kind);
        Assert.Equal(move, action.Move);
        Assert.Equal(Ten, action.Remaining);
        Assert.Empty(exec.Presets);
        Assert.Equal([(move, Ten)], exec.Moves);

        // 停留（移動）期滿才再發一次；同一步不重複下指令。
        clock.Now += TimeSpan.FromSeconds(5);
        var wait = await runner.TickOnceAsync();
        Assert.Equal(PatrolActionKind.Wait, wait.Kind);
        Assert.Single(exec.Moves);

        clock.Now += Ten;
        await runner.TickOnceAsync();
        Assert.Equal(2, exec.Moves.Count);
    }

    [Fact]
    public async Task 軌跡與預設點可混合並繞回()
    {
        var move = new PatrolMove(0, 0.25, 0);
        var (runner, exec, clock) = Setup([
            new PatrolStep(string.Empty, Ten, move),
            new PatrolStep("入口", Ten),
        ]);

        Assert.Equal(PatrolActionKind.Move, (await runner.TickOnceAsync()).Kind);
        clock.Now += Ten;
        Assert.Equal("入口", (await runner.TickOnceAsync()).PresetName);
        clock.Now += Ten;
        Assert.Equal(PatrolActionKind.Move, (await runner.TickOnceAsync()).Kind);

        Assert.Equal(["入口"], exec.Presets);
        Assert.Equal(2, exec.Moves.Count);
    }

    [Fact]
    public void 移動向量超範圍或全零視為不合法()
    {
        Assert.True(new PatrolMove(0.5, 0, 0).IsValid);
        Assert.True(new PatrolMove(0, 0, -1).IsValid);
        Assert.False(new PatrolMove(0, 0, 0).IsValid);
        Assert.False(new PatrolMove(1.5, 0, 0).IsValid);
        Assert.False(new PatrolMove(0, double.NaN, 0).IsValid);

        var normalized = PatrolMove.Normalize(2, -3, double.NaN);
        Assert.Equal(1, normalized.Pan);
        Assert.Equal(-1, normalized.Tilt);
        Assert.Equal(0, normalized.Zoom);
        Assert.True(normalized.IsValid);
    }

    [Fact]
    public void 軌跡步驟的Dwell為移動秒數且預設點欄留空()
    {
        var step = new PatrolStep(string.Empty, Ten, new PatrolMove(0, 0, 0.5));
        Assert.True(step.IsMove);
        Assert.Equal(Ten, step.Dwell);

        var preset = new PatrolStep("入口", Ten);
        Assert.False(preset.IsMove);
    }
}
