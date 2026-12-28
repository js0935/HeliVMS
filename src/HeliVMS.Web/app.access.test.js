import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');
const libSource = readFileSync(join(root, 'lib.js'), 'utf8');
const cssSource = readFileSync(join(root, 'styles.css'), 'utf8');

describe('access control panel (§104)', () => {
  it('adds an access tab wired to its panel', () => {
    expect(indexSource).toMatch(/id="tabbtn-access"[^>]*data-tab="access"[^>]*aria-controls="panel-access"/);
    expect(indexSource).toMatch(/id="panel-access"[^>]*data-panel="access"[^>]*role="tabpanel"[^>]*aria-labelledby="tabbtn-access"/);
  });

  it('loads the card list when the tab opens and through the refresh button', () => {
    expect(appSource).toMatch(/if \(name === 'access'\) \{/);
    expect(appSource).toMatch(/fire\(refreshAccessCards\(\)\);/);
    expect(appSource).toMatch(/\$\('access-cards-refresh'\)\.addEventListener\('click'/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/cards'\)/);
  });

  it('adds and deletes cards through the authenticated transport', () => {
    expect(appSource).toMatch(/\$\('access-card-form'\)\.addEventListener\('submit', addAccessCard\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/cards', \{\s*method: 'POST'/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/cards\/\$\{encodeURIComponent\(id\)\}`, \{ method: 'DELETE' \}\)/);
    expect(appSource).toMatch(/closest\('\[data-access-card-del\]'\)/);
  });

  it('escapes card data and uses tx() for the delete button label', () => {
    expect(appSource).toMatch(/data-access-card-del="\$\{esc\(c\.id\)\}"/);
    expect(appSource).toMatch(/\$\{tx\('access\.delete'\)\}/);
  });

  it('evaluates a decision and shows the reason code', () => {
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/evaluate'/);
    expect(appSource).toMatch(/access\.evalResult/);
    expect(appSource).toMatch(/access\.evalGranted/);
  });

  it('loads access statistics with the chosen bucket', () => {
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/stats\?bucket=\$\{bucket\}`\)/);
    expect(appSource).toMatch(/access\.statsLoaded/);
  });

  it('ships both locales for the new keys', () => {
    for (const key of ['nav.access', 'access.title', 'access.addCard', 'access.evaluate', 'access.statsLoad', 'access.evalResult', 'access.statsLoaded']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('lists time groups and holidays and adds them', () => {
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/time-groups'\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/time-groups', \{ method: 'POST'/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/holidays'\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/holidays', \{ method: 'POST'/);
    expect(appSource).toMatch(/closest\('\[data-access-holiday-del\]'\)/);
    expect(appSource).toMatch(/\$\('access-group-form'\)\.addEventListener\('submit', addAccessGroup\)/);
    expect(appSource).toMatch(/\$\('access-holiday-form'\)\.addEventListener\('submit', addAccessHoliday\)/);
  });

  it('allows and revokes card permissions per door', () => {
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/cards\/\$\{cardId\}\/doors\/\$\{doorId\}`, \{ method: allow \? 'POST' : 'DELETE' \}\)/);
    expect(appSource).toMatch(/\$\('access-perm-form'\)\.addEventListener\('submit'/);
    expect(appSource).toMatch(/\$\('access-perm-revoke'\)\.addEventListener\('click'/);
  });

  it('ships both locales for the group, holiday and permission keys', () => {
    for (const key of ['access.timeTitle', 'access.holidayTitle', 'access.permTitle', 'access.permAllow', 'access.groupsLoaded']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('decodes pasted raw lines through the preview endpoint', () => {
    expect(appSource).toMatch(/\$\('access-decode-form'\)\.addEventListener\('submit', decodeAccessPreview\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/decode-preview', \{\s*method: 'POST'/);
    expect(appSource).toMatch(/access\.decodeEmpty/);
    expect(appSource).toMatch(/access\.decodeFailed/);
  });

  it('clears stale preview rows before decoding', () => {
    expect(appSource).toMatch(/\$\('access-decode-result'\)\.querySelector\('tbody'\)\.innerHTML = '';/);
  });

  it('escapes every decoded field when rendering the preview table', () => {
    expect(appSource).toMatch(/<td>\$\{esc\(item\.raw\)\}<\/td>/);
    expect(appSource).toMatch(/esc\(item\.rawHex\)/);
    expect(appSource).toMatch(/esc\(item\.reason\)/);
  });

  it('ships both locales for the decode preview keys', () => {
    for (const key of ['access.decodeTitle', 'access.decodeRun', 'access.decodeEmpty', 'access.decodeFailed', 'access.colHex']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('adds time zones and edits up to 8 segments', () => {
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/timezones', \{ method: 'POST'/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/timezones\/\$\{accessZoneId\}\/segments`, \{\s*method: 'PUT'/);
    expect(appSource).toMatch(/accessSegments\.length >= 8/);
    expect(appSource).toMatch(/closest\('\[data-access-zone-edit\]'\)/);
    expect(appSource).toMatch(/closest\('\[data-access-segment-del\]'\)/);
    expect(appSource).toMatch(/\$\('access-segment-form'\)\.addEventListener\('submit', addAccessSegment\)/);
  });

  it('validates segment input before saving', () => {
    expect(appSource).toMatch(/access\.segmentNeedDays/);
    expect(appSource).toMatch(/access\.segmentNeedTime/);
    expect(appSource).toMatch(/access\.zoneNeedSelect/);
    expect(appSource).toMatch(/access\.segmentsFailed/);
  });

  it('escapes zone and segment fields and ships both locales', () => {
    expect(appSource).toMatch(/data-access-zone-edit="\$\{esc\(z\.id\)\}"/);
    expect(appSource).toMatch(/esc\(formatAccessMinutes\(seg\.startMinute\)\)/);
    for (const key of ['access.zoneTitle', 'access.segmentsTitle', 'access.addZone', 'access.day6']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('adds and removes zones in a time group', () => {
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/time-groups'\)\.catch/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/time-groups', \{ method: 'POST'/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/time-groups\/\$\{accessGroupId\}\/zones`, \{\s*method: 'POST'/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/time-groups\/\$\{accessGroupId\}\/zones\/\$\{zoneId\}`, \{\s*method: 'DELETE'/);
    expect(appSource).toMatch(/\$\('access-group-zone-form'\)\.addEventListener\('submit', addZoneToGroup\)/);
    expect(appSource).toMatch(/closest\('\[data-access-group-zone-del\]'\)/);
  });

  it('validates group zone edits and reports failures', () => {
    expect(appSource).toMatch(/access\.groupNeedSelect/);
    expect(appSource).toMatch(/access\.needZone/);
    expect(appSource).toMatch(/access\.groupZoneFailed/);
    expect(appSource).toMatch(/access\.groupZoneAdded/);
    expect(appSource).toMatch(/access\.groupZoneRemoved/);
  });

  it('escapes group and zone names and ships both locales', () => {
    expect(appSource).toMatch(/esc\(zones \|\| '—'\)/);
    expect(appSource).toMatch(/data-access-group-edit="\$\{esc\(g\.id\)\}"/);
    expect(appSource).toMatch(/<option value="\$\{esc\(z\.id\)\}">\$\{esc\(z\.name\)\}<\/option>/);
    for (const key of ['access.groupZones', 'access.groupZonesTitle', 'access.addZoneToGroup', 'access.groupZoneFailed']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('lists doors and patches door binding settings', () => {
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/doors'\)\.catch/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/doors\/\$\{accessDoorId\}`, \{\s*method: 'PATCH'/);
    expect(appSource).toMatch(/\$\('access-door-form'\)\.addEventListener\('submit', saveAccessDoorSettings\)/);
    expect(appSource).toMatch(/closest\('\[data-access-door-edit\]'\)/);
    expect(appSource).toMatch(/timeGroupId: timeGroup === '' \? null : Number\(timeGroup\)/);
  });

  it('validates door settings and reports failures', () => {
    expect(appSource).toMatch(/access\.doorNeedSelect/);
    expect(appSource).toMatch(/access\.doorSettingsFailed/);
    expect(appSource).toMatch(/access\.doorSettingsSaved/);
    expect(appSource).toMatch(/access\.doorNone/);
  });

  it('escapes door fields and ships both locales', () => {
    expect(appSource).toMatch(/<td>\$\{esc\(tg\)\}<\/td><td>\$\{esc\(fg\)\}<\/td>/);
    expect(appSource).toMatch(/esc\(accessCompareFlags\(d\) \|\| '—'\)/);
    expect(appSource).toMatch(/data-access-door-edit="\$\{esc\(d\.id\)\}"/);
    for (const key of ['access.doorsTitle', 'access.timeGroup', 'access.freeGroup', 'access.doorSettingsFailed']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('lists, adds and deletes door links', () => {
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/door-links'\)\.catch/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/door-links', \{\s*method: 'POST'/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/door-links\/\$\{id\}`, \{\s*method: 'DELETE'/);
    expect(appSource).toMatch(/\$\('access-link-form'\)\.addEventListener\('submit', addAccessLink\)/);
    expect(appSource).toMatch(/closest\('\[data-access-link-del\]'\)/);
    expect(appSource).toMatch(/sourceDoorId === targetDoorId/);
  });

  it('validates door links and reports failures', () => {
    expect(appSource).toMatch(/access\.linkNeedDoors/);
    expect(appSource).toMatch(/access\.linkSameDoor/);
    expect(appSource).toMatch(/access\.linkFailed/);
    expect(appSource).toMatch(/access\.linkAdded/);
    expect(appSource).toMatch(/access\.linkDeleted/);
  });

  it('escapes door link fields and ships both locales', () => {
    expect(appSource).toMatch(/<td>\$\{esc\(source\)\}<\/td><td>\$\{esc\(target\)\}<\/td>/);
    expect(appSource).toMatch(/data-access-link-del="\$\{esc\(l\.id\)\}"/);
    expect(appSource).toMatch(/esc\(accessLinkModeLabel\(l\.mode\)\)/);
    for (const key of ['access.linksTitle', 'access.linkSource', 'access.linkModeLock', 'access.linkFailed']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('loads access audit entries from the audit endpoint', () => {
    expect(appSource).toMatch(/apiRaw\('\/api\/audit\?category=access&limit=100'\)\.catch/);
    expect(appSource).toMatch(/\$\('access-audit-refresh'\)\.addEventListener\('click', \(\) => \{\s*fire\(refreshAccessAudit\(\)\);/);
    expect(appSource).toMatch(/accessAuditRows = body\.items \?\? \[\]/);
    expect(indexSource).toMatch(/id="access-audit-refresh"/);
    expect(indexSource).toMatch(/id="access-audit"/);
  });

  it('formats audit rows with time, action, target and detail', () => {
    expect(appSource).toMatch(/function formatAuditTime\(iso\)/);
    expect(appSource).toMatch(/function accessAuditTarget\(row\)/);
    expect(appSource).toMatch(/<td>\$\{esc\(formatAuditTime\(row\.occurredAtUtc\)\)\}<\/td><td>\$\{esc\(row\.action\)\}<\/td><td>\$\{esc\(target\)\}<\/td><td>\$\{esc\(row\.detail \?\? '—'\)\}<\/td>/);
  });

  it('ships both locales for the audit keys', () => {
    for (const key of ['access.auditTitle', 'access.auditTime', 'access.auditAction', 'access.auditTarget', 'access.auditDetail', 'access.auditLoaded']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('creates and deletes controllers through the devices endpoint', () => {
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/devices'\)\.catch/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/devices', \{\s*method: 'POST'/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/devices\/\$\{id\}`, \{ method: 'DELETE' \}\)/);
    expect(appSource).toMatch(/\$\('access-device-form'\)\.addEventListener\('submit', addAccessDevice\)/);
    expect(appSource).toMatch(/closest\('\[data-access-device-del\]'\)/);
    expect(appSource).toMatch(/access\.deviceNeedName/);
  });

  it('creates and deletes doors through the doors endpoint', () => {
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/doors', \{\s*method: 'POST'/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/doors\/\$\{id\}`, \{ method: 'DELETE' \}\)/);
    expect(appSource).toMatch(/\$\('access-door-new-form'\)\.addEventListener\('submit', addAccessDoor\)/);
    expect(appSource).toMatch(/closest\('\[data-access-door-del\]'\)/);
    expect(appSource).toMatch(/access\.doorNeedDevice/);
    expect(appSource).toMatch(/access\.doorNeedAddress/);
    expect(appSource).toMatch(/access\.doorNeedName/);
    expect(appSource).toMatch(/access\.doorCreateFailed/);
    expect(appSource).toMatch(/access\.doorDeleteFailed/);
  });

  it('escapes controller and door fields and ships both locales', () => {
    expect(appSource).toMatch(/<td>\$\{esc\(accessDeviceName\(d\.deviceId\)\)\}<\/td>/);
    expect(appSource).toMatch(/data-access-device-del="\$\{esc\(d\.id\)\}"/);
    expect(appSource).toMatch(/data-access-door-del="\$\{esc\(d\.id\)\}"/);
    expect(appSource).toMatch(/<option value="\$\{esc\(d\.id\)\}">\$\{esc\(d\.name\)\}<\/option>/);
    for (const key of ['access.devicesTitle', 'access.addDevice', 'access.addDoor', 'access.doorDeleteFailed']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('edits a controller through the devices endpoint', () => {
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/devices\/\$\{accessDeviceId\}`, \{\s*method: 'PATCH'/);
    expect(appSource).toMatch(/\$\('access-device-edit-form'\)\.addEventListener\('submit', saveAccessDevice\)/);
    expect(appSource).toMatch(/closest\('\[data-access-device-edit\]'\)/);
    expect(appSource).toMatch(/\$\('access-device-edit-poll'\)\.value = String\(device\.pollMs \?\? 500\)/);
    expect(appSource).toMatch(/\$\('access-device-edit-enabled'\)\.checked = !!device\.enabled/);
  });

  it('validates controller edits and reports failures', () => {
    expect(appSource).toMatch(/access\.deviceNeedSelect/);
    expect(appSource).toMatch(/access\.deviceNeedName/);
    expect(appSource).toMatch(/access\.deviceFailed/);
    expect(appSource).toMatch(/access\.deviceSaved/);
  });

  it('ships both locales for the controller edit keys', () => {
    for (const key of ['access.deviceEditTitle', 'access.devicePoll', 'access.deviceTimeout', 'access.deviceEnabled', 'access.saveDevice', 'access.deviceSaved', 'access.deviceNeedSelect']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('patches door name, direction and enabled with the binding settings', () => {
    expect(appSource).toMatch(/defaultDirection: \$\('access-door-edit-direction'\)\.value/);
    expect(appSource).toMatch(/enabled: \$\('access-door-edit-enabled'\)\.checked/);
    expect(appSource).toMatch(/\$\('access-door-edit-name'\)\.value = door\.name \?\? ''/);
    expect(appSource).toMatch(/\$\('access-door-edit-direction'\)\.value = door\.defaultDirection === 'Out' \? 'Out' : 'In'/);
    expect(appSource).toMatch(/\$\('access-door-edit-enabled'\)\.checked = !!door\.enabled/);
    expect(indexSource).toMatch(/id="access-door-edit-name"/);
    expect(indexSource).toMatch(/id="access-door-edit-direction"/);
    expect(indexSource).toMatch(/id="access-door-edit-enabled"/);
  });

  it('blocks saving a door with an empty name', () => {
    expect(appSource).toMatch(/const name = \$\('access-door-edit-name'\)\.value\.trim\(\);/);
    expect(appSource).toMatch(/if \(!name\) \{\s*msg\.textContent = t\('access\.doorNeedName'\);/);
  });

  it('ships both locales for the door edit keys', () => {
    for (const key of ['access.doorName', 'access.direction', 'access.dirIn', 'access.dirOut', 'access.deviceEnabled', 'access.doorNeedName']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('shows and edits the door open time in seconds', () => {
    expect(appSource).toMatch(/<td>\$\{esc\(d\.openSeconds\)\}<\/td>/);
    expect(indexSource).toMatch(/id="access-door-edit-open-seconds"/);
    expect(appSource).toMatch(/\$\('access-door-edit-open-seconds'\)\.value = String\(door\.openSeconds \?\? 5\)/);
    expect(appSource).toMatch(/openSeconds,/);
    expect(appSource).toMatch(/access\.openSecondsRange/);
  });

  it('ships both locales for the open time keys', () => {
    for (const key of ['access.openSeconds', 'access.openSecondsRange']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('opens a door from the access page and shows the revert time', () => {
    expect(appSource).toMatch(/data-access-door-open="\$\{esc\(d\.id\)\}"/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/doors\/\$\{id\}\/open`, \{ method: 'POST' \}\)/);
    expect(appSource).toMatch(/access\.doorOpenedReverts/);
    expect(appSource).toMatch(/access\.doorOpenFailed/);
    expect(appSource).toMatch(/closest\('\[data-access-door-open\]'\)/);
  });

  it('ships both locales for the open door keys', () => {
    for (const key of ['access.openDoor', 'access.doorOpenedReverts', 'access.doorOpenFailed']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('sends the optional open reason with the door open request', () => {
    // §181：有填原因才帶 JSON body；沒填維持原本不帶 body 的 POST。
    expect(indexSource).toMatch(/id="access-door-open-reason"/);
    expect(appSource).toContain("$('access-door-open-reason')");
    expect(appSource).toContain("body: JSON.stringify({ reason })");
    expect(appSource).toContain("method: 'POST',");
    for (const key of ['access.openReason', 'access.openReasonPh']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('shows a clear permission message when the API returns 403', () => {
    expect(appSource).toMatch(/async function failureText\(resp\)/);
    expect(appSource).toMatch(/errorLine\(info, resp\.status, String\(resp\.status\)\)/);
    expect(appSource).toMatch(/reason: await failureText\(resp\)/);
    // 不再有把狀態碼直接丟給使用者的寫法。
    expect(appSource).not.toMatch(/reason: resp\.status/);
    expect(appSource).not.toMatch(/info\?\.error \?\? resp\.status/);
  });

  it('ships both locales for the permission message', () => {
    const matches = i18nSource.split(`'state.forbidden':`).length - 1;
    expect(matches).toBe(2);
  });

  it('shows heartbeat status columns for controllers and card readers', () => {
    expect(indexSource).toMatch(/data-i18n="access\.heartbeat"/);
    expect(appSource).toMatch(/async function refreshAccessHeartbeats\(\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/heartbeats'\)/);
    expect(appSource).toMatch(/accessHeartbeatText\('device', d\.id\)/);
    expect(appSource).toMatch(/accessHeartbeatText\('door', d\.id\)/);
    expect(appSource).toMatch(/await refreshAccessHeartbeats\(\);\s*renderAccessDevices\(\);/);
    expect(appSource).toMatch(/await refreshAccessHeartbeats\(\);\s*renderAccessDoors\(\);/);
  });

  it('ships both locales for the heartbeat keys', () => {
    for (const key of ['access.heartbeat', 'access.heartbeatOnline', 'access.heartbeatOffline', 'access.heartbeatUnknown']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('binds a door to a camera channel for card event recording', () => {
    expect(indexSource).toMatch(/id="access-door-camera"/);
    expect(appSource).toMatch(/\$\('access-door-camera'\)/);
    expect(appSource).toMatch(/access\.cameraNone/);
    expect(appSource).toMatch(/cameraChannelId: camera === '' \? null : Number\(camera\)/);
    for (const key of ['access.camera', 'access.cameraNone']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('polls heartbeats every 5 seconds while the access page is open', () => {
    expect(appSource).toMatch(/const ACCESS_HEARTBEAT_POLL_MS = 5000;/);
    expect(appSource).toMatch(/function scheduleAccessHeartbeatPoll\(\)/);
    expect(appSource).toMatch(/accessHeartbeatTimer = window\.setTimeout\(/);
    expect(appSource).toMatch(/!document\.hidden && !\$\('panel-access'\)\?\.hidden/);
    expect(appSource).toMatch(/function updateAccessHeartbeatCells\(\)/);
    expect(appSource).toMatch(/data-access-heartbeat-kind="device"/);
    expect(appSource).toMatch(/data-access-heartbeat-kind="door"/);
    expect(appSource).toMatch(/scheduleAccessHeartbeatPoll\(\);/);
  });

  it('lets the heartbeat threshold be configured from the settings page', () => {
    expect(indexSource).toMatch(/id="set-access-heartbeat-missed"[^>]*min="1"[^>]*max="20"/);
    expect(appSource).toMatch(/\$\('set-access-heartbeat-missed'\)\.value = String\(card\.accessHeartbeatMissed\)/);
    expect(appSource).toMatch(/accessHeartbeatMissed: Number\(\$\('set-access-heartbeat-missed'\)\.value\)/);
    const matches = i18nSource.split(`'setting.accessHeartbeatMissed':`).length - 1;
    expect(matches).toBe(2);
  });

  it('shows the weekly schedule for the selected door', () => {
    expect(indexSource).toMatch(/id="access-door-schedule"/);
    expect(appSource).toMatch(/async function loadAccessDoorSchedule\(id\)/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/doors\/\$\{id\}\/schedule`\)/);
    expect(appSource).toMatch(/function formatWeeklyLines\(windows\)/);
    expect(appSource).toMatch(/access\.crossesMidnight/);
    expect(appSource).toMatch(/access\.continuedFromPrevious/);
    expect(appSource).toMatch(/fire\(loadAccessDoorSchedule\(door\.id\)\);/);
    expect(appSource).toMatch(/fire\(loadAccessDoorSchedule\(accessDoorId\)\);/);
    for (const key of [
      'access.scheduleTitle',
      'access.scheduleEmpty',
      'access.scheduleNoGroup',
      'access.scheduleFreeTitle',
      'access.crossesMidnight',
      'access.continuedFromPrevious',
      'access.weekday0',
      'access.weekday6',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('syncs reader clocks with the host and edits clock offset', () => {
    expect(indexSource).toMatch(/id="access-door-clock-offset"/);
    expect(indexSource).toMatch(/id="access-timesync-all"/);
    expect(appSource).toMatch(/async function syncAccessDoor\(id\)/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/doors\/\$\{id\}\/time-sync`/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/time-sync', \{ method: 'POST' \}\)/);
    expect(appSource).toMatch(/clockOffsetSeconds: clockOffset/);
    expect(appSource).toMatch(/data-access-door-sync="\$\{esc\(d\.id\)\}"/);
    for (const key of [
      'access.clockOffset',
      'access.clockOffsetRange',
      'access.timeSync',
      'access.timeSyncAll',
      'access.timeSynced',
      'access.timeSyncAllDone',
      'access.timeSyncFailed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('manages interlock groups and their member doors', () => {
    expect(indexSource).toMatch(/id="access-interlock-form"/);
    expect(indexSource).toMatch(/id="access-interlocks"/);
    expect(indexSource).toMatch(/id="access-interlock-door-form"/);
    expect(indexSource).toMatch(/id="access-interlock-group-select"/);
    expect(indexSource).toMatch(/id="access-interlock-door-select"/);
    expect(appSource).toMatch(/async function refreshAccessInterlockGroups\(\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/interlock-groups'\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/interlock-groups', \{\s*method: 'POST'/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/interlock-groups\/\$\{id\}`, \{ method: 'DELETE' \}\)/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/interlock-groups\/\$\{groupId\}\/doors`, \{\s*method: 'POST'/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/interlock-groups\/\$\{groupId\}\/doors\/\$\{doorId\}`, \{ method: 'DELETE' \}\)/);
    expect(appSource).toMatch(/data-access-interlock-del="\$\{esc\(g\.id\)\}"/);
    expect(indexSource).toMatch(/id="access-interlock-remove-door"/);
    expect(appSource).toMatch(/\$\('access-interlock-remove-door'\)\.addEventListener\('click'/);
    expect(appSource).toMatch(/fire\(refreshAccessInterlockGroups\(\)\);/);
    for (const key of [
      'access.interlockTitle',
      'access.interlockName',
      'access.interlockMembers',
      'access.interlockGroup',
      'access.interlockDoor',
      'access.addInterlock',
      'access.addInterlockDoor',
      'access.removeInterlockDoor',
      'access.interlocksLoaded',
      'access.interlockAdded',
      'access.interlockDeleted',
      'access.interlockDoorAdded',
      'access.interlockDoorRemoved',
      'access.interlockNeedName',
      'access.interlockNeedGroup',
      'access.interlockFailed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('queries access events with filters and exports CSV', () => {
    expect(indexSource).toMatch(/id="access-events-form"/);
    expect(indexSource).toMatch(/id="access-events-from"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="access-events-to"[^>]*type="datetime-local"/);
    expect(indexSource).toMatch(/id="access-events-door"/);
    expect(indexSource).toMatch(/id="access-events-card"/);
    expect(indexSource).toMatch(/id="access-events-granted"/);
    expect(indexSource).toMatch(/id="access-events-export"/);
    expect(indexSource).toMatch(/id="access-events"/);
    expect(appSource).toMatch(/async function refreshAccessEvents\(\)/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/door\/events\?\$\{accessEventsQuery\(\)\}`\)/);
    expect(appSource).toMatch(/params\.set\('from', new Date\(from\)\.toISOString\(\)\)/);
    expect(appSource).toMatch(/params\.set\('to', new Date\(to\)\.toISOString\(\)\)/);
    expect(appSource).toMatch(/params\.set\('doorId', doorId\)/);
    expect(appSource).toMatch(/params\.set\('card', card\)/);
    expect(appSource).toMatch(/params\.set\('granted', granted\)/);
    expect(appSource).toMatch(/function rawHex\(raw\)/);
    expect(appSource).toMatch(/function accessEventsCsv\(\)/);
    expect(appSource).toContain("link.download = exportFileName('access-events', accessEventsFormParams(), exportTimestamp());");
    expect(appSource).toMatch(/fire\(refreshAccessEvents\(\)\);/);
    expect(appSource).toMatch(/\$\('access-events-export'\)\.addEventListener\('click', exportAccessEventsCsv\)/);
    for (const key of [
      'access.eventsTitle',
      'access.eventsFrom',
      'access.eventsTo',
      'access.eventsDoor',
      'access.eventsAllDoors',
      'access.eventsGranted',
      'access.eventsGrantedAll',
      'access.eventsGrantedYes',
      'access.eventsGrantedNo',
      'access.eventsLimit',
      'access.eventsLoad',
      'access.eventsExport',
      'access.eventsTime',
      'access.eventsDirection',
      'access.eventsReason',
      'access.eventsRaw',
      'access.eventsLoaded',
      'access.eventsEmpty',
      'access.eventsExported',
      'access.eventsFailed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('edits an existing card through the PATCH endpoint', () => {
    expect(indexSource).toMatch(/id="access-card-edit-form"/);
    expect(indexSource).toMatch(/id="access-card-edit-no"/);
    expect(indexSource).toMatch(/id="access-card-edit-name"/);
    expect(indexSource).toMatch(/id="access-card-edit-from"[^>]*type="date"/);
    expect(indexSource).toMatch(/id="access-card-edit-to"[^>]*type="date"/);
    expect(indexSource).toMatch(/id="access-card-edit-enabled"/);
    expect(appSource).toMatch(/function selectAccessCard\(id\)/);
    expect(appSource).toMatch(/async function saveAccessCard\(event\)/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/cards\/\$\{encodeURIComponent\(accessCardId\)\}`, \{\s*method: 'PATCH'/);
    expect(appSource).toMatch(/validFromUtc: from \? new Date\(from\)\.toISOString\(\) : ''/);
    expect(appSource).toMatch(/validToUtc: to \? new Date\(to\)\.toISOString\(\) : ''/);
    expect(appSource).toMatch(/data-access-card-edit="\$\{esc\(c\.id\)\}"/);
    expect(appSource).toMatch(/\$\('access-card-edit-form'\)\.addEventListener\('submit', saveAccessCard\)/);
    for (const key of [
      'access.cardEnabled',
      'access.saveCard',
      'access.cardUpdated',
      'access.cardUpdateFailed',
      'access.cardNeedSelect',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('shows card expiry state and configures warning days', () => {
    expect(indexSource).toMatch(/data-i18n="access.expiryState"/);
    expect(indexSource).toMatch(/id="set-access-card-expiry-days"[^>]*min="1"[^>]*max="365"/);
    expect(appSource).toMatch(/function accessExpiryLabel\(card\)/);
    expect(appSource).toMatch(/card\.expiryState === 'expired'/);
    expect(appSource).toMatch(/card\.expiryState === 'expiring'/);
    expect(appSource).toMatch(/\$\{esc\(accessExpiryLabel\(c\)\)\}/);
    expect(appSource).toMatch(/\$\('set-access-card-expiry-days'\)\.value = String\(card\.accessCardExpiryDays\)/);
    expect(appSource).toMatch(/accessCardExpiryDays: Number\(\$\('set-access-card-expiry-days'\)\.value\)/);
    expect(libSource).toMatch(/accessCardExpiryDays: Number\(r\.accessCardExpiryDays/);
    for (const key of [
      'access.expiryState',
      'access.expiryExpiring',
      'access.expiryExpired',
      'setting.accessCardExpiryDays',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('schedules auto open per time group on doors', () => {
    expect(indexSource).toMatch(/data-i18n="access.autoOpen"/);
    expect(indexSource).toMatch(/id="access-door-auto-open"/);
    expect(appSource).toMatch(/function accessAutoOpenLabel\(door\)/);
    expect(appSource).toMatch(/door\.autoOpenActive/);
    expect(appSource).toMatch(/access\.autoOpenActive/);
    expect(appSource).toMatch(/autoOpenGroupId: autoOpenGroup === '' \? 0 : Number\(autoOpenGroup\)/);
    expect(appSource).toMatch(/\$\('access-door-auto-open'\)/);
    for (const key of ['access.autoOpen', 'access.autoOpenNone', 'access.autoOpenActive']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('triggers, lists and releases emergency release from the access page', () => {
    expect(indexSource).toMatch(/id="access-emergency-form"/);
    expect(indexSource).toMatch(/id="access-emergency-scope"/);
    expect(indexSource).toMatch(/id="access-emergency-group"/);
    expect(indexSource).toMatch(/id="access-emergency-refresh"/);
    expect(indexSource).toMatch(/id="access-emergency-active"/);
    expect(indexSource).toMatch(/id="access-emergency-release-all"/);
    expect(appSource).toMatch(/async function refreshAccessEmergencyActive\(\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/emergency'\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/emergency', \{\s*method: 'POST'/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/emergency\/release', \{\s*method: 'POST'/);
    expect(appSource).toMatch(/data-access-emergency-release="\$\{esc\(r\.id\)\}"/);
    expect(appSource).toMatch(/function accessEmergencyScopeLabel\(scope\)/);
    expect(appSource).toMatch(/fire\(refreshAccessEmergencyActive\(\)\);/);
    for (const key of [
      'access.emergencyTitle',
      'access.emergencyScope',
      'access.emergencyScopeAll',
      'access.emergencyScopeGroup',
      'access.emergencyGroup',
      'access.emergencyTrigger',
      'access.emergencyRelease',
      'access.emergencyReleaseAll',
      'access.emergencyTriggered',
      'access.emergencySource',
      'access.emergencyLoaded',
      'access.emergencyNone',
      'access.emergencyDone',
      'access.emergencyAlreadyActive',
      'access.emergencyReleased',
      'access.emergencyNeedGroup',
      'access.emergencyFailed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('deletes time groups and timezones and surfaces reference conflicts', () => {
    expect(appSource).toMatch(/data-access-group-del="\$\{esc\(g\.id\)\}"/);
    expect(appSource).toMatch(/data-access-zone-del="\$\{esc\(z\.id\)\}"/);
    expect(appSource).toMatch(/async function deleteAccessGroup\(id\)/);
    expect(appSource).toMatch(/async function deleteAccessZone\(id\)/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/time-groups\/\$\{id\}`, \{ method: 'DELETE' \}\)/);
    expect(appSource).toMatch(/apiRaw\(`\/api\/access\/timezones\/\$\{id\}`, \{ method: 'DELETE' \}\)/);
    expect(appSource).toMatch(/closest\('\[data-access-group-del\]'\)/);
    expect(appSource).toMatch(/closest\('\[data-access-zone-del\]'\)/);
    expect(appSource).toMatch(/access\.groupDeleteFailed/);
    expect(appSource).toMatch(/access\.zoneDeleteFailed/);
    for (const key of [
      'access.groupDeleted',
      'access.groupDeleteFailed',
      'access.zoneDeleted',
      'access.zoneDeleteFailed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('imports and exports cards as CSV', () => {
    expect(indexSource).toMatch(/id="access-cards-bulk"/);
    expect(indexSource).toMatch(/id="access-cards-import-file"[^>]*type="file"[^>]*accept="\.csv,text\/csv"/);
    expect(indexSource).toMatch(/id="access-cards-import-csv"/);
    expect(indexSource).toMatch(/id="access-cards-import"/);
    expect(indexSource).toMatch(/id="access-cards-export"/);
    expect(appSource).toMatch(/async function importAccessCards\(\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/cards\/import', \{\s*method: 'POST'/);
    expect(appSource).toMatch(/async function loadAccessCardsCsvFile\(event\)/);
    expect(appSource).toMatch(/await file\.text\(\)/);
    expect(appSource).toMatch(/function exportAccessCardsCsv\(\)/);
    expect(appSource).toContain("link.download = stampedCsvName('access-cards');");
    expect(appSource).toMatch(/access\.importErrorLine/);
    expect(appSource).toMatch(/access\.importMoreErrors/);
    for (const key of [
      'access.importCsv',
      'access.importCsvLabel',
      'access.importCsvPh',
      'access.importRun',
      'access.exportCards',
      'access.importFileLoaded',
      'access.importEmpty',
      'access.importDone',
      'access.importFailed',
      'access.importErrorLine',
      'access.importMoreErrors',
      'access.exportCardsEmpty',
      'access.exportCardsDone',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('toggles denied card swipe notifications in settings', () => {
    expect(indexSource).toMatch(/type="checkbox" id="set-access-denied-notify"/);
    expect(appSource).toMatch(/\$\('set-access-denied-notify'\)\.checked = !!card\.accessDeniedNotify/);
    expect(appSource).toMatch(/accessDeniedNotify: \$\('set-access-denied-notify'\)\.checked/);
    expect(libSource).toMatch(/accessDeniedNotify: Boolean\(r\.accessDeniedNotify/);
    const matches = i18nSource.split(`'setting.accessDeniedNotify':`).length - 1;
    expect(matches).toBe(2);
  });

  it('wires anti-passback and repeat-card settings into door settings and evaluation', () => {
    expect(indexSource).toMatch(/id="access-door-anti-passback"/);
    expect(indexSource).toMatch(/id="access-door-repeat-card"[^>]*aria-label="Repeat card seconds"/);
    expect(appSource).toContain("fillAccessSelect($('access-door-repeat-card'), rangeValues(0, 60));");
    expect(indexSource).toMatch(/id="access-eval-direction"/);
    expect(indexSource).toMatch(/id="access-eval-record"/);
    expect(appSource).toMatch(/antiPassbackMode,\s*repeatCardSeconds,/);
    expect(appSource).toMatch(/direction: direction \|\| null, record/);
    expect(appSource).toMatch(/access\.antiPassbackMulti/);
    expect(appSource).toMatch(/access\.repeatCardRange/);
    for (const key of [
      'access.antiPassback',
      'access.antiPassbackOff',
      'access.antiPassbackSingle',
      'access.antiPassbackMulti',
      'access.repeatCard',
      'access.repeatCardRange',
      'access.evalDirection',
      'access.evalDirectionNone',
      'access.evalRecord',
      'access.evalRecorded',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('shows the access overview and interlock state on the access page', () => {
    expect(indexSource).toMatch(/id="access-overview"/);
    expect(indexSource).toMatch(/id="access-ov-devices"/);
    expect(indexSource).toMatch(/id="access-ov-doors"/);
    expect(indexSource).toMatch(/id="access-ov-interlock"/);
    expect(indexSource).toMatch(/id="access-ov-emergency"/);
    expect(indexSource).toMatch(/id="access-ov-autoopen"/);
    expect(indexSource).toMatch(/id="access-ov-cards"/);
    expect(indexSource).toMatch(/id="access-ov-today"/);
    expect(indexSource).toMatch(/id="access-overview-refresh"/);
    expect(indexSource).toMatch(/data-i18n="access.interlockState"/);
    expect(appSource).toMatch(/async function refreshAccessOverview\(\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/overview'\)/);
    expect(appSource).toMatch(/async function refreshAccessInterlockStatus\(\)/);
    expect(appSource).toMatch(/apiRaw\('\/api\/access\/interlock-status'\)/);
    expect(appSource).toMatch(/fire\(refreshAccessOverview\(\)\);/);
    expect(appSource).toMatch(/fire\(refreshAccessInterlockStatus\(\)\);/);
    expect(appSource).toMatch(/access\.interlockActive/);
    for (const key of [
      'access.overviewTitle',
      'access.ovDevices',
      'access.ovDoors',
      'access.ovInterlock',
      'access.ovEmergency',
      'access.ovAutoOpen',
      'access.ovCards',
      'access.ovToday',
      'access.ovOnlineValue',
      'access.ovCardsValue',
      'access.ovTodayValue',
      'access.ovLoaded',
      'access.ovFailed',
      'access.interlockState',
      'access.interlockActive',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('shows the attendance report form and table on the access page', () => {
    expect(indexSource).toMatch(/id="access-attendance-form"/);
    expect(indexSource).toMatch(/id="access-attendance-from"/);
    expect(indexSource).toMatch(/id="access-attendance-to"/);
    expect(indexSource).toMatch(/id="access-attendance"/);
    expect(indexSource).toMatch(/id="access-attendance-msg"/);
    expect(appSource).toContain('async function loadAccessAttendance(event)');
    expect(appSource).toContain('apiRaw(`/api/access/attendance${query');
    expect(appSource).toContain("addEventListener('submit', loadAccessAttendance)");
    expect(appSource).toContain('access.attendanceLoaded');
    for (const key of [
      'access.attendanceTitle',
      'access.attendanceFrom',
      'access.attendanceTo',
      'access.attendanceLoad',
      'access.attendanceFailed',
      'access.attendanceLoaded',
      'access.attDate',
      'access.attFirstIn',
      'access.attLastOut',
      'access.attIn',
      'access.attOut',
      'access.attDenied',
      'access.attSpan',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('shows the per-card attendance summary and exports CSV', () => {
    // §180：依卡彙總表與日明細／依卡彙總兩顆 CSV 匯出鈕。
    expect(indexSource).toMatch(/id="access-attendance-cards"/);
    expect(indexSource).toMatch(/id="access-attendance-export-days"/);
    expect(indexSource).toMatch(/id="access-attendance-export-cards"/);
    expect(appSource).toContain('async function exportAccessAttendanceCsv(part)');
    expect(appSource).toContain('apiRaw(`/api/access/attendance/csv?${params.toString()}`)');
    expect(appSource).toContain("exportAccessAttendanceCsv('days')");
    expect(appSource).toContain("exportAccessAttendanceCsv('cards')");
    expect(appSource).toContain("$('access-attendance-cards')");
    expect(appSource).toContain('access.attendanceExported');
    for (const key of [
      'access.attTotalSpan',
      'access.attDays',
      'access.attExportDays',
      'access.attExportCards',
      'access.attendanceExported',
      'access.attendanceExportFailed',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('batches card actions from the access page', () => {
    // §183：勾選欄、全選、批次操作列（啟用／停用／延長／刪除＋延長天數）。
    expect(indexSource).toMatch(/id="access-cards-select-all"/);
    expect(indexSource).toMatch(/id="access-cards-batch"/);
    expect(indexSource).toMatch(/id="access-cards-batch-days"/);
    expect(indexSource).toMatch(/id="access-cards-batch-enable"/);
    expect(indexSource).toMatch(/id="access-cards-batch-disable"/);
    expect(indexSource).toMatch(/id="access-cards-batch-extend"/);
    expect(indexSource).toMatch(/id="access-cards-batch-delete"/);
    expect(indexSource).toMatch(/id="access-cards-batch-msg"/);
    expect(appSource).toContain('data-access-card-check="${esc(c.id)}"');
    expect(appSource).toContain('async function batchAccessCards(action)');
    expect(appSource).toContain("apiRaw('/api/access/cards/batch'");
    expect(appSource).toContain("batchAccessCards('enable')");
    expect(appSource).toContain("batchAccessCards('disable')");
    expect(appSource).toContain("batchAccessCards('extend')");
    expect(appSource).toContain("batchAccessCards('delete')");
    expect(appSource).toContain('payload.days = Number');
    for (const key of [
      'access.selectAll',
      'access.selectCard',
      'access.batchExtendDays',
      'access.batchEnable',
      'access.batchDisable',
      'access.batchExtend',
      'access.batchDelete',
      'access.batchNeedSelect',
      'access.batchFailed',
      'access.batchDone',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('shows and saves the scheduled time sync settings', () => {
    // §184：設定頁的定期自動對時開關、間隔小時與偏差門檻；lib 正規化與雙語鍵。
    expect(indexSource).toMatch(/id="set-access-timesync-enabled"/);
    expect(indexSource).toMatch(/id="set-access-timesync-interval"/);
    expect(indexSource).toMatch(/id="set-access-timesync-max-offset"/);
    expect(appSource).toContain("$('set-access-timesync-enabled').checked = !!card.accessTimeSyncEnabled");
    expect(appSource).toContain("$('set-access-timesync-interval').value = String(card.accessTimeSyncIntervalHours)");
    expect(appSource).toContain("$('set-access-timesync-max-offset').value = String(card.accessTimeSyncMaxOffsetSeconds)");
    expect(appSource).toContain("accessTimeSyncEnabled: $('set-access-timesync-enabled').checked");
    expect(appSource).toContain("accessTimeSyncIntervalHours: Number($('set-access-timesync-interval').value)");
    expect(appSource).toContain("accessTimeSyncMaxOffsetSeconds: Number($('set-access-timesync-max-offset').value)");
    expect(libSource).toContain('accessTimeSyncEnabled: Boolean(r.accessTimeSyncEnabled ?? r.AccessTimeSyncEnabled ?? false)');
    expect(libSource).toContain('accessTimeSyncIntervalHours: Number(r.accessTimeSyncIntervalHours ?? r.AccessTimeSyncIntervalHours ?? 24)');
    expect(libSource).toContain('accessTimeSyncMaxOffsetSeconds: Number(r.accessTimeSyncMaxOffsetSeconds ?? r.AccessTimeSyncMaxOffsetSeconds ?? 300)');
    for (const key of [
      'setting.accessTimeSyncEnabled',
      'setting.accessTimeSyncIntervalHours',
      'setting.accessTimeSyncMaxOffsetSeconds',
    ]) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('draws the access stats bar chart from bucketed totals', () => {
    // §186：統計區塊下有長條圖容器（比例條＋最近 24 個分桶的堆疊長條），純前端用 /api/access/stats 的分桶資料畫。
    expect(indexSource).toMatch(/id="access-stats-chart"/);
    expect(indexSource).toMatch(/id="access-stats-ratio"/);
    expect(indexSource).toMatch(/id="access-stats-bars"/);
    expect(indexSource).toMatch(/role="img"[^>]*data-i18n-attr="aria-label:access.chartLabel"/);
    expect(appSource).toContain('function renderAccessStatsChart(buckets)');
    expect(appSource).toContain('renderAccessStatsChart(stats.buckets ?? [])');
    expect(appSource).toContain('buckets.slice(-24)');
    expect(appSource).toContain("t('access.chartBarTitle'");
    expect(appSource).toContain("t('access.chartEmpty')");
    expect(appSource).toContain('stack.style.height');
    expect(appSource).toContain('ok.style.flexGrow');
    expect(appSource).toContain('bad.style.flexGrow');
    // 文字一律 textContent（不組 HTML 字串，分桶 key 不進 innerHTML）。
    expect(appSource).toContain('label.textContent = String(b.key');
    expect(appSource).toContain('empty.textContent = t(\'access.chartEmpty\')');
    // 樣式在 styles.css（CSP style-src 'self'，不用 inline style 屬性）。
    expect(cssSource).toContain('.stats-bars');
    expect(cssSource).toContain('.stats-bar-granted');
    expect(cssSource).toContain('.stats-bar-denied');
    for (const key of ['access.chartLabel', 'access.chartEmpty', 'access.chartBarTitle']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('streams live access events over the websocket', () => {
    // §187：刷卡記錄表有即時狀態列，開門禁頁時連 /api/access/events/ws，新事件插到最前面。
    expect(indexSource).toMatch(/id="access-events-live"[^>]*aria-live="polite"/);
    expect(appSource).toContain('function connectAccessEvents()');
    expect(appSource).toContain('/api/access/events/ws?key=');
    expect(appSource).toContain('connectAccessEvents();');
    expect(appSource).toContain('accessEventSocket?.close();');
    expect(appSource).toContain('accessEvents = [msg, ...accessEvents].slice(0, 200)');
    expect(appSource).toContain("t(online ? 'access.liveOn' : 'access.liveOff')");
    expect(appSource).toContain("t('access.eventsLiveNew'");
    for (const key of ['access.liveOn', 'access.liveOff', 'access.eventsLiveNew']) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });

  it('reports results through aria-live regions', () => {
    expect(indexSource).toMatch(/id="access-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="access-eval-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="access-stats-msg"[^>]*aria-live="polite"/);
  });
});
