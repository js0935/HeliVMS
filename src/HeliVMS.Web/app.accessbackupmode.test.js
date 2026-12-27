import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('backup conflict mode and snapshots (§268)', () => {
  it('adds the conflict mode select and snapshot rollback area', () => {
    expect(indexSource).toContain('id="access-backup-mode"');
    expect(indexSource).toContain('id="access-backup-snapshots"');
    for (const mode of ['overwrite', 'skip', 'addonly']) {
      expect(indexSource).toContain(`<option value="${mode}"`);
    }
    expect(appSource).toContain("const mode = $('access-backup-mode').value;");
    expect(appSource).toContain('body: JSON.stringify({ json, dryRun, mode })');
    expect(appSource).toContain('async function loadAccessBackupSnapshots()');
    expect(appSource).toContain('async function rollbackAccessConfigBackup(name)');
    expect(appSource).toContain("apiRaw('/api/access/config-backup/snapshots')");
    expect(appSource).toContain("apiRaw('/api/access/config-backup/rollback'");
    expect(appSource).toContain("$('access-backup-snapshots').addEventListener('click'");
    expect(appSource).toContain('data-backup-rollback');
  });

  it('ships both locales for the conflict mode and snapshot keys', () => {
    for (const key of [
      'backup.mode',
      'backup.modeOverwrite',
      'backup.modeSkip',
      'backup.modeAddOnly',
      'backup.snapshots',
      'backup.snapshotNone',
      'backup.rollback',
      'backup.rolledBack',
      'backup.rollbackFailed',
    ]) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
