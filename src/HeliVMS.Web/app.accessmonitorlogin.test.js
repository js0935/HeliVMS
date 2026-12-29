import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access redesign (禮345): live monitor login-records polling panel', () => {
  it('adds the polling panel controls to the monitor page', () => {
    for (const id of [
      'access-monitor-login-auto', 'access-monitor-login-refresh', 'access-monitor-login-msg',
      'access-monitor-login-rows',
    ]) {
      expect(indexSource).toContain(`id="${id}"`);
    }
    expect(indexSource).toMatch(/data-access-page="monitor"/);
    expect(indexSource).toContain('data-access-target="monitor"');
    expect(appSource).toContain("$('access-monitor-login-auto').addEventListener('change'");
    expect(appSource).toContain("$('access-monitor-login-refresh').addEventListener('click'");
  });

  it('polls /api/access/login-records with toggleable auto refresh and new-record hint', () => {
    expect(appSource).toContain("apiRaw('/api/access/login-records?limit=50')");
    expect(appSource).toContain('const ACCESS_MONITOR_LOGIN_POLL_MS = 3000;');
    expect(appSource).toContain('let accessMonitorLoginTimer = null;');
    expect(appSource).toContain('let accessMonitorLoginLastMaxId = 0;');
    expect(appSource).toContain('function stopAccessMonitorLoginPolling()');
    expect(appSource).toContain('function setAccessMonitorLoginPolling(enabled)');
    expect(appSource).toContain('async function loadAccessMonitorLogin()');
    expect(appSource).toContain('setTimeout(runAccessMonitorLoginPoll, ACCESS_MONITOR_LOGIN_POLL_MS)');
    expect(appSource).toContain('async function runAccessMonitorLoginPoll()');
    expect(appSource).toContain('await loadAccessMonitorLogin();');
    expect(appSource).toContain('fire(loadAccessMonitorLogin());');
    expect(appSource).toContain("t('access.monitorLoginNew', { count: fresh })");
    expect(appSource).toContain("stopAccessMonitorLoginPolling();");
    expect(appSource).toContain('fire(loadAccessMonitorLogin());');
    expect(appSource).toMatch(/target === 'monitor'[\s\S]*loadAccessMonitor\(\)[\s\S]*loadAccessMonitorLogin\(\)/);
  });

  it('ships zh-TW and en keys for the polling panel labels', () => {
    const keys = [
      'access.monitorLoginTitle',
      'access.monitorLoginAuto',
      'access.monitorLoginRefresh',
      'access.monitorLoginColTime',
      'access.monitorLoginColCard',
      'access.monitorLoginColDirection',
      'access.monitorLoginColDoor',
      'access.monitorLoginEmpty',
      'access.monitorLoginLoaded',
      'access.monitorLoginNew',
      'access.monitorLoginPollingOn',
      'access.monitorLoginPollingOff',
    ];
    for (const key of keys) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
