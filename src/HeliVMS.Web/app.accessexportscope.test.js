import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access events export scope (§358): table rows or paused unread events', () => {
  it('offers a scope selector with rows and unread options', () => {
    expect(indexSource).toContain('id="access-events-export-scope"');
    expect(indexSource).toMatch(/<option value="rows" data-i18n="access\.eventsExportScopeRows"( selected)?>/);
    expect(indexSource).toMatch(/<option value="unread" data-i18n="access\.eventsExportScopeUnread">/);
    expect(indexSource).toContain('data-i18n-attr="aria-label:access.eventsExportScope"');
  });

  it('collects paused unread events and exports the selected scope', () => {
    expect(appSource).toContain('let accessEventsUnread = [];');
    expect(appSource).toContain('accessEventsUnread = [msg, ...accessEventsUnread].slice(0, 200);');
    expect(appSource).toContain('accessEventsUnread = [];');
    expect(appSource).toContain("const scopeEl = $('access-events-export-scope');");
    expect(appSource).toContain("const scope = scopeEl && scopeEl.value === 'unread' ? 'unread' : 'rows';");
    expect(appSource).toContain('const rows = (scope === \'unread\' ? accessEventsUnread : accessEvents).length;');
    expect(appSource).toContain('function accessEventsCsvFor(rows)');
    expect(appSource).toContain('return accessEventsCsvFor(accessEvents);');
    expect(appSource).toContain("const exportRows = precheck.scope === 'unread' ? accessEventsUnread : accessEvents;");
    expect(appSource).toContain('accessEventsCsvFor(exportRows)');
    expect(appSource).toContain("link.download = link.download.replace('access-events', 'access-events-unread');");
    expect(appSource).toContain("t('access.eventsExportHintUnread', { rows: precheck.rows })");
    expect(appSource).toContain("t('access.eventsExportUnreadEmpty')");
    expect(appSource).toContain("t('access.eventsExportedUnread', { count: precheck.rows })");
  });

  it('ships zh-TW and en keys for the export scope labels and hints', () => {
    for (const key of [
      'access.eventsExportScope',
      'access.eventsExportScopeRows',
      'access.eventsExportScopeUnread',
      'access.eventsExportHintUnread',
      'access.eventsExportUnreadEmpty',
      'access.eventsExportedUnread',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
