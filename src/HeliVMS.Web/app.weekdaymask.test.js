import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('weekday mask presentation (§237)', () => {
  it('shows the API daysText in both tables with the raw mask only in the tooltip', () => {
    // 錄影排程：星期欄用 API 的 daysText，數字（days_mask）只留在 title。
    expect(appSource).toContain(`title="\${esc(t('days.maskTip', { mask: s.daysMask }))}">\${esc(s.daysText)}`);
    // 門禁時段：同一套文字（API 給的 daysText），不再自己拼 day0…day6。
    expect(appSource).toContain(`title="\${esc(t('days.maskTip', { mask: seg.daysMask }))}">\${esc(seg.daysText)}`);
    expect(appSource).not.toContain('function scheduleDaysText(');
    expect(appSource).not.toContain('function accessDayLabels(');
  });

  it('offers module-correct preset buttons (access 31, schedules 62, both 96/127/custom)', () => {
    // 門禁時段的位元是 ISO（bit0＝週一）：工作日＝31。
    for (const mask of ['31', '96', '127', '0']) {
      expect(indexSource).toMatch(new RegExp(`data-access-preset="${mask}"`));
    }

    // 錄影排程的位元是 DayOfWeek（bit0＝週日）：工作日＝62、週末＝65（bit0＋bit6）。
    for (const mask of ['62', '65', '127', '0']) {
      expect(indexSource).toMatch(new RegExp(`data-schedule-preset="${mask}"`));
    }

    // 兩邊的數字不可互換：門禁沒有 62、錄影排程沒有 31／96。
    expect(indexSource).not.toMatch(/data-access-preset="62"/);
    expect(indexSource).not.toMatch(/data-schedule-preset="31"/);
    expect(indexSource).not.toMatch(/data-schedule-preset="96"/);
    expect(indexSource).not.toMatch(/data-access-preset="65"/);

    expect(appSource).toContain('function applyAccessPreset(mask)');
    expect(appSource).toContain('function applySchedulePreset(mask)');
    expect(appSource).toContain("e.target.closest('[data-access-preset]')");
    expect(appSource).toContain("e.target.closest('[data-schedule-preset]')");
    // 0＝自訂：全部清空，讓使用者自己勾。
    expect(appSource).toContain('box.checked = mask !== 0 && (mask & (1 << Number(box.dataset.day))) !== 0;');
    expect(appSource).toContain('$(`schedule-day-${i}`).checked = mask !== 0 && (mask & (1 << i)) !== 0;');
  });

  it('ships both locales for the weekday presentation keys', () => {
    for (const key of [
      'days.presets',
      'days.presetWorkdays31',
      'days.presetWorkdays62',
      'days.presetWeekend96',
      'days.presetWeekend65',
      'days.presetEveryday127',
      'days.presetCustom',
      'days.maskTip',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
