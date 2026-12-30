import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access events comment memory and shared limit tooltip (§373)', () => {
  it('remembers the export comment checkbox through the shared export preference', () => {
    expect(appSource).toContain("const EXPORT_COMMENT_KEY = 'helivms.export.comment';");
    expect(appSource).toContain("for (const id of ['access-events-comment', 'events-comment', 'settings-export-comment']) {");
    expect(appSource).toContain('box.checked = exportCommentEnabled();');
    expect(appSource).toContain("box.addEventListener('change', () => setExportComment(box.checked));");
    expect(indexSource).toContain('id="access-events-comment"');
    expect(indexSource).toContain('data-i18n-attr="title:access.eventsCommentHint"');
  });

  it('shares the limit tooltip with the inquiry and audit limit inputs', () => {
    expect(indexSource).toContain('data-i18n-attr="aria-label:inquiry.limit,title:access.eventsLimitHint"');
    expect(indexSource).toContain('data-i18n-attr="aria-label:audit.limit,title:access.eventsLimitHint"');
    expect(indexSource).toContain('data-i18n-attr="aria-label:access.eventsLimit,title:access.eventsLimitHint"');
  });

  it('ships zh-TW and en keys for the comment tooltip', () => {
    const matches = i18nSource.split("'access.eventsCommentHint':").length - 1;
    expect(matches).toBe(2);
    const limit = i18nSource.split("'access.eventsLimitHint':").length - 1;
    expect(limit).toBe(2);
  });
});
