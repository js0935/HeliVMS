import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('maintenance panel (§202)', () => {
  it('adds a maintenance sub-tab with retention purge and backup controls', () => {
    expect(indexSource).toMatch(/id="subtabbtn-maintenance"[^>]*data-subtab="maintenance"[^>]*aria-controls="subpanel-maintenance"/);
    expect(indexSource).toMatch(/id="subpanel-maintenance"[^>]*data-subpanel="maintenance"/);
    expect(indexSource).toMatch(/id="retention-run"/);
    expect(indexSource).toMatch(/id="retention-run-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="retention-run-result"/);
    expect(indexSource).toMatch(/id="backup-form"/);
    expect(indexSource).toMatch(/id="backup-source"/);
    expect(indexSource).toMatch(/id="backup-target"/);
    expect(indexSource).toMatch(/id="backup-runs-refresh"/);
    expect(indexSource).toMatch(/id="backup-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="backup-runs"/);
  });

  it('runs retention purge and backup through the existing endpoints', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshBackupRuns\(\)\);/);
    expect(appSource).toContain('async function runRetentionPurge()');
    expect(appSource).toContain("apiRaw('/api/retention/run', { method: 'POST' })");
    expect(appSource).toContain("t('maintenance.retentionResult'");
    expect(appSource).toContain("t('maintenance.retentionFailed'");
    expect(appSource).toContain('async function refreshBackupRuns()');
    expect(appSource).toContain("apiRaw('/api/backup/runs')");
    expect(appSource).toContain('async function runBackup(event)');
    expect(appSource).toContain("apiRaw('/api/backup/run', {");
    expect(appSource).toContain('body: JSON.stringify({ sourceRoot, targetRoot })');
    expect(appSource).toContain("msg.textContent = t('maintenance.backupNeedRoots')");
    expect(appSource).toContain("t('maintenance.backupDone'");
    expect(appSource).toContain("$('retention-run').addEventListener('click'");
    expect(appSource).toContain("$('backup-form').addEventListener('submit', runBackup)");
    // 備份紀錄列渲染全走 esc()。
    expect(appSource).toContain('<td>${esc(r.sourceRoot)}</td>');
    expect(appSource).toContain('<td>${esc(r.targetRoot)}</td>');
  });

  it('ships both locales for the maintenance keys', () => {
    for (const key of [
      'nav.maintenance',
      'maintenance.title',
      'maintenance.retentionTitle',
      'maintenance.runRetention',
      'maintenance.working',
      'maintenance.retentionDone',
      'maintenance.retentionFailed',
      'maintenance.retentionResult',
      'maintenance.backupTitle',
      'maintenance.sourceRoot',
      'maintenance.targetRoot',
      'maintenance.runBackup',
      'maintenance.backupDone',
      'maintenance.backupNeedRoots',
      'maintenance.backupFailed',
      'maintenance.runsLoaded',
      'maintenance.runsEmpty',
      'maintenance.time',
      'maintenance.copied',
      'maintenance.failed',
      'maintenance.detail',
      'maintenance.yes',
      'maintenance.no',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
