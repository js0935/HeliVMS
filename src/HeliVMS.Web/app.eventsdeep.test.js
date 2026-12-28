import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('event center deep links and copyable filters (§307)', () => {
  it('parses #events deep links and fills the event search form on boot or hash change', () => {
    expect(appSource).toContain('function eventsHashState()');
    expect(appSource).toContain('/^#events(?:\\?(.*))?$/.exec(window.location.hash || \'\')');
    expect(appSource).toContain('function applyEventsHash()');
    expect(appSource).toMatch(/function applyEventsHash\(\) \{[\s\S]*?showTab\('events'\);/);
    expect(appSource).toContain("$('q').value = q;");
    expect(appSource).toContain("$('event-type').value = source;");
    expect(appSource).toContain("$('event-from').value = localDateTimeValue(from);");
    expect(appSource).toContain("$('event-to').value = localDateTimeValue(to);");
    expect(appSource).toContain('fire(searchEvents(q));');
    expect(appSource).toMatch(/applyAccessHash\(\);\s*applyEventsHash\(\);/);
    expect(appSource).toMatch(/addEventListener\('hashchange', \(\) => \{\s*applyEventsHash\(\);/);
    expect(appSource).toMatch(/addEventListener\('popstate', \(\) => \{\s*applyEventsHash\(\);/);
  });

  it('writes the event center form filters back to #events and clears them in one click', () => {
    expect(appSource).toContain('function eventsFormParams()');
    expect(appSource).toContain("if (source && source !== 'all')");
    expect(appSource).toContain("params.set('source', source);");
    expect(appSource).toContain('function syncEventsHash()');
    expect(appSource).toContain("window.history.replaceState(null, '', `#events${query ? `?${query}` : ''}`);");
    expect(appSource).toMatch(/\$\('search-form'\)\.addEventListener\('submit', \(e\) => \{\s*e\.preventDefault\(\);\s*syncEventsHash\(\);/);
    expect(appSource).toContain('function clearEventsDeepLink()');
    expect(appSource).toContain("window.history.replaceState(null, '', '#events');");
    expect(appSource).toContain("$('events-deeplink-clear').addEventListener('click', clearEventsDeepLink);");
  });

  it('shows access-event conditions on the event center page and copies the deep link', () => {
    expect(indexSource).toContain('id="events-deeplink"');
    expect(indexSource).toContain('id="events-deeplink-text"');
    expect(indexSource).toContain('id="events-deeplink-copy"');
    expect(indexSource).toContain('id="events-deeplink-clear"');
    expect(indexSource).toContain('id="events-deeplink-msg"');
    expect(indexSource).toMatch(/id="events-deeplink"[^>]*hidden/);
    expect(indexSource).toMatch(/id="events-deeplink-copy"[^>]*data-i18n="access.deepLinkCopy"/);
    expect(indexSource).toMatch(/id="events-deeplink-clear"[^>]*data-i18n="access.deepLinkClear"/);
    expect(appSource).toContain('function currentEventDeepLinkParams()');
    expect(appSource).toContain("access && access.page === 'events' ? access.params : new URLSearchParams()");
    expect(appSource).toContain("if (name === 'events') renderEventsDeepLink(currentEventDeepLinkParams());");
    expect(appSource).toContain('function renderEventsDeepLink(params)');
    expect(appSource).toContain("parts.push(t('events.deepKeyword', { value: q }));");
    expect(appSource).toContain('function copyEventsDeepLink()');
    expect(appSource).toContain('navigator.clipboard.writeText(link)');
    expect(appSource).toContain("$('events-deeplink-copy').addEventListener('click', copyEventsDeepLink);");
    expect(appSource).toContain("msg.textContent = t('access.deepLinkCopied');");
  });

  it('ships both locales for the event deep-link keys', () => {
    for (const key of [
      'access.deepLinkCopy',
      'access.deepLinkCopied',
      'access.deepLinkCopyFailed',
      'events.deepKeyword',
    ]) {
      expect(i18nSource.split(`'${key}':`).length - 1, key).toBe(2);
    }
  });
});
