import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const catalogSource = readFileSync(join(root, '..', 'HeliVMS.App', 'AccessPageCatalog.cs'), 'utf8');
const windowSource = readFileSync(join(root, '..', 'HeliVMS.App', 'AccessWindow.xaml.cs'), 'utf8');

describe('access nav collapse ids match between Web and desktop (§392)', () => {
  it('uses the same three group ids in Web markup and desktop catalog', () => {
    const webIds = [...indexSource.matchAll(/data-nav-group="([^"]+)"/g)].map((m) => m[1]);
    expect(webIds).toEqual(['overview-people', 'readers-rules', 'events-maintenance']);

    const desktopIds = [...catalogSource.matchAll(/=> "([a-z-]+)",/g)]
      .map((m) => m[1])
      .filter((id) => webIds.includes(id));
    expect(desktopIds).toEqual(['overview-people', 'readers-rules', 'events-maintenance']);
  });

  it('stores the same group ids in localStorage and in app_settings', () => {
    expect(appSource).toContain("const ACCESS_NAV_COLLAPSED_KEY = 'helivms.accessNavCollapsed';");
    expect(appSource).toContain('window.localStorage.setItem(ACCESS_NAV_COLLAPSED_KEY, JSON.stringify(list));');
    expect(catalogSource).toContain('public const string NavCollapsedKey = "access.navCollapsed";');
    expect(catalogSource).toContain('public static string NavGroupId(string groupKey) => groupKey switch');
    expect(catalogSource).toContain('public static HashSet<string> ReadNavCollapsed(SqliteStore store)');
    expect(catalogSource).toContain('public static void SaveNavCollapsed(SqliteStore store, IEnumerable<string> ids)');
  });

  it('shows the keyboard hint as text and tooltip on the desktop nav', () => {
    expect(windowSource).toContain('NavHintText.Text = Localizer.T("Access.NavKeyboardHint");');
    expect(windowSource).toContain('NavHintText.ToolTip = Localizer.T("Access.NavKeyboardHint");');
    expect(windowSource).toContain('ToolTip = Localizer.T("Access.NavGroupToggleHint"),');
  });
});
