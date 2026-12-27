import { defineConfig } from 'vitest/config';

export default defineConfig({
  test: {
    // §207：i18n.test.js 的「掃描所有模組字串」棘輪在慢機器上會超過預設 5 秒（實測 5–7 秒），
    // 放寬單一測試逾時，避免把機器慢誤判成契約紅。
    testTimeout: 20000,
  },
});
