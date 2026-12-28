import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('visitor card door permissions (§283)', () => {
  it('adds the allowed-doors multi select and sends doorIds on issue', () => {
    expect(indexSource).toContain('id="visitor-doors"');
    expect(indexSource).toContain('multiple size="3"');
    expect(appSource).toContain('async function loadAccessVisitorDoors()');
    expect(appSource).toContain("apiRaw('/api/access/doors')");
    expect(appSource).toContain('await loadAccessVisitorDoors();');
    expect(appSource).toContain("doorIds: Array.from($('visitor-doors').selectedOptions).map((o) => Number(o.value)),");
    expect(appSource).toContain("option.value = String(door.id);");
  });

  it('ships both locales for the doors label', () => {
    expect(i18nSource.split("'visitor.doors':").length - 1).toBe(2);
  });
});
