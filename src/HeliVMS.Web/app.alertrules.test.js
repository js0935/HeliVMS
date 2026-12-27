import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('alert rules management (§201)', () => {
  it('adds an alert rules sub-tab under settings with a table and a form', () => {
    expect(indexSource).toMatch(/id="subtabbtn-alertrules"[^>]*data-subtab="alertrules"[^>]*aria-controls="subpanel-alertrules"/);
    expect(indexSource).toMatch(/id="subpanel-alertrules"[^>]*data-subpanel="alertrules"/);
    expect(indexSource).toMatch(/id="alert-rules"/);
    expect(indexSource).toMatch(/id="alert-rule-form"/);
    expect(indexSource).toMatch(/id="alert-rule-name"/);
    expect(indexSource).toMatch(/id="alert-rule-event-type"/);
    expect(indexSource).toMatch(/id="alert-rule-channel"/);
    expect(indexSource).toMatch(/id="alert-rule-keyword"/);
    expect(indexSource).toMatch(/id="alert-rule-channels"/);
    expect(indexSource).toMatch(/id="alert-rule-match-types"/);
    expect(indexSource).toMatch(/id="alert-rule-frame-minutes"/);
    expect(indexSource).toMatch(/id="alert-rule-min-events"/);
    expect(indexSource).toMatch(/id="alert-rules-refresh"/);
    expect(indexSource).toMatch(/id="alert-rule-msg"[^>]*aria-live="polite"/);
  });

  it('wires list, create, update, enable toggle and delete through the alert-rules API', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(refreshAlertRules\(\)\);/);
    expect(appSource).toContain('async function refreshAlertRules()');
    expect(appSource).toContain("apiRaw('/api/alert-rules')");
    expect(appSource).toContain('async function saveAlertRule(event)');
    expect(appSource).toContain("const url = alertRuleId === null ? '/api/alert-rules' : `/api/alert-rules/${encodeURIComponent(alertRuleId)}`");
    expect(appSource).toContain("method: alertRuleId === null ? 'POST' : 'PUT'");
    expect(appSource).toContain('async function toggleAlertRule(id, enabled)');
    expect(appSource).toContain('apiRaw(`/api/alert-rules/${encodeURIComponent(id)}/enabled`, {');
    expect(appSource).toContain('body: JSON.stringify({ enabled })');
    expect(appSource).toContain('async function deleteAlertRule(id)');
    expect(appSource).toContain("$('alert-rule-form').addEventListener('submit', saveAlertRule)");
    expect(appSource).toContain("$('alert-rules').addEventListener('click'");
    expect(appSource).toContain('data-alert-rule-edit=');
    expect(appSource).toContain('data-alert-rule-toggle=');
    expect(appSource).toContain('data-alert-rule-del=');
    // 列渲染全走 esc()／tx()，彙整條件欄抽成 alertRuleWindowText。
    expect(appSource).toContain('<td>${esc(r.name)}</td>');
    expect(appSource).toContain('function alertRuleWindowText(r)');
    expect(appSource).toContain("t('alertRules.windowValue'");
    expect(appSource).toContain("msg.textContent = t('alertRules.needName')");
  });

  it('ships both locales for the alert rule keys', () => {
    for (const key of [
      'alertRules.title',
      'alertRules.name',
      'alertRules.eventType',
      'alertRules.channelId',
      'alertRules.keyword',
      'alertRules.channels',
      'alertRules.matchTypes',
      'alertRules.frameMinutes',
      'alertRules.minEvents',
      'alertRules.window',
      'alertRules.windowValue',
      'alertRules.enabled',
      'alertRules.edit',
      'alertRules.save',
      'alertRules.enable',
      'alertRules.disable',
      'alertRules.loaded',
      'alertRules.empty',
      'alertRules.needName',
      'alertRules.failed',
      'alertRules.saved',
      'alertRules.deleted',
      'alertRules.enabledDone',
      'alertRules.disabledDone',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
