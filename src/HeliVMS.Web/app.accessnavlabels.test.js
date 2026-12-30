import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access nav labels (§361): Chinese only, no English parentheticals', () => {
  const navKeys = ['access.employeesNav', 'access.switchCardNav', 'access.elevatorNav', 'access.backupNav'];

  it('uses dedicated nav keys instead of the Pongee/JSON headings', () => {
    expect(indexSource).toContain('data-access-target="employees" aria-pressed="false" data-i18n="access.employeesNav"');
    expect(indexSource).toContain('data-access-target="switchcard" aria-pressed="false" data-i18n="access.switchCardNav"');
    expect(indexSource).toContain('data-access-target="elevator" aria-pressed="false" data-i18n="access.elevatorNav"');
    expect(indexSource).toContain('data-access-target="maintenance" aria-pressed="false" data-i18n="access.backupNav"');
    for (const key of navKeys) {
      expect(i18nSource.split(`'${key}':`).length - 1, key).toBe(2);
    }
  });

  it('keeps the zh-TW nav labels free of ASCII letters', () => {
    for (const key of navKeys) {
      const m = i18nSource.match(new RegExp(`'${key}': '([^']*)'`));
      expect(m, key).not.toBeNull();
      expect(m[1], key).not.toMatch(/[A-Za-z]/);
    }
  });
});
