import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('switch card form (§241)', () => {
  it('adds add/edit forms and a table with time, mode, seven weekdays and holiday', () => {
    expect(indexSource).toMatch(/id="access-switch-card-form"/);
    expect(indexSource).toMatch(/id="access-switch-card-edit-form"/);
    expect(indexSource).toMatch(/id="access-switch-cards"/);
    expect(indexSource).toMatch(/id="switch-card-time"[^>]*type="time"/);
    expect(indexSource).toMatch(/id="switch-card-edit-time"[^>]*type="time"/);
    for (let d = 0; d <= 6; d += 1) {
      expect(indexSource).toContain(`id="switch-card-day${d}"`);
      expect(indexSource).toContain(`id="switch-card-edit-day${d}"`);
    }
    expect(indexSource).toContain('id="switch-card-holiday"');
    expect(indexSource).toContain('id="switch-card-edit-holiday"');
    expect(indexSource).toMatch(/id="switch-card-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="switch-card-edit-msg"[^>]*aria-live="polite"/);
    for (const mode of ['card_only', 'card_password', 'card_or_pin', 'pin_only']) {
      expect(indexSource).toContain(`<option value="${mode}"`);
    }
  });

  it('sends CRUD through the switch-cards API and refreshes on the access tab', () => {
    expect(appSource).toContain('async function refreshAccessSwitchCards()');
    expect(appSource).toContain('async function addAccessSwitchCard(event)');
    expect(appSource).toContain('async function saveAccessSwitchCard(event)');
    expect(appSource).toContain('async function deleteAccessSwitchCard(id)');
    expect(appSource).toContain("apiRaw('/api/access/switch-cards'");
    expect(appSource).toContain('`/api/access/switch-cards/${encodeURIComponent(accessSwitchCardId)}`');
    expect(appSource).toContain("method: 'PATCH'");
    expect(appSource).toContain("method: 'DELETE'");
    expect(appSource).toContain("$('access-switch-card-form').addEventListener('submit', addAccessSwitchCard)");
    expect(appSource).toContain("$('access-switch-card-edit-form').addEventListener('submit', saveAccessSwitchCard)");
    expect(appSource).toContain('fire(refreshAccessSwitchCards())');
    expect(appSource).toContain('function switchCardMaskFrom(dayIds, holidayId)');
    expect(appSource).toContain('mask |= 1 << 7');
    // 只存與顯示：不在這一頁呼叫任何下發端點。
    expect(appSource).not.toContain('upload-switch-card');
  });

  it('ships both locales for the switch-card keys', () => {
    for (const key of [
      'switchCard.title',
      'switchCard.hint',
      'switchCard.time',
      'switchCard.mode',
      'switchCard.weekday',
      'switchCard.holiday',
      'switchCard.add',
      'switchCard.save',
      'switchCard.editTitle',
      'switchCard.needTime',
      'switchCard.needDays',
      'switchCard.loaded',
      'switchCard.added',
      'switchCard.updated',
      'switchCard.deleted',
      'switchCard.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}'`);
    }
  });
});
