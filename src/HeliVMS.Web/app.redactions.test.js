import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('redactions panel (§212)', () => {
  it('adds a redactions sub-tab with filter, table and create form', () => {
    expect(indexSource).toMatch(/id="subtabbtn-redactions"[^>]*data-subtab="redactions"[^>]*aria-controls="subpanel-redactions"/);
    expect(indexSource).toMatch(/id="subpanel-redactions"[^>]*data-subpanel="redactions"/);
    expect(indexSource).toMatch(/id="redaction-filter-form"/);
    expect(indexSource).toMatch(/id="redaction-filter-source"/);
    expect(indexSource).toMatch(/id="redaction-filter-ref"/);
    expect(indexSource).toMatch(/id="redaction-filter-channel"/);
    expect(indexSource).toMatch(/id="redaction-filter-from"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="redaction-filter-to"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="redaction-filter-limit"/);
    expect(indexSource).toMatch(/id="redactions-refresh"/);
    expect(indexSource).toMatch(/id="redaction-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="redactions"/);
    expect(indexSource).toMatch(/id="redaction-create-form"/);
    expect(indexSource).toMatch(/id="redaction-source"/);
    expect(indexSource).toMatch(/id="redaction-ref"/);
    expect(indexSource).toMatch(/id="redaction-channel"/);
    expect(indexSource).toMatch(/id="redaction-occurred"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="redaction-x"/);
    expect(indexSource).toMatch(/id="redaction-y"/);
    expect(indexSource).toMatch(/id="redaction-width"/);
    expect(indexSource).toMatch(/id="redaction-height"/);
    expect(indexSource).toMatch(/type="checkbox" id="redaction-filled"/);
    expect(indexSource).toMatch(/id="redaction-create-msg"[^>]*aria-live="polite"/);
  });

  it('wires list, create and delete through the redactions API', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshRedactions\(\)\);/);
    expect(appSource).toContain('async function refreshRedactions(event)');
    expect(appSource).toContain('apiRaw(`/api/redactions?${query}`)');
    expect(appSource).toContain("params.set('sourceType', source)");
    expect(appSource).toContain("params.set('refId', refRaw)");
    expect(appSource).toContain("params.set('channelId', channelRaw)");
    expect(appSource).toContain('Math.min(limitRaw, 500)');
    expect(appSource).toContain('function redactionBoxText(r)');
    expect(appSource).toContain('async function createRedaction(event)');
    expect(appSource).toContain("apiRaw('/api/redactions', {");
    expect(appSource).toContain('occurredAtUtc: new Date(occurredValue).toISOString()');
    expect(appSource).toContain("msg.textContent = t('redactions.invalid')");
    expect(appSource).toContain('async function deleteRedaction(id)');
    expect(appSource).toContain("apiRaw(`/api/redactions/${encodeURIComponent(id)}`, { method: 'DELETE' })");
    expect(appSource).toContain("$('redaction-filter-form').addEventListener('submit', refreshRedactions)");
    expect(appSource).toContain("$('redaction-create-form').addEventListener('submit', createRedaction)");
    expect(appSource).toContain("$('redactions').addEventListener('click'");
    expect(appSource).toContain('data-redaction-del=');
    // 列渲染全走 esc()／tx()。
    expect(appSource).toContain('<td>${esc(r.sourceType)}</td>');
    expect(appSource).toContain('redactionBoxText(r)');
  });

  it('ships both locales for the redaction keys', () => {
    for (const key of [
      'nav.redactions',
      'redactions.title',
      'redactions.createTitle',
      'redactions.sourceType',
      'redactions.sourceAll',
      'redactions.kindClip',
      'redactions.kindSnapshot',
      'redactions.refId',
      'redactions.channel',
      'redactions.from',
      'redactions.to',
      'redactions.limit',
      'redactions.query',
      'redactions.occurredAt',
      'redactions.x',
      'redactions.y',
      'redactions.width',
      'redactions.height',
      'redactions.box',
      'redactions.filled',
      'redactions.createdAt',
      'redactions.create',
      'redactions.created',
      'redactions.deleted',
      'redactions.loaded',
      'redactions.empty',
      'redactions.invalid',
      'redactions.failed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
