import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

const targets = [
  'overview', 'emergency', 'cards', 'visitors', 'employees', 'people-advanced',
  'devices', 'doors', 'reader', 'switchcard', 'time', 'rules', 'elevator', 'auto',
  'events', 'anomaly', 'reports', 'tools', 'maintenance',
];

describe('access panel left navigation groups (§303)', () => {
  it('groups all access blocks into three nav groups with every target backed by blocks', () => {
    expect(indexSource).toContain('id="access-nav"');
    expect(indexSource).toContain('data-i18n-attr="aria-label:access.navLabel"');
    expect(indexSource.match(/class="access-nav-group"/g)?.length).toBe(3);
    for (const target of targets) {
      expect(indexSource).toContain(`data-access-target="${target}"`);
      expect(indexSource).toMatch(new RegExp(`data-access-page="${target}"`));
    }
    // 除了總覽以外，其餘區塊預設隱藏，避免第一次載入全部攤開。
    expect(indexSource).toContain('data-access-page="overview"');
    expect(indexSource).not.toContain('data-access-page="overview" hidden');
    expect(indexSource.match(/data-access-page="[^"]+" hidden/g)?.length).toBeGreaterThan(40);
    // 既有子頁標題仍在（例如備份、稽核、解碼），只是被分配到對應頁面。
    for (const key of ['access.auditTitle', 'backup.title', 'access.decodeTitle', 'readerParams.title']) {
      expect(indexSource).toContain(`data-i18n="${key}"`);
    }
  });

  it('wires navigation switching and ships both locales for the new keys', () => {
    expect(appSource).toContain('function showAccessPage(pageId');
    expect(appSource).toContain('function bindAccessNav()');
    expect(appSource).toContain('bindAccessNav();');
    expect(appSource).toContain("nav.addEventListener('click'");
    expect(appSource).toContain("block.hidden = block.dataset.accessPage !== target;");
    expect(appSource).toContain("btn.classList.toggle('active', active);");
    for (const key of [
      'access.navLabel',
      'access.groupOverviewPeople',
      'access.groupReadersRules',
      'access.groupEventsMaintenance',
      'access.cardsTitle',
      'access.peopleAdvanced',
      'access.readerNav',
      'access.timeNav',
      'access.rulesNav',
      'access.autoAlarmNav',
      'access.reportsNav',
      'access.toolsNav',
    ]) {
      expect(i18nSource.split(`'${key}':`).length - 1, key).toBe(2);
    }
  });

  it('persists access page in URL hash and applies deep links on reload or hash change', () => {
    expect(appSource).toContain('function accessHashState()');
    expect(appSource).toContain('function accessPageFromHash()');
    expect(appSource).toContain("window.history.replaceState(null, '', hash)");
    expect(appSource).toContain("window.history.pushState(null, '', hash)");
    expect(appSource).toContain("window.addEventListener('hashchange'");
    expect(appSource).toContain("window.addEventListener('popstate'");
    expect(appSource).toContain("showAccessPage(accessPageFromHash() ?? 'overview');");
    expect(appSource).toContain('function applyAccessHash()');
    expect(appSource).toContain("showTab('access');");
    expect(appSource).toContain('showAccessPage(state.page, { updateHash: false });');
    expect(appSource).toContain('applyAccessHash();');
  });
});
