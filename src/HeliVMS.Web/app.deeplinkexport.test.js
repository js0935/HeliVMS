import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('deep-link condition summaries in exports and copyable access filters (§308)', () => {
  it('builds export filenames with the current deep-link condition summary', () => {
    expect(appSource).toContain('function deepLinkFileSummary(params)');
    expect(appSource).toContain("push('src', params.get('source'));");
    expect(appSource).toContain("push('card', params.get('card'));");
    expect(appSource).toContain("return parts.join('_').replace(/[^A-Za-z0-9_-]+/g, '-');");
    expect(appSource).toContain("function exportFileName(base, params, stamp = '')");
    expect(appSource).toContain("return `${parts.join('-')}.csv`;");
    expect(appSource).toContain("link.download = exportFileName('access-events', accessEventsFormParams(), exportTimestamp());");
    expect(appSource).toContain("link.download = exportFileName('events', eventsFormParams(), exportTimestamp());");
  });

  it('exports the event center search results as CSV with the condition filename', () => {
    expect(appSource).toContain('let eventSearchRows = [];');
    expect(appSource).toContain('eventSearchRows = rows;');
    expect(appSource).toContain('function eventsSearchCsv()');
    expect(appSource).toContain('function exportEventsSearchCsv()');
    expect(appSource).toContain("const exported = t('events.exported', { count: eventSearchRows.length });");
    expect(appSource).toContain("$('events-export').addEventListener('click', exportEventsSearchCsv);");
    expect(indexSource).toContain('id="events-export"');
    expect(indexSource).toMatch(/id="events-export"[^>]*data-i18n="events.exportCsv"/);
    expect(i18nSource.split("'events.exportCsv':").length - 1).toBe(2);
    expect(i18nSource.split("'events.exported':").length - 1).toBe(2);
  });

  it('shares the copy-link helper with the access events condition bar', () => {
    expect(appSource).toContain('function copyDeepLink(messageId)');
    expect(appSource).toMatch(/function copyEventsDeepLink\(\) \{\s*copyDeepLink\('events-deeplink-msg'\);/);
    expect(appSource).toMatch(/function copyAccessEventsDeepLink\(\) \{\s*copyDeepLink\('access-events-deeplink-msg'\);/);
    expect(appSource).toContain("$('access-events-deeplink-copy').addEventListener('click', copyAccessEventsDeepLink);");
    expect(indexSource).toContain('id="access-events-deeplink-copy"');
    expect(indexSource).toContain('id="access-events-deeplink-msg"');
    expect(indexSource).toMatch(/id="access-events-deeplink-copy"[^>]*data-i18n="access.deepLinkCopy"/);
  });

  it('clears the stored event search rows when the deep-link filters are cleared', () => {
    expect(appSource).toMatch(/eventSearchRows = \[\];\s*if \(\$\('events-msg'\)\)/);
    expect(appSource).toContain('function clearEventsDeepLink()');
  });
});
