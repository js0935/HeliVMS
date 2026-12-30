import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const app = readFileSync(join(root, 'app.js'), 'utf8');
const css = readFileSync(join(root, 'styles.css'), 'utf8');

describe('access page header i18n and single-block full width (§398)', () => {
  it('resolves the group title through t() using the nav group i18n key', () => {
    expect(app).toContain("const groupTitle = navBtn?.closest('.access-nav-group')?.querySelector('.access-nav-title');");
    expect(app).toContain("const groupKey = groupTitle?.dataset.i18n;");
    expect(app).toContain("heading.textContent = groupKey ? t(groupKey) : (groupTitle?.textContent ?? '');");
  });

  it('repaints the header when the locale changes', () => {
    const applyLocaleStart = app.indexOf('async function applyLocale(');
    expect(applyLocaleStart).toBeGreaterThan(0);
    const applyLocaleBody = app.slice(applyLocaleStart, applyLocaleStart + 1200);
    expect(applyLocaleBody).toContain('applyDom(document);');
    expect(applyLocaleBody).toContain('syncAccessPageHeader(currentAccessPageId);');
  });

  it('marks the grid as single when only one block is visible for the page', () => {
    expect(app).toContain("const visible = blocks.filter((block) => !block.hidden && block.dataset.accessPage === pageId);");
    expect(app).toContain("grid.classList.toggle('is-single', visible.length === 1);");
  });

  it('spans the single visible block across the whole grid row', () => {
    const normalized = css.replace(/\r\n/g, '\n');
    expect(normalized).toContain(
      '#panel-access .access-page-grid.is-single > .access-block:not([hidden]) {\n  grid-column: 1 / -1;\n}'
    );
  });
});
