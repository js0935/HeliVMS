import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('elevator / floor control forms (§248)', () => {
  it('adds elevator, floor relay and door-elevator binding forms with tables', () => {
    expect(indexSource).toMatch(/id="access-elevator-form"/);
    expect(indexSource).toMatch(/id="access-elevator-edit-form"/);
    expect(indexSource).toMatch(/id="access-elevators"/);
    expect(indexSource).toMatch(/id="access-floor-relay-form"/);
    expect(indexSource).toMatch(/id="access-floor-relays"/);
    expect(indexSource).toMatch(/id="access-door-elevator-form"/);
    expect(indexSource).toMatch(/id="access-door-elevators"/);
    for (const id of [
      'elevator-no', 'elevator-name', 'elevator-access', 'elevator-upload-code',
      'elevator-edit-no', 'elevator-edit-name', 'elevator-edit-access', 'elevator-edit-upload-code',
    ]) {
      expect(indexSource).toContain(`id="${id}"`);
    }
    expect(indexSource).toMatch(/id="floor-relay-id"[^>]*min="1"[^>]*max="96"/);
    expect(indexSource).toContain('id="floor-relay-name"');
    expect(indexSource).toContain('id="door-elevator-door"');
    expect(indexSource).toContain('id="door-elevator-elevator"');
    expect(indexSource).toMatch(/id="elevator-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="floor-relay-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="door-elevator-msg"[^>]*aria-live="polite"/);
  });

  it('sends CRUD and bindings through the elevator APIs', () => {
    expect(appSource).toContain('async function refreshAccessElevators()');
    expect(appSource).toContain('async function addAccessElevator(event)');
    expect(appSource).toContain('async function saveAccessElevator(event)');
    expect(appSource).toContain('async function deleteAccessElevator(id)');
    expect(appSource).toContain('async function refreshAccessFloorRelays()');
    expect(appSource).toContain('async function saveAccessFloorRelay(event)');
    expect(appSource).toContain('async function refreshAccessDoorElevators()');
    expect(appSource).toContain('async function bindAccessDoorElevator(event)');
    expect(appSource).toContain("apiRaw('/api/access/elevators'");
    expect(appSource).toContain('`/api/access/elevators/${encodeURIComponent(accessElevatorId)}`');
    expect(appSource).toContain("apiRaw('/api/access/floor-relays'");
    expect(appSource).toContain('`/api/access/floor-relays/${relayId}`');
    expect(appSource).toContain("apiRaw('/api/access/door-elevators'");
    expect(appSource).toContain('`/api/access/door-elevators/${doorId}`');
    expect(appSource).toContain("$('access-elevator-form').addEventListener('submit', addAccessElevator)");
    expect(appSource).toContain("$('access-elevator-edit-form').addEventListener('submit', saveAccessElevator)");
    expect(appSource).toContain("$('access-floor-relay-form').addEventListener('submit', saveAccessFloorRelay)");
    expect(appSource).toContain("$('access-door-elevator-form').addEventListener('submit', bindAccessDoorElevator)");
    expect(appSource).toContain('fire(refreshAccessElevators())');
    expect(appSource).toContain('fire(refreshAccessFloorRelays())');
    expect(appSource).toContain('fire(refreshAccessDoorElevators())');
    // 只存與顯示：不在這一頁呼叫任何下發端點。
    expect(appSource).not.toContain('upload-elevator');
  });

  it('ships both locales for the elevator keys', () => {
    for (const key of [
      'elevator.title',
      'elevator.hint',
      'elevator.no',
      'elevator.name',
      'elevator.access',
      'elevator.uploadCode',
      'elevator.add',
      'elevator.save',
      'elevator.relayTitle',
      'elevator.relayId',
      'elevator.relayName',
      'elevator.saveRelay',
      'elevator.doorTitle',
      'elevator.door',
      'elevator.elevator',
      'elevator.none',
      'elevator.bind',
      'elevator.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}'`);
    }
  });
});
