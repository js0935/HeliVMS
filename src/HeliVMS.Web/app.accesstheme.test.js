import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const css = readFileSync(join(root, 'styles.css'), 'utf8');
const appXaml = readFileSync(join(root, '..', 'HeliVMS.App', 'App.xaml'), 'utf8');

describe('access panel visual redesign matches desktop brand tokens (§396)', () => {
  it('declares the access palette on #panel-access', () => {
    const block = css.slice(css.indexOf('§396 門禁視覺重設計'));
    for (const line of [
      '--access-bg: #0B1B2E;',
      '--access-panel: #12233C;',
      '--access-accent: #2660AA;',
      '--access-text: #EBF3FF;',
      '--access-dim: #8296B4;',
      '--access-border: #1E3350;',
      '--access-selection: #1C3554;',
    ]) {
      expect(block).toContain(line);
    }
  });

  it('uses the same brand hex values as the desktop App.xaml tokens', () => {
    for (const hex of ['#0B1B2E', '#12233C', '#2660AA', '#EBF3FF', '#8296B4']) {
      expect(appXaml).toContain(`Color="${hex}"`);
      expect(css.slice(css.indexOf('§396 門禁視覺重設計'))).toContain(hex);
    }
  });

  it('styles nav buttons, collapsed titles and focus rings', () => {
    expect(css).toContain('#panel-access .access-nav-btn.active,\n#panel-access .access-nav-btn[aria-pressed="true"] {');
    expect(css).toContain('#panel-access .access-nav-btn[hidden] {');
    expect(css).toContain('#panel-access .access-nav-title[aria-expanded="false"]::after {');
    expect(css).toContain('#panel-access .access-nav-title[aria-expanded="true"]::after {');
    expect(css).toContain('outline: 2px solid #4D9FFF;');
    expect(css).toContain('outline-offset: 2px;');
  });

  it('styles cards, tables, hover rows and inputs inside the access panel', () => {
    expect(css).toContain('#panel-access .access-block {');
    expect(css).toContain('#panel-access .access-deeplink {');
    expect(css).toContain('#panel-access thead th {');
    expect(css).toContain('#panel-access tbody tr:hover {');
    expect(css).toContain('background: var(--access-selection);');
    expect(css).toContain('#panel-access input::placeholder {');
    expect(css).toContain('#panel-access .btn-quiet {');
    expect(css).toContain('#panel-access .danger,');
  });
});
