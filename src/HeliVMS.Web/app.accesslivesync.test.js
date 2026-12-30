import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access live event sync (禮349): monitor page updates from the event stream', () => {
  it('adds the live status span to the monitor page and wires it to the socket status', () => {
    expect(indexSource).toContain('id="access-monitor-live"');
    expect(indexSource).toMatch(/data-access-page="monitor"/);
    expect(appSource).toContain("const monitorLive = $('access-monitor-live');");
    expect(appSource).toContain("if (monitorLive) monitorLive.textContent = label;");
    expect(appSource).toContain("const el = $('access-events-live');");
  });

  it('applies incoming access events to the monitor table and detail without polling', () => {
    expect(appSource).toContain('applyLiveAccessEvent(msg);');
    expect(appSource).toContain('function buildLiveMonitorRow(msg)');
    expect(appSource).toContain('function applyLiveAccessEvent(msg)');
    expect(appSource).toContain("tr.dataset.accessMonitorRow = String(msg.id);");
    expect(appSource).toContain("const tbody = $('access-monitor-rows')?.querySelector('tbody');");
    expect(appSource).toContain('tbody.prepend(buildLiveMonitorRow(msg));');
    expect(appSource).toContain('while (tbody.children.length > 50)');
    expect(appSource).toContain('accessMonitorLiveNewCount += 1;');
    expect(appSource).toContain("t('access.monitorLiveNew', { count: accessMonitorLiveNewCount })");
    expect(appSource).toContain("$('access-monitor-detail-card').textContent");
    expect(appSource).toContain("accessRecordOpenStatusLabel(msg.granted ? 'open' : 'denied')");
    expect(appSource).toContain('accessMonitorLiveNewCount = 0;');
  });

  it('ships zh-TW and en keys for the live sync labels', () => {
    for (const key of ['access.monitorLiveNew', 'access.liveOn', 'access.liveOff', 'access.eventsLiveNew']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
