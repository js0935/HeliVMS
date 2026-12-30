import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access live event center (§356): persisted unread count and tab title', () => {
  it('persists the paused flag and unread count in localStorage', () => {
    expect(appSource).toContain("const ACCESS_LIVE_COUNT_KEY = 'helivms.accessLiveCount';");
    expect(appSource).toContain("const ACCESS_LIVE_PAUSED_KEY = 'helivms.accessLivePaused';");
    expect(appSource).toContain('function restoreAccessEventsLiveState()');
    expect(appSource).toContain('function persistAccessEventsLiveState()');
    expect(appSource).toContain('window.localStorage.getItem(ACCESS_LIVE_PAUSED_KEY)');
    expect(appSource).toContain('window.localStorage.getItem(ACCESS_LIVE_COUNT_KEY)');
    expect(appSource).toContain('window.localStorage.setItem(ACCESS_LIVE_PAUSED_KEY, accessEventsLivePaused ? ');
    expect(appSource).toContain('window.localStorage.setItem(ACCESS_LIVE_COUNT_KEY, String(accessEventsLiveCount))');
    expect(appSource).toContain('window.localStorage.removeItem(ACCESS_LIVE_COUNT_KEY)');
    expect(appSource).toContain('restoreAccessEventsLiveState();');
    expect(appSource).toContain('persistAccessEventsLiveState();');
  });

  it('shows the unread count in the tab title and restores it on resume or clear', () => {
    expect(appSource).toContain('function updateAccessEventsTitle()');
    expect(appSource).toContain('document.title = accessEventsLiveCount > 0');
    expect(appSource).toContain("t('access.eventsUnreadTitle', { count: accessEventsLiveCount })");
    expect(appSource).toContain("t('app.title')");
    expect(appSource).toContain('function clearAccessEventsLiveCount()');
    expect(appSource).toContain("$('access-events-live-clear').addEventListener('click', clearAccessEventsLiveCount);");
    expect(indexSource).toContain('id="access-events-live-clear"');
    expect(indexSource).toContain('data-i18n="access.eventsLiveClear"');
  });

  it('ships zh-TW and en keys for the unread title and clear button', () => {
    for (const key of ['access.eventsUnreadTitle', 'access.eventsLiveClear']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
