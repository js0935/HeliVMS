import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('alarm time zone form (§243)', () => {
  it('adds add/edit forms and a table with tz number, two data fields and duration', () => {
    expect(indexSource).toMatch(/id="access-alarm-tz-form"/);
    expect(indexSource).toMatch(/id="access-alarm-tz-edit-form"/);
    expect(indexSource).toMatch(/id="access-alarm-tzs"/);
    for (const suffix of ['', 'edit-']) {
      expect(indexSource).toMatch(new RegExp(`id="alarm-tz-${suffix}no"[^>]*min="0"[^>]*max="15"`));
      expect(indexSource).toContain(`id="alarm-tz-${suffix}data1"`);
      expect(indexSource).toContain(`id="alarm-tz-${suffix}data2"`);
      expect(indexSource).toMatch(new RegExp(`id="alarm-tz-${suffix}duration"[^>]*max="65535"`));
    }
    expect(indexSource).toMatch(/id="alarm-tz-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="alarm-tz-edit-msg"[^>]*aria-live="polite"/);
  });

  it('sends CRUD through the alarm-timezones API and refreshes on the access tab', () => {
    expect(appSource).toContain('async function refreshAccessAlarmTimezones()');
    expect(appSource).toContain('async function addAccessAlarmTimezone(event)');
    expect(appSource).toContain('async function saveAccessAlarmTimezone(event)');
    expect(appSource).toContain('async function deleteAccessAlarmTimezone(id)');
    expect(appSource).toContain("apiRaw('/api/access/alarm-timezones'");
    expect(appSource).toContain('`/api/access/alarm-timezones/${encodeURIComponent(accessAlarmTimezoneId)}`');
    expect(appSource).toContain("method: 'PATCH'");
    expect(appSource).toContain("method: 'DELETE'");
    expect(appSource).toContain("$('access-alarm-tz-form').addEventListener('submit', addAccessAlarmTimezone)");
    expect(appSource).toContain("$('access-alarm-tz-edit-form').addEventListener('submit', saveAccessAlarmTimezone)");
    expect(appSource).toContain('fire(refreshAccessAlarmTimezones())');
    expect(appSource).toContain("msg.textContent = t('alarmTz.needTzNo')");
    // 只存與顯示：不在這一頁呼叫任何下發端點。
    expect(appSource).not.toContain('upload-alarm-tz');
  });

  it('ships both locales for the alarm-tz keys', () => {
    for (const key of [
      'alarmTz.title',
      'alarmTz.hint',
      'alarmTz.editTitle',
      'alarmTz.tzNo',
      'alarmTz.data1',
      'alarmTz.data2',
      'alarmTz.duration',
      'alarmTz.add',
      'alarmTz.save',
      'alarmTz.needTzNo',
      'alarmTz.loaded',
      'alarmTz.added',
      'alarmTz.updated',
      'alarmTz.deleted',
      'alarmTz.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}'`);
    }
  });
});
