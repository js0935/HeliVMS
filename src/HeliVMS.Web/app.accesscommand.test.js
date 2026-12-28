import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { configCard } from './lib.js';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');
const libSource = readFileSync(join(root, 'lib.js'), 'utf8');

describe('controller command panel and dispatch switch (§260)', () => {
  it('adds the command panel with device, kind, address, value, first and second controls', () => {
    expect(indexSource).toContain('id="access-command-form"');
    expect(indexSource).toContain('id="access-command-device"');
    expect(indexSource).toContain('id="access-command-kind"');
    expect(indexSource).toContain('id="access-command-address"');
    expect(indexSource).toContain('id="access-command-value"');
    expect(indexSource).toContain('id="access-command-first"');
    expect(indexSource).toContain('id="access-command-second"');
    expect(indexSource).toContain('id="access-command-msg"');
    for (const kind of [
      'clock',
      'setholiday',
      'setholidayall',
      'functioncode',
      'dutycode',
      'buffercounter',
      'inquiry',
      'timezone',
      'inquirytimezone',
      'floor',
      'pmcommand',
      'pmcommandover',
      'broadcast',
      'dateadjust',
    ]) {
      expect(indexSource).toContain(`<option value="${kind}"`);
    }
    expect(indexSource).toMatch(/id="access-command-address"[^>]*aria-label="Address"/);
    expect(indexSource).toMatch(/id="access-command-first"[^>]*aria-label="First"/);
    expect(indexSource).toMatch(/id="access-command-second"[^>]*aria-label="Second"/);
    expect(appSource).toContain("for (const id of ['access-command-first', 'access-command-second']) {");
    expect(appSource).toContain("fillAccessSelect($(id), rangeValues(0, 255), { keepFirst: true });");
    expect(indexSource).toContain('data-i18n="access.commandHint"');
  });

  it('adds the access.command_dispatch switch to the settings form and loads/saves it via config', () => {
    expect(indexSource).toContain('<input type="checkbox" id="set-access-command-dispatch"');
    expect(indexSource).toContain('data-i18n="setting.accessCommandDispatch"');
    expect(appSource).toContain("$('set-access-command-dispatch').checked = !!card.accessCommandDispatch;");
    expect(appSource).toContain("accessCommandDispatch: $('set-access-command-dispatch').checked,");
    expect(libSource).toContain('accessCommandDispatch: Boolean(r.accessCommandDispatch ?? r.AccessCommandDispatch ?? false),');
    expect(configCard({ accessCommandDispatch: true }).accessCommandDispatch).toBe(true);
    expect(configCard({ AccessCommandDispatch: true }).accessCommandDispatch).toBe(true);
    expect(configCard({}).accessCommandDispatch).toBe(false);
  });

  it('posts to the device command endpoint and shows outcome and raw response', () => {
    expect(appSource).toContain("$('access-command-form').addEventListener('submit', sendAccessControllerCommand)");
    expect(appSource).toContain('async function sendAccessControllerCommand(event)');
    expect(appSource).toContain('`/api/access/devices/${deviceId}/command`');
    expect(appSource).toContain("method: 'POST'");
    expect(appSource).toContain("msg.textContent = t('access.commandNeedDevice')");
    expect(appSource).toContain("t('access.commandResult', {");
    expect(appSource).toContain("t('access.commandFailed', { reason: errorLine(info, resp.status, String(resp.status)) })");
    expect(appSource).toContain('function fillAccessCommandDeviceSelect()');
    expect(appSource).toContain('fillAccessCommandDeviceSelect();');
  });

  it('ships both locales for the command panel and dispatch keys', () => {
    for (const key of [
      'setting.accessCommandDispatch',
      'access.commandTitle',
      'access.commandKind',
      'access.commandClock',
      'access.commandHoliday',
      'access.commandHolidayAll',
      'access.commandFunction',
      'access.commandDuty',
      'access.commandCounter',
      'access.commandInquiry',
      'access.commandTimezone',
      'access.commandInquiryTimezone',
      'access.commandFloor',
      'access.commandPm',
      'access.commandPmOver',
      'access.commandBroadcast',
      'access.commandDateAdjust',
      'access.commandValue',
      'access.commandFirst',
      'access.commandSecond',
      'access.commandSend',
      'access.commandHint',
      'access.commandNeedDevice',
      'access.commandResult',
      'access.commandFailed',
    ]) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
