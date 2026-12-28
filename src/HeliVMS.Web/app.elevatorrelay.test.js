import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('elevator group to floor relay mapping (§276)', () => {
  it('adds the mapping form and the floor group filter for the card-floor matrix', () => {
    expect(indexSource).toContain('id="card-floor-group"');
    expect(indexSource).toContain('id="access-elevator-relay-form"');
    expect(indexSource).toContain('id="elevator-relay-group"');
    expect(indexSource).toContain('id="elevator-relay-ids"');
    expect(indexSource).toContain('id="elevator-relay-msg"');
    expect(indexSource).toContain('id="access-elevator-relays"');
    expect(appSource).toContain("$('card-floor-group').addEventListener('change', () => renderAccessCardFloorChecks())");
    expect(appSource).toContain("$('access-elevator-relay-form').addEventListener('submit', saveElevatorRelays)");
    expect(appSource).toContain("const clear = e.target.closest('[data-elevator-relay-clear]')");
    expect(appSource).toContain('async function saveElevatorRelays(event)');
    expect(appSource).toContain('async function clearElevatorRelays(group)');
    expect(appSource).toContain('`/api/access/elevator-relays/${encodeURIComponent(group)}`');
    expect(appSource).toContain('const groupRelays = group');
    expect(appSource).toContain('if (groupRelays && !groupRelays.has(relay.relayId))');
    expect(appSource).toContain("apiRaw('/api/access/elevator-relays')");
  });

  it('ships both locales for the mapping keys', () => {
    for (const key of [
      'cardFloor.group',
      'cardFloor.groupAll',
      'elevatorRelay.title',
      'elevatorRelay.hint',
      'elevatorRelay.group',
      'elevatorRelay.ids',
      'elevatorRelay.save',
      'elevatorRelay.clear',
      'elevatorRelay.saved',
      'elevatorRelay.cleared',
      'elevatorRelay.none',
      'elevatorRelay.needGroup',
      'elevatorRelay.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
