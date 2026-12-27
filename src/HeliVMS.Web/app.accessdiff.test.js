import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access config snapshot diff (§270)', () => {
  it('adds the diff form and wiring', () => {
    expect(indexSource).toContain('id="access-diff-form"');
    expect(indexSource).toContain('id="access-diff-from"');
    expect(indexSource).toContain('id="access-diff-to"');
    expect(indexSource).toContain('id="access-diff-msg"');
    expect(indexSource).toContain('id="access-diff-result"');
    expect(appSource).toContain("$('access-diff-form').addEventListener('submit', runAccessConfigDiff)");
    expect(appSource).toContain('function fillAccessDiffSelects(snapshots)');
    expect(appSource).toContain('async function runAccessConfigDiff(event)');
    expect(appSource).toContain('`/api/access/config-backup/diff?${params.toString()}`');
    expect(appSource).toContain("params.set('from', from)");
    expect(appSource).toContain("params.set('to', to)");
    expect(appSource).toContain('fillAccessDiffSelects(Array.isArray(list) ? list : [])');
  });

  it('ships both locales for the diff keys', () => {
    for (const key of [
      'diff.title',
      'diff.hint',
      'diff.from',
      'diff.to',
      'diff.current',
      'diff.run',
      'diff.noChanges',
      'diff.summary',
      'diff.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
