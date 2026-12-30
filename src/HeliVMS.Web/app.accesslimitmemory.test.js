import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access events limit memory and unread reset after export (§372)', () => {
  it('remembers the events limit in localStorage within 1-500', () => {
    expect(appSource).toContain("const ACCESS_EVENTS_LIMIT_KEY = 'helivms.accessEventsLimit';");
    expect(appSource).toContain('function restoreAccessEventsLimit()');
    expect(appSource).toContain('function saveAccessEventsLimit()');
    expect(appSource).toContain('window.localStorage.getItem(ACCESS_EVENTS_LIMIT_KEY)');
    expect(appSource).toContain('window.localStorage.setItem(ACCESS_EVENTS_LIMIT_KEY, String(Math.floor(value)))');
    expect(appSource).toContain('if (Number.isFinite(stored) && stored >= 1 && stored <= 500) input.value = String(Math.floor(stored));');
    expect(appSource).toContain('restoreAccessEventsLimit();');
    expect(appSource).toContain("$('access-events-limit').addEventListener('change', saveAccessEventsLimit);");
  });

  it('clears the unread counter after a successful export', () => {
    const exportIndex = appSource.indexOf('function exportAccessEventsCsv()');
    const clearIndex = appSource.indexOf('clearAccessEventsLiveCount();', exportIndex);
    const exportedIndex = appSource.indexOf("const exported = t('access.eventsExported'", exportIndex);
    expect(exportIndex).toBeGreaterThan(-1);
    expect(clearIndex).toBeGreaterThan(exportIndex);
    expect(exportedIndex).toBeGreaterThan(clearIndex);
    expect(appSource).toContain('if (accessEventsLiveCount > 0) {');
  });

  it('ships zh-TW and en keys for the limit tooltip', () => {
    const matches = i18nSource.split("'access.eventsLimitHint':").length - 1;
    expect(matches).toBe(2);
    expect(indexSource).toContain('data-i18n-attr="aria-label:access.eventsLimit,title:access.eventsLimitHint"');
  });
});
