import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');

describe('access settings numeric/password/advanced fields use dropdown suggestions (§290)', () => {
  it('adds datalist suggestions to the remaining numeric and PIN inputs while keeping custom input', () => {
    const expected = {
      'reader-open-sec-code': 'reader-open-sec-code-list',
      'reader-repeat-card': 'reader-repeat-card-list',
      'reader-trial-error': 'reader-trial-error-list',
      'reader-anti-collision': 'reader-anti-collision-list',
      'reader-watch-seconds': 'reader-watch-seconds-list',
      'reader-card-digits': 'reader-card-digits-list',
      'reader-channel': 'reader-channel-list',
      'reader-upload-timeout': 'reader-upload-timeout-list',
      'reader-rev-timeout': 'reader-rev-timeout-list',
      'reader-auto-clear-hours': 'reader-auto-clear-hours-list',
      'advanced-auto-clear-hours': 'advanced-auto-clear-hours-list',
      'door-pin-1': 'door-pin-list',
      'door-pin-8': 'door-pin-list',
      'alarm-tz-no': 'alarm-tz-no-list',
      'alarm-tz-duration': 'alarm-tz-duration-list',
      'alarm-tz-edit-no': 'alarm-tz-no-list',
      'alarm-tz-edit-duration': 'alarm-tz-duration-list',
      'person-door-mode': 'person-door-mode-list',
      'person-door-edit-mode': 'person-door-mode-list',
      'floor-relay-id': 'floor-relay-id-list',
      'access-duress-code': 'door-pin-list',
      'visitor-hours': 'visitor-hours-list',
      'visitor-warn-hours': 'visitor-warn-hours-list',
      'visitor-retain-days': 'visitor-retain-days-list',
      'access-inquiry-limit': 'access-inquiry-limit-list',
      'access-anomaly-days': 'access-anomaly-days-list',
      'access-anomaly-auto-interval': 'access-anomaly-auto-interval-list',
      'access-anomaly-auto-threshold': 'access-anomaly-auto-threshold-list',
      'access-auto-backup-interval': 'access-auto-backup-interval-list',
      'access-auto-backup-keep': 'access-auto-backup-keep-list',
      'access-auto-backup-keepdays': 'access-auto-backup-keepdays-list',
      'access-events-limit': 'access-events-limit-list',
      'access-cards-batch-days': 'access-cards-batch-days-list',
    };
    for (const [id, list] of Object.entries(expected)) {
      expect(indexSource).toContain(`<input id="${id}" list="${list}"`);
    }
    // 仍然是可自訂輸入的 input，不是只能挑清單值的 select
    expect(indexSource).not.toContain('<select id="reader-open-sec-code"');
    expect(indexSource).not.toContain('<select id="door-pin-1"');
    expect(indexSource).toMatch(/id="reader-open-sec-code"[^>]*type="number"[^>]*min="0"[^>]*max="99"/);
    expect(indexSource).toMatch(/id="door-pin-1"[^>]*maxlength="4"/);
  });

  it('populates the datalists from app.js with SDK ranges', () => {
    expect(appSource).toContain('function fillAccessDatalist(id, values)');
    expect(appSource).toContain('function populateAccessDatalists()');
    expect(appSource).toContain('populateAccessDatalists();');
    expect(appSource).toContain("fillAccessDatalist('reader-open-sec-code-list', seconds);");
    expect(appSource).toContain("fillAccessDatalist('reader-anti-collision-list', rangeValues(0, 80));");
    expect(appSource).toContain("fillAccessDatalist('reader-card-digits-list', rangeValues(1, 16));");
    expect(appSource).toContain("fillAccessDatalist('reader-channel-list', rangeValues(0, 255));");
    expect(appSource).toContain("fillAccessDatalist('reader-watch-seconds-list',");
    expect(appSource).toContain("fillAccessDatalist('door-pin-list', rangeValues(1, 9999).map((n) => ({ value: String(n).padStart(4, '0') })));");
    expect(appSource).toContain("fillAccessDatalist('alarm-tz-no-list', rangeValues(0, 15));");
    expect(appSource).toContain("fillAccessDatalist('alarm-tz-duration-list', [0, 1, 5, 10, 30, 60, 120, 300, 600, 1800, 3600, 7200, 65535]);");
    expect(appSource).toContain("fillAccessDatalist('person-door-mode-list', rangeValues(0, 99));");
    expect(appSource).toContain("fillAccessDatalist('floor-relay-id-list', rangeValues(1, 96));");
  });
});
