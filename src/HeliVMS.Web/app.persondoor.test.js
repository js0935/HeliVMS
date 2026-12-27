import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('personal door access map form (§244)', () => {
  it('adds add/edit forms, a table and a clear-all button', () => {
    expect(indexSource).toMatch(/id="access-person-door-form"/);
    expect(indexSource).toMatch(/id="access-person-door-edit-form"/);
    expect(indexSource).toMatch(/id="access-person-doors"/);
    expect(indexSource).toMatch(/id="person-door-clear"/);
    for (const suffix of ['', 'edit-']) {
      expect(indexSource).toContain(`id="person-door-${suffix}card-no"`);
      expect(indexSource).toContain(`id="person-door-${suffix}door-no"`);
      expect(indexSource).toMatch(new RegExp(`id="person-door-${suffix}mode"[^>]*min="0"[^>]*max="99"`));
    }
    expect(indexSource).toMatch(/id="person-door-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="person-door-edit-msg"[^>]*aria-live="polite"/);
  });

  it('sends CRUD and clear-all through the person-doors API', () => {
    expect(appSource).toContain('async function refreshAccessPersonDoors()');
    expect(appSource).toContain('async function addAccessPersonDoor(event)');
    expect(appSource).toContain('async function saveAccessPersonDoor(event)');
    expect(appSource).toContain('async function deleteAccessPersonDoor(id)');
    expect(appSource).toContain('async function clearAccessPersonDoors()');
    expect(appSource).toContain("apiRaw('/api/access/person-doors'");
    expect(appSource).toContain('`/api/access/person-doors/${encodeURIComponent(accessPersonDoorId)}`');
    expect(appSource).toContain("method: 'PATCH'");
    expect(appSource).toContain("method: 'DELETE'");
    expect(appSource).toContain("$('access-person-door-form').addEventListener('submit', addAccessPersonDoor)");
    expect(appSource).toContain("$('access-person-door-edit-form').addEventListener('submit', saveAccessPersonDoor)");
    expect(appSource).toContain("$('person-door-clear').addEventListener('click', () => fire(clearAccessPersonDoors()))");
    expect(appSource).toContain('fire(refreshAccessPersonDoors())');
    expect(appSource).toContain("msg.textContent = t('personDoor.cleared', { count: Number(result?.deleted ?? 0) })");
    // 只存與顯示：不在這一頁呼叫任何下發端點。
    expect(appSource).not.toContain('upload-person-doors');
  });

  it('ships both locales for the person-door keys', () => {
    for (const key of [
      'personDoor.title',
      'personDoor.hint',
      'personDoor.editTitle',
      'personDoor.cardNo',
      'personDoor.doorNo',
      'personDoor.mode',
      'personDoor.add',
      'personDoor.save',
      'personDoor.clearAll',
      'personDoor.needCardNo',
      'personDoor.loaded',
      'personDoor.added',
      'personDoor.updated',
      'personDoor.deleted',
      'personDoor.cleared',
      'personDoor.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}'`);
    }
  });
});
