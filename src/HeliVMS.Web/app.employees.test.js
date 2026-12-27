import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('employee profiles and departments (§242)', () => {
  it('adds department and employee forms with every frmEmployeeEdit field', () => {
    expect(indexSource).toMatch(/id="access-department-form"/);
    expect(indexSource).toMatch(/id="access-departments"/);
    expect(indexSource).toMatch(/id="access-employee-form"/);
    expect(indexSource).toMatch(/id="access-employee-edit-form"/);
    expect(indexSource).toMatch(/id="access-employees"/);
    for (const suffix of ['', 'edit-']) {
      for (const field of [
        'card-no', 'password', 'emp-id', 'name', 'department',
        'issue-date', 'enable-date', 'disable-date', 'timegroup', 'photo', 'esd',
      ]) {
        expect(indexSource).toContain(`id="employee-${suffix}${field}"`);
      }
    }
    expect(indexSource).toMatch(/id="employee-issue-date"[^>]*type="date"/);
    expect(indexSource).toMatch(/id="employee-edit-disable-date"[^>]*type="date"/);
    expect(indexSource).toMatch(/id="employee-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="employee-edit-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="access-department-msg"[^>]*aria-live="polite"/);
  });

  it('sends CRUD through the departments and employees APIs', () => {
    expect(appSource).toContain('async function refreshAccessDepartments()');
    expect(appSource).toContain('async function addAccessDepartment(event)');
    expect(appSource).toContain('async function deleteAccessDepartment(id)');
    expect(appSource).toContain('async function refreshAccessEmployees()');
    expect(appSource).toContain('async function addAccessEmployee(event)');
    expect(appSource).toContain('async function saveAccessEmployee(event)');
    expect(appSource).toContain('async function deleteAccessEmployee(id)');
    expect(appSource).toContain("apiRaw('/api/access/departments'");
    expect(appSource).toContain('`/api/access/departments/${encodeURIComponent(id)}`');
    expect(appSource).toContain("apiRaw('/api/access/employees'");
    expect(appSource).toContain('`/api/access/employees/${encodeURIComponent(accessEmployeeId)}`');
    expect(appSource).toContain("method: 'PATCH'");
    expect(appSource).toContain("method: 'DELETE'");
    expect(appSource).toContain("$('access-department-form').addEventListener('submit', addAccessDepartment)");
    expect(appSource).toContain("$('access-employee-form').addEventListener('submit', addAccessEmployee)");
    expect(appSource).toContain("$('access-employee-edit-form').addEventListener('submit', saveAccessEmployee)");
    expect(appSource).toContain('fire(refreshAccessDepartments())');
    expect(appSource).toContain('fire(refreshAccessEmployees())');
    expect(appSource).toContain('body.clearDepartment = departmentId === null;');
    expect(appSource).toContain('body.clearTimeGroup = timeGroupId === null;');
    // 只存與顯示：不在這一頁呼叫任何下發端點。
    expect(appSource).not.toContain('upload-employees');
  });

  it('ships both locales for the employee keys', () => {
    for (const key of [
      'employees.title',
      'employees.hint',
      'employees.editTitle',
      'employees.deptTitle',
      'employees.deptName',
      'employees.addDept',
      'employees.cardNo',
      'employees.password',
      'employees.empId',
      'employees.name',
      'employees.department',
      'employees.issueDate',
      'employees.enableDate',
      'employees.disableDate',
      'employees.timeGroup',
      'employees.photo',
      'employees.esd',
      'employees.add',
      'employees.save',
      'employees.none',
      'employees.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}'`);
    }
  });
});
