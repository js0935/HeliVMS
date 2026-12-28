import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('duress codes (§280)', () => {
  it('adds the duress form and wiring', () => {
    expect(indexSource).toContain('id="access-duress-form"');
    expect(indexSource).toContain('id="access-duress-card"');
    expect(indexSource).toContain('id="access-duress-code"');
    expect(indexSource).toContain('id="access-duress-msg"');
    expect(indexSource).toContain('id="access-duress-codes"');
    expect(appSource).toContain("$('access-duress-form').addEventListener('submit', saveAccessDuressCode)");
    expect(appSource).toContain("const clear = e.target.closest('[data-duress-clear]')");
    expect(appSource).toContain('async function loadAccessDuressCodes()');
    expect(appSource).toContain('async function saveAccessDuressCode(event)');
    expect(appSource).toContain('async function deleteAccessDuressCode(card)');
    expect(appSource).toContain('`/api/access/duress-codes/${encodeURIComponent(card)}`');
    expect(appSource).toContain("apiRaw('/api/access/duress-codes')");
    expect(appSource).toContain('fire(loadAccessDuressCodes())');
  });

  it('ships both locales for the duress keys and the coercion event label', () => {
    for (const key of [
      'duress.title',
      'duress.hint',
      'duress.card',
      'duress.code',
      'duress.save',
      'duress.delete',
      'duress.disabled',
      'duress.none',
      'duress.saved',
      'duress.cleared',
      'duress.failed',
      'eventType.access_coercion',
    ]) {
      expect(i18nSource.split(`'${key}':`).length - 1).toBe(2);
    }
  });
});
