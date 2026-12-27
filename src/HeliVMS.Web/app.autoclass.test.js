import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('auto class form (§249)', () => {
  it('adds add/edit forms with duty code, start/end time and seven weekday checkboxes', () => {
    expect(indexSource).toMatch(/id="access-auto-class-form"/);
    expect(indexSource).toMatch(/id="access-auto-class-edit-form"/);
    expect(indexSource).toMatch(/id="access-auto-classes"/);
    for (const suffix of ['', 'edit-']) {
      expect(indexSource).toContain(`id="auto-class-${suffix}code"`);
      expect(indexSource).toMatch(new RegExp(`id="auto-class-${suffix}start"[^>]*type="time"`));
      expect(indexSource).toMatch(new RegExp(`id="auto-class-${suffix}end"[^>]*type="time"`));
      expect(indexSource).toContain(`id="auto-class-${suffix}enabled"`);
      for (let d = 0; d <= 6; d += 1) {
        expect(indexSource).toContain(`id="auto-class-${suffix}day${d}"`);
      }
    }
    expect(indexSource).toMatch(/id="auto-class-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="auto-class-edit-msg"[^>]*aria-live="polite"/);
  });

  it('sends CRUD through the auto-classes API and shows the AutoClass.txt line', () => {
    expect(appSource).toContain('async function refreshAccessAutoClasses()');
    expect(appSource).toContain('async function addAccessAutoClass(event)');
    expect(appSource).toContain('async function saveAccessAutoClass(event)');
    expect(appSource).toContain('async function deleteAccessAutoClass(id)');
    expect(appSource).toContain("apiRaw('/api/access/auto-classes'");
    expect(appSource).toContain('`/api/access/auto-classes/${encodeURIComponent(accessAutoClassId)}`');
    expect(appSource).toContain("method: 'PATCH'");
    expect(appSource).toContain("method: 'DELETE'");
    expect(appSource).toContain("$('access-auto-class-form').addEventListener('submit', addAccessAutoClass)");
    expect(appSource).toContain("$('access-auto-class-edit-form').addEventListener('submit', saveAccessAutoClass)");
    expect(appSource).toContain('fire(refreshAccessAutoClasses())');
    expect(appSource).toContain('<code>${esc(c.line)}</code>');
    // 只存與顯示：不在這一頁呼叫任何下發端點。
    expect(appSource).not.toContain('upload-auto-class');
  });

  it('ships both locales for the auto-class keys', () => {
    for (const key of [
      'autoClass.title',
      'autoClass.hint',
      'autoClass.editTitle',
      'autoClass.code',
      'autoClass.start',
      'autoClass.end',
      'autoClass.weekday',
      'autoClass.line',
      'autoClass.add',
      'autoClass.save',
      'autoClass.needFields',
      'autoClass.needDays',
      'autoClass.loaded',
      'autoClass.added',
      'autoClass.updated',
      'autoClass.deleted',
      'autoClass.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}'`);
    }
  });
});
