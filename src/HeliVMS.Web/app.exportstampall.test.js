import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');

describe('export preferences applied to remaining exports and kept in localStorage (§315)', () => {
  it('inserts the timestamp before the extension for server-provided file names', () => {
    expect(appSource).toContain('function stampedFileName(name)');
    expect(appSource).toMatch(/function stampedFileName\(name\) \{\s*if \(!exportStampEnabled\(\)\) \{\s*return name;\s*\}/);
    expect(appSource).toContain("const dot = name.lastIndexOf('.');");
    expect(appSource).toContain("const base = dot > 0 ? name.slice(0, dot) : name;");
    expect(appSource).toContain("const ext = dot > 0 ? name.slice(dot) : '';");
    expect(appSource).toContain('return `${base}-${exportTimestamp()}${ext}`;');
  });

  it('applies the stamp toggle to the daily report files and the config backup', () => {
    expect(appSource).toContain('link.download = stampedFileName(file.fileName);');
    expect(appSource).toContain("link.download = stampedFileName('access-config-backup.json');");
    // JSON 備份內容不套 CSV 首行註解（仍是純 JSON Blob）
    expect(appSource).toMatch(/const blob = new Blob\(\[text\], \{ type: 'application\/json;charset=utf-8' \}\);/);
    expect(appSource).not.toContain("withCsvComment(file.fileName)");
  });

  it('keeps both export toggles in localStorage only and exposes them in the settings export block', () => {
    expect(appSource).toContain("const EXPORT_COMMENT_KEY = 'helivms.export.comment';");
    expect(appSource).toContain("const EXPORT_STAMP_KEY = 'helivms.export.timestamp';");
    // 沒有任何後端設定鍵：兩個 setter 都不打 API
    expect(appSource).toMatch(/function setExportComment\(enabled\) \{[\s\S]*?\n\}/);
    const commentBody = appSource.match(/function setExportComment\(enabled\) \{[\s\S]*?\n\}/)[0];
    const stampBody = appSource.match(/function setExportStamp\(enabled\) \{[\s\S]*?\n\}/)[0];
    expect(commentBody).not.toContain('apiRaw');
    expect(stampBody).not.toContain('apiRaw');
    expect(commentBody).toContain('window.localStorage.setItem(EXPORT_COMMENT_KEY');
    expect(stampBody).toContain('window.localStorage.setItem(EXPORT_STAMP_KEY');
    expect(indexSource).toContain('id="settings-export-comment"');
    expect(indexSource).toContain('id="settings-export-stamp"');
    expect(indexSource).toContain('id="settings-export-comment-state"');
    expect(indexSource).toContain('id="settings-export-stamp-state"');
  });
});
