import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access redesign P1 (§330): monitor and record query pages', () => {
  it('adds monitor and records-query nav targets backed by blocks and deep-link loading', () => {
    for (const target of ['monitor', 'records-query']) {
      expect(indexSource).toContain(`data-access-target="${target}"`);
      expect(indexSource).toMatch(new RegExp(`data-access-page="${target}"`));
    }
    expect(indexSource).toContain('id="access-monitor-rows"');
    expect(indexSource).toContain('id="access-monitor-detail"');
    expect(indexSource).toContain('id="access-records-form"');
    expect(indexSource).toContain('id="access-records-rows"');
    expect(appSource).toContain("if (target === 'monitor')");
    expect(appSource).toContain('fire(loadAccessMonitor());');
    expect(appSource).toContain("else if (target === 'records-query')");
    expect(appSource).toContain('fire(loadAccessRecordsQuery());');
  });

  it('calls the new records query endpoint with filters and renders open status and direction', () => {
    expect(appSource).toContain('async function fetchAccessRecords(params)');
    expect(appSource).toContain('`/api/access/records/query?${query.toString()}`');
    expect(appSource).toContain("params.scope =");
    expect(appSource).toContain("params.card = card");
    expect(appSource).toContain("params.departmentId = dept");
    expect(appSource).toContain("params.from = new Date(from).toISOString()");
    expect(appSource).toContain("params.to = new Date(to).toISOString()");
    expect(appSource).toContain('function accessRecordOpenStatusLabel(openStatus)');
    expect(appSource).toContain('function accessRecordDirectionLabel(direction)');
    expect(appSource).toContain('async function loadAccessRecordsQuery()');
    expect(appSource).toContain('async function loadAccessMonitor()');
  });

  it('ships zh-TW and en keys for the new page labels', () => {
    const keys = [
      'access.monitorTitle',
      'access.recordsQueryTitle',
      'access.recordsScope',
      'access.recordsScopeToday',
      'access.recordsScopeAll',
      'access.recordsCard',
      'access.recordsEmpId',
      'access.recordsName',
      'access.recordsDoor',
      'access.recordsOpenStatus',
      'access.recordsDirection',
      'access.recordsDate',
      'access.recordsDept',
      'access.recordsDeptName',
      'access.recordsFrom',
      'access.recordsTo',
      'access.recordsSearch',
      'access.recordsEmpty',
      'access.recordsLoaded',
      'access.recordsTruncated',
      'access.recordOpen',
      'access.recordDenied',
      'access.recordIn',
      'access.recordOut',
      'access.monitorDetail',
    ];
    for (const key of keys) {
      expect(i18nSource.split(`'${key}':`).length - 1).toBe(2);
    }
  });
});
