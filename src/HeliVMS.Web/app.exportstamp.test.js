import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('export timestamp toggle in export settings (§314)', () => {
  it('reads and stores the export timestamp toggle in localStorage', () => {
    expect(appSource).toContain("const EXPORT_STAMP_KEY = 'helivms.export.timestamp';");
    expect(appSource).toContain('function exportStampEnabled()');
    expect(appSource).toContain("return window.localStorage.getItem(EXPORT_STAMP_KEY) !== '0';");
    expect(appSource).toContain('function setExportStamp(enabled)');
    expect(appSource).toContain("window.localStorage.setItem(EXPORT_STAMP_KEY, enabled ? '1' : '0');");
    expect(appSource).toMatch(/function setExportStamp\(enabled\) \{[\s\S]*?\$\('settings-export-stamp'\)[\s\S]*?renderExportStampState\(\);/);
  });

  it('applies the timestamp toggle to exportFileName and the other CSV names', () => {
    expect(appSource).toMatch(/if \(stamp && exportStampEnabled\(\)\) \{\s*parts\.push\(stamp\);/);
    expect(appSource).toContain('function stampedCsvName(base)');
    expect(appSource).toContain("return exportStampEnabled() ? `${base}-${exportTimestamp()}.csv` : `${base}.csv`;");
    for (const base of [
      'audit', 'access-cards', 'access-anomalies', 'access-report',
      'access-inquiry', 'door-events', 'access-visitors',
    ]) {
      expect(appSource, base).toContain(`link.download = stampedCsvName('${base}');`);
    }
    expect(appSource).toContain("link.download = stampedCsvName(`access-attendance-${params.get('part')}`);");
  });

  it('shows the timestamp toggle state in the export settings block and re-renders it on locale change', () => {
    expect(indexSource).toContain('id="settings-export-stamp"');
    expect(indexSource).toContain('id="settings-export-stamp-state"');
    expect(indexSource).toContain('data-i18n="settings.exportStampLabel"');
    expect(appSource).toContain('function renderExportStampState()');
    expect(appSource).toContain("const state = $('settings-export-stamp-state');");
    expect(appSource).toContain("? t('settings.exportStampOn')");
    expect(appSource).toContain(": t('settings.exportStampOff');");
    expect(appSource).toContain('stampBox.checked = exportStampEnabled();');
    expect(appSource).toContain("stampBox.addEventListener('change', () => setExportStamp(stampBox.checked));");
    expect(appSource).toMatch(/async function applyLocale[\s\S]*?renderExportCommentState\(\);\s*renderExportStampState\(\);/);
    for (const key of ['settings.exportStampLabel', 'settings.exportStampOn', 'settings.exportStampOff']) {
      expect(i18nSource.split(`'${key}':`).length - 1, key).toBe(2);
    }
  });
});
