import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access deep links and event center jump (§305)', () => {
  it('supports query parameters, pushState, popstate and hashchange', () => {
    expect(appSource).toContain('function accessHashState()');
    expect(appSource).toContain('(?:\\?(.*))?$/.exec(window.location.hash || \'\')');
    expect(appSource).toContain("window.history.pushState(null, '', hash)");
    expect(appSource).toContain("window.addEventListener('popstate'");
    expect(appSource).toContain("window.addEventListener('hashchange'");
    expect(appSource).toContain('showAccessPage(btn.dataset.accessTarget, { push: true });');
    expect(appSource).toContain("if (state.page === 'events')");
    expect(appSource).toContain('applyAccessEventsDeepLink(state.params);');
  });

  it('adds a door-event jump button that builds #access/events with filters', () => {
    expect(appSource).toContain('const FORENSIC_SOURCE_DOOR = 2;');
    expect(appSource).toContain('class="btn-quiet event-access"');
    expect(appSource).toContain('data-event-at="${esc(at)}" data-event-card="${esc(accessCard)}"');
    expect(appSource).toContain('function jumpEventToAccess(button)');
    expect(appSource).toContain("params.set('from', start.toISOString());");
    expect(appSource).toContain("params.set('to', end.toISOString());");
    expect(appSource).toMatch(/if \(card\) \{\s*params\.set\('card', card\);\s*\}/);
    expect(appSource).toContain('window.location.hash = `#access/events${query ? `?${query}` : \'\'}`;');
    expect(appSource).toContain("const accessButton = ev.target.closest?.('.event-access');");
    expect(i18nSource.split("'event.toAccessEvents':").length - 1).toBe(2);
  });

  it('applies event filters to the access events form and waits for door options', () => {
    expect(appSource).toContain('function applyAccessEventsDeepLink(params)');
    expect(appSource).toContain("setValue('access-events-from', localDateTimeValue(from))");
    expect(appSource).toContain("setValue('access-events-to', localDateTimeValue(to))");
    expect(appSource).toContain("setValue('access-events-card', card)");
    expect(appSource).toContain("setValue('access-events-granted', granted)");
    expect(appSource).toContain("setValue('access-events-limit', limit)");
    expect(appSource).toContain('pendingAccessEventDoor = doorId;');
    expect(appSource).toContain('if (pendingAccessEventDoor)');
    expect(appSource).toContain('fire(refreshAccessEvents());');
  });
});
