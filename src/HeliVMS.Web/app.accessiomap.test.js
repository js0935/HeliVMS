import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

function bodyOf(name) {
  const m = appSource.match(new RegExp(`(?:async )?function ${name}\\([^)]*\\) \\{[\\s\\S]*?\\n\\}`));
  return m ? m[0] : '';
}

describe('門禁 IO 角色與地圖表單（第452節）', () => {
  it('卡機管理頁可設定五種門禁 IO 角色與刷卡觸發器', () => {
    for (const id of [
      'access-door-io-form', 'door-io-sensor', 'door-io-exit', 'door-io-lock', 'door-io-alarm',
      'door-io-beep', 'door-io-active-low', 'door-io-pulse', 'door-io-clear', 'door-io-msg',
      'access-door-trigger-form', 'door-trigger-name', 'door-trigger-event', 'door-trigger-action',
      'door-trigger-channel', 'door-trigger-pulse', 'door-trigger-delay', 'door-trigger-cooldown',
      'door-trigger-enabled', 'door-trigger-update', 'door-trigger-delete', 'door-trigger-test',
      'door-trigger-msg', 'access-door-triggers',
    ]) {
      expect(indexSource, id).toContain(`id="${id}"`);
    }
    expect(indexSource).toMatch(/id="door-io-msg"[^>]*aria-live="polite"/);
    expect(indexSource).toMatch(/id="door-trigger-msg"[^>]*aria-live="polite"/);

    expect(appSource).toContain('const DOOR_IO_ROLES = [');
    expect(appSource).toContain("['door-io-sensor', 'door_sensor'],");
    expect(appSource).toContain("['door-io-beep', 'reader_beep'],");
    expect(appSource).toContain('async function loadAccessIoChannels()');
    expect(appSource).toContain('async function loadDoorIoLinks()');
    expect(appSource).toContain('async function saveDoorIoLinks(event)');
    expect(appSource).toContain('async function clearDoorIoLinks()');
    expect(appSource).toContain('async function loadDoorTriggers()');
    expect(appSource).toContain('async function addDoorTrigger(event)');
    expect(appSource).toContain('async function updateDoorTrigger()');
    expect(appSource).toContain('async function deleteDoorTrigger(id)');
    expect(appSource).toContain('async function testDoorTrigger()');
    expect(appSource).toContain('function doorIoLinksPayload()');
    expect(appSource).toContain('function doorTriggerPayload()');

    expect(appSource).toContain("apiRaw('/api/io/channels')");
    expect(appSource).toContain('`/api/access/doors/${encodeURIComponent(accessDoorId)}/io-links`');
    expect(bodyOf('saveDoorIoLinks')).toContain("method: 'PUT'");
    expect(bodyOf('saveDoorIoLinks')).toContain('body: JSON.stringify(doorIoLinksPayload())');
    expect(bodyOf('clearDoorIoLinks')).toContain('body: JSON.stringify({ links: [] })');
    expect(bodyOf('loadDoorTriggers')).toContain('`/api/access/io-triggers?doorId=${encodeURIComponent(accessDoorId)}`');
    expect(bodyOf('addDoorTrigger')).toContain("apiRaw('/api/access/io-triggers'");
    expect(bodyOf('addDoorTrigger')).toContain("method: 'POST'");
    expect(bodyOf('updateDoorTrigger')).toContain('`/api/access/io-triggers/${encodeURIComponent(accessTriggerId)}`');
    expect(bodyOf('updateDoorTrigger')).toContain("method: 'PUT'");
    expect(bodyOf('deleteDoorTrigger')).toContain("method: 'DELETE'");
    expect(bodyOf('testDoorTrigger')).toContain('`/api/access/io-triggers/${encodeURIComponent(accessTriggerId)}/test`');
    expect(bodyOf('testDoorTrigger')).toContain('JSON.stringify({ doorId: accessDoorId })');

    expect(appSource).toContain("$('access-door-io-form').addEventListener('submit', saveDoorIoLinks);");
    expect(appSource).toContain("$('door-io-clear').addEventListener('click', () => fire(clearDoorIoLinks()));");
    expect(appSource).toContain("$('access-door-trigger-form').addEventListener('submit', addDoorTrigger);");
    expect(appSource).toContain("$('door-trigger-update').addEventListener('click', () => fire(updateDoorTrigger()));");
    expect(appSource).toContain("$('door-trigger-delete').addEventListener('click', () => fire(deleteDoorTrigger()));");
    expect(appSource).toContain("$('door-trigger-test').addEventListener('click', () => fire(testDoorTrigger()));");
    expect(appSource).toContain('fire(loadDoorIoLinks());');
    expect(appSource).toContain('fire(loadDoorTriggers());');
  });

  it('門禁 IO 角色清空與觸發器試運行都接上 API 並顯示結果', () => {
    const clearBody = bodyOf('clearDoorIoLinks');
    expect(clearBody).toContain("for (const [id] of DOOR_IO_ROLES) $(id).value = '0';");
    expect(clearBody).toContain("$('door-io-active-low').checked = false;");
    expect(clearBody).toContain("t('access.ioCleared')");

    const saveBody = bodyOf('saveDoorIoLinks');
    expect(saveBody).toContain("t('access.ioFailed'");
    expect(saveBody).toContain("t('access.ioSaved'");

    const testBody = bodyOf('testDoorTrigger');
    expect(testBody).toContain("t('access.triggerMatched')");
    expect(testBody).toContain("t('access.triggerNotMatched')");
    expect(testBody).toContain("t('access.triggerTestResult'");

    const payload = bodyOf('doorIoLinksPayload');
    expect(payload).toContain("const activeLow = $('door-io-active-low').checked;");
    expect(payload).toContain('if (channelId > 0) {');
    expect(payload).toContain('links.push({ role, ioChannelId: channelId, activeLow, pulseSeconds });');

    const triggerPayload = bodyOf('doorTriggerPayload');
    expect(triggerPayload).toContain("doorId: accessDoorId,");
    expect(triggerPayload).toContain("enabled: $('door-trigger-enabled').checked,");
  });

  it('地圖頁提供地圖選單與關聯線及分區及時間軸表單', () => {
    expect(indexSource).toContain('data-access-target="map"');
    expect(indexSource).toMatch(/data-access-page="map"/);
    for (const id of [
      'access-map-form', 'access-map-select', 'access-map-msg',
      'access-map-link-form', 'map-link-source-kind', 'map-link-source-id',
      'map-link-target-kind', 'map-link-target-id', 'map-link-type', 'map-link-label',
      'access-map-link-msg', 'access-map-links',
      'access-map-zone-form', 'map-zone-name', 'map-zone-kind', 'map-zone-color',
      'map-zone-opacity', 'map-zone-polygon', 'map-zone-door-ids', 'map-zone-io-port-ids',
      'map-zone-update', 'map-zone-clear', 'access-map-zone-msg', 'access-map-zones',
      'map-timeline-limit', 'access-map-timeline-msg', 'access-map-timeline',
    ]) {
      expect(indexSource, id).toContain(`id="${id}"`);
    }
    expect(indexSource).toMatch(/id="access-map-timeline-msg"[^>]*aria-live="polite"/);

    for (const name of [
      'loadAccessMaps', 'loadAccessMapData', 'loadAccessMapLinks', 'addMapLink', 'deleteMapLink',
      'loadAccessMapZones', 'addMapZone', 'updateMapZone', 'deleteMapZone', 'loadAccessMapTimeline',
      'startAccessMapTimelinePolling', 'stopAccessMapTimelinePolling',
    ]) {
      expect(bodyOf(name), name).not.toBe('');
    }
    expect(appSource).toContain("apiRaw('/api/maps')");
    expect(appSource).toContain('`/api/maps/${encodeURIComponent(accessMapId)}/links`');
    expect(appSource).toContain('`/api/maps/${encodeURIComponent(accessMapId)}/links/${encodeURIComponent(id)}`');
    expect(appSource).toContain('`/api/maps/${encodeURIComponent(accessMapId)}/zones`');
    expect(appSource).toContain('`/api/maps/${encodeURIComponent(accessMapId)}/zones/${encodeURIComponent(accessMapZoneId)}`');
    expect(appSource).toContain('`/api/maps/${encodeURIComponent(accessMapId)}/zones/${encodeURIComponent(target)}`');
    expect(appSource).toContain('`/api/maps/${encodeURIComponent(accessMapId)}/timeline?limit=${limit}`');

    expect(appSource).toContain("else if (target === 'map')");
    expect(appSource).toContain('startAccessMapTimelinePolling();');
    expect(appSource).toContain('stopAccessMapTimelinePolling();');
    expect(appSource).toContain('function scheduleAccessMapTimelinePolling()');
    expect(appSource).toContain('const ACCESS_MAP_TIMELINE_INTERVAL_MS = 15000;');
    expect(appSource).toContain('clearTimeout(accessMapTimelineTimer);');

    expect(appSource).toContain("$('access-map-form').addEventListener('submit', (e) => { e.preventDefault(); fire(loadAccessMaps()); });");
    expect(appSource).toContain("$('access-map-link-form').addEventListener('submit', addMapLink);");
    expect(appSource).toContain("$('access-map-zone-form').addEventListener('submit', addMapZone);");
    expect(appSource).toContain("$('map-zone-update').addEventListener('click', () => fire(updateMapZone()));");
    expect(appSource).toContain("$('map-zone-clear').addEventListener('click', () => fire(deleteMapZone()));");
    expect(appSource).toContain('fire(loadAccessMaps());');
  });

  it('門禁 IO 與地圖表單的雙語系鍵齊備', () => {
    const keys = [
      'access.mapNav', 'access.doorIoTitle', 'access.ioRoleSensor', 'access.ioRoleExit',
      'access.ioRoleLock', 'access.ioRoleAlarm', 'access.ioRoleBeep', 'access.ioRoleActiveLow',
      'access.ioRolePulse', 'access.ioRoleApply', 'access.ioRoleClear', 'access.ioNone',
      'access.ioNeedDoor', 'access.ioLoaded', 'access.ioSaved', 'access.ioCleared', 'access.ioFailed',
      'access.triggerTitle', 'access.triggerName', 'access.triggerEvent', 'access.triggerAction',
      'access.triggerChannel', 'access.triggerPulse', 'access.triggerDelay', 'access.triggerCooldown',
      'access.triggerEnabled', 'access.triggerAdd', 'access.triggerUpdate', 'access.triggerDelete',
      'access.triggerTest', 'access.triggerNeedDoor', 'access.triggerPick', 'access.triggerLoaded',
      'access.triggerSaved', 'access.triggerDeleted', 'access.triggerFailed', 'access.triggerTestResult',
      'access.triggerMatched', 'access.triggerNotMatched',
      'access.mapTitle', 'access.mapSelect', 'access.mapRefresh', 'access.mapLoaded', 'access.mapFailed',
      'access.mapNeedMap', 'access.mapLinksTitle', 'access.mapLinkSourceKind', 'access.mapLinkSourceId',
      'access.mapLinkTargetKind', 'access.mapLinkTargetId', 'access.mapLinkType', 'access.mapLinkLabel',
      'access.mapLinkAdd', 'access.mapLinkLoaded', 'access.mapLinkSaved', 'access.mapLinkDeleted',
      'access.mapLinkFailed', 'access.mapKindDoor', 'access.mapKindIoPort', 'access.mapKindDevice',
      'access.mapLinkTypeDoorCamera', 'access.mapLinkTypeDoorIo', 'access.mapLinkTypeIoIo',
      'access.mapLinkTypeTrigger', 'access.mapLinkTypeInterlock',
      'access.mapZonesTitle', 'access.mapZoneName', 'access.mapZoneKind', 'access.mapZoneColor',
      'access.mapZoneOpacity', 'access.mapZonePolygon', 'access.mapZoneDoorIds', 'access.mapZoneIoPortIds',
      'access.mapZoneAdd', 'access.mapZoneUpdate', 'access.mapZoneDelete', 'access.mapZoneEdit',
      'access.mapZoneLoaded', 'access.mapZoneSaved', 'access.mapZoneDeleted', 'access.mapZoneNeedPick',
      'access.mapZoneFailed', 'access.mapZoneKindArea', 'access.mapZoneKindFloor',
      'access.mapZoneKindRestricted', 'access.mapZoneKindEvacuation',
      'access.mapTimelineTitle', 'access.mapTimelineLimit', 'access.mapTimelineLoaded',
      'access.mapTimelineFailed', 'access.mapTimelineTime', 'access.mapTimelineKind',
      'access.mapTimelineRef', 'access.mapTimelineStatus', 'access.mapTimelineDetail',
      'access.mapTimelineKindDoor', 'access.mapTimelineKindAlarm',
    ];
    for (const key of keys) {
      const matches = i18nSource.split(`'${key}':`).length - 1;
      expect(matches, key).toBe(2);
    }
  });
});
