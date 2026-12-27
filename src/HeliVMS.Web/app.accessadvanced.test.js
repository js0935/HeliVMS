import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('frmAdvanced form and merged inquiry (§266)', () => {
  it('adds the frmAdvanced form with the six Pongee controls', () => {
    expect(indexSource).toContain('id="access-advanced-form"');
    expect(indexSource).toContain('id="advanced-keypad-lock"');
    expect(indexSource).toContain('id="advanced-custom-message"');
    expect(indexSource).toContain('id="advanced-anti-passback-clear"');
    expect(indexSource).toContain('id="advanced-auto-clear-hours"');
    expect(indexSource).toContain('id="advanced-lcd-show-emp-id"');
    expect(indexSource).toContain('id="advanced-time-signal"');
    expect(indexSource).toContain('id="advanced-msg"');
    expect(indexSource).toMatch(/id="advanced-auto-clear-hours"[^>]*min="0"[^>]*max="999"/);
    for (const value of ['0', '1']) {
      expect(indexSource).toContain(`<option value="${value}" data-i18n="advanced.`);
    }
    expect(appSource).toContain("$('access-advanced-form').addEventListener('submit', saveAdvancedSettings)");
    expect(appSource).toContain('async function loadAdvancedSettings()');
    expect(appSource).toContain('async function saveAdvancedSettings(event)');
    expect(appSource).toContain('keypadLock:');
    expect(appSource).toContain('customMessage:');
    expect(appSource).toContain('antiPassbackClear:');
    expect(appSource).toContain('autoClearHours:');
    expect(appSource).toContain('lcdShowEmpId:');
    expect(appSource).toContain('advancedTimeSignal:');
    expect(appSource).toContain('fire(loadAdvancedSettings());');
  });

  it('adds the merged inquiry form, query and CSV export wiring', () => {
    expect(indexSource).toContain('id="access-inquiry-form"');
    for (const id of [
      'access-inquiry-department',
      'access-inquiry-employee',
      'access-inquiry-empid',
      'access-inquiry-cardno',
      'access-inquiry-from',
      'access-inquiry-to',
      'access-inquiry-device',
      'access-inquiry-granted',
      'access-inquiry-direction',
      'access-inquiry-limit',
      'access-inquiry-csv',
      'access-inquiry-msg',
      'access-inquiry',
    ]) {
      expect(indexSource).toContain(`id="${id}"`);
    }
    expect(indexSource).toMatch(/id="access-inquiry-limit"[^>]*min="1"[^>]*max="500"/);
    expect(indexSource).toContain('id="access-inquiry-from" type="datetime-local"');
    expect(appSource).toContain("$('access-inquiry-form').addEventListener('submit', queryAccessInquiry)");
    expect(appSource).toContain('async function queryAccessInquiry(event)');
    expect(appSource).toContain('async function exportAccessInquiryCsv()');
    expect(appSource).toContain("`/api/access/inquiry?${params.toString()}`");
    expect(appSource).toContain("`/api/access/inquiry/csv?${params.toString()}`");
    expect(appSource).toContain('function fillAccessInquiryDeviceSelect()');
    expect(appSource).toContain("'access-inquiry-department'");
    expect(appSource).toContain("t('inquiry.truncated', { count: rows.length, limit: body.limit ?? 500 })");
  });

  it('ships both locales for the frmAdvanced and inquiry keys', () => {
    for (const key of [
      'advanced.title',
      'advanced.hint',
      'advanced.keypadLock',
      'advanced.lockOff',
      'advanced.lockOn',
      'advanced.customMessage',
      'advanced.messageOriginal',
      'advanced.messageCustom',
      'advanced.antiPassbackClear',
      'advanced.autoClearHours',
      'advanced.lcdShowEmpId',
      'advanced.timeSignal',
      'advanced.save',
      'advanced.saved',
      'advanced.loaded',
      'advanced.failed',
      'advanced.needDoor',
      'inquiry.title',
      'inquiry.hint',
      'inquiry.department',
      'inquiry.employee',
      'inquiry.empid',
      'inquiry.cardno',
      'inquiry.from',
      'inquiry.to',
      'inquiry.device',
      'inquiry.granted',
      'inquiry.grantedYes',
      'inquiry.grantedNo',
      'inquiry.direction',
      'inquiry.limit',
      'inquiry.all',
      'inquiry.query',
      'inquiry.exportCsv',
      'inquiry.loaded',
      'inquiry.truncated',
      'inquiry.failed',
      'inquiry.exported',
      'inquiry.exportFailed',
      'inquiry.colTime',
      'inquiry.colCard',
      'inquiry.colResult',
      'inquiry.colReason',
      'inquiry.colEmpId',
      'inquiry.colEmployee',
      'inquiry.colDepartment',
    ]) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
