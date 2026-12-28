import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');

const fields = {
  'set-lock-threshold': 'set-lock-threshold-list',
  'set-lock-minutes': 'set-lock-minutes-list',
  'set-retention-days': 'set-retention-days-list',
  'set-watermark-gb': 'set-watermark-gb-list',
  'set-alarm-retention': 'set-alarm-retention-list',
  'set-audit-retention': 'set-audit-retention-list',
  'set-access-retention': 'set-access-retention-list',
  'set-access-heartbeat-missed': 'set-access-heartbeat-missed-list',
  'set-access-card-expiry-days': 'set-access-card-expiry-days-list',
  'set-access-timesync-interval': 'set-access-timesync-interval-list',
  'set-access-timesync-max-offset': 'set-access-timesync-max-offset-list',
  'audit-category': 'audit-category-list',
  'audit-limit': 'audit-limit-list',
  'alert-rule-event-type': 'alert-rule-event-type-list',
  'alert-rule-channel': 'settings-channel-list',
  'alert-rule-frame-minutes': 'alert-rule-frame-minutes-list',
  'alert-rule-min-events': 'alert-rule-min-events-list',
  'notif-limit': 'notif-limit-list',
  'share-max-uses': 'share-max-uses-list',
  'legal-hold-channel': 'settings-channel-list',
  'patrol-channel': 'settings-channel-list',
  'patrol-window-start': 'settings-time-list',
  'patrol-window-end': 'settings-time-list',
  'pos-device': 'settings-device-list',
  'pos-limit': 'pos-limit-list',
  'detection-channel': 'settings-channel-list',
  'detection-min-confidence': 'detection-min-confidence-list',
  'detection-limit': 'detection-limit-list',
  'schedule-channel': 'settings-channel-list',
  'schedule-start': 'settings-time-list',
  'schedule-end': 'settings-time-list',
  'redaction-filter-channel': 'settings-channel-list',
  'redaction-filter-limit': 'redaction-filter-limit-list',
  'redaction-channel': 'settings-channel-list',
};

describe('settings center all subpages: enumerable fields use dropdown suggestions (§297)', () => {
  it('adds list attributes and matching datalists for every enumerable setting field', () => {
    for (const [id, list] of Object.entries(fields)) {
      expect(indexSource).toContain(`<input id="${id}" list="${list}"`);
      expect(indexSource).toContain(`<datalist id="${list}"></datalist>`);
    }
  });

  it('populates setting datalists, channel/device lists and keeps custom input', () => {
    expect(appSource).toContain('function populateSettingsDatalists()');
    expect(appSource).toContain('populateSettingsDatalists();');
    expect(appSource).toContain("fillAccessDatalist('set-lock-threshold-list',");
    expect(appSource).toContain("fillAccessDatalist('set-retention-days-list',");
    expect(appSource).toContain("fillAccessDatalist('set-access-timesync-max-offset-list',");
    expect(appSource).toContain("fillAccessDatalist('audit-category-list',");
    expect(appSource).toContain("fillAccessDatalist('alert-rule-event-type-list',");
    expect(appSource).toContain("fillAccessDatalist('alert-rule-min-events-list',");
    expect(appSource).toContain("fillAccessDatalist('detection-min-confidence-list',");
    expect(appSource).toContain("fillAccessDatalist('settings-time-list', times);");
    expect(appSource).toContain("'settings-channel-list'");
    expect(appSource).toContain("fillAccessDatalist('settings-device-list',");
    // list+datalist 保留自訂輸入，不把設定欄位鎖成只能挑清單。
    expect(indexSource).not.toContain('<select id="set-lock-threshold"');
    expect(indexSource).not.toContain('<select id="alert-rule-event-type"');
  });

  it('keeps selected settings values through PUT then reload (round-trip)', () => {
    const pairs = [
      ['set-lock-threshold', 'lockoutThreshold'],
      ['set-lock-minutes', 'lockoutMinutes'],
      ['set-retention-days', 'recordingRetentionDays'],
      ['set-watermark-gb', 'recordingWatermarkGb'],
      ['set-alarm-retention', 'alarmRetentionDays'],
      ['set-audit-retention', 'auditRetentionDays'],
      ['set-access-retention', 'accessRetentionDays'],
      ['set-access-heartbeat-missed', 'accessHeartbeatMissed'],
      ['set-access-card-expiry-days', 'accessCardExpiryDays'],
      ['set-access-timesync-interval', 'accessTimeSyncIntervalHours'],
      ['set-access-timesync-max-offset', 'accessTimeSyncMaxOffsetSeconds'],
    ];
    for (const [id, prop] of pairs) {
      expect(appSource).toContain(`$('${id}').value = String(card.${prop});`);
      expect(appSource).toContain(`${prop}: Number($('${id}').value),`);
    }
    expect(appSource).toContain("apiRaw('/api/config', {");
    expect(appSource).toContain("method: 'PUT'");
    expect(appSource).toContain('await loadSettings();');
  });
});
