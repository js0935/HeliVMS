import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');
const cssSource = readFileSync(join(root, 'styles.css'), 'utf8');

describe('access page filters in deep links and condition banner (§306)', () => {
  it('carries event-center source=access into the access events deep link', () => {
    expect(appSource).toMatch(/params\.set\('card', card\);\s*\}\s*params\.set\('source', 'access'\);/);
    expect(appSource).toContain("accessEventsDeepSource = params.get('source') || '';");
    expect(appSource).toContain('function accessEventsFormParams()');
    expect(appSource).toContain("params.set('source', accessEventsDeepSource)");
    expect(appSource).toContain('function renderAccessEventsDeepLink(params)');
    expect(appSource).toContain("parts.push(t('access.deepSource', { value: source === 'access' ? t('access.deepSourceAccess') : source }));");
    expect(appSource).toContain("text.textContent = t('access.deepConditions', { list: parts.join(' · ') });");
  });

  it('shows the current deep-link filters on the events page with a one-click clear', () => {
    expect(indexSource).toContain('id="access-events-deeplink"');
    expect(indexSource).toContain('id="access-events-deeplink-text"');
    expect(indexSource).toContain('id="access-events-deeplink-clear"');
    expect(indexSource).toMatch(/id="access-events-deeplink"[^>]*hidden/);
    expect(indexSource).toMatch(/id="access-events-deeplink-clear"[^>]*data-i18n="access.deepLinkClear"/);
    expect(cssSource).toContain('.access-deeplink[hidden]');
    expect(appSource).toContain('function syncAccessEventsHash()');
    expect(appSource).toContain("writeAccessHash('events', params)");
    expect(appSource).toContain('function clearAccessEventsDeepLink()');
    expect(appSource).toContain("$('access-events-deeplink-clear').addEventListener('click', clearAccessEventsDeepLink)");
    expect(appSource).toContain("renderAccessEventsDeepLink(new URLSearchParams());");
    expect(appSource).toContain("writeAccessHash('events', new URLSearchParams())");
    expect(appSource).toContain('box.hidden = true;');
    expect(appSource).toContain('box.hidden = false;');
  });

  it('persists the card search keyword in #access/cards?q= and applies it on deep link', () => {
    expect(indexSource).toContain('id="access-cards-search"');
    expect(indexSource).toContain('id="access-cards-search-clear"');
    expect(indexSource).toContain('data-i18n="access.cardsSearch"');
    expect(appSource).toContain('function renderAccessCards()');
    expect(appSource).toContain('function applyAccessCardsDeepLink(params)');
    expect(appSource).toContain("input.value = params.get('q') ?? '';");
    expect(appSource).toContain('function syncAccessCardsHash()');
    expect(appSource).toContain("writeAccessHash('cards', params)");
    expect(appSource).toContain("applyAccessCardsDeepLink(state.params);");
    expect(appSource).toContain("$('access-cards-search').addEventListener('input', () => {");
    expect(appSource).toContain("t('access.cardsFiltered', { shown: cards.length, total: accessCards.length })");
  });

  it('supports anomaly days deep links and writes them back on submit', () => {
    expect(appSource).toContain('function applyAccessAnomalyDeepLink(params)');
    expect(appSource).toContain('function syncAccessAnomalyHash()');
    expect(appSource).toContain("writeAccessHash('anomaly', params)");
    expect(appSource).toContain("applyAccessAnomalyDeepLink(state.params);");
    expect(appSource).toMatch(/async function queryAccessAnomalies\(event\) \{\s*if \(event\) \{\s*event\.preventDefault\(\);\s*syncAccessAnomalyHash\(\);/);
    expect(appSource).toContain('fire(queryAccessAnomalies());');
  });

  it('writes the page filters back into the hash only on the matching page', () => {
    expect(appSource).toContain('function writeAccessHash(page, params)');
    expect(appSource).toContain('window.history.replaceState(null, \'\', `#access/${page}${query ? `?${query}` : \'\'}`);');
    expect(appSource).toContain('let currentAccessPageId =');
    expect(appSource).toContain('currentAccessPageId = target;');
    expect(appSource).toContain("if (currentAccessPageId === 'events')");
    expect(appSource).toContain("if (currentAccessPageId === 'cards')");
    expect(appSource).toContain("if (currentAccessPageId === 'anomaly')");
    expect(appSource).toContain("const keepQuery = !options.push && existing && existing.page === target ? existing.params.toString() : '';");
    expect(appSource).toMatch(/if \(target === 'events'\) \{\s*syncAccessEventsHash\(\);/);
    expect(appSource).toMatch(/\} else if \(target === 'cards'\) \{\s*syncAccessCardsHash\(\);/);
    for (const key of [
      'access.deepConditions',
      'access.deepLinkClear',
      'access.deepSource',
      'access.deepSourceAccess',
      'access.deepFrom',
      'access.deepTo',
      'access.deepDoor',
      'access.deepCard',
      'access.deepGranted',
      'access.deepLimit',
      'access.cardsSearch',
      'access.cardsFiltered',
    ]) {
      expect(i18nSource.split(`'${key}':`).length - 1, key).toBe(2);
    }
  });
});
