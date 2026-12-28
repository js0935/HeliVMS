import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('anomaly detection schedule (§278)', () => {
  it('adds the schedule form and wiring', () => {
    expect(indexSource).toContain('id="access-anomaly-schedule-form"');
    expect(indexSource).toContain('id="access-anomaly-auto-enabled"');
    expect(indexSource).toContain('id="access-anomaly-auto-interval"');
    expect(indexSource).toContain('id="access-anomaly-auto-threshold"');
    expect(indexSource).toContain('id="access-anomaly-auto-run"');
    expect(indexSource).toContain('id="access-anomaly-auto-msg"');
    expect(appSource).toContain("$('access-anomaly-schedule-form').addEventListener('submit', saveAccessAnomalySchedule)");
    expect(appSource).toContain("$('access-anomaly-auto-run').addEventListener('click', () => fire(runAccessAnomalySchedule()))");
    expect(appSource).toContain('async function loadAccessAnomalySchedule()');
    expect(appSource).toContain('async function saveAccessAnomalySchedule(event)');
    expect(appSource).toContain('async function runAccessAnomalySchedule()');
    expect(appSource).toContain("apiRaw('/api/access/anomalies/schedule')");
    expect(appSource).toContain("apiRaw('/api/access/anomalies/schedule', {");
    expect(appSource).toContain("apiRaw('/api/access/anomalies/schedule/run', { method: 'POST' })");
    expect(appSource).toContain('fire(loadAccessAnomalySchedule())');
  });

  it('ships both locales for the schedule keys', () => {
    for (const key of [
      'anomaly.autoEnabled',
      'anomaly.autoInterval',
      'anomaly.autoThreshold',
      'anomaly.autoSave',
      'anomaly.autoRun',
      'anomaly.autoSaved',
      'anomaly.autoRan',
      'anomaly.autoNever',
      'anomaly.autoLastRun',
      'anomaly.autoFailed',
    ]) {
      expect(i18nSource).toContain(`'${key}':`);
    }
  });
});
