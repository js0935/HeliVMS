import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');

describe('access nav collapsible groups and cross-group arrow keys (§390)', () => {
  it('marks the three group titles as expandable buttons', () => {
    for (const key of ['overview-people', 'readers-rules', 'events-maintenance']) {
      expect(indexSource).toContain(`role="button" tabindex="0" aria-expanded="true" data-nav-group="${key}"`);
    }
    expect(indexSource.split('data-nav-group=').length - 1).toBe(3);
  });

  it('persists collapsed groups in localStorage and keeps aria-expanded in sync', () => {
    expect(appSource).toContain("const ACCESS_NAV_COLLAPSED_KEY = 'helivms.accessNavCollapsed';");
    expect(appSource).toContain('function accessNavCollapsedGroups()');
    expect(appSource).toContain('function saveAccessNavCollapsed(list)');
    expect(appSource).toContain("window.localStorage.setItem(ACCESS_NAV_COLLAPSED_KEY, JSON.stringify(list));");
    expect(appSource).toContain('function applyAccessNavCollapsed()');
    expect(appSource).toContain("title.setAttribute('aria-expanded', isCollapsed ? 'false' : 'true');");
    expect(appSource).toContain('btn.hidden = isCollapsed;');
  });

  it('toggles a group on click and Enter/Space, and re-expands the group of the target page', () => {
    expect(appSource).toContain('function toggleAccessNavGroup(title)');
    expect(appSource).toContain("title.addEventListener('click', () => toggleAccessNavGroup(title));");
    expect(appSource).toContain("if (event.key === 'Enter' || event.key === ' ') {");
    expect(appSource).toContain('function expandAccessNavGroupFor(pageId)');
    expect(appSource).toContain('expandAccessNavGroupFor(target);');
    expect(appSource).toContain('applyAccessNavCollapsed();');
  });

  it('moves between the three groups with ArrowLeft and ArrowRight', () => {
    expect(appSource).toContain("if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {");
    expect(appSource).toContain("const step = event.key === 'ArrowRight' ? 1 : -1;");
    expect(appSource).toContain('groups[(index + step + groups.length) % groups.length][0].focus();');
    expect(appSource).toContain('.filter((btn) => !btn.hidden)');
  });
});
