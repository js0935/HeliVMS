import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('visitor reservation event filter (§288)', () => {
  it('adds the reservation event source option and prefix filter', () => {
    expect(indexSource).toContain('<option value="reservation" data-i18n="events.sourceReservation">訪客預約</option>');
    expect(appSource).toContain("const reservationOnly = sourceValue === 'reservation';");
    expect(appSource).toContain(
      'const sourceFilter = accessAlarmOnly || visitorOnly || reservationOnly ? 0 : (FORENSIC_SOURCE_FILTERS[sourceValue] ?? 0);',
    );
    expect(appSource).toContain("String(hit.eventType ?? hit.EventType ?? '').startsWith('access_visitor_reservation_')");
    expect(appSource).toContain("String(hit.eventType ?? hit.EventType ?? '').startsWith('access_visitor_')");
  });

  it('ships both locales for the reservation filter key', () => {
    expect(i18nSource.split("'events.sourceReservation':").length - 1).toBe(2);
    expect(i18nSource).toContain("'events.sourceReservation': '訪客預約'");
    expect(i18nSource).toContain("'events.sourceReservation': 'Visitor reservations'");
  });
});
