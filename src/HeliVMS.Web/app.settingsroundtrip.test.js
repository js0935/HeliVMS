import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');

const forms = [
  {
    save: ['$(\'alert-rule-name\').value', '$(\'alert-rule-event-type\').value', '$(\'alert-rule-channel\').value', '$(\'alert-rule-frame-minutes\').value', '$(\'alert-rule-min-events\').value'],
    refresh: 'await refreshAlertRules();',
    endpoint: "apiRaw('/api/alert-rules')",
  },
  {
    save: ['$(\'patrol-name\').value', '$(\'patrol-channel\').value', '$(\'patrol-window-start\').value', '$(\'patrol-window-end\').value', '$(\'patrol-steps\').value'],
    refresh: 'await refreshPatrols();',
    endpoint: "apiRaw('/api/patrols')",
  },
  {
    save: ['$(\'share-kind\').value', '$(\'share-path\').value', '$(\'share-label\').value', '$(\'share-max-uses\').value'],
    refresh: 'await refreshShares();',
    endpoint: "apiRaw('/api/shares')",
  },
  {
    save: ['$(\'backup-source\').value', '$(\'backup-target\').value'],
    refresh: 'await refreshBackupRuns();',
    endpoint: "apiRaw('/api/backup/runs')",
  },
  {
    save: ['$(\'auth-provider-name\').value', '$(\'auth-provider-kind\').value', '$(\'auth-provider-config\').value'],
    refresh: 'await refreshAuthProviders();',
    endpoint: "apiRaw('/api/auth/providers')",
  },
  {
    save: ['$(\'legal-hold-channel\').value', '$(\'legal-hold-from\').value', '$(\'legal-hold-to\').value', '$(\'legal-hold-reason\').value'],
    refresh: 'await refreshLegalHolds();',
    endpoint: "apiRaw('/api/legal-holds')",
  },
  {
    save: ['$(\'schedule-channel\').value', '$(\'schedule-start\').value', '$(\'schedule-end\').value'],
    refresh: 'await refreshSchedules();',
    endpoint: "apiRaw('/api/recording/schedules')",
  },
  {
    save: ['$(\'redaction-source\').value', '$(\'redaction-ref\').value', '$(\'redaction-channel\').value', '$(\'redaction-occurred\').value', '$(\'redaction-width\').value', '$(\'redaction-height\').value'],
    refresh: 'await refreshRedactions();',
    endpoint: "apiRaw(`/api/redactions?${query}`)",
  },
  {
    save: ['$(\'central-name\').value', '$(\'central-url\').value', '$(\'central-key\').value', '$(\'central-enabled\').checked'],
    refresh: 'await refreshCentral();',
    endpoint: "apiRaw('/api/central/nodes')",
  },
];

describe('settings subpage persisted forms round-trip (§299)', () => {
  it('saves the same field ids and refreshes the list after success', () => {
    for (const form of forms) {
      for (const field of form.save) {
        expect(appSource).toContain(field);
      }
      expect(appSource).toContain(form.refresh);
    }
  });

  it('reloads each subpage list from its API endpoint after save', () => {
    for (const form of forms) {
      expect(appSource).toContain(form.endpoint);
      expect(appSource).toContain(form.refresh);
    }
    // 表單成功後都重新載入清單，讓新值立即回顯；不是只寫入不重讀。
    expect(appSource).toContain("if (name === 'settings') fire(refreshAlertRules());");
    expect(appSource).toContain("if (name === 'settings') fire(refreshPatrols());");
    expect(appSource).toContain("if (name === 'settings') fire(refreshShares());");
    expect(appSource).toContain("if (name === 'settings') fire(refreshBackupRuns());");
    expect(appSource).toContain("if (name === 'settings') fire(refreshAuthProviders());");
    expect(appSource).toContain("if (name === 'settings') fire(refreshLegalHolds());");
    expect(appSource).toContain("if (name === 'settings') fire(refreshSchedules());");
    expect(appSource).toContain("if (name === 'settings') fire(refreshRedactions());");
    expect(appSource).toContain("if (name === 'settings') fire(refreshCentral());");
  });
});
