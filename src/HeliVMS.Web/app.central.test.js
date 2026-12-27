import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('central nodes panel (§215)', () => {
  it('adds a central sub-tab with nodes, channels and alarms tables', () => {
    expect(indexSource).toMatch(/id="subtabbtn-central"[^>]*data-subtab="central"[^>]*aria-controls="subpanel-central"/);
    expect(indexSource).toMatch(/id="subpanel-central"[^>]*data-subpanel="central"/);
    expect(indexSource).toMatch(/id="central-refresh"/);
    expect(indexSource).toMatch(/id="central-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="central-nodes"/);
    expect(indexSource).toMatch(/id="central-form"/);
    expect(indexSource).toMatch(/id="central-name"/);
    expect(indexSource).toMatch(/id="central-url"/);
    expect(indexSource).toMatch(/id="central-key"[^>]*type="password"/);
    expect(indexSource).toMatch(/type="checkbox" id="central-enabled"/);
    expect(indexSource).toMatch(/id="central-form-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="central-channels"/);
    expect(indexSource).toMatch(/id="central-alarms"/);
  });

  it('wires node list, create, update and delete through the central API', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshCentral\(\)\);/);
    expect(appSource).toContain('async function refreshCentral()');
    expect(appSource).toContain("apiRaw('/api/central/nodes')");
    expect(appSource).toContain("apiRaw('/api/central/channels')");
    expect(appSource).toContain("apiRaw('/api/central/alarms?take=100')");
    expect(appSource).toContain('async function saveCentralNode(event)');
    expect(appSource).toContain("const url = editing ? `/api/central/nodes/${encodeURIComponent(centralNodeId)}` : '/api/central/nodes'");
    expect(appSource).toContain("method: editing ? 'PUT' : 'POST'");
    expect(appSource).toContain("apiKey: key ? key : null");
    expect(appSource).toContain("msg.textContent = t('central.invalid')");
    expect(appSource).toContain('async function deleteCentralNode(id)');
    expect(appSource).toContain("apiRaw(`/api/central/nodes/${encodeURIComponent(id)}`, { method: 'DELETE' })");
    expect(appSource).toContain("$('central-form').addEventListener('submit', saveCentralNode)");
    expect(appSource).toContain("$('central-nodes').addEventListener('click'");
    expect(appSource).toContain('data-central-edit=');
    expect(appSource).toContain('data-central-del=');
    // 列渲染全走 esc()／tx()。
    expect(appSource).toContain('<td class="wrap">${esc(n.baseUrl)}</td>');
    expect(appSource).toContain('<td>${esc(c.channelName)}</td>');
    expect(appSource).toContain('<td>${esc(a.eventType)}</td>');
  });

  it('ships both locales for the central keys', () => {
    for (const key of [
      'nav.central',
      'central.title',
      'central.nodesTitle',
      'central.name',
      'central.baseUrl',
      'central.apiKey',
      'central.enabled',
      'central.online',
      'central.onlineYes',
      'central.onlineNo',
      'central.version',
      'central.channels',
      'central.lastSeen',
      'central.error',
      'central.edit',
      'central.save',
      'central.saved',
      'central.deleted',
      'central.loaded',
      'central.empty',
      'central.invalid',
      'central.failed',
      'central.channelsTitle',
      'central.channelId',
      'central.channelName',
      'central.alarmsTitle',
      'central.node',
      'central.eventId',
      'central.eventType',
      'central.status',
      'central.priority',
      'central.overdue',
      'central.startTime',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
