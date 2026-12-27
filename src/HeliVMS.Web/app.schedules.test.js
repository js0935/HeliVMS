import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('recording schedules panel (§211)', () => {
  it('adds a schedules sub-tab with a table and a form', () => {
    expect(indexSource).toMatch(/id="subtabbtn-schedules"[^>]*data-subtab="schedules"[^>]*aria-controls="subpanel-schedules"/);
    expect(indexSource).toMatch(/id="subpanel-schedules"[^>]*data-subpanel="schedules"/);
    expect(indexSource).toMatch(/id="schedules"/);
    expect(indexSource).toMatch(/id="schedule-form"/);
    expect(indexSource).toMatch(/id="schedule-channel"[^>]*type="number"/);
    for (let i = 0; i < 7; i++) {
      expect(indexSource).toMatch(new RegExp(`type="checkbox" id="schedule-day-${i}"`));
    }
    expect(indexSource).toMatch(/id="schedule-start"/);
    expect(indexSource).toMatch(/id="schedule-end"/);
    expect(indexSource).toMatch(/type="checkbox" id="schedule-enabled"/);
    expect(indexSource).toMatch(/id="schedules-refresh"/);
    expect(indexSource).toMatch(/id="schedule-msg"[^>]*aria-live="polite"/);
  });

  it('wires list, create and delete through the recording schedules API', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshSchedules\(\)\);/);
    expect(appSource).toContain('async function refreshSchedules()');
    expect(appSource).toContain("apiRaw('/api/recording/schedules')");
    expect(appSource).toContain('function formatScheduleMinute(minute)');
    expect(appSource).toContain('function parseScheduleMinute(text)');
    expect(appSource).toContain('function scheduleDaysText(mask)');
    expect(appSource).toContain('async function createSchedule(event)');
    expect(appSource).toContain("apiRaw('/api/recording/schedules', {");
    expect(appSource).toContain('daysMask,');
    expect(appSource).toContain('startMinute,');
    expect(appSource).toContain('endMinute,');
    expect(appSource).toContain("msg.textContent = t('schedules.invalid')");
    expect(appSource).toContain('async function deleteSchedule(id)');
    expect(appSource).toContain("apiRaw(`/api/recording/schedules/${encodeURIComponent(id)}`, { method: 'DELETE' })");
    expect(appSource).toContain("$('schedule-form').addEventListener('submit', createSchedule)");
    expect(appSource).toContain("$('schedules').addEventListener('click'");
    expect(appSource).toContain('data-schedule-del=');
    // 列渲染全走 esc()／tx()。
    expect(appSource).toContain('<td>${esc(s.channelId)}</td>');
    expect(appSource).toContain('scheduleDaysText(s.daysMask)');
  });

  it('ships both locales for the schedule keys', () => {
    for (const key of [
      'nav.schedules',
      'schedules.title',
      'schedules.channel',
      'schedules.days',
      'schedules.daysNone',
      'schedules.window',
      'schedules.start',
      'schedules.end',
      'schedules.enabled',
      'schedules.create',
      'schedules.created',
      'schedules.deleted',
      'schedules.loaded',
      'schedules.empty',
      'schedules.invalid',
      'schedules.failed',
      'schedules.day0',
      'schedules.day1',
      'schedules.day2',
      'schedules.day3',
      'schedules.day4',
      'schedules.day5',
      'schedules.day6',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
