import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access page keyboard and a11y alignment (§388)', () => {
  it('moves focus to the page heading after nav click', () => {
    expect(appSource).toContain('focusAccessPageHeading(target);');
    expect(appSource).toMatch(/if \(options\.push\) \{\s*focusAccessPageHeading\(target\);/);
    expect(appSource).toContain('function focusAccessPageHeading(pageId)');
    expect(appSource).toContain("heading.setAttribute('tabindex', '-1');");
    expect(appSource).toContain('heading.focus();');
  });

  it('closes the deeplink panel on Escape and returns focus to the export button', () => {
    expect(appSource).toContain('function onAccessEscapeKey(ev)');
    expect(appSource).toContain("if (ev.key !== 'Escape') {");
    expect(appSource).toContain('deeplink.hidden = true;');
    expect(appSource).toContain("$('access-events-export')?.focus();");
    expect(appSource).toContain("document.addEventListener('keydown', onAccessEscapeKey);");
  });

  it('exposes shortcut and table labels for screen readers', () => {
    expect(indexSource).toContain('id="access-events-export" data-csv-export class="btn-quiet" aria-keyshortcuts="Control+Shift+E"');
    expect(indexSource).toContain('<table id="access-events" aria-label="刷卡記錄" data-i18n-attr="aria-label:access.eventsTitle">');
  });

  it('has both locales for every access key used in markup and script', () => {
    const panelStart = indexSource.indexOf('id="panel-access"');
    const panelMarkup = indexSource.slice(panelStart);
    const htmlKeys = [...panelMarkup.matchAll(/data-i18n="([^"]+)"/g)].map((m) => m[1]);
    const attrKeys = [...panelMarkup.matchAll(/data-i18n-attr="([^"]+)"/g)]
      .flatMap((m) => m[1].split(','))
      .map((pair) => pair.split(':')[1]?.trim())
      .filter(Boolean);
    const jsKeys = [...appSource.matchAll(/\bt\('((?:access|events|visitor|elevator|switchCard|employees|anomaly|backup|inquiry|report|export)\.[A-Za-z0-9_.]+)'/g)]
      .map((m) => m[1]);
    const missing = [...new Set([...htmlKeys, ...attrKeys, ...jsKeys])]
      .filter((key) => i18nSource.split(`'${key}':`).length - 1 !== 2);
    expect(missing).toEqual([]);
  });
});
