import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('evidence center panel (§207)', () => {
  it('adds an evidence sub-tab with list, package, verify and signing key sections', () => {
    expect(indexSource).toMatch(/id="subtabbtn-evidence"[^>]*data-subtab="evidence"[^>]*aria-controls="subpanel-evidence"/);
    expect(indexSource).toMatch(/id="subpanel-evidence"[^>]*data-subpanel="evidence"/);
    expect(indexSource).toMatch(/id="evidence-list"/);
    expect(indexSource).toMatch(/id="evidence-refresh"/);
    expect(indexSource).toMatch(/id="evidence-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="evidence-package-form"/);
    expect(indexSource).toMatch(/id="evidence-bundle-name"/);
    expect(indexSource).toMatch(/id="evidence-files"/);
    expect(indexSource).toMatch(/id="evidence-password"[^>]*type="password"/);
    expect(indexSource).toMatch(/id="evidence-package-result"/);
    expect(indexSource).toMatch(/id="evidence-verify-form"/);
    expect(indexSource).toMatch(/id="evidence-verify-path"/);
    expect(indexSource).toMatch(/id="evidence-verify-result"/);
    expect(indexSource).toMatch(/id="evidence-keys"/);
    expect(indexSource).toMatch(/id="evidence-rotate-form"/);
    expect(indexSource).toMatch(/id="evidence-rotate-actor"/);
    expect(indexSource).toMatch(/id="evidence-keys-msg"[^>]*aria-live="polite"/);
  });

  it('wires evidence list, package, verify and key rotation through the API', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshEvidence\(\)\);/);
    expect(appSource).toContain('async function refreshEvidence()');
    expect(appSource).toContain("apiRaw('/api/evidence')");
    expect(appSource).toContain("apiRaw('/api/evidence/signing-keys')");
    expect(appSource).toContain("t('evidence.keysSummary'");
    expect(appSource).toContain('async function packageEvidence(event)');
    expect(appSource).toContain("apiRaw('/api/evidence/package', {");
    expect(appSource).toContain('body: JSON.stringify({ bundleName, files, password: password || null })');
    expect(appSource).toContain('async function verifyEvidence(event)');
    expect(appSource).toContain("apiRaw('/api/evidence/verify', {");
    expect(appSource).toContain("t('evidence.verifyValid'");
    expect(appSource).toContain("t('evidence.verifyInvalid'");
    expect(appSource).toContain('async function rotateSigningKey(event)');
    expect(appSource).toContain("apiRaw('/api/evidence/signing-keys/rotate', {");
    expect(appSource).toContain('body: JSON.stringify({ actor })');
    expect(appSource).toContain("$('evidence-package-form').addEventListener('submit', packageEvidence)");
    expect(appSource).toContain("$('evidence-verify-form').addEventListener('submit', verifyEvidence)");
    expect(appSource).toContain("$('evidence-rotate-form').addEventListener('submit', rotateSigningKey)");
    // 列渲染全走 esc()。
    expect(appSource).toContain('<td>${esc(m.status)}</td>');
    expect(appSource).toContain("msg.textContent = t('evidence.needActor')");
  });

  it('ships both locales for the evidence keys', () => {
    for (const key of [
      'nav.evidence',
      'evidence.title',
      'evidence.listTitle',
      'evidence.packageTitle',
      'evidence.verifyTitle',
      'evidence.keysTitle',
      'evidence.state',
      'evidence.items',
      'evidence.createdAt',
      'evidence.lastVerified',
      'evidence.bundleName',
      'evidence.files',
      'evidence.password',
      'evidence.package',
      'evidence.packaged',
      'evidence.packagedDone',
      'evidence.verify',
      'evidence.verifyPath',
      'evidence.verifyValid',
      'evidence.verifyInvalid',
      'evidence.verified',
      'evidence.expired',
      'evidence.rotateActor',
      'evidence.rotate',
      'evidence.rotated',
      'evidence.keysSummary',
      'evidence.needActor',
      'evidence.loaded',
      'evidence.empty',
      'evidence.invalid',
      'evidence.failed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
