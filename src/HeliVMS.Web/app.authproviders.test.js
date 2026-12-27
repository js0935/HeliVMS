import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('auth providers panel (§208)', () => {
  it('adds an auth providers sub-tab with a table and a form', () => {
    expect(indexSource).toMatch(/id="subtabbtn-authproviders"[^>]*data-subtab="authproviders"[^>]*aria-controls="subpanel-authproviders"/);
    expect(indexSource).toMatch(/id="subpanel-authproviders"[^>]*data-subpanel="authproviders"/);
    expect(indexSource).toMatch(/id="auth-providers"/);
    expect(indexSource).toMatch(/id="auth-provider-form"/);
    expect(indexSource).toMatch(/id="auth-provider-name"/);
    expect(indexSource).toMatch(/id="auth-provider-kind"/);
    expect(indexSource).toMatch(/id="auth-provider-config"/);
    expect(indexSource).toMatch(/type="checkbox" id="auth-provider-enabled"/);
    expect(indexSource).toMatch(/id="auth-providers-refresh"/);
    expect(indexSource).toMatch(/id="auth-provider-msg"[^>]*aria-live="polite"/);
  });

  it('wires list, create, toggle and delete through the auth providers API', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshAuthProviders\(\)\);/);
    expect(appSource).toContain('async function refreshAuthProviders()');
    expect(appSource).toContain("apiRaw('/api/auth/providers')");
    expect(appSource).toContain('async function createAuthProvider(event)');
    expect(appSource).toContain("apiRaw('/api/auth/providers', {");
    expect(appSource).toContain('JSON.parse(configJson)');
    expect(appSource).toContain("msg.textContent = t('authProviders.invalidJson')");
    expect(appSource).toContain("msg.textContent = t('authProviders.needFields')");
    expect(appSource).toContain('async function toggleAuthProvider(id, enabled)');
    expect(appSource).toContain('apiRaw(`/api/auth/providers/${encodeURIComponent(id)}`, {');
    expect(appSource).toContain('body: JSON.stringify({ enabled })');
    expect(appSource).toContain('async function deleteAuthProvider(id)');
    expect(appSource).toContain("apiRaw(`/api/auth/providers/${encodeURIComponent(id)}`, { method: 'DELETE' })");
    expect(appSource).toContain("$('auth-provider-form').addEventListener('submit', createAuthProvider)");
    expect(appSource).toContain("$('auth-providers').addEventListener('click'");
    expect(appSource).toContain('data-auth-provider-toggle=');
    expect(appSource).toContain('data-auth-provider-del=');
    // 列渲染全走 esc()／tx()（設定 JSON 可能含任意字元）。
    expect(appSource).toContain('<td class="wrap">${esc(p.configJson || \'—\')}</td>');
    expect(appSource).toContain('<td>${esc(p.kind)}</td>');
  });

  it('ships both locales for the auth provider keys', () => {
    for (const key of [
      'nav.authProviders',
      'authProviders.title',
      'authProviders.name',
      'authProviders.kind',
      'authProviders.enabled',
      'authProviders.config',
      'authProviders.createdAt',
      'authProviders.enable',
      'authProviders.disable',
      'authProviders.create',
      'authProviders.created',
      'authProviders.toggled',
      'authProviders.deleted',
      'authProviders.loaded',
      'authProviders.empty',
      'authProviders.needFields',
      'authProviders.invalidJson',
      'authProviders.failed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
