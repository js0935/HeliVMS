using System.Text.Json;
using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §17 IO 連動規則升級的儲存層契約：有序多動作子表、觸發語意、SOP 群組、
/// 舊資料合成與刪除牽連、設定備份白名單。
/// </summary>
public sealed class IoAutomationStorageTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly IoPortRepository _ports;
    private readonly IoRuleRepository _rules;
    private readonly IoSopRepository _sops;

    public IoAutomationStorageTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-ioauto-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _ports = new IoPortRepository(_store);
        _rules = new IoRuleRepository(_store);
        _sops = new IoSopRepository(_store);
        _store.Execute(
            """
            INSERT INTO channels (device_id, name, main_rtsp, sub_rtsp, codec, audio_enabled, audio_encoder)
            VALUES (NULL, '測試頻道', 'rtsp://127.0.0.1:8554/ch1', NULL, 'h264', 1, 'copy');
            """);
    }

    private long AddPort(IoPortKind kind, int number, string name = "接點")
        => _ports.Add(1, kind, number, name, IoPolarity.NormallyOpen);

    private long CountRows(string table) =>
        _store.Query($"SELECT COUNT(*) FROM {table};", static r =>
        {
            r.Read();
            return r.GetInt64(0);
        });

    [Fact]
    public void 舊版新增規則會轉成一筆動作子列()
    {
        var di = AddPort(IoPortKind.Di, 1);
        var ruleId = _rules.Add(
            di,
            IoActionKind.Alarm,
            null,
            "motion",
            retriggerSec: 45,
            linkChannelId: 1,
            linkSnapshot: true,
            linkSoundPath: "alert.wav",
            linkMap: true,
            resetSeconds: 9);

        var child = Assert.Single(_rules.ListActions(ruleId));
        Assert.Equal(ruleId, child.RuleId);
        Assert.Equal(0, child.Seq);
        Assert.Equal(IoActionKind.Alarm, child.ActionKind);
        Assert.Equal("motion", child.EventType);
        Assert.Equal(1, child.TargetChannelId);
        Assert.True(child.LinkSnapshot);
        Assert.Equal("alert.wav", child.SoundPath);
        Assert.True(child.LinkMap);
        Assert.Equal(9, child.ResetSeconds);

        var rule = Assert.Single(_rules.List());
        Assert.Equal(IoTriggerMode.Edge, rule.TriggerMode);
        var attached = Assert.Single(rule.Actions!);
        Assert.Equal(child.Id, attached.Id);
    }

    [Fact]
    public void 確認警報動作可寫入並讀回()
    {
        var di = AddPort(IoPortKind.Di, 1);
        var ruleId = _rules.Add(
            di,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.AcknowledgeAlarms, DelayMs: 120)],
            IoTriggerMode.Edge,
            retriggerSec: 0);

        var action = Assert.Single(_rules.ListActions(ruleId));
        Assert.Equal(IoActionKind.AcknowledgeAlarms, action.ActionKind);
        Assert.Equal(120, action.DelayMs);
    }

    [Fact]
    public void 沒有動作子列時會由舊欄位合成動作()
    {
        var di = AddPort(IoPortKind.Di, 1);
        var ruleId = _rules.Add(di, IoActionKind.Alarm, null, "tamper", linkChannelId: 1, linkFullscreen: true);
        _store.Execute("DELETE FROM io_rule_actions WHERE rule_id = $id;", cmd => cmd.Parameters.AddWithValue("$id", ruleId));

        var rule = Assert.Single(_rules.List());
        var action = Assert.Single(rule.Actions!);
        Assert.Equal(0, action.Id);
        Assert.Equal(ruleId, action.RuleId);
        Assert.Equal(IoActionKind.Alarm, action.ActionKind);
        Assert.Equal("tamper", action.EventType);
        Assert.Equal(1, action.TargetChannelId);
        Assert.True(action.LinkFullscreen);
    }

    [Fact]
    public void 多動作依序號讀回且整批取代()
    {
        var di = AddPort(IoPortKind.Di, 1);
        var doPort = AddPort(IoPortKind.Do, 1);
        var ruleId = _rules.Add(
            di,
            [
                new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: doPort, OutputSeconds: 5),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "io_trigger"),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.BringToWall, TargetChannelId: 1, LinkFullscreen: true),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.PtzPreset, TargetChannelId: 1, Param: "大門口", DelayMs: 250),
            ],
            IoTriggerMode.Level,
            retriggerSec: 12);

        var actions = _rules.ListActions(ruleId);
        Assert.Equal([0, 1, 2, 3], actions.Select(a => a.Seq).ToArray());
        Assert.Equal(
            [IoActionKind.ToggleDo, IoActionKind.Alarm, IoActionKind.BringToWall, IoActionKind.PtzPreset],
            actions.Select(a => a.ActionKind).ToArray());
        Assert.Equal(5, actions[0].OutputSeconds);
        Assert.Equal(250, actions[3].DelayMs);
        Assert.Equal("大門口", actions[3].Param);

        var rule = Assert.Single(_rules.List());
        Assert.Equal(IoTriggerMode.Level, rule.TriggerMode);
        Assert.Equal(12, rule.RetriggerSec);
        Assert.Equal(4, rule.Actions!.Count);

        var replaced = _rules.ReplaceActions(
            ruleId,
            [
                new IoRuleActionRecord(0, 0, 0, IoActionKind.Sound, SoundPath: "siren.wav"),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.Notify, Param: "閘門開啟"),
            ]);
        Assert.Equal([0, 1], replaced.Select(a => a.Seq).ToArray());
        Assert.Equal([IoActionKind.Sound, IoActionKind.Notify], replaced.Select(a => a.ActionKind).ToArray());
        Assert.Equal("sound", _store.Query("SELECT action_kind FROM io_rules WHERE id = $id;", static r =>
        {
            r.Read();
            return r.GetString(0);
        }, cmd => cmd.Parameters.AddWithValue("$id", ruleId)));

        Assert.True(_rules.Update(
            ruleId,
            di,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "door")],
            IoTriggerMode.Edge,
            retriggerSec: 30));
        var updated = Assert.Single(_rules.List());
        Assert.Equal(IoTriggerMode.Edge, updated.TriggerMode);
        Assert.Equal("door", Assert.Single(updated.Actions!).EventType);
    }

    [Fact]
    public void 舊版更新會同步取代動作子列()
    {
        var di = AddPort(IoPortKind.Di, 1);
        var doPort = AddPort(IoPortKind.Do, 1);
        var ruleId = _rules.Add(
            di,
            [
                new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: doPort),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.BringToWall, TargetChannelId: 1),
            ]);

        Assert.True(_rules.Update(ruleId, di, IoActionKind.Alarm, null, "tamper", 20, true, linkMap: true));

        var rule = Assert.Single(_rules.List());
        var action = Assert.Single(_rules.ListActions(ruleId));
        Assert.Equal(IoActionKind.Alarm, rule.ActionKind);
        Assert.Equal("tamper", action.EventType);
        Assert.True(action.LinkMap);
        Assert.Equal(1, CountRows("io_rule_actions"));
    }

    [Fact]
    public void 刪除規則會清掉動作子列()
    {
        var di = AddPort(IoPortKind.Di, 1);
        var ruleId = _rules.Add(
            di,
            [
                new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "io_trigger"),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.BringToWall, TargetChannelId: 1),
            ]);

        Assert.Equal(2, CountRows("io_rule_actions"));
        Assert.True(_rules.Delete(ruleId));
        Assert.Empty(_rules.List());
        Assert.Equal(0, CountRows("io_rule_actions"));
        Assert.Empty(_rules.ListActions(ruleId));
    }

    [Fact]
    public void 刪除輸入接點會清掉規則與動作子列()
    {
        var di = AddPort(IoPortKind.Di, 1);
        var di2 = AddPort(IoPortKind.Di, 2);
        var modbusPort = _ports.EnsureForIoChannel(1, 901, IoPortKind.Di, 1, "Modbus DI", IoPolarity.NormallyOpen).Id;
        var ruleDi = _rules.Add(di, [new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "io_trigger")]);
        var ruleDi2 = _rules.Add(di2, [new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "io_trigger")]);
        var ruleModbus = _rules.Add(modbusPort, [new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "io_trigger")]);

        Assert.True(_ports.Delete(di));
        Assert.DoesNotContain(_rules.List(), r => r.InputPortId == di);
        Assert.Empty(_rules.ListActions(ruleDi));
        Assert.Equal(2, CountRows("io_rule_actions"));

        _ports.DeleteByIoChannel(901);
        Assert.DoesNotContain(_rules.List(), r => r.InputPortId == modbusPort);
        Assert.Equal(ruleDi2, Assert.Single(_rules.List()).Id);
        Assert.Equal(1, CountRows("io_rule_actions"));
        Assert.Empty(_rules.ListActions(ruleModbus));
    }

    [Fact]
    public void 刪除輸出接點會清掉參照它的動作與SOP步驟()
    {
        var di = AddPort(IoPortKind.Di, 1);
        var do1 = AddPort(IoPortKind.Do, 1);
        var do2 = AddPort(IoPortKind.Do, 2);
        var ruleA = _rules.Add(di, [
            new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: do1),
            new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "io_trigger"),
        ]);
        var ruleB = _rules.Add(di, [
            new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: do2),
        ]);
        _sops.Add("SOP", null, [
            new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: do1),
            new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: do2),
        ]);

        Assert.True(_ports.Delete(do1));

        var actionA = Assert.Single(_rules.ListActions(ruleA));
        Assert.Equal(IoActionKind.Alarm, actionA.ActionKind);
        Assert.Single(_rules.ListActions(ruleB));
        var sop = Assert.Single(_sops.List());
        var step = Assert.Single(sop.Steps!);
        Assert.Equal(do2, step.OutputPortId);

        Assert.True(_ports.Delete(do2));
        Assert.Empty(_rules.ListActions(ruleB));
        Assert.Empty(Assert.Single(_sops.List()).Steps!);
    }

    [Fact]
    public void SOP群組會保存有序步驟且刪除時一併清掉()
    {
        var doPort = AddPort(IoPortKind.Do, 1);
        var groupId = _sops.Add("夜間鎖門", "大門與側門", [
            new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "io_trigger"),
            new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: doPort, OutputSeconds: 8, DelayMs: 500),
        ]);

        var group = Assert.Single(_sops.List());
        Assert.Equal(groupId, group.Id);
        Assert.Equal("夜間鎖門", group.Name);
        Assert.Equal("大門與側門", group.Comment);
        var steps = group.Steps!;
        Assert.Equal([0, 1], steps.Select(s => s.Seq).ToArray());
        Assert.Equal(500, steps[1].DelayMs);
        Assert.Equal(groupId, steps[1].RuleId);

        Assert.True(_sops.Update(groupId, "夜間鎖門2", null, [
            new IoRuleActionRecord(0, 0, 0, IoActionKind.Notify, Param: "完成"),
        ]));
        var updated = Assert.Single(_sops.List());
        Assert.Equal("夜間鎖門2", updated.Name);
        Assert.Equal("", updated.Comment);
        Assert.Equal(IoActionKind.Notify, Assert.Single(updated.Steps!).ActionKind);

        Assert.True(_sops.Delete(groupId));
        Assert.Empty(_sops.List());
        Assert.Equal(0, CountRows("io_sop_groups"));
        Assert.Equal(0, CountRows("io_sop_steps"));
        Assert.Throws<ArgumentException>(() => _sops.Add("空", null, []));
    }

    [Fact]
    public void 無效動作在儲存前被擋下()
    {
        var di = AddPort(IoPortKind.Di, 1);
        Assert.Throws<ArgumentException>(() => _rules.Add(di, [], IoTriggerMode.Edge));
        Assert.Throws<ArgumentException>(() => _rules.Add(di, [new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo)]));
        Assert.Throws<ArgumentException>(() => _rules.Add(di, [new IoRuleActionRecord(0, 0, 0, IoActionKind.BringToWall)]));
        Assert.Throws<ArgumentException>(() => _rules.Add(di, [new IoRuleActionRecord(0, 0, 0, IoActionKind.Sound)]));
        Assert.Throws<ArgumentException>(() => _rules.Add(di, [new IoRuleActionRecord(0, 0, 0, IoActionKind.PtzPreset, TargetChannelId: 1)]));
        Assert.Throws<ArgumentException>(() => _rules.Add(di, [new IoRuleActionRecord(0, 0, 0, IoActionKind.ResetLayout)]));
        Assert.Throws<ArgumentException>(() => _rules.Add(di, [new IoRuleActionRecord(0, 0, 0, IoActionKind.Notify)]));
        Assert.Throws<ArgumentException>(() => _rules.Add(di, [new IoRuleActionRecord(0, 0, 0, IoActionKind.Sop)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => _rules.Add(di, [new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "x", DelayMs: -1)]));
        Assert.Empty(_rules.List());
        Assert.Equal(0, CountRows("io_rule_actions"));
    }

    [Fact]
    public void 重新初始化會補回缺失的動作子表與觸發模式欄位()
    {
        var di = AddPort(IoPortKind.Di, 1);
        _rules.Add(di, IoActionKind.Alarm, null, "motion");

        _store.Execute(
            """
            DROP TABLE io_rule_actions;
            DROP TABLE io_sop_groups;
            DROP TABLE io_sop_steps;
            ALTER TABLE io_rules DROP COLUMN trigger_mode;
            """);

        _store.Initialize();

        Assert.Equal(3, _store.Query(
            "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('io_rule_actions','io_sop_groups','io_sop_steps');",
            static r =>
            {
                r.Read();
                return r.GetInt32(0);
            }));
        var rule = Assert.Single(_rules.List());
        Assert.Equal(IoTriggerMode.Edge, rule.TriggerMode);
        Assert.Equal(IoActionKind.Alarm, Assert.Single(rule.Actions!).ActionKind);
        Assert.True(_sops.List().Count == 0);
    }

    [Fact]
    public void 設定備份包含IO動作與SOP子表()
    {
        var di = AddPort(IoPortKind.Di, 1);
        _rules.Add(di, [
            new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "io_trigger"),
            new IoRuleActionRecord(0, 0, 0, IoActionKind.BringToWall, TargetChannelId: 1),
        ], IoTriggerMode.Level);
        _sops.Add("SOP", null, [
            new IoRuleActionRecord(0, 0, 0, IoActionKind.Notify, Param: "完成"),
        ]);

        var backupPath = Path.Combine(Path.GetTempPath(), $"helivms-ioauto-backup-{Guid.NewGuid():N}.json");
        try
        {
            var service = new SettingsBackupService(_store, "test");
            service.ExportTo(backupPath);

            using (var doc = JsonDocument.Parse(File.ReadAllText(backupPath)))
            {
                var tables = doc.RootElement.GetProperty("tables");
                Assert.Equal(2, tables.GetProperty("io_rule_actions").GetArrayLength());
                Assert.Equal(1, tables.GetProperty("io_sop_groups").GetArrayLength());
                Assert.Equal(1, tables.GetProperty("io_sop_steps").GetArrayLength());

                var names = tables.EnumerateObject().Select(p => p.Name).ToList();
                Assert.True(names.IndexOf("io_rules") < names.IndexOf("io_rule_actions"));
                Assert.True(names.IndexOf("io_sop_groups") < names.IndexOf("io_sop_steps"));
            }

            _rules.Delete(Assert.Single(_rules.List()).Id);
            _sops.Delete(Assert.Single(_sops.List()).Id);
            Assert.Empty(_rules.List());
            Assert.Empty(_sops.List());

            service.ImportFrom(backupPath);

            var rule = Assert.Single(_rules.List());
            Assert.Equal(IoTriggerMode.Level, rule.TriggerMode);
            Assert.Equal(2, rule.Actions!.Count);
            var sop = Assert.Single(_sops.List());
            Assert.Equal(IoActionKind.Notify, Assert.Single(sop.Steps!).ActionKind);
        }
        finally
        {
            if (File.Exists(backupPath))
            {
                File.Delete(backupPath);
            }
        }
    }

    public void Dispose()
    {
        _store.Dispose();
        try
        {
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }
        }
        catch (IOException)
        {
        }
    }
}
