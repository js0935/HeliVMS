import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('patrols panel (§206)', () => {
  it('adds a patrols sub-tab with a table and a form', () => {
    expect(indexSource).toMatch(/id="subtabbtn-patrols"[^>]*data-subtab="patrols"[^>]*aria-controls="subpanel-patrols"/);
    expect(indexSource).toMatch(/id="subpanel-patrols"[^>]*data-subpanel="patrols"/);
    expect(indexSource).toMatch(/id="patrols"/);
    expect(indexSource).toMatch(/id="patrol-form"/);
    expect(indexSource).toMatch(/id="patrol-name"/);
    expect(indexSource).toMatch(/id="patrol-channel"[^>]*type="number"/);
    expect(indexSource).toMatch(/id="patrol-window-start"/);
    expect(indexSource).toMatch(/id="patrol-window-end"/);
    expect(indexSource).toMatch(/type="checkbox" id="patrol-enabled"/);
    expect(indexSource).toMatch(/id="patrol-steps"/);
    expect(indexSource).toMatch(/id="patrols-refresh"/);
    expect(indexSource).toMatch(/id="patrol-msg"[^>]*aria-live="polite"/);
  });

  it('wires list, create, update and delete through the patrols API', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshPatrols\(\)\);/);
    expect(appSource).toContain('async function refreshPatrols()');
    expect(appSource).toContain("apiRaw('/api/patrols')");
    expect(appSource).toContain('function parsePatrolSteps(text)');
    expect(appSource).toContain('async function savePatrol(event)');
    expect(appSource).toContain("const url = patrolId === null ? '/api/patrols' : `/api/patrols/${encodeURIComponent(patrolId)}`");
    expect(appSource).toContain("method: patrolId === null ? 'POST' : 'PUT'");
    expect(appSource).toContain('async function deletePatrol(id)');
    expect(appSource).toContain("apiRaw(`/api/patrols/${encodeURIComponent(id)}`, { method: 'DELETE' })");
    expect(appSource).toContain("$('patrol-form').addEventListener('submit', savePatrol)");
    expect(appSource).toContain("$('patrols').addEventListener('click'");
    expect(appSource).toContain('data-patrol-edit=');
    expect(appSource).toContain('data-patrol-del=');
    expect(appSource).toContain("msg.textContent = t('patrols.invalid')");
    // 列渲染全走 esc()／tx()。
    expect(appSource).toContain('<td>${esc(p.name)}</td>');
    expect(appSource).toContain("t('patrols.stepsValue'");
  });

  it('ships both locales for the patrol keys', () => {
    for (const key of [
      'nav.patrols',
      'patrols.title',
      'patrols.name',
      'patrols.channel',
      'patrols.window',
      'patrols.windowStart',
      'patrols.windowEnd',
      'patrols.enabled',
      'patrols.steps',
      'patrols.stepsPh',
      'patrols.stepsValue',
      'patrols.updated',
      'patrols.edit',
      'patrols.save',
      'patrols.loaded',
      'patrols.empty',
      'patrols.invalid',
      'patrols.failed',
      'patrols.saved',
      'patrols.deleted',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
