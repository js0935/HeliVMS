import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('abnormal swipe detection (§277)', () => {
  it('adds the anomaly form, table and CSV export wiring', () => {
    expect(indexSource).toContain('id="access-anomaly-form"');
    expect(indexSource).toContain('id="access-anomaly-days"');
    expect(indexSource).toContain('id="access-anomaly-csv"');
    expect(indexSource).toContain('id="access-anomaly-msg"');
    expect(indexSource).toContain('id="access-anomalies"');
    expect(appSource).toContain("$('access-anomaly-form').addEventListener('submit', queryAccessAnomalies)");
    expect(appSource).toContain("$('access-anomaly-csv').addEventListener('click', () => fire(exportAccessAnomaliesCsv()))");
    expect(appSource).toContain('async function queryAccessAnomalies(event)');
    expect(appSource).toContain('async function exportAccessAnomaliesCsv()');
    expect(appSource).toContain('`/api/access/anomalies?days=${encodeURIComponent(days)}&utcOffsetMinutes=${encodeURIComponent(offset)}`');
    expect(appSource).toContain('`/api/access/anomalies/csv?days=${encodeURIComponent(days)}&utcOffsetMinutes=${encodeURIComponent(offset)}`');
    expect(appSource).toContain('finding.kindLabel ?? finding.kind');
    expect(appSource).toContain('fire(queryAccessAnomalies())');
  });

  it('ships both locales for the anomaly keys', () => {
    for (const key of [
      'anomaly.title',
      'anomaly.hint',
      'anomaly.days',
      'anomaly.query',
      'anomaly.exportCsv',
      'anomaly.kind',
      'anomaly.door',
      'anomaly.first',
      'anomaly.count',
      'anomaly.detail',
      'anomaly.none',
      'anomaly.loaded',
      'anomaly.exported',
      'anomaly.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
