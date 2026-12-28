import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access page: 卡機 wording and dropdown selects (§289)', () => {
  it('converts enumerated access fields to select elements', () => {
    for (const id of [
      'access-device-port',
      'access-device-serial-port',
      'access-device-station',
      'access-device-edit-port',
      'access-device-edit-poll',
      'access-device-edit-timeout',
      'access-device-edit-serial-port',
      'access-device-edit-station',
      'access-command-address',
      'access-command-first',
      'access-command-second',
      'access-door-new-address',
      'access-door-edit-open-seconds',
      'access-door-clock-offset',
      'access-door-repeat-card',
    ]) {
      expect(indexSource).toContain(`<select id="${id}"`);
      expect(indexSource).not.toContain(`<input id="${id}"`);
    }
    expect(indexSource).toContain('<option value="8" selected data-i18n="access.dataBits8">8 位元</option>');
    expect(indexSource).toContain('<option value="N" selected data-i18n="access.parityNone">無同位檢查</option>');
    expect(indexSource).toContain('<option value="1" selected data-i18n="access.stopBits1">1 位元</option>');
    expect(indexSource).toContain('data-i18n="access.commandAddressAuto"');
    expect(indexSource).toContain('data-i18n="access.commandByteDefault"');
  });

  it('populates the selects from app.js and keeps existing values on edit', () => {
    expect(appSource).toContain('function fillAccessSelect(select, values, options = {})');
    expect(appSource).toContain('function ensureAccessSelectValue(select, value, label)');
    expect(appSource).toContain('function populateAccessSelects()');
    expect(appSource).toContain('populateAccessSelects();');
    expect(appSource).toContain("const serialPorts = rangeValues(1, 256).map((n) => ({ value: `COM${n}`, label: `COM${n}` }));");
    expect(appSource).toContain("for (const id of ['access-device-serial-port', 'access-device-edit-serial-port']) {");
    expect(appSource).toContain("fillAccessSelect($('access-door-edit-open-seconds'), [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 15, 20, 30, 45, 60, 90, 120, 180, 300, 600]);");
    expect(appSource).toContain("fillAccessSelect($('access-door-repeat-card'), rangeValues(0, 60));");
    expect(appSource).toContain("ensureAccessSelectValue($('access-device-edit-port'), device.port ?? 4001);");
    expect(appSource).toContain("ensureAccessSelectValue($('access-device-edit-serial-port'), device.serialPort ?? '');");
    expect(appSource).toContain("ensureAccessSelectValue($('access-door-edit-open-seconds'), door.openSeconds ?? 5);");
  });

  it('uses 卡機 wording in the Traditional Chinese catalog and ships both locales for new keys', () => {
    expect(i18nSource).toContain("'access.ovDoors': '卡機',");
    expect(i18nSource).toContain("'access.doorsTitle': '卡機管理',");
    expect(i18nSource).toContain("'access.doorName': '卡機名稱',");
    expect(i18nSource).toContain("'access.addDoor': '新增卡機',");
    expect(i18nSource).toContain("'access.doorSettingsTitle': '卡機的綁定設定',");
    expect(i18nSource).toContain("'access.interlockTitle': '互鎖卡機組',");
    expect(i18nSource).toContain("'access.devicePort': '連接埠',");
    expect(i18nSource).toContain("'access.commandFirst': '第一參數',");
    expect(i18nSource).toContain("'access.commandSecond': '第二參數',");
    expect(i18nSource).toContain("'access.dirIn': '進',");
    expect(i18nSource).toContain("'access.dirOut': '出',");
    for (const key of [
      'access.dataBits8',
      'access.dataBits7',
      'access.parityNone',
      'access.parityEven',
      'access.parityOdd',
      'access.stopBits1',
      'access.stopBits2',
      'access.commandAddressAuto',
      'access.commandByteDefault',
    ]) {
      expect(i18nSource.split(`'${key}':`).length - 1).toBe(2);
    }
  });
});
