import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('reader parameters form (§238)', () => {
  it('adds a reader-parameters form with the key Pongee Door controls', () => {
    expect(indexSource).toMatch(/id="access-reader-params-form"/);
    expect(indexSource).toMatch(/id="reader-open-sec-code"[^>]*type="number"[^>]*min="0"[^>]*max="99"/);
    expect(indexSource).toMatch(/id="reader-op-card"/);
    expect(indexSource).toMatch(/id="reader-repeat-card"/);
    expect(indexSource).toMatch(/id="reader-trial-error"/);
    expect(indexSource).toMatch(/id="reader-anti-collision"[^>]*max="80"/);
    expect(indexSource).toMatch(/id="reader-polling"/);
    expect(indexSource).toMatch(/id="reader-connect-mode"/);
    expect(indexSource).toMatch(/id="reader-reader-type"/);
    expect(indexSource).toMatch(/id="reader-card-digits"/);
    expect(indexSource).toMatch(/id="reader-watch"/);
    expect(indexSource).toMatch(/id="reader-safety"/);
    expect(indexSource).toMatch(/id="reader-support24g"/);
    expect(indexSource).toMatch(/id="reader-no-auto-clear"/);
    expect(indexSource).toMatch(/id="reader-show-name"/);
    expect(indexSource).toMatch(/id="reader-multi-controller"/);
    expect(indexSource).toMatch(/id="reader-keypad-lock"/);
    expect(indexSource).toMatch(/id="reader-lcd-show-emp-id"/);
    expect(indexSource).toMatch(/id="reader-params-msg"[^>]*aria-live="polite"/);
    // 開門方式四個選項都要在。
    for (const mode of ['card_only', 'card_password', 'card_or_pin', 'pin_only']) {
      expect(indexSource).toContain(`<option value="${mode}"`);
    }
  });

  it('loads and saves through the door params API and reloads when a door is selected', () => {
    expect(appSource).toContain('async function loadReaderParams()');
    expect(appSource).toContain('async function saveReaderParams(event)');
    expect(appSource).toContain('`/api/access/doors/${encodeURIComponent(accessDoorId)}/params`');
    expect(appSource).toContain("method: 'PATCH'");
    expect(appSource).toContain("$('access-reader-params-form').addEventListener('submit', saveReaderParams)");
    expect(appSource).toContain('fire(loadReaderParams())');
    expect(appSource).toContain("msg.textContent = t('readerParams.needDoor')");
    expect(appSource).toContain('const READER_PARAM_CHECKS = [');
    expect(appSource).toContain("['reader-open-sec-code', 'openSecCode']");
    // 只存與顯示：不在這一頁呼叫任何下發端點。
    expect(appSource).not.toContain('upload-reader-params');
  });

  it('ships both locales for the reader-parameters keys', () => {
    for (const key of [
      'readerParams.title',
      'readerParams.hint',
      'readerParams.openSecCode',
      'readerParams.repeatCard',
      'readerParams.trialError',
      'readerParams.antiCollision',
      'readerParams.opCard',
      'readerParams.polling',
      'readerParams.connectMode',
      'readerParams.readerType',
      'readerParams.watch',
      'readerParams.safety',
      'readerParams.support24g',
      'readerParams.noAutoClear',
      'readerParams.showName',
      'readerParams.multiController',
      'readerParams.keypadLock',
      'readerParams.lcdShowEmpId',
      'readerParams.save',
      'readerParams.saved',
      'readerParams.failed',
      'readerParams.needDoor',
      'readerParams.opt.opCard.card_only',
      'readerParams.opt.opCard.pin_only',
      'readerParams.opt.polling.1',
      'readerParams.opt.connectMode.offline',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
