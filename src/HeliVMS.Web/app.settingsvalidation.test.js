import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

function bodyOf(source, name) {
  const start = source.indexOf(`function ${name}(`);
  if (start < 0) throw new Error(`function not found: ${name}`);
  const open = source.indexOf('{', start);
  let depth = 0;
  for (let i = open; i < source.length; i++) {
    if (source[i] === '{') depth++;
    else if (source[i] === '}') {
      depth--;
      if (depth === 0) return source.slice(start, i + 1);
    }
  }
  throw new Error(`unclosed function: ${name}`);
}

describe('settings free fields format hints and validation (§300)', () => {
  it('adds path/url hints and both locales for the new messages', () => {
    for (const id of ['backup-source', 'backup-target', 'share-path', 'evidence-verify-path', 'dbmaint-legacy-path', 'central-url']) {
      expect(indexSource).toMatch(new RegExp(`id="${id}"[^>]*placeholder="[^"]+"[^>]*title="[^"]+"`));
    }
    expect(indexSource).toMatch(/id="evidence-files"[^>]*title="[^"]+"/);
    expect(indexSource).toContain('data-i18n-attr="aria-label:maintenance.sourceRoot,title:maintenance.pathHint"');
    expect(indexSource).toContain('data-i18n-attr="aria-label:shares.path,title:shares.pathHint"');
    expect(indexSource).toContain('data-i18n-attr="aria-label:evidence.files,title:evidence.pathHint"');
    expect(indexSource).toContain('data-i18n-attr="aria-label:dbMaint.legacyPath,title:dbMaint.pathHint"');
    expect(indexSource).toContain('data-i18n-attr="aria-label:central.baseUrl,title:central.baseUrlHint"');
    for (const key of [
      'maintenance.pathHint', 'maintenance.invalidPath',
      'shares.pathHint', 'shares.invalidPath',
      'evidence.pathHint', 'evidence.invalidPath',
      'dbMaint.pathHint', 'dbMaint.invalidPath',
      'central.baseUrlHint', 'central.invalidUrl',
    ]) {
      expect(i18nSource.split(`'${key}':`).length - 1, key).toBe(2);
    }
  });

  it('validates URL and absolute path formats before sending requests', () => {
    expect(appSource).toContain('function isHttpUrl(value)');
    expect(appSource).toContain('function isAbsolutePath(value)');
    expect(bodyOf(appSource, 'saveCentralNode')).toContain("if (!isHttpUrl(baseUrl))");
    expect(bodyOf(appSource, 'saveCentralNode')).toContain("t('central.invalidUrl')");
    expect(bodyOf(appSource, 'createShare')).toContain("if (!isAbsolutePath(resourcePath))");
    expect(bodyOf(appSource, 'createShare')).toContain("t('shares.invalidPath')");
    expect(bodyOf(appSource, 'runBackup')).toContain("if (!isAbsolutePath(sourceRoot) || !isAbsolutePath(targetRoot))");
    expect(bodyOf(appSource, 'runBackup')).toContain("t('maintenance.invalidPath')");
    expect(bodyOf(appSource, 'packageEvidence')).toContain('files.some((file) => !isAbsolutePath(file))');
    expect(bodyOf(appSource, 'verifyEvidence')).toContain("if (!isAbsolutePath(bundlePath))");
    expect(bodyOf(appSource, 'submitDbMaintenanceLegacy')).toContain("if (!path || !isAbsolutePath(path))");
  });

  it('keeps user input and shows an error when submit fails', () => {
    const clearingAfterSuccess = [
      ['createShare', "$('share-path').value = '';", "t('shares.failed'"],
      ['createAuthProvider', "$('auth-provider-name').value = '';", "t('authProviders.failed'"],
      ['createLegalHold', "$('legal-hold-reason').value = '';", "t('legalHolds.failed'"],
      ['saveCentralNode', "$('central-key').value = '';", "t('central.failed'"],
    ];
    for (const [fn, clearLine, errorLine] of clearingAfterSuccess) {
      const body = bodyOf(appSource, fn);
      const failAt = body.indexOf('if (!resp.ok)');
      const clearAt = body.indexOf(clearLine);
      expect(failAt, `${fn} 應有失敗分支`).toBeGreaterThan(-1);
      expect(body, `${fn} 應顯示錯誤`).toContain(errorLine);
      expect(clearAt, `${fn} 成功後才清空輸入`).toBeGreaterThan(failAt);
    }

    for (const [fn, input] of [
      ['runBackup', "$('backup-source').value = ''"],
      ['packageEvidence', "$('evidence-files').value = ''"],
      ['verifyEvidence', "$('evidence-verify-path').value = ''"],
      ['submitDbMaintenanceLegacy', "$('dbmaint-legacy-path').value = ''"],
    ]) {
      const body = bodyOf(appSource, fn);
      expect(body, `${fn} 失敗時不清空輸入`).not.toContain(input);
      expect(body).toContain('if (!resp.ok)');
      expect(body).toMatch(/msg\.textContent = t\('[^']+failed/i);
    }
  });
});
