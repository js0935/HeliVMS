import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('system health diagnostics (禮347): /api/health Web panel', () => {
  it('adds the health check block to the maintenance page', () => {
    for (const id of [
      'access-health-refresh', 'access-health-msg', 'access-health-summary', 'access-health-errors',
    ]) {
      expect(indexSource).toContain(`id="${id}"`);
    }
    expect(indexSource).toMatch(/data-access-page="maintenance"/);
    expect(appSource).toContain("$('access-health-refresh').addEventListener('click'");
    expect(appSource).toContain("else if (target === 'maintenance')");
    expect(appSource).toContain('fire(loadAccessHealth());');
  });

  it('wires GET /api/health and renders summary plus recent errors', () => {
    expect(appSource).toContain("apiRaw('/api/health')");
    expect(appSource).toContain('async function loadAccessHealth()');
    expect(appSource).toContain("t('access.healthSummary', {");
    expect(appSource).toContain("$('access-health-summary').textContent");
    expect(appSource).toContain("$('access-health-errors').querySelector('tbody').innerHTML");
    expect(appSource).toContain("t('access.healthCheckedAt'");
    expect(appSource).toContain("t('access.healthErrorsEmpty')");
    expect(appSource).toContain("t('access.healthFailed')");
  });

  it('ships zh-TW and en keys for the health labels', () => {
    const keys = [
      'access.healthTitle',
      'access.healthRefresh',
      'access.healthSummary',
      'access.healthCheckedAt',
      'access.healthColTime',
      'access.healthColEvent',
      'access.healthColPriority',
      'access.healthColDetail',
      'access.healthErrorsEmpty',
      'access.healthFailed',
    ];
    for (const key of keys) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
