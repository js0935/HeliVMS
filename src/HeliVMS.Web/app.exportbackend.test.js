import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { configCard } from './lib.js';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const libSource = readFileSync(join(root, 'lib.js'), 'utf8');

describe('export preferences shared with backend config keys (§316)', () => {
  it('normalizes the two export flags from /api/config with defaults on', () => {
    expect(libSource).toContain('exportCommentHeader: Boolean(r.exportCommentHeader ?? r.ExportCommentHeader ?? true),');
    expect(libSource).toContain('exportFilenameTimestamp: Boolean(r.exportFilenameTimestamp ?? r.ExportFilenameTimestamp ?? true),');
    expect(configCard({}).exportCommentHeader).toBe(true);
    expect(configCard({}).exportFilenameTimestamp).toBe(true);
    expect(configCard({ ExportCommentHeader: false, ExportFilenameTimestamp: false })).toMatchObject({
      exportCommentHeader: false,
      exportFilenameTimestamp: false,
    });
    expect(configCard({ exportCommentHeader: false })).toMatchObject({
      exportCommentHeader: false,
      exportFilenameTimestamp: true,
    });
  });

  it('loads the backend flags into the checkboxes and localStorage', () => {
    expect(appSource).toContain('applyExportPreferences(!!card.exportCommentHeader, !!card.exportFilenameTimestamp);');
    expect(appSource).toContain('function applyExportPreferences(commentEnabled, stampEnabled)');
    expect(appSource).toContain("window.localStorage.setItem(EXPORT_COMMENT_KEY, commentEnabled ? '1' : '0');");
    expect(appSource).toContain("window.localStorage.setItem(EXPORT_STAMP_KEY, stampEnabled ? '1' : '0');");
    expect(appSource).toMatch(/function applyExportPreferences\(commentEnabled, stampEnabled\) \{[\s\S]*?renderExportCommentState\(\);\s*renderExportStampState\(\);/);
  });

  it('persists both toggles to /api/config when changed or saved', () => {
    expect(appSource).toContain('function persistExportPreferences()');
    expect(appSource).toContain("apiRaw('/api/config', {");
    expect(appSource).toContain('exportCommentHeader: exportCommentEnabled(),');
    expect(appSource).toContain('exportFilenameTimestamp: exportStampEnabled(),');
    expect(appSource).toMatch(/function setExportComment\(enabled\) \{[\s\S]*?fire\(persistExportPreferences\(\)\);\s*\}/);
    expect(appSource).toMatch(/function setExportStamp\(enabled\) \{[\s\S]*?fire\(persistExportPreferences\(\)\);\s*\}/);
    expect(appSource).toContain("exportCommentHeader: $('settings-export-comment').checked,");
    expect(appSource).toContain("exportFilenameTimestamp: $('settings-export-stamp').checked,");
  });
});
