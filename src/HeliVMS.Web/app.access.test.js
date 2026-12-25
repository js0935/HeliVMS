import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access control panel (§104)', () => {
  it('adds an access tab wired to its panel', () => {
    expect(indexSource).toMatch(/id="tabbtn-access"[^>]*data-tab="access"[^>]*aria-controls="panel-access"/);
    expect(indexSource).toMatch(/id="panel-access"[^>]*data-panel="access"[^>]*role="tabpanel"[^>]*aria-labelledby="tabbtn-access"/);
  });

  it('loads the card list when the tab opens and through the refresh button', () => {
    expect(appSource).toMatch(/if \(name === 'access'\) void refreshAccessCards\(\);/);
    expect(appSource).toMatch(/\$\('access-cards-refresh'\)\.addEventListener\('click'/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/cards'\)/);
  });

  it('adds and deletes cards through the authenticated transport', () => {
    expect(appSource).toMatch(/\$\('access-card-form'\)\.addEventListener\('submit', addAccessCard\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/cards', \{\s*method: 'POST'/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/cards\/\$\{encodeURIComponent\(id\)\}`, \{ method: 'DELETE' \}\)/);
    expect(appSource).toMatch(/closest\('\[data-access-card-del\]'\)/);
  });

  it('escapes card data and uses tx() for the delete button label', () => {
    expect(appSource).toMatch(/data-access-card-del="\$\{esc\(c\.id\)\}"/);
    expect(appSource).toMatch(/\$\{tx\('access\.delete'\)\}/);
  });

  it('evaluates a decision and shows the reason code', () => {
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/evaluate'/);
    expect(appSource).toMatch(/access\.evalResult/);
    expect(appSource).toMatch(/access\.evalGranted/);
  });

  it('loads access statistics with the chosen bucket', () => {
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/stats\?bucket=\$\{bucket\}`\)/);
    expect(appSource).toMatch(/access\.statsLoaded/);
  });

  it('ships both locales for the new keys', () => {
    for (const key of ['nav.access', 'access.title', 'access.addCard', 'access.evaluate', 'access.statsLoad', 'access.evalResult', 'access.statsLoaded']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('reports results through aria-live regions', () => {
    expect(indexSource).toMatch(/id="access-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="access-eval-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="access-stats-msg"[^>]*aria-live="polite"/);
  });
});
