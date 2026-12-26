import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

// §150：把 errorLine 套到 Web 剩下的裸狀態碼路徑——api()／fetchBytes、健康與授權與匯出輪詢、
// 兩顆刪除鈕、以及 WHEP 的非 JSON 錯誤（live.js 另有 live.test.js 的 403／502 兩條）。
const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const liveSource = readFileSync(join(root, 'live.js'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('readable errors on polling and transport paths (§150)', () => {
  it('api() and fetchBytes turn non-2xx into errorLine text instead of a raw path and status', () => {
    expect(appSource).not.toMatch(/-> \$\{response\.status\}/);
    expect(appSource).not.toMatch(/-> \$\{resp\.status\}/);
    expect(appSource).toMatch(/const err = new Error\(errorLine\(info, response\.status, t\('state\.httpFailed', \{ status: response\.status \}\)\)\);/);
    expect(appSource).toMatch(/err\.status = response\.status;/);
  });

  it('health, license and exports polling all show a readable reason on failure', () => {
    const health = appSource.match(/async function refreshHealth\(\)[\s\S]*?\n\}/)?.[0] ?? '';
    expect(health).toContain('err?.message');
    expect(health).not.toMatch(/textContent = String\(err\)/);

    const lic = appSource.match(/async function refreshLicense\(\)[\s\S]*?\n\}/)?.[0] ?? '';
    expect(lic).toContain('await failureText(res)');
    expect(lic).not.toMatch(/el\.textContent = '';\s*return;/);

    const exp = appSource.match(/async function refreshExports\(\)[\s\S]*?\n\}/)?.[0] ?? '';
    expect(exp).toContain("t('export.loadFailed'");
    expect(exp).toContain('err?.message');
    expect(exp).not.toContain(".catch(() => [])");
  });

  it('the two remaining delete buttons use failureText and report disconnects', () => {
    const card = appSource.match(/async function deleteAccessCard\(btn\)[\s\S]*?\n\}/)?.[0] ?? '';
    expect(card).toContain('await failureText(resp)');
    expect(card).toContain("t('state.disconnected')");
    expect(card).not.toContain('resp?.status');

    const holiday = appSource.match(/async function deleteAccessHoliday\(btn\)[\s\S]*?\n\}/)?.[0] ?? '';
    expect(holiday).toContain('await failureText(resp)');
    expect(holiday).toContain("t('state.disconnected')");
    expect(holiday).not.toContain('resp?.status');
  });

  it('the WHEP path no longer leaks its internal string', () => {
    expect(liveSource).not.toMatch(/`live -> \$\{/);
    expect(liveSource).toContain("t('state.httpFailed', { status: response.status })");
    expect(liveSource).toContain("t('state.forbidden')");
  });

  it('ships both locales for the new readable-error keys', () => {
    for (const key of ['state.httpFailed', 'export.loadFailed']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
