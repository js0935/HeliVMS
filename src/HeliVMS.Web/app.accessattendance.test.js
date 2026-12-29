import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access redesign P6 Web (禮336): attendance records, record formats and schedules', () => {
  it('adds attendance-records nav target backed by blocks with the expected controls', () => {
    expect(indexSource).toContain('data-access-target="attendance-records"');
    expect(indexSource).toMatch(/data-access-page="attendance-records" hidden/);
    for (const id of [
      'access-attendance-refresh', 'access-attendance-summary-msg', 'access-attendance-rows',
      'access-format-rows', 'access-format-form', 'access-format-name', 'access-format-delimiter',
      'access-format-fields', 'access-format-date', 'access-format-default', 'access-format-msg',
      'access-schedule-rows', 'access-schedule-form', 'access-schedule-device',
      'access-schedule-format', 'access-schedule-interval', 'access-schedule-enabled',
      'access-schedule-msg', 'access-record-device', 'access-record-format',
      'access-record-import', 'access-record-export', 'access-record-io-msg',
      'access-record-import-text', 'access-record-export-text',
    ]) {
      expect(indexSource).toContain(`id="${id}"`);
    }
    expect(appSource).toContain("else if (target === 'attendance-records')");
    expect(appSource).toContain('fire(loadAccessAttendanceRecords());');
  });

  it('wires the record format, schedule, import, export and attendance endpoints', () => {
    expect(appSource).toContain("apiRaw('/api/access/record-formats')");
    expect(appSource).toContain('`/api/access/record-formats/${id}`');
    expect(appSource).toContain("apiRaw('/api/access/record-schedules')");
    expect(appSource).toContain('`/api/access/record-schedules/${id}`');
    expect(appSource).toContain('`/api/access/record-schedules/${id}/run`');
    expect(appSource).toContain("apiRaw('/api/access/login-records/import'");
    expect(appSource).toContain('`/api/access/login-records/export?${params.toString()}`');
    expect(appSource).toContain("apiRaw('/api/access/login-records/attendance?limit=200')");
    for (const fn of [
      'async function loadAccessAttendanceRecords()',
      'async function loadAccessRecordFormats()',
      'async function saveAccessRecordFormat()',
      'async function deleteAccessRecordFormat(id)',
      'async function loadAccessRecordSchedules()',
      'async function saveAccessRecordSchedule()',
      'async function runAccessRecordSchedule(id)',
      'async function deleteAccessRecordSchedule(id)',
      'async function loadAccessAttendanceSummary()',
      'async function importAccessRecords()',
      'async function exportAccessRecords()',
    ]) {
      expect(appSource).toContain(fn);
    }
  });

  it('ships zh-TW and en keys for the new labels', () => {
    const keys = [
      'access.attendanceRecordsTitle',
      'access.attendanceSummaryTitle',
      'access.attendanceRefresh',
      'access.attendanceCard',
      'access.attendanceDate',
      'access.attendanceIn',
      'access.attendanceOut',
      'access.attendanceFirstIn',
      'access.attendanceLastOut',
      'access.attendanceEmpty',
      'access.attendanceSummaryLoaded',
      'access.recordFormatsTitle',
      'access.recordFormatName',
      'access.recordFormatLabel',
      'access.recordFormatDelimiter',
      'access.recordFormatFields',
      'access.recordFormatDate',
      'access.recordFormatDefault',
      'access.recordFormatSave',
      'access.recordFormatDelete',
      'access.recordFormatEmpty',
      'access.recordFormatSaved',
      'access.recordSchedulesTitle',
      'access.scheduleDevice',
      'access.scheduleInterval',
      'access.scheduleEnabled',
      'access.scheduleLastRun',
      'access.scheduleLastStatus',
      'access.scheduleSave',
      'access.scheduleRun',
      'access.scheduleDelete',
      'access.recordScheduleEmpty',
      'access.scheduleSaved',
      'access.scheduleRan',
      'access.recordIoTitle',
      'access.recordImport',
      'access.recordExport',
      'access.recordImported',
      'access.recordExportEmpty',
      'access.recordNeedDevice',
    ];
    for (const key of keys) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
