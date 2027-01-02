import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');

describe('employee date defaults (禮474)', () => {
  it('defines today for issue/enable and 2199-12-31 for disable', () => {
    expect(appSource).toContain("const EMPLOYEE_DEFAULT_DISABLE_DATE = '2199-12-31';");
    expect(appSource).toContain('function employeeTodayIso()');
    expect(appSource).toContain('function applyEmployeeDateDefaults(prefix)');
    expect(appSource).toContain('if (issue && !issue.value) issue.value = today;');
    expect(appSource).toContain('if (enable && !enable.value) enable.value = today;');
    expect(appSource).toContain('if (disable && !disable.value) disable.value = EMPLOYEE_DEFAULT_DISABLE_DATE;');
  });

  it('fills defaults on add form load, after add reset, and when editing an employee', () => {
    expect(appSource).toContain("applyEmployeeDateDefaults('employee-');");
    expect(appSource).toContain("applyEmployeeDateDefaults('employee-edit-');");
    expect(appSource).toContain('const today = employeeTodayIso();');
    const refresh = appSource.slice(appSource.indexOf('async function refreshAccessEmployees()'), appSource.indexOf('function selectAccessEmployee('));
    expect(refresh).toContain("applyEmployeeDateDefaults('employee-');");
    const select = appSource.slice(appSource.indexOf('function selectAccessEmployee('), appSource.indexOf('async function addAccessEmployee('));
    expect(select).toContain("applyEmployeeDateDefaults('employee-edit-');");
    const add = appSource.slice(appSource.indexOf('async function addAccessEmployee('), appSource.indexOf('async function saveAccessEmployee('));
    expect(add).toContain("applyEmployeeDateDefaults('employee-');");
  });
});
