import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('snapshot management panel (§273)', () => {
  it('lists snapshot metadata with delete and shows usage against the limit', () => {
    expect(indexSource).toContain('id="access-backup-usage"');
    expect(appSource).toContain('function formatSnapshotBytes(bytes)');
    expect(appSource).toContain('async function loadAccessBackupUsage()');
    expect(appSource).toContain("apiRaw('/api/access/config-backup/snapshots/usage')");
    expect(appSource).toContain('async function deleteAccessConfigBackupSnapshot(name)');
    expect(appSource).toContain('`/api/access/config-backup/snapshots/${encodeURIComponent(name)}`');
    expect(appSource).toContain("method: 'DELETE',");
    expect(appSource).toContain('window.confirm(t(\'backup.deleteConfirm\'');
    expect(appSource).toContain("del.dataset.backupDelete");
    expect(appSource).toContain("remove.dataset.backupDelete = snapshot.name;");
    expect(appSource).toContain("rows: snapshot.rowCount ?? 0,");
    expect(appSource).toContain('await loadAccessBackupUsage();');
  });

  it('ships both locales for the snapshot management keys', () => {
    for (const key of [
      'backup.usage',
      'backup.usageOver',
      'backup.snapshotMeta',
      'backup.delete',
      'backup.deleteConfirm',
      'backup.deleted',
      'backup.deleteFailed',
    ]) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
