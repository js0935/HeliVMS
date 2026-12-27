import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('floor permission matrix (§274)', () => {
  it('adds the card-floor form with card select and floor checkboxes', () => {
    expect(indexSource).toContain('id="access-card-floor-form"');
    expect(indexSource).toContain('id="card-floor-card"');
    expect(indexSource).toContain('id="card-floor-checks"');
    expect(indexSource).toContain('id="card-floor-msg"');
    expect(indexSource).toContain('id="access-card-floors"');
    expect(appSource).toContain("$('access-card-floor-form').addEventListener('submit', saveAccessCardFloors)");
    expect(appSource).toContain("$('card-floor-card').addEventListener('change', () => fire(reloadAccessCardFloorChecks()))");
    expect(appSource).toContain("const clear = e.target.closest('[data-card-floor-clear]')");
    expect(appSource).toContain('async function loadAccessCardFloors()');
    expect(appSource).toContain('async function saveAccessCardFloors(event)');
    expect(appSource).toContain('async function clearAccessCardFloors(card)');
    expect(appSource).toContain('box.dataset.cardFloorRelay = String(relay.relayId)');
    expect(appSource).toContain('`/api/access/card-floors/${encodeURIComponent(card)}`');
    expect(appSource).toContain("fire(loadAccessCardFloors())");
  });

  it('ships both locales for the card-floor keys', () => {
    for (const key of [
      'cardFloor.title',
      'cardFloor.hint',
      'cardFloor.card',
      'cardFloor.floors',
      'cardFloor.pick',
      'cardFloor.save',
      'cardFloor.clear',
      'cardFloor.noRelays',
      'cardFloor.needCard',
      'cardFloor.saved',
      'cardFloor.cleared',
      'cardFloor.none',
      'cardFloor.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
