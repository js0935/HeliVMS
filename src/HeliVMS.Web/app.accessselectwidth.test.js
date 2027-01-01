import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const styleSource = readFileSync(join(root, 'styles.css'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');

describe('access form select widths (§436)', () => {
  it('gives access and row-form selects an 8ch floor without flex shrink', () => {
    expect(styleSource).toContain(
      '#panel-access select,\n.row-form select {\n  flex: 0 0 auto;\n  min-width: 8ch;\n  max-width: 100%;\n}',
    );
  });

  it('places the select rule after the row-form reset and the date/time width rules', () => {
    const resetIndex = styleSource.indexOf('.row-form input, .row-form select {');
    const dateRuleIndex = styleSource.indexOf('#panel-access input[type="date"],');
    const timeRuleIndex = styleSource.indexOf('#panel-access input[type="time"],\n.row-form input[type="time"] {');
    const selectRuleIndex = styleSource.indexOf('#panel-access select,\n.row-form select {');
    expect(resetIndex).toBeGreaterThan(-1);
    expect(dateRuleIndex).toBeGreaterThan(resetIndex);
    expect(timeRuleIndex).toBeGreaterThan(dateRuleIndex);
    expect(selectRuleIndex).toBeGreaterThan(timeRuleIndex);
  });

  it('covers the access panel selects that the rule protects', () => {
    const start = indexSource.indexOf('id="panel-access"');
    const nextPanel = indexSource.indexOf('id="panel-', start + 10);
    const panel = indexSource.slice(start, nextPanel > start ? nextPanel : undefined);
    expect(panel.split('<select').length - 1).toBeGreaterThanOrEqual(80);
    for (const id of [
      'access-tz-type',
      'access-tz-select',
      'access-holiday-kind',
      'access-modes-device',
      'access-modes-direction',
      'access-records-scope',
      'access-schedule-device',
    ]) {
      expect(panel).toContain(`id="${id}"`);
    }
  });
});
