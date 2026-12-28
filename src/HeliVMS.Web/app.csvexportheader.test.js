import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('CSV header comment with deep-link URL and export time (§310)', () => {
  it('writes the deep-link URL into the CSV header comment', () => {
    expect(appSource).toContain('function csvConditionsLine(params, exportedAt)');
    expect(appSource).toContain('const link = window.location.href;');
    expect(appSource).toMatch(/if \(summary\) \{\s*parts\.push\(t\('export\.conditionsLine', \{ summary \}\)\);/);
    expect(appSource).toContain("parts.push(t('export.deepLinkLine', { url: link }));");
    expect(appSource).toContain("return csvField(`# ${parts.join(' · ')}`);");
    expect(i18nSource.split("'export.deepLinkLine':").length - 1).toBe(2);
  });

  it('adds the export time field to the CSV header for both exports', () => {
    expect(appSource).toMatch(/if \(exportedAt\) \{\s*parts\.push\(t\('export\.exportedAtLine', \{ time: exportedAt \}\)\);/);
    expect(appSource).toMatch(/\? csvConditionsLine\(accessEventsFormParams\(\), formatAuditTime\(new Date\(\)\.toISOString\(\)\)\)\s*: '';/);
    expect(appSource).toMatch(/\? csvConditionsLine\(eventsFormParams\(\), formatAuditTime\(new Date\(\)\.toISOString\(\)\)\)\s*: '';/);
    expect(i18nSource.split("'export.exportedAtLine':").length - 1).toBe(2);
  });

  it('always puts the header comment before the column row', () => {
    expect(appSource.split('lines.unshift(conditions);').length - 1).toBe(2);
    expect(appSource).toMatch(/const conditions = exportCommentEnabled\(\)\s*\? csvConditionsLine\(accessEventsFormParams\(\), formatAuditTime\(new Date\(\)\.toISOString\(\)\)\)\s*: '';\s*if \(conditions\) \{\s*lines\.unshift\(conditions\);/);
    expect(appSource).toMatch(/const conditions = exportCommentEnabled\(\)\s*\? csvConditionsLine\(eventsFormParams\(\), formatAuditTime\(new Date\(\)\.toISOString\(\)\)\)\s*: '';\s*if \(conditions\) \{\s*lines\.unshift\(conditions\);/);
  });
});
