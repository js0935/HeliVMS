import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('detections panel (§210)', () => {
  it('adds a detections sub-tab with a filter form, summary and list tables', () => {
    expect(indexSource).toMatch(/id="subtabbtn-detections"[^>]*data-subtab="detections"[^>]*aria-controls="subpanel-detections"/);
    expect(indexSource).toMatch(/id="subpanel-detections"[^>]*data-subpanel="detections"/);
    expect(indexSource).toMatch(/id="detection-form"/);
    expect(indexSource).toMatch(/id="detection-channel"[^>]*type="number"/);
    expect(indexSource).toMatch(/id="detection-class"/);
    expect(indexSource).toMatch(/id="detection-min-confidence"/);
    expect(indexSource).toMatch(/id="detection-from"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="detection-to"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="detection-limit"/);
    expect(indexSource).toMatch(/id="detection-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="detection-summary"/);
    expect(indexSource).toMatch(/id="detection-list"/);
  });

  it('loads detections and class summary through the existing endpoints', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(loadDetections\(\)\);/);
    expect(appSource).toContain('async function loadDetections(event)');
    expect(appSource).toContain('apiRaw(`/api/detections?${query}`)');
    expect(appSource).toContain('apiRaw(`/api/detections/summary?${query}`)');
    expect(appSource).toContain('function ensureDetectionWindow()');
    expect(appSource).toContain('function detectionBoxText(d)');
    expect(appSource).toContain("params.set('channelId', channelRaw)");
    expect(appSource).toContain("params.set('class', cls)");
    expect(appSource).toContain("params.set('minConfidence', confRaw)");
    expect(appSource).toContain('Math.min(limitRaw, 500)');
    expect(appSource).toContain("msg.textContent = t('detections.needWindow')");
    expect(appSource).toContain("$('detection-form').addEventListener('submit', loadDetections)");
    // 列渲染全走 esc()。
    expect(appSource).toContain('<td>${esc(d.class)}</td>');
    expect(appSource).toContain('<td>${esc(c.count ?? 0)}</td>');
  });

  it('ships both locales for the detection keys', () => {
    for (const key of [
      'nav.detections',
      'detections.title',
      'detections.channel',
      'detections.class',
      'detections.classAll',
      'detections.minConfidence',
      'detections.from',
      'detections.to',
      'detections.limit',
      'detections.query',
      'detections.summaryTitle',
      'detections.listTitle',
      'detections.colClass',
      'detections.colCount',
      'detections.colChannel',
      'detections.colConfidence',
      'detections.colBox',
      'detections.colTime',
      'detections.loaded',
      'detections.empty',
      'detections.needWindow',
      'detections.failed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
