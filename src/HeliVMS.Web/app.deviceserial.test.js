import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access controller serial transport form (§239)', () => {
  it('adds transport and serial parameter controls to both add and edit forms', () => {
    for (const suffix of ['', '-edit']) {
      expect(indexSource).toContain(`id="access-device${suffix}-transport"`);
      expect(indexSource).toContain(`id="access-device${suffix}-serial-port"`);
      expect(indexSource).toContain(`id="access-device${suffix}-baud"`);
      expect(indexSource).toContain(`id="access-device${suffix}-interface"`);
      expect(indexSource).toContain(`id="access-device${suffix}-station"`);
    }
    // 編輯表單另外有資料位元／同位／停止位。
    expect(indexSource).toContain('id="access-device-edit-databits"');
    expect(indexSource).toContain('id="access-device-edit-parity"');
    expect(indexSource).toContain('id="access-device-edit-stopbits"');
    // 介面三選項與傳輸兩選項。
    for (const iface of ['rs232', 'rs422', 'rs485']) {
      expect(indexSource).toContain(`<option value="${iface}"`);
    }
    for (const transport of ['tcp', 'serial']) {
      expect(indexSource).toContain(`<option value="${transport}"`);
    }
    // 鮑率白名單。
    for (const baud of ['2400', '4800', '9600', '19200', '38400', '57600', '115200']) {
      expect(indexSource).toContain(`<option value="${baud}"`);
    }
  });

  it('sends serial fields on create and edit and shows serial summary in the list', () => {
    expect(appSource).toContain("$('access-device-transport').value === 'serial' ? 'serial' : 'tcp'");
    expect(appSource).toContain("$('access-device-edit-transport').value === 'serial' ? 'serial' : 'tcp'");
    expect(appSource).toContain('transport,');
    expect(appSource).toContain('serialPort,');
    expect(appSource).toContain('baudRate:');
    expect(appSource).toContain('interfaceMode:');
    expect(appSource).toContain('stationAddress:');
    // 序列埠控制器在列表顯示埠名與介面（而不是 IP）。
    expect(appSource).toContain("d.transport === 'serial' ? `${d.serialPort ?? '—'} · ${d.interfaceMode ?? 'rs232'}` : d.host");
    // 選取控制器時回填序列欄位。
    expect(appSource).toContain("$('access-device-edit-transport').value = device.transport === 'serial' ? 'serial' : 'tcp'");
    expect(appSource).toContain("$('access-device-edit-serial-port').value = device.serialPort ?? ''");
  });

  it('ships both locales for the serial transport keys', () => {
    for (const key of [
      'access.transport',
      'access.transportTcp',
      'access.transportSerial',
      'access.serialPort',
      'access.baudRate',
      'access.dataBits',
      'access.parity',
      'access.stopBits',
      'access.interfaceMode',
      'access.ifaceRs232',
      'access.ifaceRs422',
      'access.ifaceRs485',
      'access.stationAddress',
    ]) {
      expect(i18nSource).toContain(`'${key}'`);
    }
  });
});
