import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');
const libSource = readFileSync(join(root, 'lib.js'), 'utf8');

describe('new event type labels on the web events page (§279)', () => {
  it('ships both locales for every access event type label', () => {
    for (const code of [
      'access_clock_drift',
      'access_config_backup_failed',
      'access_floor_denied',
      'access_anomaly_detected',
    ]) {
      const key = `'eventType.${code}':`;
      expect(i18nSource.split(key).length - 1).toBe(2);
    }
  });

  it('resolves labels via the eventType.<code> catalog and falls back to the raw code', () => {
    expect(libSource).toContain('export function eventTypeLabel(kind)');
    expect(libSource).toContain('const key = `eventType.${kind}`;');
    expect(libSource).toContain('return label === key ? kind : label;');
  });
});
