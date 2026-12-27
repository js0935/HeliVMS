import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('offsite replication panel (§213)', () => {
  it('adds a replication sub-tab with a read-only table', () => {
    expect(indexSource).toMatch(/id="subtabbtn-replication"[^>]*data-subtab="replication"[^>]*aria-controls="subpanel-replication"/);
    expect(indexSource).toMatch(/id="subpanel-replication"[^>]*data-subpanel="replication"/);
    expect(indexSource).toMatch(/id="replication-refresh"/);
    expect(indexSource).toMatch(/id="replication-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="replication"/);
    expect(indexSource).toMatch(/data-i18n="replication.source"/);
    expect(indexSource).toMatch(/data-i18n="replication.dest"/);
    expect(indexSource).toMatch(/data-i18n="replication.due"/);
    expect(indexSource).toMatch(/data-i18n="replication.failures"/);
  });

  it('loads replication status through the existing endpoint', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshReplication\(\)\);/);
    expect(appSource).toContain('async function refreshReplication()');
    expect(appSource).toContain("apiRaw('/api/replication')");
    expect(appSource).toContain("$('replication-refresh').addEventListener('click'");
    expect(appSource).toContain("t('replication.dueYes')");
    expect(appSource).toContain("t('replication.dueNo')");
    expect(appSource).toContain("t('replication.loaded'");
    expect(appSource).toContain("t('replication.empty')");
    expect(appSource).toContain("t('replication.failed'");
    // 列渲染全走 esc()。
    expect(appSource).toContain('<td class="wrap">${esc(j.sourcePath)}</td>');
    expect(appSource).toContain('<td class="wrap">${esc(j.lastError || \'—\')}</td>');
  });

  it('ships both locales for the replication keys', () => {
    for (const key of [
      'nav.replication',
      'replication.title',
      'replication.source',
      'replication.dest',
      'replication.interval',
      'replication.enabled',
      'replication.due',
      'replication.dueYes',
      'replication.dueNo',
      'replication.lastRun',
      'replication.result',
      'replication.failures',
      'replication.error',
      'replication.loaded',
      'replication.empty',
      'replication.failed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
