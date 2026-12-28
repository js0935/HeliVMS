import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('audit log view (§200)', () => {
  it('adds an audit sub-tab under settings with filters and a table', () => {
    expect(indexSource).toMatch(/id="subtabbtn-audit"[^>]*data-subtab="audit"[^>]*aria-controls="subpanel-audit"/);
    expect(indexSource).toMatch(/id="subpanel-audit"[^>]*data-subpanel="audit"/);
    expect(indexSource).toMatch(/id="audit-form"/);
    expect(indexSource).toMatch(/id="audit-category"/);
    expect(indexSource).toMatch(/id="audit-actor"/);
    expect(indexSource).toMatch(/id="audit-action"/);
    expect(indexSource).toMatch(/id="audit-from"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="audit-to"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="audit-limit"[^>]*type="number"/);
    expect(indexSource).toMatch(/id="audit-export"/);
    expect(indexSource).toMatch(/id="audit-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="audit-log"/);
  });

  it('queries /api/audit with filters and exports CSV through the shared transport', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshAudit\(\)\);/);
    expect(appSource).toContain('function auditQuery()');
    expect(appSource).toContain('async function refreshAudit()');
    expect(appSource).toContain('apiRaw(`/api/audit?${auditQuery()}`)');
    expect(appSource).toContain('async function exportAuditCsv()');
    expect(appSource).toContain('apiRaw(`/api/audit/export.csv?${auditQuery()}`)');
    expect(appSource).toContain("$('audit-form').addEventListener('submit'");
    expect(appSource).toContain("$('audit-export').addEventListener('click'");
    expect(appSource).toContain("params.set('category', category)");
    expect(appSource).toContain("params.set('actor', actor)");
    expect(appSource).toContain("params.set('action', action)");
    expect(appSource).toContain("params.set('from', new Date(from).toISOString())");
    expect(appSource).toContain("params.set('to', new Date(to).toISOString())");
    expect(appSource).toContain('Math.min(limit, 500)');
    // 列渲染全走 esc()（明細可能含任意文字），匯出補 BOM 下載。
    expect(appSource).toContain('<td>${esc(a.actor)}</td>');
    expect(appSource).toContain('<td>${esc(a.detail || \'—\')}</td>');
    expect(appSource).toContain('function auditTarget(a)');
    expect(appSource).toContain("link.download = stampedCsvName('audit');");
  });

  it('ships both locales for the audit keys', () => {
    for (const key of [
      'audit.title',
      'audit.category',
      'audit.actor',
      'audit.action',
      'audit.from',
      'audit.to',
      'audit.limit',
      'audit.query',
      'audit.export',
      'audit.time',
      'audit.target',
      'audit.detail',
      'audit.loaded',
      'audit.empty',
      'audit.failed',
      'audit.exported',
      'audit.exportFailed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
