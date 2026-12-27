import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('block card form (§245)', () => {
  it('adds add/edit forms and a table with start/end card numbers and card count', () => {
    expect(indexSource).toMatch(/id="access-block-card-form"/);
    expect(indexSource).toMatch(/id="access-block-card-edit-form"/);
    expect(indexSource).toMatch(/id="access-block-cards"/);
    for (const suffix of ['', 'edit-']) {
      expect(indexSource).toContain(`id="block-card-${suffix}start"`);
      expect(indexSource).toContain(`id="block-card-${suffix}end"`);
      expect(indexSource).toContain(`id="block-card-${suffix}enabled"`);
    }
    expect(indexSource).toMatch(/id="block-card-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="block-card-edit-msg"[^>]*aria-live="polite"/);
  });

  it('sends CRUD through the block-cards API and shows card count', () => {
    expect(appSource).toContain('async function refreshAccessBlockCards()');
    expect(appSource).toContain('async function addAccessBlockCard(event)');
    expect(appSource).toContain('async function saveAccessBlockCard(event)');
    expect(appSource).toContain('async function deleteAccessBlockCard(id)');
    expect(appSource).toContain("apiRaw('/api/access/block-cards'");
    expect(appSource).toContain('`/api/access/block-cards/${encodeURIComponent(accessBlockCardId)}`');
    expect(appSource).toContain("method: 'PATCH'");
    expect(appSource).toContain("method: 'DELETE'");
    expect(appSource).toContain("$('access-block-card-form').addEventListener('submit', addAccessBlockCard)");
    expect(appSource).toContain("$('access-block-card-edit-form').addEventListener('submit', saveAccessBlockCard)");
    expect(appSource).toContain('fire(refreshAccessBlockCards())');
    expect(appSource).toContain("b.cardCount == null ? '—' : b.cardCount");
    // 只存與顯示：不在這一頁呼叫任何下發端點。
    expect(appSource).not.toContain('upload-block-cards');
  });

  it('ships both locales for the block-card keys', () => {
    for (const key of [
      'blockCard.title',
      'blockCard.hint',
      'blockCard.editTitle',
      'blockCard.start',
      'blockCard.end',
      'blockCard.count',
      'blockCard.add',
      'blockCard.save',
      'blockCard.needCards',
      'blockCard.loaded',
      'blockCard.added',
      'blockCard.updated',
      'blockCard.deleted',
      'blockCard.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}'`);
    }
  });
});
