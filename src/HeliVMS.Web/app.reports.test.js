import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('reports panel (§203)', () => {
  it('adds a reports sub-tab with notification log and daily report controls', () => {
    expect(indexSource).toMatch(/id="subtabbtn-reports"[^>]*data-subtab="reports"[^>]*aria-controls="subpanel-reports"/);
    expect(indexSource).toMatch(/id="subpanel-reports"[^>]*data-subpanel="reports"/);
    expect(indexSource).toMatch(/id="notif-limit"/);
    expect(indexSource).toMatch(/id="notif-refresh"/);
    expect(indexSource).toMatch(/id="notif-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="notif-log"/);
    expect(indexSource).toMatch(/id="daily-report-form"/);
    expect(indexSource).toMatch(/id="daily-from"[^>]*type="date"/);
    expect(indexSource).toMatch(/id="daily-to"[^>]*type="date"/);
    expect(indexSource).toMatch(/id="daily-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="daily-disconnects"/);
    expect(indexSource).toMatch(/id="daily-recording"/);
    expect(indexSource).toMatch(/id="daily-capacity"/);
    expect(indexSource).toMatch(/id="daily-events"/);
  });

  it('loads notifications and daily report through the existing endpoints', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshNotifications\(\)\);/);
    expect(appSource).toContain('async function refreshNotifications()');
    expect(appSource).toContain('apiRaw(`/api/notifications?limit=${limit}`)');
    expect(appSource).toContain('Math.min(rawLimit, 500)');
    expect(appSource).toContain('async function loadDailyReport(event)');
    expect(appSource).toContain('apiRaw(`/api/reports/daily?${params.toString()}`)');
    expect(appSource).toContain("params.set('from', new Date(`${fromValue}T00:00:00`).toISOString())");
    expect(appSource).toContain('to.setDate(to.getDate() + 1)');
    expect(appSource).toContain("$('notif-refresh').addEventListener('click'");
    expect(appSource).toContain("$('daily-report-form').addEventListener('submit', loadDailyReport)");
    expect(appSource).toContain("t('reports.dailyDisconnects'");
    expect(appSource).toContain("t('reports.notifyFailed'");
    expect(appSource).toContain("t('reports.dailyFailed'");
    // 列渲染全走 esc()。
    expect(appSource).toContain('<td>${esc(n.eventType)}</td>');
    expect(appSource).toContain('<td>${esc(r.channelName)}</td>');
    expect(appSource).toContain('<td>${esc(e.eventType)}</td>');
  });

  it('ships both locales for the report keys', () => {
    for (const key of [
      'nav.reports',
      'reports.title',
      'reports.notifyTitle',
      'reports.notifyLimit',
      'reports.notifyTime',
      'reports.notifyChannel',
      'reports.notifyEvent',
      'reports.notifyRoute',
      'reports.notifyOk',
      'reports.notifyAttempts',
      'reports.notifyDetail',
      'reports.okYes',
      'reports.okNo',
      'reports.notifyLoaded',
      'reports.notifyEmpty',
      'reports.notifyFailed',
      'reports.dailyTitle',
      'reports.dailyFrom',
      'reports.dailyTo',
      'reports.dailyQuery',
      'reports.dailyDisconnects',
      'reports.dailyRecording',
      'reports.dailyChannel',
      'reports.dailyName',
      'reports.dailyHours',
      'reports.dailyBytes',
      'reports.dailyCapacity',
      'reports.dailyDay',
      'reports.dailyEvents',
      'reports.dailyEventType',
      'reports.dailyCount',
      'reports.dailyLoaded',
      'reports.dailyEmpty',
      'reports.dailyFailed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
