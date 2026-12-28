import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('visitor reservations (§286)', () => {
  it('adds the reservation form, table and wiring', () => {
    expect(indexSource).toContain('id="visitor-reservation-form"');
    expect(indexSource).toContain('id="reservation-name"');
    expect(indexSource).toContain('id="reservation-from"');
    expect(indexSource).toContain('id="reservation-to"');
    expect(indexSource).toContain('id="reservation-note"');
    expect(indexSource).toContain('id="visitor-reservations"');
    expect(appSource).toContain("$('visitor-reservation-form').addEventListener('submit', addAccessReservation)");
    expect(appSource).toContain("const convert = e.target.closest('[data-reservation-convert]')");
    expect(appSource).toContain("const cancel = e.target.closest('[data-reservation-cancel]')");
    expect(appSource).toContain('async function loadAccessReservations()');
    expect(appSource).toContain('async function addAccessReservation(event)');
    expect(appSource).toContain('async function convertAccessReservation(id)');
    expect(appSource).toContain('async function cancelAccessReservation(id)');
    expect(appSource).toContain("apiRaw('/api/access/visitor-reservations')");
    expect(appSource).toContain('`/api/access/visitor-reservations/${encodeURIComponent(id)}/convert`');
    expect(appSource).toContain('function reservationStatusLabel(status)');
    expect(appSource).toContain('fire(loadAccessReservations())');
  });

  it('wires the overdue reservation sweep result and label (§287)', () => {
    expect(appSource).toContain('overdue: body?.overdueReservationsCancelled ?? 0,');
    expect(appSource).toContain('if ((body?.overdueReservationsCancelled ?? 0) > 0) {');
    expect(i18nSource.split("'eventType.access_visitor_reservation_expired':").length - 1).toBe(2);
    expect(i18nSource.split('{overdue}').length - 1).toBe(2);
  });

  it('ships both locales for the reservation keys', () => {
    for (const key of [
      'reservation.title',
      'reservation.hint',
      'reservation.from',
      'reservation.to',
      'reservation.note',
      'reservation.add',
      'reservation.none',
      'reservation.status.reserved',
      'reservation.status.converted',
      'reservation.status.cancelled',
      'reservation.convert',
      'reservation.cancel',
      'reservation.added',
      'reservation.converted',
      'reservation.cancelled',
      'reservation.failed',
    ]) {
      expect(i18nSource.split(`'${key}':`).length - 1).toBe(2);
    }
  });
});
