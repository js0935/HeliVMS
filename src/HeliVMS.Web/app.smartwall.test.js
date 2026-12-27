import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('smartwall board panel (§214)', () => {
  it('adds a smartwall sub-tab with a read-only board table', () => {
    expect(indexSource).toMatch(/id="subtabbtn-smartwall"[^>]*data-subtab="smartwall"[^>]*aria-controls="subpanel-smartwall"/);
    expect(indexSource).toMatch(/id="subpanel-smartwall"[^>]*data-subpanel="smartwall"/);
    expect(indexSource).toMatch(/id="smartwall-refresh"/);
    expect(indexSource).toMatch(/id="smartwall-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="smartwall-board"/);
    expect(indexSource).toMatch(/data-i18n="smartwall.rank"/);
    expect(indexSource).toMatch(/data-i18n="smartwall.priority"/);
    expect(indexSource).toMatch(/data-i18n="smartwall.highlight"/);
    expect(indexSource).toMatch(/data-i18n="smartwall.age"/);
  });

  it('loads the board snapshot through the existing endpoint', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshSmartwallBoard\(\)\);/);
    expect(appSource).toContain('async function refreshSmartwallBoard()');
    expect(appSource).toContain("apiRaw('/api/smartwall/board')");
    expect(appSource).toContain("$('smartwall-refresh').addEventListener('click'");
    expect(appSource).toContain("t('smartwall.highlightYes')");
    expect(appSource).toContain("t('smartwall.highlightNo')");
    expect(appSource).toContain("t('smartwall.loaded'");
    expect(appSource).toContain("t('smartwall.empty')");
    expect(appSource).toContain("t('smartwall.failed'");
    // 列渲染全走 esc()。
    expect(appSource).toContain('<td>${esc(c.eventType)}</td>');
    expect(appSource).toContain('<td>${esc(c.age ?? \'—\')}</td>');
  });

  it('ships both locales for the smartwall keys', () => {
    for (const key of [
      'nav.smartwall',
      'smartwall.title',
      'smartwall.rank',
      'smartwall.channel',
      'smartwall.eventType',
      'smartwall.priority',
      'smartwall.highlight',
      'smartwall.highlightYes',
      'smartwall.highlightNo',
      'smartwall.age',
      'smartwall.loaded',
      'smartwall.empty',
      'smartwall.failed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
