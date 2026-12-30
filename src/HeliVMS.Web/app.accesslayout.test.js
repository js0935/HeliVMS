import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const html = readFileSync(join(root, 'index.html'), 'utf8');
const app = readFileSync(join(root, 'app.js'), 'utf8');
const css = readFileSync(join(root, 'styles.css'), 'utf8');

describe('access page structure: shared header toolbar and card grid (§397)', () => {
  it('adds a shared page header and a card grid around all access blocks', () => {
    expect(html).toContain('<header class="access-page-header" id="access-page-header">');
    expect(html).toContain('<h2 class="access-page-heading" id="access-page-heading"></h2>');
    expect(html).toContain('<span class="access-page-meta" id="access-page-meta" aria-live="polite"></span>');
    expect(html).toContain('<div class="access-page-grid" id="access-page-grid">');
    expect(html.split('class="access-block"').length - 1).toBe(65);
    const headerAt = html.indexOf('id="access-page-header"');
    const gridAt = html.indexOf('id="access-page-grid"');
    const firstBlockAt = html.indexOf('class="access-block"');
    expect(headerAt).toBeGreaterThan(0);
    expect(gridAt).toBeGreaterThan(headerAt);
    expect(firstBlockAt).toBeGreaterThan(gridAt);
  });

  it('updates the shared header from the active page group and index', () => {
    expect(app).toContain('function syncAccessPageHeader(pageId)');
    expect(app).toContain('syncAccessPageHeader(target);');
    expect(app).toContain("const navBtn = panel.querySelector(`#access-nav [data-access-target=\"${pageId}\"]`);");
    expect(app).toContain("meta.textContent = `${index >= 0 ? index + 1 : 1} / ${order.length}`;");
    expect(app).toContain("const order = [...new Set(blocks.map((block) => block.dataset.accessPage))];");
  });

  it('styles the header toolbar, sticky bar and responsive card grid', () => {
    expect(css).toContain('#panel-access .access-page-header {');
    expect(css).toContain('position: sticky;');
    expect(css).toContain('border-left: 3px solid var(--access-accent);');
    expect(css).toContain('#panel-access .access-page-grid {');
    expect(css).toContain('grid-template-columns: repeat(auto-fit, minmax(420px, 1fr));');
    expect(css).toContain('@media (max-width: 900px) {');
  });

  it('turns block headings and row forms into a section header and toolbar', () => {
    expect(css).toContain('#panel-access .access-block > h2 {');
    expect(css).toContain('border-bottom: 1px solid var(--access-border);');
    expect(css).toContain('#panel-access .access-block > .row-form {');
    expect(css).toContain('#panel-access .access-block > table {');
    expect(css).toContain('#panel-access .access-page-meta {');
  });
});
