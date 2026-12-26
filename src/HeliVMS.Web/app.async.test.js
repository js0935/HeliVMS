import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

// §143 前端非同步衛生：fire-and-forget 要有錯誤處理、監聽器只綁一次、計時器只有頁面生命週期那一個、
// 交付的模組不得留 console.log。
const root = dirname(fileURLToPath(import.meta.url));
const read = (file) => readFileSync(join(root, file), 'utf8');
const appSource = read('app.js');
const modules = ['app.js', 'lib.js', 'live.js', 'alerts.js', 'auth.js', 'i18n.js', 'login.js']
  .map((file) => [file, read(file)]);

describe('async hygiene (§143)', () => {
  it('fire-and-forget calls go through fire() so rejections are handled', () => {
    expect(appSource).toMatch(/function fire\(promise\) \{\s*Promise\.resolve\(promise\)\.catch/);
    // 不允許再出現裸的 `void someCall()`——那會讓失敗變成未處理的 Promise 拒絕。
    expect(appSource).not.toMatch(/\bvoid\s+[A-Za-z_$]/);
  });

  it('keeps only the page-lifetime poll interval and stops live reconnects on pagehide', () => {
    expect(appSource.match(/\bsetInterval\(/g) ?? []).toHaveLength(1);
    expect(appSource).toMatch(/setInterval\([\s\S]{0,300}POLL_MS\);/);
    expect(appSource).toMatch(/addEventListener\('pagehide', disconnectLive\)/);
  });

  it('binds static listeners once and never inside refresh functions', () => {
    expect(appSource.match(/\bwire\(\);/g) ?? []).toHaveLength(1);
    expect(appSource.match(/\bbindTabs\(\);/g) ?? []).toHaveLength(1);
    expect(appSource.match(/\bbindPtzPad\(\);/g) ?? []).toHaveLength(1);

    for (const name of [
      'refreshAccessCards', 'refreshAccessDoors', 'refreshAccessAudit', 'refreshAccessZones',
      'refreshExports', 'refreshDeviceInfo',
    ]) {
      const body = appSource.match(new RegExp(`async function ${name}\\([^)]*\\)[\\s\\S]*?\\n\\}`))?.[0] ?? '';
      expect(body, name).not.toBe('');
      expect(body, name).not.toMatch(/addEventListener/);
    }
  });

  it('leaves no console.log or console.debug in shipped modules', () => {
    for (const [name, source] of modules) {
      expect(source, name).not.toMatch(/console\.(log|debug)\(/);
    }
  });
});
