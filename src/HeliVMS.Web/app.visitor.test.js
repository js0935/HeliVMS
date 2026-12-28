import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('visitor / temporary cards (§281)', () => {
  it('adds the visitor form, table and wiring', () => {
    expect(indexSource).toContain('id="access-visitor-form"');
    expect(indexSource).toContain('id="visitor-name"');
    expect(indexSource).toContain('id="visitor-hours"');
    expect(indexSource).toContain('id="visitor-create-card"');
    expect(indexSource).toContain('id="visitor-csv"');
    expect(indexSource).toContain('id="access-visitors"');
    expect(appSource).toContain("$('access-visitor-form').addEventListener('submit', issueAccessVisitor)");
    expect(appSource).toContain("$('visitor-csv').addEventListener('click', () => fire(exportAccessVisitorsCsv()))");
    expect(appSource).toContain('async function loadAccessVisitors()');
    expect(appSource).toContain('async function issueAccessVisitor(event)');
    expect(appSource).toContain('async function visitorAction(id, action)');
    expect(appSource).toContain('async function deleteAccessVisitor(id)');
    expect(appSource).toContain('async function exportAccessVisitorsCsv()');
    expect(appSource).toContain("apiRaw('/api/access/visitors')");
    expect(appSource).toContain('`/api/access/visitors/${encodeURIComponent(id)}/${action}`');
    expect(appSource).toContain("fire(loadAccessVisitors())");
  });

  it('ships both locales for the visitor keys', () => {
    for (const key of [
      'visitor.title',
      'visitor.hint',
      'visitor.name',
      'visitor.company',
      'visitor.host',
      'visitor.idNumber',
      'visitor.escort',
      'visitor.cardNo',
      'visitor.cardNoShort',
      'visitor.hours',
      'visitor.createCard',
      'visitor.issue',
      'visitor.exportCsv',
      'visitor.validTo',
      'visitor.status',
      'visitor.checkIn',
      'visitor.checkOut',
      'visitor.revoke',
      'visitor.delete',
      'visitor.none',
      'visitor.needName',
      'visitor.issued',
      'visitor.loaded',
      'visitor.exported',
      'visitor.failed',
    ]) {
      expect(i18nSource.split(`'${key}':`).length - 1).toBe(2);
    }
  });
});
