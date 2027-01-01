import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const styleSource = readFileSync(join(root, 'styles.css'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');

describe('access form date/time input widths (§435)', () => {
  it('keeps access date and month inputs wide enough for the full date', () => {
    expect(styleSource).toContain('#panel-access input[type="date"],');
    expect(styleSource).toContain('#panel-access input[type="month"],');
    expect(styleSource).toContain('#panel-access input[type="time"],');
    expect(styleSource).toContain('.row-form input[type="date"],');
    expect(styleSource).toContain('.row-form input[type="month"],');
    expect(styleSource).toContain('.row-form input[type="time"] {');
    expect(styleSource).toContain('flex: 0 0 auto;\n  min-width: 10ch;\n}');
  });

  it('gives time inputs a 7ch floor and overrides the row-form min-width reset', () => {
    const resetIndex = styleSource.indexOf('.row-form input, .row-form select {');
    const dateRuleIndex = styleSource.indexOf('#panel-access input[type="date"],');
    expect(resetIndex).toBeGreaterThan(-1);
    expect(dateRuleIndex).toBeGreaterThan(resetIndex);
    const timeRuleIndex = styleSource.indexOf('#panel-access input[type="time"],\n.row-form input[type="time"] {');
    expect(timeRuleIndex).toBeGreaterThan(dateRuleIndex);
    expect(styleSource).toContain('#panel-access input[type="time"],\n.row-form input[type="time"] {\n  min-width: 7ch;\n}');
  });

  it('lists the access date, month and time inputs that the rule protects', () => {
    const ids = [
      'access-holiday-month',
      'access-card-edit-from',
      'access-card-edit-to',
      'switch-card-time',
      'switch-card-edit-time',
      'employee-issue-date',
      'employee-enable-date',
      'employee-disable-date',
      'auto-class-start',
      'auto-class-end',
      'access-report-from',
      'access-report-to',
      'access-attendance-from',
      'access-attendance-to',
      'access-segment-start',
      'access-segment-end',
      'access-holiday-day',
    ];
    for (const id of ids) {
      expect(indexSource).toContain(`id="${id}"`);
    }
    expect(indexSource.split('type="time"').length - 1).toBeGreaterThanOrEqual(8);
    expect(indexSource.split('type="date"').length - 1).toBeGreaterThanOrEqual(14);
    expect(indexSource.split('type="month"').length - 1).toBeGreaterThanOrEqual(1);
  });
});
