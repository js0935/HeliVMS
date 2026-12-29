import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access redesign P4 extension (禮338): floor uploads and floor parameter plan', () => {
  it('adds floor upload and floor plan controls to the elevator page', () => {
    for (const id of [
      'access-elevator-upload', 'access-floor-relay-upload', 'access-door-elevator-upload',
      'access-floor-upload-msg', 'access-floor-plan-device', 'access-floor-plan-apply',
      'access-floor-plan-msg',
    ]) {
      expect(indexSource).toContain(`id="${id}"`);
    }
    expect(appSource).toContain("else if (target === 'elevator')");
    expect(appSource).toContain('fire(loadAccessFloorUpload());');
    expect(appSource).toContain("fire(uploadAccessFloor('elevators'));");
    expect(appSource).toContain("fire(uploadAccessFloor('floor-relays'));");
    expect(appSource).toContain("fire(uploadAccessFloor('door-elevators'));");
    expect(appSource).toContain('fire(applyAccessFloorPlan());');
  });

  it('wires the floor upload and floor plan endpoints', () => {
    expect(appSource).toContain('`/api/access/${kind}/upload`');
    expect(appSource).toContain('`/api/access/devices/${deviceId}/floor-plan/apply`');
    expect(appSource).toContain('async function loadAccessFloorUpload()');
    expect(appSource).toContain('async function uploadAccessFloor(kind)');
    expect(appSource).toContain('async function applyAccessFloorPlan()');
    expect(appSource).toContain("apiRaw('/api/access/devices')");
  });

  it('ships zh-TW and en keys for the floor upload and plan labels', () => {
    const keys = [
      'access.floorUploadTitle',
      'access.elevatorUpload',
      'access.floorRelayUpload',
      'access.doorElevatorUpload',
      'access.floorPlanTitle',
      'access.floorPlanDevice',
      'access.floorPlanApply',
      'access.floorPlanApplied',
    ];
    for (const key of keys) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
