import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const styleSource = readFileSync(join(root, 'styles.css'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');

const inputRule =
  '#panel-access input:not([type]),\n' +
  '#panel-access input[type="text"],\n' +
  '#panel-access input[type="password"],\n' +
  '#panel-access input[type="search"],\n' +
  '#panel-access input[type="email"],\n' +
  '#panel-access input[type="tel"],\n' +
  '#panel-access input[type="url"],\n' +
  '.row-form input:not([type]),\n' +
  '.row-form input[type="text"],\n' +
  '.row-form input[type="password"],\n' +
  '.row-form input[type="search"],\n' +
  '.row-form input[type="email"],\n' +
  '.row-form input[type="tel"],\n' +
  '.row-form input[type="url"] {\n' +
  '  flex: 0 0 auto;\n' +
  '  min-width: 8ch;\n' +
  '  max-width: 100%;\n' +
  '}';

describe('access form text input widths (§437)', () => {
  it('gives access and row-form text inputs an 8ch floor without flex shrink', () => {
    expect(styleSource).toContain(inputRule);
  });

  it('places the text input rule after the row-form reset and the select rule', () => {
    const resetIndex = styleSource.indexOf('.row-form input, .row-form select {');
    const selectRuleIndex = styleSource.indexOf('#panel-access select,\n.row-form select {');
    const inputRuleIndex = styleSource.indexOf('#panel-access input:not([type]),');
    expect(resetIndex).toBeGreaterThan(-1);
    expect(selectRuleIndex).toBeGreaterThan(resetIndex);
    expect(inputRuleIndex).toBeGreaterThan(selectRuleIndex);
    expect(styleSource.slice(inputRuleIndex, inputRuleIndex + inputRule.length)).toBe(inputRule);
  });

  it('does not touch checkbox or radio inputs and covers the plain text inputs', () => {
    expect(inputRule).not.toContain('checkbox');
    expect(inputRule).not.toContain('radio');
    const start = indexSource.indexOf('id="panel-access"');
    const nextPanel = indexSource.indexOf('id="panel-', start + 10);
    const panel = indexSource.slice(start, nextPanel > start ? nextPanel : undefined);
    const tags = panel.match(/<input\b[^>]*>/g) ?? [];
    const plain = tags.filter((t) => !t.includes('type='));
    expect(plain.length).toBeGreaterThanOrEqual(90);
    expect(panel).toContain('id="access-pg-code"');
    expect(panel).toContain('id="access-pg-member-card"');
  });
});
