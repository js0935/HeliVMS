import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('automatic access config backup schedule (§269)', () => {
  it('adds the auto backup form and wiring', () => {
    expect(indexSource).toContain('id="access-auto-backup-form"');
    expect(indexSource).toContain('id="access-auto-backup-enabled"');
    expect(indexSource).toContain('id="access-auto-backup-interval"');
    expect(indexSource).toContain('id="access-auto-backup-daily"');
    expect(indexSource).toContain('id="access-auto-backup-keep"');
    expect(indexSource).toContain('id="access-auto-backup-run"');
    expect(indexSource).toContain('id="access-auto-backup-msg"');
    expect(appSource).toContain("$('access-auto-backup-form').addEventListener('submit', saveAccessAutoBackup)");
    expect(appSource).toContain("$('access-auto-backup-run').addEventListener('click', () => fire(runAccessAutoBackup()))");
    expect(appSource).toContain('async function loadAccessAutoBackup()');
    expect(appSource).toContain('async function saveAccessAutoBackup(event)');
    expect(appSource).toContain('async function runAccessAutoBackup()');
    expect(appSource).toContain("apiRaw('/api/access/config-backup/auto')");
    expect(appSource).toContain("apiRaw('/api/access/config-backup/auto', {");
    expect(appSource).toContain("method: 'PUT',");
    expect(appSource).toContain("apiRaw('/api/access/config-backup/auto/run', { method: 'POST' })");
    expect(appSource).toContain('fire(loadAccessAutoBackup())');
  });

  it('ships both locales for the auto backup keys', () => {
    for (const key of [
      'autoBackup.title',
      'autoBackup.hint',
      'autoBackup.enabled',
      'autoBackup.interval',
      'autoBackup.dailyTime',
      'autoBackup.keep',
      'autoBackup.save',
      'autoBackup.runNow',
      'autoBackup.saved',
      'autoBackup.ran',
      'autoBackup.lastRun',
      'autoBackup.never',
      'autoBackup.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
