import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('custom report and access config backup (§267)', () => {
  it('adds the custom report form with column checkboxes and daily export', () => {
    expect(indexSource).toContain('id="access-report-form"');
    expect(indexSource).toContain('id="access-report-from"');
    expect(indexSource).toContain('id="access-report-to"');
    expect(indexSource).toContain('id="access-report-daily"');
    expect(indexSource).toContain('id="access-report-msg"');
    expect(indexSource).toContain('id="access-report-daily-files"');
    for (const col of ['time', 'cardNo', 'result', 'reason', 'door', 'device', 'empId', 'employee', 'department']) {
      expect(indexSource).toContain(`data-report-col="${col}"`);
    }
    expect(appSource).toContain("$('access-report-form').addEventListener('submit', exportAccessReportCsv)");
    expect(appSource).toContain('async function exportAccessReportCsv(event)');
    expect(appSource).toContain('async function exportAccessReportDaily()');
    expect(appSource).toContain('`/api/access/report/csv?${params.toString()}`');
    expect(appSource).toContain('`/api/access/report/daily?${params.toString()}`');
    expect(appSource).toContain('function accessReportCols()');
    expect(appSource).toContain("params.set('utcOffsetMinutes', String(-new Date().getTimezoneOffset()))");
  });

  it('adds the access configuration backup export/import wiring', () => {
    expect(indexSource).toContain('id="access-backup-form"');
    expect(indexSource).toContain('id="access-backup-export"');
    expect(indexSource).toContain('id="access-backup-file"');
    expect(indexSource).toContain('id="access-backup-dryrun"');
    expect(indexSource).toContain('id="access-backup-msg"');
    expect(appSource).toContain("$('access-backup-export').addEventListener('click', () => fire(exportAccessConfigBackup()))");
    expect(appSource).toContain("$('access-backup-form').addEventListener('submit', importAccessConfigBackup)");
    expect(appSource).toContain('async function exportAccessConfigBackup()');
    expect(appSource).toContain('async function importAccessConfigBackup(event)');
    expect(appSource).toContain("apiRaw('/api/access/config-backup')");
    expect(appSource).toContain("apiRaw('/api/access/config-backup/import'");
    expect(appSource).toContain("const dryRun = $('access-backup-dryrun').checked;");
  });

  it('ships both locales for the report and backup keys', () => {
    for (const key of [
      'report.title',
      'report.hint',
      'report.from',
      'report.to',
      'report.colTime',
      'report.colCard',
      'report.colResult',
      'report.colReason',
      'report.colDoor',
      'report.colDevice',
      'report.colEmpId',
      'report.colEmployee',
      'report.colDepartment',
      'report.exportCsv',
      'report.exportDaily',
      'report.exported',
      'report.dailyLoaded',
      'report.failed',
      'backup.title',
      'backup.hint',
      'backup.export',
      'backup.file',
      'backup.dryRun',
      'backup.import',
      'backup.needFile',
      'backup.exported',
      'backup.dryRunOk',
      'backup.imported',
      'backup.invalid',
      'backup.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
