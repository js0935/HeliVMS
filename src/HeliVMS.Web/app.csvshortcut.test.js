import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');

describe('shared CSV export shortcut (§360): Ctrl+Shift+E hits the visible export button', () => {
  it('marks every CSV export button with data-csv-export', () => {
    for (const id of [
      'access-events-export',
      'access-cards-export',
      'access-attendance-export-days',
      'access-attendance-export-cards',
      'access-inquiry-csv',
      'access-anomaly-csv',
      'events-export',
      'visitor-csv',
      'audit-export',
      'dbmaint-export',
    ]) {
      expect(indexSource, id).toContain(`id="${id}" data-csv-export`);
    }
    // 非 CSV 匯出（JSON／文字）不應掛上快速鍵標記
    expect(indexSource).not.toContain('id="access-backup-export" data-csv-export');
    expect(indexSource).not.toContain('id="access-record-export" data-csv-export');
  });

  it('clicks the first export button that is not inside a hidden block', () => {
    expect(appSource).toContain('function visibleCsvExportButton()');
    expect(appSource).toContain("for (const btn of document.querySelectorAll('[data-csv-export]')) {");
    expect(appSource).toContain("if (!btn.closest('[hidden]')) return btn;");
    expect(appSource).toContain('function onCsvExportShortcut(ev)');
    expect(appSource).toContain('const btn = visibleCsvExportButton();');
    expect(appSource).toContain('btn.click();');
    expect(appSource).toContain("document.addEventListener('keydown', onCsvExportShortcut);");
    expect(appSource).not.toContain('onAccessEventsExportShortcut');
  });
});
