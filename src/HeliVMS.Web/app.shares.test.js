import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('share links panel (§204)', () => {
  it('adds a shares sub-tab with a table and a create form', () => {
    expect(indexSource).toMatch(/id="subtabbtn-shares"[^>]*data-subtab="shares"[^>]*aria-controls="subpanel-shares"/);
    expect(indexSource).toMatch(/id="subpanel-shares"[^>]*data-subpanel="shares"/);
    expect(indexSource).toMatch(/id="shares"/);
    expect(indexSource).toMatch(/id="share-form"/);
    expect(indexSource).toMatch(/id="share-kind"/);
    expect(indexSource).toMatch(/id="share-path"/);
    expect(indexSource).toMatch(/id="share-label"/);
    expect(indexSource).toMatch(/id="share-expires"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="share-max-uses"[^>]*type="number"/);
    expect(indexSource).toMatch(/id="shares-refresh"/);
    expect(indexSource).toMatch(/id="share-msg"[^>]*aria-live="polite"/);
  });

  it('wires list, create, revoke and delete through the shares API', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshShares\(\)\);/);
    expect(appSource).toContain('async function refreshShares()');
    expect(appSource).toContain("apiRaw('/api/shares')");
    expect(appSource).toContain('async function createShare(event)');
    expect(appSource).toContain("apiRaw('/api/shares', {");
    expect(appSource).toContain("msg.textContent = t('shares.needPath')");
    expect(appSource).toContain("expiresAt: expiresValue ? new Date(expiresValue).toISOString() : null");
    expect(appSource).toContain('async function revokeShare(id)');
    expect(appSource).toContain('apiRaw(`/api/shares/${encodeURIComponent(id)}/revoke`, { method: \'PUT\' })');
    expect(appSource).toContain('async function deleteShare(id)');
    expect(appSource).toContain("apiRaw(`/api/shares/${encodeURIComponent(id)}`, { method: 'DELETE' })");
    expect(appSource).toContain("$('share-form').addEventListener('submit', createShare)");
    expect(appSource).toContain("$('shares').addEventListener('click'");
    expect(appSource).toContain('data-share-revoke=');
    expect(appSource).toContain('data-share-del=');
    // 列渲染全走 esc()／tx()，使用次數欄抽成 shareUsesText。
    expect(appSource).toContain('<td>${esc(s.resourcePath)}</td>');
    expect(appSource).toContain('function shareUsesText(s)');
    expect(appSource).toContain("t('shares.usesOf'");
    expect(appSource).toContain("t('shares.usesUnlimited'");
  });

  it('ships both locales for the share keys', () => {
    for (const key of [
      'nav.shares',
      'shares.title',
      'shares.kind',
      'shares.path',
      'shares.label',
      'shares.createdBy',
      'shares.expires',
      'shares.uses',
      'shares.usesOf',
      'shares.usesUnlimited',
      'shares.state',
      'shares.active',
      'shares.inactive',
      'shares.create',
      'shares.revoke',
      'shares.delete',
      'shares.created',
      'shares.revoked',
      'shares.deleted',
      'shares.loaded',
      'shares.empty',
      'shares.needPath',
      'shares.failed',
      'shares.kindSegment',
      'shares.kindSnapshot',
      'shares.kindEvidence',
      'shares.noExpiry',
      'shares.maxUses',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
