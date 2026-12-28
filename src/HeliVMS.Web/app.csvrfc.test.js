import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');

describe('CSV header comment RFC 4180 escaping and unconditional emission (§311)', () => {
  it('escapes the whole CSV header comment line with csvField', () => {
    expect(appSource).toMatch(/function csvConditionsLine\(params, exportedAt\) \{[\s\S]*?return csvField\(`# \$\{parts\.join\(' · '\)\}`\);/);
    expect(appSource).toContain("text.replace(/\"/g, '\"\"')");
    expect(appSource).toContain('function csvField(value)');
  });

  it('still emits the header comment when there are no deep-link conditions', () => {
    expect(appSource).toMatch(/if \(summary\) \{\s*parts\.push\(t\('export\.conditionsLine', \{ summary \}\)\);\s*\}\s*parts\.push\(t\('export\.deepLinkLine', \{ url: link \}\)\);/);
    expect(appSource).toMatch(/if \(exportedAt\) \{\s*parts\.push\(t\('export\.exportedAtLine', \{ time: exportedAt \}\)\);\s*\}\s*return csvField\(`# \$\{parts\.join\(' · '\)\}`\);/);
    expect(appSource.split('if (conditions) {').length - 1).toBe(2);
    expect(appSource.split('lines.unshift(conditions);').length - 1).toBe(2);
  });

  it('keeps the CSV column header rows unchanged', () => {
    expect(appSource).toContain("const header = ['ID', t('col.time'), t('col.source'), t('col.text'), t('col.status')];");
    expect(appSource).toMatch(/const header = \[\s*t\('access\.eventsTime'\),\s*t\('access\.eventsDoor'\),\s*t\('access\.cardNo'\),\s*t\('access\.eventsDirection'\),\s*t\('access\.eventsGranted'\),\s*t\('access\.eventsReason'\),\s*t\('access\.eventsRaw'\),\s*\];/);
    expect(appSource).toContain("header.map(csvField).join(',')");
  });
});
