import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('door pins form (§240)', () => {
  it('adds a door-pins form with eight PIN inputs, save and clear buttons', () => {
    expect(indexSource).toMatch(/id="access-door-pins-form"/);
    for (let i = 1; i <= 8; i += 1) {
      expect(indexSource).toContain(`id="door-pin-${i}"`);
    }
    expect(indexSource).toMatch(/id="door-pin-1"[^>]*maxlength="4"/);
    expect(indexSource).toMatch(/id="door-pins-clear"/);
    expect(indexSource).toMatch(/id="door-pins-msg"[^>]*aria-live="polite"/);
  });

  it('loads, saves and clears through the door pins API and reloads when a door is selected', () => {
    expect(appSource).toContain('async function loadDoorPins()');
    expect(appSource).toContain('async function saveDoorPins(event)');
    expect(appSource).toContain('async function clearDoorPins()');
    expect(appSource).toContain('`/api/access/doors/${encodeURIComponent(accessDoorId)}/pins`');
    // 儲存用 PATCH、全部清除用 DELETE（各自在自己的函式裡，不能只看整份檔有沒出現）。
    const body = (name) => {
      const m = appSource.match(new RegExp(`async function ${name}\\([^)]*\\) \\{[\\s\\S]*?\\n\\}`));
      return m ? m[0] : '';
    };
    expect(body('saveDoorPins')).toContain('/pins');
    expect(body('saveDoorPins')).toContain("method: 'PATCH'");
    expect(body('clearDoorPins')).toContain('/pins');
    expect(body('clearDoorPins')).toContain("method: 'DELETE'");
    expect(body('loadDoorPins')).toContain('/pins`');
    expect(appSource).toContain("$('access-door-pins-form').addEventListener('submit', saveDoorPins)");
    expect(appSource).toContain("$('door-pins-clear').addEventListener('click', () => fire(clearDoorPins()))");
    expect(appSource).toContain('fire(loadDoorPins())');
    expect(appSource).toContain('const DOOR_PIN_FIELDS = [');
    expect(appSource).toContain("['door-pin-1', 'pin1']");
    expect(appSource).toContain("['door-pin-8', 'pin8']");
    // 只存與顯示：不在這一頁呼叫任何下發端點。
    expect(appSource).not.toContain('upload-door-pins');
  });

  it('ships both locales for the door-pins keys', () => {
    for (const key of [
      'doorPins.title',
      'doorPins.hint',
      'doorPins.save',
      'doorPins.clear',
      'doorPins.needDoor',
      'doorPins.failed',
      'doorPins.saved',
      'doorPins.cleared',
      'doorPins.count',
      'doorPins.pin1',
      'doorPins.pin8',
    ]) {
      expect(i18nSource).toContain(`'${key}'`);
    }
  });
});
