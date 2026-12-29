import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

const allCommands = [
  'set_time', 'query_time', 'sync_time', 'remote_open', 'fetch_records', 'reset_offline',
  'set_floor_params', 'set_person_access', 'set_group_params', 'set_holidays',
  'set_parameters', 'query_parameters',
  'upload_timezones', 'upload_auto_switch_timezones', 'upload_free_timezones',
  'clear_buffer_count', 'clear_person_records', 'clear_timezones',
  'clear_permission_groups', 'clear_holidays',
];

describe('access redesign (禮339/禮340): controller command placeholders', () => {
  it('adds controller command buttons with the expected command tags on the devices page', () => {
    for (const id of [
      'access-device-cmd-device', 'access-device-cmd-actions', 'access-device-cmd-msg',
      'access-device-cmd-set-time', 'access-device-cmd-query-time', 'access-device-cmd-sync-time',
      'access-device-cmd-remote-open', 'access-device-cmd-fetch-records',
      'access-device-cmd-set-parameters', 'access-device-cmd-query-parameters',
      'access-device-cmd-set-floor-params', 'access-device-cmd-set-person-access',
      'access-device-cmd-set-group-params', 'access-device-cmd-set-holidays',
      'access-device-cmd-upload-timezones', 'access-device-cmd-upload-auto-switch-timezones',
      'access-device-cmd-upload-free-timezones',
      'access-device-cmd-clear-buffer', 'access-device-cmd-clear-persons',
      'access-device-cmd-clear-timezones', 'access-device-cmd-clear-groups',
      'access-device-cmd-clear-holidays', 'access-device-cmd-reset-offline',
    ]) {
      expect(indexSource).toContain(`id="${id}"`);
    }
    expect(appSource).toContain("else if (target === 'devices')");
    expect(appSource).toContain('fire(loadAccessDeviceCommands());');
    expect(appSource).toContain("$('access-device-cmd-actions').addEventListener('click'");
  });

  it('covers all 20 pending-hardware commands from the command engine', () => {
    for (const command of allCommands) {
      expect(indexSource, command).toContain(`data-command="${command}"`);
    }
    const found = [...indexSource.matchAll(/data-command="([^"]+)"/g)].map((m) => m[1]);
    expect([...new Set(found)].sort()).toEqual([...allCommands].sort());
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
      'access.deviceCommandSetTime',
      'access.deviceCommandQueryTime',
      'access.deviceCommandSyncTime',
      'access.deviceCommandRemoteOpen',
      'access.deviceCommandFetchRecords',
      'access.deviceCommandSetParameters',
      'access.deviceCommandQueryParameters',
      'access.deviceCommandSetFloorParams',
      'access.deviceCommandSetPersonAccess',
      'access.deviceCommandSetGroupParams',
      'access.deviceCommandSetHolidays',
      'access.deviceCommandUploadTimezones',
      'access.deviceCommandUploadAutoSwitchTimezones',
      'access.deviceCommandUploadFreeTimezones',
    ];
    for (const key of keys) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
