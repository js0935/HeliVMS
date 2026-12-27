import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('legal holds panel (§205)', () => {
  it('adds a legal holds sub-tab with a table and a create form', () => {
    expect(indexSource).toMatch(/id="subtabbtn-legalholds"[^>]*data-subtab="legalholds"[^>]*aria-controls="subpanel-legalholds"/);
    expect(indexSource).toMatch(/id="subpanel-legalholds"[^>]*data-subpanel="legalholds"/);
    expect(indexSource).toMatch(/id="legal-holds"/);
    expect(indexSource).toMatch(/id="legal-hold-form"/);
    expect(indexSource).toMatch(/id="legal-hold-channel"[^>]*type="number"/);
    expect(indexSource).toMatch(/id="legal-hold-from"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="legal-hold-to"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="legal-hold-reason"/);
    expect(indexSource).toMatch(/id="legal-hold-by"/);
    expect(indexSource).toMatch(/id="legal-holds-refresh"/);
    expect(indexSource).toMatch(/id="legal-hold-msg"[^>]*aria-live="polite"/);
  });

  it('wires list, create and revoke through the legal-holds API', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshLegalHolds\(\)\);/);
    expect(appSource).toContain('async function refreshLegalHolds()');
    expect(appSource).toContain("apiRaw('/api/legal-holds')");
    expect(appSource).toContain('async function createLegalHold(event)');
    expect(appSource).toContain("apiRaw('/api/legal-holds', {");
    expect(appSource).toContain('!(to > from)');
    expect(appSource).toContain("msg.textContent = t('legalHolds.invalid')");
    expect(appSource).toContain('fromUtc: from.toISOString()');
    expect(appSource).toContain('toUtc: to.toISOString()');
    expect(appSource).toContain('async function revokeLegalHold(id)');
    expect(appSource).toContain('apiRaw(`/api/legal-holds/${encodeURIComponent(id)}/revoke`, {');
    expect(appSource).toContain("$('legal-hold-form').addEventListener('submit', createLegalHold)");
    expect(appSource).toContain("$('legal-holds').addEventListener('click'");
    expect(appSource).toContain('data-legal-hold-revoke=');
    // 列渲染全走 esc()／tx()。
    expect(appSource).toContain('<td>${esc(h.reason)}</td>');
    expect(appSource).toContain("tx('legalHolds.revoke')");
  });

  it('ships both locales for the legal hold keys', () => {
    for (const key of [
      'nav.legalHolds',
      'legalHolds.title',
      'legalHolds.channel',
      'legalHolds.from',
      'legalHolds.to',
      'legalHolds.reason',
      'legalHolds.createdBy',
      'legalHolds.state',
      'legalHolds.active',
      'legalHolds.revoked',
      'legalHolds.revoke',
      'legalHolds.revokeReason',
      'legalHolds.create',
      'legalHolds.created',
      'legalHolds.revokedDone',
      'legalHolds.loaded',
      'legalHolds.empty',
      'legalHolds.invalid',
      'legalHolds.failed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
