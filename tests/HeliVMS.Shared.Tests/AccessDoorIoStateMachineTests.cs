using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §440 門磁／出口按鈕狀態機：DI 邊緣（含 active_low）、door_open／door_closed／door_held／tamper、
/// 出口按鈕授權與門未關門檻。
/// </summary>
public sealed class AccessDoorIoStateMachineTests
{
    private static readonly DateTime T0 = new(2027, 1, 2, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void 門磁上升沿代表門開而下降沿代表門關並帶開啟秒數()
    {
        var machine = new AccessDoorIoStateMachine(1);

        var opened = machine.OnDoorSensor(true, T0);
        Assert.Equal(new[] { DoorIoEventType.DoorOpen, DoorIoEventType.Tamper }, opened.Select(e => e.Type).ToArray());
        Assert.True(machine.IsOpen);
        Assert.Equal(T0, machine.OpenedAtUtc);

        var closed = machine.OnDoorSensor(false, T0.AddSeconds(12));
        var closedEvent = Assert.Single(closed);
        Assert.Equal(DoorIoEventType.DoorClosed, closedEvent.Type);
        Assert.Equal(12, closedEvent.OpenSeconds);
        Assert.False(machine.IsOpen);
        Assert.Null(machine.OpenedAtUtc);
    }

    [Fact]
    public void activeLow時下降沿代表門開而上升沿代表門關()
    {
        var machine = new AccessDoorIoStateMachine(1, activeLow: true);

        Assert.Empty(machine.OnDoorSensor(true, T0));
        Assert.False(machine.IsOpen);

        var opened = machine.OnDoorSensor(false, T0.AddSeconds(1));
        Assert.Contains(opened, e => e.Type == DoorIoEventType.DoorOpen);
        Assert.True(machine.IsOpen);

        var closed = machine.OnDoorSensor(true, T0.AddSeconds(6));
        var closedEvent = Assert.Single(closed);
        Assert.Equal(DoorIoEventType.DoorClosed, closedEvent.Type);
        Assert.Equal(5, closedEvent.OpenSeconds);
    }

    [Fact]
    public void 重複餵相同狀態不會重複產生事件()
    {
        var machine = new AccessDoorIoStateMachine(1);
        machine.OnAuthorizedUnlock(T0);

        Assert.Single(machine.OnDoorSensor(true, T0));
        Assert.Empty(machine.OnDoorSensor(true, T0.AddSeconds(1)));
        Assert.Empty(machine.OnDoorSensor(true, T0.AddSeconds(2)));

        Assert.Single(machine.OnDoorSensor(false, T0.AddSeconds(3)));
        Assert.Empty(machine.OnDoorSensor(false, T0.AddSeconds(4)));
    }

    [Fact]
    public void 未經授權開門會多產生一筆tamper事件()
    {
        var machine = new AccessDoorIoStateMachine(1);

        var events = machine.OnDoorSensor(true, T0);

        Assert.Equal(2, events.Count);
        Assert.Equal(DoorIoEventType.DoorOpen, events[0].Type);
        Assert.Equal(DoorIoEventType.Tamper, events[1].Type);
        Assert.Equal("no-authorization", events[1].Detail);
    }

    [Fact]
    public void 授權窗內開門不算tamper而超過窗才算()
    {
        var fresh = new AccessDoorIoStateMachine(1, tamperWindowSeconds: 5);
        fresh.OnAuthorizedUnlock(T0);
        Assert.Single(fresh.OnDoorSensor(true, T0.AddSeconds(2)));

        var stale = new AccessDoorIoStateMachine(1, tamperWindowSeconds: 5);
        stale.OnAuthorizedUnlock(T0);
        var events = stale.OnDoorSensor(true, T0.AddSeconds(10));
        Assert.Equal(2, events.Count);
        Assert.Equal(DoorIoEventType.Tamper, events[1].Type);
        Assert.Equal("authorization-expired", events[1].Detail);
    }

    [Fact]
    public void 出口按鈕上升沿回按鈕事件並授權開門()
    {
        var machine = new AccessDoorIoStateMachine(1, tamperWindowSeconds: 5);

        var pressed = machine.OnExitButton(true, T0);
        var button = Assert.Single(pressed);
        Assert.Equal(DoorIoEventType.ExitButton, button.Type);
        Assert.Empty(machine.OnExitButton(true, T0.AddSeconds(1)));
        Assert.Empty(machine.OnExitButton(false, T0.AddSeconds(2)));

        var opened = machine.OnDoorSensor(true, T0.AddSeconds(3));
        var openEvent = Assert.Single(opened);
        Assert.Equal(DoorIoEventType.DoorOpen, openEvent.Type);
    }

    [Fact]
    public void 門開超過門檻才回一次門未關事件()
    {
        var machine = new AccessDoorIoStateMachine(1, heldSeconds: 60);
        machine.OnAuthorizedUnlock(T0);
        machine.OnDoorSensor(true, T0);

        Assert.Empty(machine.Tick(T0.AddSeconds(59)));
        var held = machine.Tick(T0.AddSeconds(60));
        var heldEvent = Assert.Single(held);
        Assert.Equal(DoorIoEventType.DoorHeld, heldEvent.Type);
        Assert.Equal(60, heldEvent.OpenSeconds);
        Assert.Empty(machine.Tick(T0.AddSeconds(70)));

        machine.OnDoorSensor(false, T0.AddSeconds(80));
        machine.OnAuthorizedUnlock(T0.AddSeconds(100));
        machine.OnDoorSensor(true, T0.AddSeconds(100));
        Assert.Empty(machine.Tick(T0.AddSeconds(130)));
        Assert.Single(machine.Tick(T0.AddSeconds(160)));
    }

    [Fact]
    public void 門關著時不會回門未關事件()
    {
        var machine = new AccessDoorIoStateMachine(1, heldSeconds: 10);

        Assert.Empty(machine.Tick(T0));
        Assert.Empty(machine.Tick(T0.AddSeconds(300)));
        Assert.Null(machine.OpenSecondsAt(T0));
    }

    [Fact]
    public void 建構子驗證門編號與門檻()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AccessDoorIoStateMachine(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AccessDoorIoStateMachine(1, heldSeconds: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AccessDoorIoStateMachine(1, tamperWindowSeconds: -1));
    }
}
