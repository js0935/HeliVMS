import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('CSV condition first line and timestamped exports with copied link (§309)', () => {
  it('writes the deep-link condition summary into the first CSV line', () => {
    expect(appSource).toContain('function csvConditionsLine(params, exportedAt)');
    expect(appSource).toContain("return csvField(`# ${parts.join(' · ')}`);");
    expect(appSource).toMatch(/exportCommentEnabled\(\)\s*\? csvConditionsLine\(accessEventsFormParams\(\), formatAuditTime\(new Date\(\)\.toISOString\(\)\)\)\s*: '';\s*if \(conditions\) \{\s*lines\.unshift\(conditions\);/);
    expect(appSource).toMatch(/exportCommentEnabled\(\)\s*\? csvConditionsLine\(eventsFormParams\(\), formatAuditTime\(new Date\(\)\.toISOString\(\)\)\)\s*: '';\s*if \(conditions\) \{\s*lines\.unshift\(conditions\);/);
    expect(i18nSource.split("'export.conditionsLine':").length - 1).toBe(2);
  });

  it('builds filenames from summary and timestamp parts', () => {
    expect(appSource).toContain('function exportTimestamp(now = new Date())');
    expect(appSource).toContain('return `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}-${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`;');
    expect(appSource).toContain("function exportFileName(base, params, stamp = '')");
    expect(appSource).toContain('const parts = [base];');
    expect(appSource).toMatch(/if \(summary\) \{\s*parts\.push\(summary\);/);
    expect(appSource).toMatch(/if \(stamp && exportStampEnabled\(\)\) \{\s*parts\.push\(stamp\);/);
    expect(appSource).toContain("return `${parts.join('-')}.csv`;");
  });

  it('adds the timestamp to both CSV exports and copies the deep link', () => {
    expect(appSource).toContain("link.download = exportFileName('access-events', accessEventsFormParams(), exportTimestamp());");
    expect(appSource).toContain("link.download = exportFileName('events', eventsFormParams(), exportTimestamp());");
    expect(appSource).toContain("const exported = t('access.eventsExported', { count: accessEvents.length });");
    expect(appSource).toContain("const exported = t('events.exported', { count: eventSearchRows.length });");
    expect(appSource).toMatch(/copyDeepLink\(\)\.then\(\(copied\) => \{\s*if \(copied\) \{\s*msg\.textContent = `\$\{exported\} · \$\{t\('export\.linkCopied'\)\}`;/);
    expect(i18nSource.split("'export.linkCopied':").length - 1).toBe(2);
  });

  it('keeps the shared copy helper returning success and writing its message only when asked', () => {
    expect(appSource).toContain('async function copyDeepLink(messageId)');
    expect(appSource).toContain('const msg = messageId ? $(messageId) : null;');
    expect(appSource).toMatch(/await navigator\.clipboard\.writeText\(link\);\s*if \(msg\) \{\s*msg\.textContent = t\('access\.deepLinkCopied'\);\s*\}\s*return true;/);
    expect(appSource).toMatch(/catch \{\s*if \(msg\) \{\s*msg\.textContent = t\('access\.deepLinkCopyFailed'\);\s*\}\s*return false;/);
    expect(appSource).toContain("copyDeepLink('events-deeplink-msg');");
    expect(appSource).toContain("copyDeepLink('access-events-deeplink-msg');");
  });
});
