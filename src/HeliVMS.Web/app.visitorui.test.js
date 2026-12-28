import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('visitor filter, status labels and retention (§284)', () => {
  it('adds the visitor event filter, localized status labels and retain days field', () => {
    expect(indexSource).toContain('<option value="visitor" data-i18n="events.sourceVisitor">訪客</option>');
    expect(indexSource).toContain('id="visitor-retain-days"');
    expect(appSource).toContain("const visitorOnly = sourceValue === 'visitor';");
    expect(appSource).toContain("String(hit.eventType ?? hit.EventType ?? '').startsWith('access_visitor_')");
    expect(appSource).toContain('function visitorStatusLabel(status)');
    expect(appSource).toContain('visitorStatusLabel(v.status)');
    expect(appSource).toContain("$('visitor-retain-days').value = String(s.retainDays ?? 30);");
    expect(appSource).toContain("retainDays: Number($('visitor-retain-days').value),");
    expect(appSource).toContain('purged: body?.purged ?? 0,');
  });

  it('ships both locales for the visitor status, retain days and filter keys', () => {
    for (const key of [
      'visitor.retainDays',
      'visitor.status.issued',
      'visitor.status.checked-in',
      'visitor.status.checked-out',
      'visitor.status.revoked',
      'visitor.status.expired',
      'events.sourceVisitor',
    ]) {
      expect(i18nSource.split(`'${key}':`).length - 1).toBe(2);
    }
  });
});
