import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access events export precheck (§357): row count and paused unread hint', () => {
  it('checks row count and paused unread count before exporting', () => {
    expect(appSource).toContain('function accessEventsExportPrecheck()');
    expect(appSource).toContain('const unread = accessEventsLivePaused ? accessEventsLiveCount : 0;');
    expect(appSource).toContain("suffix: unread > 0 ? `paused${unread}` : ''");
    expect(appSource).toContain('const precheck = accessEventsExportPrecheck();');
    expect(appSource).toContain('if (precheck.rows === 0) {');
    expect(appSource).toContain("t('access.eventsEmpty')");
  });

  it('shows the hint element and suffixes the file name when paused unread events exist', () => {
    expect(indexSource).toContain('id="access-events-export-hint"');
    expect(indexSource).toContain('id="access-events-export"');
    expect(appSource).toContain("const hint = $('access-events-export-hint');");
    expect(appSource).toContain("t('access.eventsExportPausedHint', { rows: precheck.rows, count: precheck.unread })");
    expect(appSource).toContain("t('access.eventsExportHint', { rows: precheck.rows })");
    expect(appSource).toContain("link.download = link.download.replace('access-events', `access-events-${precheck.suffix}`);");
    expect(appSource).toContain("t('access.eventsExported', { count: accessEvents.length })");
  });

  it('ships zh-TW and en keys for the export hints', () => {
    for (const key of ['access.eventsExportHint', 'access.eventsExportPausedHint']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
