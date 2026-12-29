import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access redesign (禮339): controller clear and reset-offline placeholders', () => {
  it('adds controller command buttons with the expected command tags on the devices page', () => {
    for (const id of [
      'access-device-cmd-device', 'access-device-cmd-actions', 'access-device-cmd-msg',
      'access-device-cmd-clear-buffer', 'access-device-cmd-clear-persons',
      'access-device-cmd-clear-timezones', 'access-device-cmd-clear-groups',
      'access-device-cmd-clear-holidays', 'access-device-cmd-reset-offline',
    ]) {
      expect(indexSource).toContain(`id="${id}"`);
    }
    for (const command of [
      'clear_buffer_count', 'clear_person_records', 'clear_timezones',
      'clear_permission_groups', 'clear_holidays', 'reset_offline',
    ]) {
      expect(indexSource).toContain(`data-command="${command}"`);
    }
    expect(appSource).toContain("else if (target === 'devices')");
    expect(appSource).toContain('fire(loadAccessDeviceCommands());');
    expect(appSource).toContain("$('access-device-cmd-actions').addEventListener('click'");
  });

  it('routes every command through parameter-apply', () => {
    expect(appSource).toContain('async function loadAccessDeviceCommands()');
    expect(appSource).toContain('async function runAccessDeviceCommand(command)');
    expect(appSource).toContain('`/api/access/devices/${deviceId}/parameter-apply`');
    expect(appSource).toContain('fire(runAccessDeviceCommand(btn.dataset.command));');
    expect(appSource).toContain("t('access.deviceCommandResult'");
    expect(appSource).toContain("t('access.recordNeedDevice')");
  });

  it('ships zh-TW and en keys for the controller command labels', () => {
    const keys = [
      'access.deviceCommandTitle',
      'access.deviceCommandHint',
      'access.deviceCommandDevice',
      'access.deviceCommandClearBuffer',
      'access.deviceCommandClearPersons',
      'access.deviceCommandClearTimezones',
      'access.deviceCommandClearGroups',
      'access.deviceCommandClearHolidays',
      'access.deviceCommandResetOffline',
      'access.deviceCommandResult',
    ];
    for (const key of keys) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
