import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)));
const appSource = readFileSync(join(root, 'app.js'), 'utf8');
const indexSource = readFileSync(join(root, 'index.html'), 'utf8');
const i18nSource = readFileSync(join(root, 'i18n.js'), 'utf8');

describe('access redesign P2 (§331): cards permissions and permission groups TG', () => {
  it('adds cards-permissions and permission-groups nav targets backed by blocks', () => {
    for (const target of ['cards-permissions', 'permission-groups']) {
      expect(indexSource).toContain(`data-access-target="${target}"`);
      expect(indexSource).toMatch(new RegExp(`data-access-page="${target}"`));
    }
    expect(indexSource).toContain('id="access-cards-permissions-rows"');
    expect(indexSource).toContain('id="access-permission-groups"');
    expect(indexSource).toContain('id="access-permission-group-form"');
    expect(indexSource).toContain('id="access-pg-members"');
    expect(indexSource).toContain('id="access-pg-matrix"');
    expect(indexSource).toContain('id="access-pg-upload"');
    expect(appSource).toContain("else if (target === 'cards-permissions')");
    expect(appSource).toContain('fire(refreshCardsPermissions());');
    expect(appSource).toContain("else if (target === 'permission-groups')");
    expect(appSource).toContain('fire(loadAccessPermissionGroups());');
  });

  it('wires the permission group endpoints and matrix cells', () => {
    expect(appSource).toContain('async function refreshCardsPermissions()');
    expect(appSource).toContain("apiRaw('/api/access/cards')");
    expect(appSource).toContain("apiRaw('/api/access/employees')");
    expect(appSource).toContain("apiRaw('/api/access/card-floors')");
    expect(appSource).toContain("apiRaw('/api/access/person-doors')");
    expect(appSource).toContain("apiRaw('/api/access/permission-groups'");
    expect(appSource).toContain('`/api/access/permission-groups/${id}/members`');
    expect(appSource).toContain('`/api/access/permission-groups/${id}/matrix`');
    expect(appSource).toContain('`/api/access/permission-groups/${accessPermissionGroupId}/matrix/${doorNo}/${slot}`');
    expect(appSource).toContain('`/api/access/permission-groups/${accessPermissionGroupId}/upload`');
    expect(appSource).toContain('async function toggleAccessPermissionGroupCell(box)');
  });

  it('ships zh-TW and en keys for the new labels', () => {
    const keys = [
      'access.cardsPermissionsTitle',
      'access.permissionGroupsTitle',
      'access.cardValidTo',
      'access.floorCount',
      'access.personDoorCount',
      'access.groupCode',
      'access.groupName',
      'access.groupFloorGroup',
      'access.groupMultiDoor',
      'access.groupLegal',
      'access.groupAllTime',
      'access.groupMembers',
      'access.groupMatrix',
      'access.groupAdd',
      'access.groupSelected',
      'access.groupUpload',
      'access.memberAdd',
      'access.memberPassword',
      'access.groupMatrixTitle',
      'access.matrixDoor',
      'access.matrixAllTime',
    ];
    for (const key of keys) {
      expect(i18nSource.split(`'${key}':`).length - 1).toBe(2);
    }
  });
});
