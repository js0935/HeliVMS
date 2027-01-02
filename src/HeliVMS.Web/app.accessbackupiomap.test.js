import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

function bodyOf(name) {
  const m = appSource.match(new RegExp(`(?:async )?function ${name}\\([^)]*\\) \\{[\\s\\S]*?\\n\\}`));
  return m ? m[0] : '';
}

describe('設定備份與維護頁接門禁 IO 與地圖新表（第459節）', () => {
  it('設定備份頁可建立快照並顯示匯入與略過筆數', () => {
    expect(indexSource).toContain('id="access-backup-export"');
    expect(indexSource).toContain('id="access-backup-snapshot"');
    expect(indexSource).toContain('data-i18n="backup.snapshot"');
    for (const mode of ['overwrite', 'skip', 'addonly']) {
      expect(indexSource).toContain(`<option value="${mode}"`);
    }
    expect(appSource).toContain('async function createAccessBackupSnapshot()');
    const snapshotBody = bodyOf('createAccessBackupSnapshot');
    expect(snapshotBody).not.toBe('');
    expect(snapshotBody).toContain("apiRaw('/api/access/config-backup/auto/run', { method: 'POST' })");
    expect(snapshotBody).toContain('await loadAccessBackupSnapshots();');
    expect(snapshotBody).toContain("t('backup.snapshotCreated'");
    expect(appSource).toContain("$('access-backup-snapshot').addEventListener('click', () => fire(createAccessBackupSnapshot()));");
    expect(appSource).toContain("t('backup.snapshotCreated'");
    expect(appSource).toContain("t('backup.snapshotFailed'");
    expect(appSource).toContain("imported: report.importedRows ?? 0, skipped: report.skippedRows ?? 0");
  });

  it('差異報表以新表名稱顯示門禁 IO 與地圖新表變更', () => {
    expect(appSource).toContain('const ACCESS_DIFF_TABLE_LABELS = {');
    expect(appSource).toContain("access_door_io_links: 'diff.tableDoorIoLinks',");
    expect(appSource).toContain("access_io_triggers: 'diff.tableIoTriggers',");
    expect(appSource).toContain("map_links: 'diff.tableMapLinks',");
    expect(appSource).toContain("map_zones: 'diff.tableMapZones',");
    expect(appSource).toContain('const labelKey = ACCESS_DIFF_TABLE_LABELS[table.table];');
    expect(appSource).toContain('const label = labelKey ? t(labelKey) : table.table;');
    expect(appSource).toContain('line.textContent = `${label}: +');
  });

  it('設定備份與差異的新表鍵雙語齊備且說明含新表', () => {
    for (const key of [
      'backup.snapshot',
      'backup.snapshotCreated',
      'backup.snapshotFailed',
      'diff.tableDoorIoLinks',
      'diff.tableIoTriggers',
      'diff.tableMapLinks',
      'diff.tableMapZones',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
    expect(i18nSource).toContain("'diff.tableMapZones': '地圖分區（map_zones）',");
    expect(i18nSource).toContain("'diff.tableMapZones': 'Map zones (map_zones)',");
    expect(i18nSource).toContain('讀卡機參數，以及門禁 IO 角色、刷卡觸發器、地圖關聯線、地圖分區');
    expect(i18nSource).toContain('reader parameters, door IO links, IO triggers, map links and map zones');
  });
});
