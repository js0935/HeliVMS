import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('evaluate with floor permission (§275)', () => {
  it('adds the floor select to the evaluate form and sends relayId', () => {
    expect(indexSource).toContain('id="access-eval-floor"');
    expect(appSource).toContain('function renderAccessEvalFloorOptions()');
    expect(appSource).toContain("const select = $('access-eval-floor');");
    expect(appSource).toContain("none.textContent = t('access.evalFloorNone');");
    expect(appSource).toContain('renderAccessEvalFloorOptions();');
    expect(appSource).toContain("const floorValue = $('access-eval-floor')?.value ?? '';");
    expect(appSource).toContain('const relayId = floorValue ? Number(floorValue) : null;');
    expect(appSource).toContain('body: JSON.stringify({ doorId, cardNo: cardNo || null, direction: direction || null, record, relayId })');
  });

  it('ships both locales for the evaluate floor keys', () => {
    for (const key of ['access.evalFloor', 'access.evalFloorNone']) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
