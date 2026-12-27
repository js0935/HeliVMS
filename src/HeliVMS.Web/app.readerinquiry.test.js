import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('reader inquiry form (§246)', () => {
  it('adds a read-only query form with device, time group, card prefix and result table', () => {
    expect(indexSource).toMatch(/id="access-reader-inquiry-form"/);
    expect(indexSource).toMatch(/id="reader-inquiry-device"/);
    expect(indexSource).toMatch(/id="reader-inquiry-timegroup"/);
    expect(indexSource).toMatch(/id="reader-inquiry-card"/);
    expect(indexSource).toMatch(/id="reader-inquiry-rows"/);
    expect(indexSource).toMatch(/id="reader-inquiry-msg"[^>]*aria-live="polite"/);
  });

  it('queries the read-only reader-inquiry API and renders rows with truncation notice', () => {
    expect(appSource).toContain('async function queryReaderInquiry(event)');
    expect(appSource).toContain('function fillReaderInquirySelects()');
    expect(appSource).toContain('`/api/access/reader-inquiry?${params.toString()}`');
    expect(appSource).toContain("params.set('deviceId', deviceId)");
    expect(appSource).toContain("params.set('timeGroupId', timeGroupId)");
    expect(appSource).toContain("params.set('cardNo', cardNo)");
    expect(appSource).toContain("$('access-reader-inquiry-form').addEventListener('submit', queryReaderInquiry)");
    expect(appSource).toContain("t('readerInquiry.truncated', { count: rows.length })");
    expect(appSource).toContain("t('readerInquiry.loaded', { count: rows.length })");
    // 唯讀：這個表單不送 POST／PATCH／DELETE。
    expect(appSource).not.toContain('upload-reader-inquiry');
  });

  it('ships both locales for the reader-inquiry keys', () => {
    for (const key of [
      'readerInquiry.title',
      'readerInquiry.hint',
      'readerInquiry.device',
      'readerInquiry.timeGroup',
      'readerInquiry.cardNo',
      'readerInquiry.door',
      'readerInquiry.query',
      'readerInquiry.all',
      'readerInquiry.loaded',
      'readerInquiry.truncated',
      'readerInquiry.failed',
    ]) {
      expect(i18nSource).toContain(`'${key}'`);
    }
  });
});
