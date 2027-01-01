import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access holiday calendar month picker (§425)', () => {
  it('replaces the year and month number inputs with a single month picker', () => {
    expect(indexSource).toContain('<input id="access-holiday-month" type="month" min="2000-01" max="2100-12" />');
    expect(indexSource).not.toContain('id="access-holiday-year"');
    expect(indexSource).not.toContain('<span data-i18n="access.holidayYear">年</span>');
    expect(indexSource).toContain('data-i18n="access.holidayMonthPicker"');
  });

  it('defaults to the current month and reloads the calendar on change or prev/next', () => {
    expect(appSource).toContain('function holidayMonthValue()');
    expect(appSource).toContain('function setHolidayMonth(year, month)');
    expect(appSource).toContain('const match = /^(\\d{4})-(\\d{2})$/.exec(value);');
    expect(appSource).toContain('setHolidayMonth(now.getFullYear(), now.getMonth() + 1);');
    expect(appSource).toContain("$('access-holiday-month').addEventListener('change', () => {");
    expect(appSource).toContain('const { year, month } = holidayMonthValue();');
    expect(appSource).toContain('let { year, month } = holidayMonthValue();');
    expect(appSource).not.toContain('access-holiday-year');
  });

  it('ships zh-TW and en keys for the month picker label', () => {
    expect(i18nSource.split("'access.holidayMonthPicker'").length - 1).toBe(2);
    expect(i18nSource).toContain("'access.holidayMonthPicker': '年月',");
    expect(i18nSource).toContain("'access.holidayMonthPicker': 'Month',");
  });
});
