import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access events export scope memory and shortcut (§359)', () => {
  it('remembers the export scope in localStorage across reloads', () => {
    expect(appSource).toContain("const ACCESS_EXPORT_SCOPE_KEY = 'helivms.accessExportScope';");
    expect(appSource).toContain('function restoreAccessEventsExportScope()');
    expect(appSource).toContain('function saveAccessEventsExportScope()');
    expect(appSource).toContain("window.localStorage.getItem(ACCESS_EXPORT_SCOPE_KEY) === 'unread' ? 'unread' : 'rows'");
    expect(appSource).toContain("window.localStorage.setItem(ACCESS_EXPORT_SCOPE_KEY, scopeEl.value === 'unread' ? 'unread' : 'rows')");
    expect(appSource).toContain('restoreAccessEventsExportScope();');
    expect(appSource).toContain("$('access-events-export-scope').addEventListener('change', saveAccessEventsExportScope);");
  });

  it('exports with Ctrl+Shift+E only when the events page is visible', () => {
    expect(appSource).toContain('function onAccessEventsExportShortcut(ev)');
    expect(appSource).toContain("if (!ev.ctrlKey || !ev.shiftKey || (ev.key !== 'E' && ev.key !== 'e')) return;");
    expect(appSource).toContain("const section = document.querySelector('[data-access-page=\"events\"]');");
    expect(appSource).toContain('if (!section || section.hidden) return;');
    expect(appSource).toContain("document.addEventListener('keydown', onAccessEventsExportShortcut);");
    expect(indexSource).toContain('data-i18n-attr="title:access.eventsExportShortcut"');
  });

  it('ships zh-TW and en keys for the export shortcut tooltip', () => {
    const matches = i18nSource.split("'access.eventsExportShortcut':").length - 1;
    expect(matches).toBe(2);
  });
});
