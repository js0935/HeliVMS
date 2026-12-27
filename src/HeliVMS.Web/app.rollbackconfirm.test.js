import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('rollback diff confirmation and snapshot keep days (§272)', () => {
  it('previews the diff before rollback and requires a confirm click', () => {
    expect(indexSource).toContain('id="access-backup-rollback-confirm"');
    expect(indexSource).toContain('id="access-auto-backup-keepdays"');
    expect(appSource).toContain("if (btn) fire(previewAccessConfigBackupRollback(btn.dataset.backupRollback));");
    expect(appSource).toContain('async function previewAccessConfigBackupRollback(name)');
    expect(appSource).toContain("new URLSearchParams({ from: 'current', to: name })");
    expect(appSource).toContain('button.dataset.backupRollbackConfirm = name;');
    expect(appSource).toContain("$('access-backup-rollback-confirm').addEventListener('click'");
    expect(appSource).toContain("btn.dataset.backupRollbackConfirm");
    expect(appSource).toContain("$('access-backup-rollback-confirm').textContent = '';");
    expect(appSource).toContain("$('access-auto-backup-keepdays').value = String(s.keepDays ?? 0);");
    expect(appSource).toContain("keepDays: Number($('access-auto-backup-keepdays').value),");
  });

  it('ships both locales for the rollback confirm and keep days keys', () => {
    for (const key of [
      'backup.rollbackPreview',
      'backup.rollbackConfirm',
      'backup.rollbackNoDiff',
      'backup.rollbackPreviewFailed',
      'autoBackup.keepDays',
    ]) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
