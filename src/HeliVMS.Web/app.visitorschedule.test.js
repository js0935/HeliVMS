import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('visitor expiry sweep schedule (§282)', () => {
  it('adds the schedule form and wiring', () => {
    expect(indexSource).toContain('id="access-visitor-schedule-form"');
    expect(indexSource).toContain('id="visitor-auto-enabled"');
    expect(indexSource).toContain('id="visitor-warn-hours"');
    expect(indexSource).toContain('id="visitor-auto-run"');
    expect(indexSource).toContain('id="visitor-auto-msg"');
    expect(appSource).toContain("$('access-visitor-schedule-form').addEventListener('submit', saveAccessVisitorSchedule)");
    expect(appSource).toContain("$('visitor-auto-run').addEventListener('click', () => fire(runAccessVisitorSchedule()))");
    expect(appSource).toContain('async function loadAccessVisitorSchedule()');
    expect(appSource).toContain('async function saveAccessVisitorSchedule(event)');
    expect(appSource).toContain('async function runAccessVisitorSchedule()');
    expect(appSource).toContain("apiRaw('/api/access/visitors/schedule')");
    expect(appSource).toContain("apiRaw('/api/access/visitors/schedule/run', { method: 'POST' })");
    expect(appSource).toContain('fire(loadAccessVisitorSchedule())');
  });

  it('ships both locales for the schedule keys and visitor event labels', () => {
    for (const key of [
      'visitor.autoEnabled',
      'visitor.warnHours',
      'visitor.autoSave',
      'visitor.autoRun',
      'visitor.autoOn',
      'visitor.autoOff',
      'visitor.autoSaved',
      'visitor.autoRan',
      'visitor.autoFailed',
      'eventType.access_visitor_expiring',
      'eventType.access_visitor_expired',
      'eventType.access_visitor_checkin',
      'eventType.access_visitor_checkout',
    ]) {
      expect(i18nSource.split(`'${key}':`).length - 1).toBe(2);
    }
  });
});
