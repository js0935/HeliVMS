import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('account management (§199)', () => {
  it('adds an accounts sub-tab under settings with list, add and edit forms', () => {
    expect(indexSource).toMatch(/id="subtabbtn-accounts"[^>]*data-subtab="accounts"[^>]*aria-controls="subpanel-accounts"/);
    expect(indexSource).toMatch(/id="subpanel-accounts"[^>]*data-subpanel="accounts"/);
    expect(indexSource).toMatch(/id="accounts"/);
    expect(indexSource).toMatch(/id="account-form"/);
    expect(indexSource).toMatch(/id="account-username"/);
    expect(indexSource).toMatch(/id="account-password"[^>]*type="password"/);
    expect(indexSource).toMatch(/id="account-display"/);
    expect(indexSource).toMatch(/id="account-role"/);
    expect(indexSource).toMatch(/id="accounts-refresh"/);
    expect(indexSource).toMatch(/id="accounts-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="account-edit-form"/);
    expect(indexSource).toMatch(/id="account-edit-role"/);
    expect(indexSource).toMatch(/id="account-edit-display"/);
    expect(indexSource).toMatch(/id="account-edit-enabled"/);
    expect(indexSource).toMatch(/id="account-edit-msg"[^>]*aria-live="polite"/);
  });

  it('loads accounts on settings tab open and wires create, edit and delete', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshAccounts\(\)\);/);
    expect(appSource).toContain('async function refreshAccounts()');
    expect(appSource).toContain("apiRaw('/api/accounts')");
    expect(appSource).toContain('async function addAccount(event)');
    expect(appSource).toContain("apiRaw('/api/accounts', {");
    expect(appSource).toContain('async function saveAccount(event)');
    expect(appSource).toContain('apiRaw(`/api/accounts/${encodeURIComponent(accountId)}`, {');
    expect(appSource).toContain('async function deleteAccount(id)');
    expect(appSource).toContain("apiRaw(`/api/accounts/${encodeURIComponent(id)}`, { method: 'DELETE' })");
    expect(appSource).toContain("$('account-form').addEventListener('submit', addAccount)");
    expect(appSource).toContain("$('account-edit-form').addEventListener('submit', saveAccount)");
    expect(appSource).toContain("$('accounts').addEventListener('click'");
    expect(appSource).toContain('data-account-edit=');
    expect(appSource).toContain('data-account-del=');
    // 列渲染全部走 esc()／tx()，不把帳號資料直接拼進 HTML。
    expect(appSource).toContain('<td>${esc(a.username)}</td>');
    expect(appSource).toContain("tx('accounts.edit')");
  });

  it('ships both locales for the account keys', () => {
    for (const key of [
      'nav.accounts',
      'accounts.title',
      'accounts.username',
      'accounts.password',
      'accounts.displayName',
      'accounts.role',
      'accounts.roleViewer',
      'accounts.roleAdmin',
      'accounts.enabled',
      'accounts.locked',
      'accounts.edit',
      'accounts.add',
      'accounts.save',
      'accounts.added',
      'accounts.saved',
      'accounts.deleted',
      'accounts.loaded',
      'accounts.needSelect',
      'accounts.failed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
