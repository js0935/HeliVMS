import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');

describe('access nav roving tabindex and arrow keys (§389)', () => {
  it('keeps only the active page button in the tab order', () => {
    expect(appSource).toContain('function syncAccessNavTabStops()');
    expect(appSource).toContain("btn.setAttribute('tabindex', btn === active ? '0' : '-1')");
    expect(appSource).toContain("visible.find((btn) => btn.classList.contains('active')) ?? visible[0]");
    expect(appSource).toContain('syncAccessNavTabStops();');
    expect(appSource).toMatch(/showAccessPage\(btn\.dataset\.accessTarget, \{ push: true \}\);\s*\}\);\s*nav\.addEventListener\('keydown', onAccessNavKeyDown\);/);
  });

  it('moves focus with ArrowUp/ArrowDown/Home/End while keeping aria state', () => {
    expect(appSource).toContain('function onAccessNavKeyDown(event)');
    expect(appSource).toContain("if (!['ArrowUp', 'ArrowDown', 'Home', 'End', 'ArrowLeft', 'ArrowRight'].includes(event.key)) {");
    expect(appSource).toContain('next = (current - 1 + buttons.length) % buttons.length;');
    expect(appSource).toContain('next = (current + 1) % buttons.length;');
    expect(appSource).toContain('next = buttons.length - 1;');
    expect(appSource).toContain('buttons[next].focus();');
    expect(appSource).toContain("nav.addEventListener('keydown', onAccessNavKeyDown);");
    expect(appSource).toContain("btn.setAttribute('aria-pressed', active ? 'true' : 'false');");
    expect(appSource).toContain("btn.setAttribute('aria-current', 'page');");
  });
});
