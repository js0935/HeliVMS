import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('database maintenance block (§247)', () => {
  it('adds summary, clear, vacuum, export, CSV import and legacy import controls', () => {
    for (const id of [
      'dbmaint-summary', 'dbmaint-summary-msg', 'dbmaint-summary-text', 'dbmaint-before',
      'dbmaint-clear-events', 'dbmaint-clear-history', 'dbmaint-vacuum', 'dbmaint-export',
      'dbmaint-action-msg', 'dbmaint-import-form', 'dbmaint-import-csv',
      'dbmaint-import-dryrun', 'dbmaint-import-msg',
      'dbmaint-legacy-form', 'dbmaint-legacy-path', 'dbmaint-legacy-dryrun',
      'dbmaint-legacy-msg',
    ]) {
      expect(indexSource).toContain(`id="${id}"`);
    }
    // 乾跑預設勾選。
    expect(indexSource).toMatch(/id="dbmaint-import-dryrun"[^>]*checked/);
    expect(indexSource).toMatch(/id="dbmaint-legacy-dryrun"[^>]*checked/);
  });

  it('calls the maintenance endpoints with dry-run imports and CSV download', () => {
    expect(appSource).toContain('async function loadDbMaintenanceSummary()');
    expect(appSource).toContain('async function runDbMaintenanceClear(path, msgId)');
    expect(appSource).toContain('async function runDbMaintenanceVacuum()');
    expect(appSource).toContain('async function exportDbMaintenanceEvents()');
    expect(appSource).toContain('async function submitDbMaintenanceImport(event)');
    expect(appSource).toContain('async function submitDbMaintenanceLegacy(event)');
    expect(appSource).toContain("apiRaw('/api/maintenance/database')");
    expect(appSource).toContain('`/api/maintenance/database/${path}`');
    expect(appSource).toContain("apiRaw('/api/maintenance/database/vacuum'");
    expect(appSource).toContain("apiRaw('/api/maintenance/database/export/door-events')");
    expect(appSource).toContain("apiRaw('/api/maintenance/database/import/door-events'");
    expect(appSource).toContain("apiRaw('/api/maintenance/database/import/legacy'");
    expect(appSource).toContain("body: JSON.stringify({ csv, dryRun })");
    expect(appSource).toContain("body: JSON.stringify({ path, dryRun })");
    expect(appSource).toContain("$('dbmaint-import-form').addEventListener('submit', submitDbMaintenanceImport)");
    expect(appSource).toContain("$('dbmaint-legacy-form').addEventListener('submit', submitDbMaintenanceLegacy)");
    expect(appSource).toContain('t(' + "'dbMaint.importDone'" + ',');
  });

  it('ships both locales for the db-maint keys', () => {
    for (const key of [
      'dbMaint.title',
      'dbMaint.hint',
      'dbMaint.summaryBtn',
      'dbMaint.summaryText',
      'dbMaint.before',
      'dbMaint.clearEvents',
      'dbMaint.clearHistory',
      'dbMaint.vacuum',
      'dbMaint.export',
      'dbMaint.clearDone',
      'dbMaint.vacuumDone',
      'dbMaint.exported',
      'dbMaint.importTitle',
      'dbMaint.csv',
      'dbMaint.dryRun',
      'dbMaint.import',
      'dbMaint.importDone',
      'dbMaint.modeDryRun',
      'dbMaint.modeWrite',
      'dbMaint.legacyTitle',
      'dbMaint.legacyPath',
      'dbMaint.importLegacy',
      'dbMaint.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}'`);
    }
  });
});
