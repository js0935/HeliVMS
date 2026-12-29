import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access redesign P3 (禮332): time zones, holiday calendar and device modes', () => {
  it('adds time-calendar and access-modes nav targets backed by blocks', () => {
    for (const target of ['time-calendar', 'access-modes']) {
      expect(indexSource).toContain(`data-access-target="${target}"`);
      expect(indexSource).toMatch(new RegExp(`data-access-page="${target}"`));
    }
    expect(indexSource).toContain('id="access-tz-rows"');
    expect(indexSource).toContain('id="access-tz-type"');
    expect(indexSource).toContain('id="access-tz-windows"');
    expect(indexSource).toContain('id="access-holiday-grid"');
    expect(indexSource).toContain('id="access-holiday-kind"');
    expect(indexSource).toContain('id="access-holiday-upload"');
    expect(indexSource).toContain('id="access-modes-form"');
    expect(indexSource).toContain('id="access-modes-direction"');
    expect(indexSource).toContain('id="access-modes-card"');
    expect(indexSource).toContain('id="access-modes-compare"');
    expect(indexSource).toContain('id="access-modes-upload"');
    expect(appSource).toContain("else if (target === 'time-calendar')");
    expect(appSource).toContain('fire(loadAccessTimeCalendar());');
    expect(appSource).toContain("else if (target === 'access-modes')");
    expect(appSource).toContain('fire(loadAccessModes());');
  });

  it('wires the time zone, holiday and device mode endpoints', () => {
    expect(appSource).toContain("apiRaw('/api/access/time-zones')");
    expect(appSource).toContain('`/api/access/time-zones/${id}/type`');
    expect(appSource).toContain('`/api/access/time-zones/${id}/upload`');
    expect(appSource).toContain('`/api/access/timezones/${id}/segments`');
    expect(appSource).toContain('`/api/access/holidays/calendar?year=${year}&month=${month}`');
    expect(appSource).toContain("apiRaw('/api/access/holidays/upload'");
    expect(appSource).toContain('`/api/access/devices/${id}/modes`');
    expect(appSource).toContain('`/api/access/devices/${id}/modes/upload`');
    expect(appSource).toContain('async function loadAccessTimeCalendar()');
    expect(appSource).toContain('async function saveAccessTimezoneWindows()');
    expect(appSource).toContain('async function toggleAccessHoliday(cell)');
    expect(appSource).toContain('async function saveAccessModes()');
  });

  it('ships zh-TW and en keys for the new labels', () => {
    const keys = [
      'access.timeCalendarTitle',
      'access.timeZoneList',
      'access.tzName',
      'access.tzType',
      'access.tzTypeAccess',
      'access.tzTypeAutoSwitch',
      'access.tzTypeChime',
      'access.tzTypeFree',
      'access.tzWindows',
      'access.tzAdd',
      'access.tzUpload',
      'access.tzEditorTitle',
      'access.tzSaveWindows',
      'access.tzSlot',
      'access.tzStart',
      'access.tzEnd',
      'access.holidayCalendarTitle',
      'access.holidayYear',
      'access.holidayMonth',
      'access.holidayKind',
      'access.holidayKindHoliday',
      'access.holidayKindFlexible',
      'access.holidayPrev',
      'access.holidayNext',
      'access.holidayUpload',
      'access.modesTitle',
      'access.modesDevice',
      'access.modesDirection',
      'access.dirCardInReaderExit',
      'access.dirReaderInCardExit',
      'access.dirBothIn',
      'access.modesCard',
      'access.cardOnly',
      'access.cardAndPassword',
      'access.modesCompare',
      'access.compareDevice',
      'access.compareComputer',
      'access.modesPasswordControl',
      'access.modesFloorControl',
      'access.modesSave',
      'access.modesUpload',
    ];
    for (const key of keys) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
