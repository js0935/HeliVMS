import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('pos reconciliation panel (§209)', () => {
  it('adds a pos sub-tab with transactions, recon and anomalies sections', () => {
    expect(indexSource).toMatch(/id="subtabbtn-pos"[^>]*data-subtab="pos"[^>]*aria-controls="subpanel-pos"/);
    expect(indexSource).toMatch(/id="subpanel-pos"[^>]*data-subpanel="pos"/);
    expect(indexSource).toMatch(/id="pos-form"/);
    expect(indexSource).toMatch(/id="pos-device"/);
    expect(indexSource).toMatch(/id="pos-register"/);
    expect(indexSource).toMatch(/id="pos-from"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="pos-to"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="pos-limit"/);
    expect(indexSource).toMatch(/id="pos-events"/);
    expect(indexSource).toMatch(/id="pos-recon-run"/);
    expect(indexSource).toMatch(/id="pos-recon-result"/);
    expect(indexSource).toMatch(/id="pos-anomalies-run"/);
    expect(indexSource).toMatch(/id="pos-anomalies-summary"/);
    expect(indexSource).toMatch(/id="pos-anomalies"/);
  });

  it('queries transactions, runs recon and anomaly detection through the API', () => {
    expect(appSource).toMatch(/if \(name === 'settings'\) fire\(loadPosEvents\(\)\);/);
    expect(appSource).toContain('async function loadPosEvents(event)');
    expect(appSource).toContain('apiRaw(`/api/pos?${params.toString()}`)');
    expect(appSource).toContain('Math.min(limitRaw, 1000)');
    expect(appSource).toContain('function ensurePosWindow()');
    expect(appSource).toContain('function formatPosAmount(cents)');
    expect(appSource).toContain('async function runPosRecon()');
    expect(appSource).toContain('apiRaw(`/api/pos/recon?${params.toString()}`)');
    expect(appSource).toContain("msg.textContent = t('pos.needReconFields')");
    expect(appSource).toContain("t('pos.reconResult'");
    expect(appSource).toContain('async function runPosAnomalies()');
    expect(appSource).toContain('apiRaw(`/api/pos/anomalies?${params.toString()}`)');
    expect(appSource).toContain("t('pos.anomaliesSummary'");
    expect(appSource).toContain('function posAnomalyKindText(kind)');
    expect(appSource).toContain("t('pos.kindOutlier')");
    expect(appSource).toContain("$('pos-form').addEventListener('submit', loadPosEvents)");
    expect(appSource).toContain("$('pos-recon-run').addEventListener('click'");
    expect(appSource).toContain("$('pos-anomalies-run').addEventListener('click'");
    // 列渲染全走 esc()。
    expect(appSource).toContain('<td>${esc(p.transactionNo)}</td>');
    expect(appSource).toContain('<td>${esc(a.registerId)}</td>');
  });

  it('ships both locales for the pos keys', () => {
    for (const key of [
      'nav.pos',
      'pos.title',
      'pos.device',
      'pos.register',
      'pos.from',
      'pos.to',
      'pos.limit',
      'pos.query',
      'pos.eventsTitle',
      'pos.colDevice',
      'pos.colRegister',
      'pos.colTx',
      'pos.colAmount',
      'pos.colTime',
      'pos.loaded',
      'pos.empty',
      'pos.needWindow',
      'pos.reconTitle',
      'pos.runRecon',
      'pos.reconDone',
      'pos.reconResult',
      'pos.needReconFields',
      'pos.anomaliesTitle',
      'pos.runAnomalies',
      'pos.anomaliesSummary',
      'pos.anomaliesLoaded',
      'pos.anomaliesEmpty',
      'pos.kindOutlier',
      'pos.kindRepeat',
      'pos.colKind',
      'pos.colScore',
      'pos.colMedian',
      'pos.failed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
