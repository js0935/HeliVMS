import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');

function accessPanelHtml() {
  const start = indexSource.indexOf('id="panel-access"');
  const end = indexSource.indexOf('id="panel-', start + 20);
  return indexSource.slice(start, end);
}

function accessSelects() {
  return [...accessPanelHtml().matchAll(/<select\b[^>]*id="([^"]+)"[^>]*>([\s\S]*?)<\/select>/g)].map((m) => ({
    id: m[1],
    body: m[2],
    raw: m[0],
  }));
}

describe('access dropdown default selection (§423)', () => {
  it('marks an explicit default option on every static access select', () => {
    const selects = accessSelects();
    expect(selects.length).toBeGreaterThanOrEqual(85);
    const staticSelects = selects.filter((s) => /<option\b/.test(s.body));
    expect(staticSelects.length).toBeGreaterThanOrEqual(30);
    for (const select of staticSelects) {
      expect(select.raw, `${select.id} 缺少 selected 預設選項`).toContain('selected');
    }
  });

  it('keeps the intended default values on key access selects', () => {
    const html = accessPanelHtml();
    expect(html).toMatch(/<option value="tcp"[^>]*selected>/);
    expect(html).toMatch(/<option value="rs232"[^>]*selected>/);
    expect(html).toMatch(/<option value="3750"[^>]*selected>/);
    expect(html).toMatch(/<option value="card_only"[^>]*selected>/);
    expect(html).toMatch(/<option value="day"[^>]*selected>/);
    expect(html).toMatch(/<option value="clock"[^>]*selected>/);
    expect(html).toMatch(/<option value=""[^>]*selected>/);
  });

  it('selects the first real option when a dynamic access select has no current value', () => {
    expect(appSource).toContain('function ensureAccessSelectDefaults()');
    expect(appSource).toContain("document.querySelectorAll('#panel-access select')");
    expect(appSource).toContain('if (select.options.length > 0 && select.selectedIndex < 0)');
    const fillStart = appSource.indexOf('function fillAccessSelect(');
    const fillEnd = appSource.indexOf('\n}', fillStart);
    const fillBody = appSource.slice(fillStart, fillEnd + 2);
    expect(fillBody).toContain('select.selectedIndex = 0;');
    expect(fillBody).toContain("select.options[0].value !== ''");
    expect(appSource.split('ensureAccessSelectDefaults();').length - 1).toBeGreaterThanOrEqual(1);
  });
});
