import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('CSV header comment toggle across exports and export settings block (§313)', () => {
  it('wraps the other CSV exports with the shared header comment helper', () => {
    expect(appSource).toContain('function withCsvComment(text, params = new URLSearchParams())');
    expect(appSource).toMatch(/if \(!exportCommentEnabled\(\)\) \{\s*return text;\s*\}/);
    expect(appSource).toContain('return comment ? `${comment}\\r\\n${text}` : text;');
    expect(appSource).toMatch(/withCsvComment\(text\)\}`\], \{ type: 'text\/csv;charset=utf-8' \}\);\s*const url = URL\.createObjectURL\(blob\);\s*const link = document\.createElement\('a'\);\s*link\.href = url;\s*link\.download = stampedCsvName\('audit'\);/);
    expect(appSource).toMatch(/new Blob\(\[withCsvComment\(text\)\], \{ type: 'text\/csv;charset=utf-8' \}\);[\s\S]{0,400}link\.download = stampedCsvName\('access-anomalies'\);/);
    expect(appSource).toContain("new Blob([`\\uFEFF${withCsvComment(lines.join('\\r\\n'))}`], { type: 'text/csv;charset=utf-8' })");
    expect(appSource).toMatch(/new Blob\(\[withCsvComment\(text\)\], \{ type: 'text\/csv;charset=utf-8' \}\);[\s\S]{0,400}link\.download = stampedCsvName\('access-visitors'\);/);
    expect(appSource).toMatch(/withCsvComment\(text\)\}`\], \{ type: 'text\/csv;charset=utf-8' \}\);\s*const url = URL\.createObjectURL\(blob\);\s*const link = document\.createElement\('a'\);\s*link\.href = url;\s*link\.download = stampedCsvName\('access-report'\);/);
    expect(appSource).toMatch(/withCsvComment\(text\)\}`\], \{ type: 'text\/csv;charset=utf-8' \}\);\s*const url = URL\.createObjectURL\(blob\);\s*const link = document\.createElement\('a'\);\s*link\.href = url;\s*link\.download = stampedCsvName\('access-inquiry'\);/);
    expect(appSource).toMatch(/withCsvComment\(text\)\}`\], \{ type: 'text\/csv;charset=utf-8' \}\);\s*const url = URL\.createObjectURL\(blob\);\s*const link = document\.createElement\('a'\);\s*link\.href = url;\s*link\.download = stampedCsvName\(`access-attendance-\$\{params\.get\('part'\)\}`\);/);
    expect(appSource).toMatch(/withCsvComment\(text\)\}`\], \{ type: 'text\/csv;charset=utf-8' \}\);\s*const url = URL\.createObjectURL\(blob\);\s*const link = document\.createElement\('a'\);\s*link\.href = url;\s*link\.download = stampedCsvName\('door-events'\);/);
    expect(appSource).toContain("new Blob([withCsvComment(text)], { type: 'text/csv;charset=utf-8' })");
    expect(appSource).toContain("withCsvComment(file.content)");
  });

  it('shows an export settings block with the current header comment state', () => {
    expect(indexSource).toContain('id="settings-export"');
    expect(indexSource).toContain('id="settings-export-comment"');
    expect(indexSource).toContain('id="settings-export-comment-state"');
    expect(indexSource).toContain('data-i18n="settings.exportTitle"');
    expect(indexSource).toContain('data-i18n="settings.exportCommentLabel"');
    expect(appSource).toContain('function renderExportCommentState()');
    expect(appSource).toContain('const state = $(\'settings-export-comment-state\');');
    expect(appSource).toContain("? t('settings.exportCommentOn')");
    expect(appSource).toContain(": t('settings.exportCommentOff');");
    expect(appSource.split('renderExportCommentState();').length - 1).toBe(3);
  });

  it('keeps the settings checkbox in sync with the other toggles and ships both locales', () => {
    expect(appSource.split("for (const id of ['access-events-comment', 'events-comment', 'settings-export-comment'])").length - 1).toBe(2);
    for (const key of [
      'settings.exportTitle',
      'settings.exportCommentLabel',
      'settings.exportCommentOn',
      'settings.exportCommentOff',
    ]) {
      expect(i18nSource.split(`'${key}':`).length - 1, key).toBe(2);
    }
  });
});
