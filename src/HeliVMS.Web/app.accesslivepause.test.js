import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access live event center (禮355): pause/resume and live count badge', () => {
  it('adds the pause toggle and live count badge to the events page', () => {
    expect(indexSource).toContain('id="access-events-live-toggle"');
    expect(indexSource).toContain('id="access-events-live-count"');
    expect(indexSource).toMatch(/data-access-page="events"/);
    expect(appSource).toContain("$('access-events-live-toggle').addEventListener('click', toggleAccessEventsLive);");
  });

  it('pauses and resumes live updates while still counting received events', () => {
    expect(appSource).toContain('let accessEventsLivePaused = false;');
    expect(appSource).toContain('let accessEventsLiveCount = 0;');
    expect(appSource).toContain('function updateAccessEventsLiveBadge()');
    expect(appSource).toContain('function toggleAccessEventsLive()');
    expect(appSource).toContain('updateAccessEventsLiveBadge();');
    expect(appSource).toContain('accessEventsLivePaused = !accessEventsLivePaused;');
    expect(appSource).toContain('accessEventsLiveCount += 1;');
    expect(appSource).toContain("t('access.eventsLiveCount', { count: accessEventsLiveCount })");
    expect(appSource).toContain("t(accessEventsLivePaused ? 'access.eventsLiveResume' : 'access.eventsLivePause')");
    expect(appSource).toContain("t('access.eventsLivePausedNew', { count: accessEventsLiveCount })");
    expect(appSource).toContain("t('access.eventsLivePausedHint')");
    expect(appSource).toContain('fire(refreshAccessEvents());');
  });

  it('ships zh-TW and en keys for the pause and badge labels', () => {
    for (const key of [
      'access.eventsLivePause',
      'access.eventsLiveResume',
      'access.eventsLivePausedHint',
      'access.eventsLivePausedNew',
      'access.eventsLiveCount',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
