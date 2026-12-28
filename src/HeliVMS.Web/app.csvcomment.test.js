import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('optional CSV header comment toggled via checkbox and localStorage (§312)', () => {
  it('reads and stores the CSV header comment toggle in localStorage', () => {
    expect(appSource).toContain("const EXPORT_COMMENT_KEY = 'helivms.export.comment';");
    expect(appSource).toContain('function exportCommentEnabled()');
    expect(appSource).toContain("return window.localStorage.getItem(EXPORT_COMMENT_KEY) !== '0';");
    expect(appSource).toContain('function setExportComment(enabled)');
    expect(appSource).toContain("window.localStorage.setItem(EXPORT_COMMENT_KEY, enabled ? '1' : '0');");
    expect(appSource).toContain("for (const id of ['access-events-comment', 'events-comment', 'settings-export-comment'])");
  });

  it('only adds the header comment when the toggle is enabled and keeps it on the first row', () => {
    expect(appSource).toMatch(/const conditions = exportCommentEnabled\(\)\s*\? csvConditionsLine\(accessEventsFormParams\(\), formatAuditTime\(new Date\(\)\.toISOString\(\)\)\)\s*: '';/);
    expect(appSource).toMatch(/const conditions = exportCommentEnabled\(\)\s*\? csvConditionsLine\(eventsFormParams\(\), formatAuditTime\(new Date\(\)\.toISOString\(\)\)\)\s*: '';/);
    expect(appSource.split('lines.unshift(conditions);').length - 1).toBe(2);
    expect(appSource).toContain('return csvField(`# ${parts.join(\' · \')}`);');
  });

  it('renders the toggle in both export forms and ships both locales', () => {
    expect(indexSource).toContain('id="access-events-comment"');
    expect(indexSource).toContain('id="events-comment"');
    expect(indexSource.split('data-i18n="export.commentHeader"').length - 1).toBe(2);
    expect(appSource).toContain('box.checked = exportCommentEnabled();');
    expect(appSource).toContain("box.addEventListener('change', () => setExportComment(box.checked));");
    expect(i18nSource.split("'export.commentHeader':").length - 1).toBe(2);
  });
});
