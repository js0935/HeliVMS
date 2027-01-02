import { applyDom, DEFAULT_LOCALE, locale, setLocale, t } from './i18n.js';
import { createAlertSocket } from './alerts.js';
import { createLiveViewer } from './live.js';
import { apiRaw, clearApiKey, hasAccess, key, readSession, storeSession } from './auth.js';
import {
  buildCentralPlaylistQuery,
  buildPlaylistQuery,
  buildRecordingClock,
  centralChannelRows,
  configCard,
  errorLine,
  esc,
  eventTypeLabel,
  eventRow,
  formatLocalClock,
  formatTimestamp,
  isReadOnly,
  liveChannelIds,
  mseMimeType,
  parseFmp4InitTracks,
  parseFmp4VideoSpan,
  parseM3u8,
  parseWsMessage,
  playbackBufferedFor,
  playbackNeedsSegment,
  playbackRangesAheadToEvict,
  playbackRangesToEvict,
  playbackSeamStart,
  playlistMediaStarts,
  playlistSegmentIndexAt,
  pollGate,
  tx,
} from './lib.js';

const $ = (id) => document.getElementById(id);

/**
 * fire-and-forget：把非同步動作接上錯誤處理（§143）。
 * 以前直接呼叫、不接錯誤——foo 內的 `await resp.json()` 失敗時會變成未處理的 Promise 拒絕，
 * 主控台只看得到一句紅字、面板停在半路。改走這裡至少留下 console.error，且不再有 unhandled rejection。
 */
function fire(promise) {
  Promise.resolve(promise).catch((err) => console.error(err));
}

/**
 * 非 2xx 的使用者訊息（§149）：403 一律顯示「需要管理員權限」而不是裸的狀態碼；
 * 其餘優先用 API 的 error／message，沒有才退回狀態碼。
 */
async function failureText(resp) {
  const info = await resp.json().catch(() => null);
  return errorLine(info, resp.status, String(resp.status));
}
const POLL_MS = 12000; // 授權與健康狀態的輪詢；分頁隱藏或焦點在控制項上時暫停。
// apiRaw / key / session 讀寫都在 auth.js：登入頁與主介面共用同一份 transport 與憑證。

async function api(path, init = {}) {
  const response = await apiRaw(path, init);
  if (!response.ok) {
    // §150：錯誤訊息一律經過 errorLine（403 →「需要管理員權限」、401 →「未登入」），
    // 沒有 JSON 內容才退回「請求失敗（狀態碼）」；不再把「/api/xxx -> 403」這種內部路徑丟給使用者。
    const info = await response.json().catch(() => null);
    const err = new Error(errorLine(info, response.status, t('state.httpFailed', { status: response.status })));
    err.status = response.status;
    throw err;
  }
  return response.json();
}

async function refreshHealth() {
  try {
    const h = await api('/api/health');
    $('health').textContent = `ok · ${h.channels} ch · db ${h.database}`;
    $('health').classList.add('on');
  } catch (err) {
    // §150：api() 已把錯誤轉成可讀訊息（err.message），不要顯示「Error: ...」。
    $('health').textContent = err?.message ?? String(err);
  }
}

async function logout() {
  // 撤銷伺服器端工作階段（M306）：token 一撤銷，帶著它的請求都回 401。
  // best-effort——連不上時仍要清掉本機憑證，伺服器端最終也會因過期而失效。
  try {
    await apiRaw('/api/accounts/logout', { method: 'POST' });
  } catch {
    // 忽略：頁面仍要回到登入頁並清除本機狀態。
  }
  storeSession(null);
  clearApiKey();
  stopLiveView();
  stopSnapshotView();
  window.location.replace('login.html');
}

function updateChrome() {
  const session = readSession();
  const who = $('who');
  who.textContent = session ? `${session.role} · ${session.name ?? ''}`.trim() : t('state.notSignedIn');
  who.classList.toggle('on', Boolean(session));
  $('logout').hidden = !session;
}

/** 通過登入頁之後才啟動需要憑證的輪詢與 WebSocket，未登入時不製造一堆 401。 */
async function enterApp() {
  $('app-shell').hidden = false;
  updateChrome();
  await refreshHealth();
  await refreshLicense();
  await refreshAll();
  if (!alertSocket) connectLive();
  // 沒有選台清單也沒有「開啟」按鈕，進來就先照目前版面開第一批，
  // 否則操作員看到的是一格空畫面，而且不知道該按哪裡才會有影像。
  fire(openLiveView());
}

/** 目前選取的次分頁（group → name）。切主頁籤再回來時要回到操作員最後看的那一頁。 */
const activeSubTab = new Map();

/**
 * 次分頁（主頁內的區段）。
 *
 * 每一組各自獨立：`data-subtab-group` 標在工具列上、`data-subpanel-group` 標在容器上，
 * 切「監看 → 截圖」不會動到設定頁的選取。切換只改可見性與 ARIA，不重建內容，
 * 所以切去截圖再切回來，監看牆上的 WebRTC 會話不會斷。
 */
function showSubTab(group, name) {
  activeSubTab.set(group, name);
  const bar = document.querySelector(`[data-subtab-group="${group}"]`);
  for (const btn of bar?.querySelectorAll('[data-subtab]') ?? []) {
    const on = btn.dataset.subtab === name;
    btn.classList.toggle('active', on);
    btn.setAttribute('aria-selected', String(on));
  }
  const holder = document.querySelector(`[data-subpanel-group="${group}"]`);
  for (const panel of holder?.querySelectorAll('[data-subpanel]') ?? []) {
    panel.hidden = panel.dataset.subpanel !== name;
  }

  // 開啟次分頁才載入它自己的資料：裝置資訊的 /config/usage 會掃錄影目錄
  // （ReconcileUsage），匯出清單則要問一次工作佇列——兩者都不該在別的頁面被輪詢。
  if (group === 'settings' && name === 'info') fire(refreshDeviceInfo());
  if (group === 'playback' && name === 'export') {
    refreshExportSources();
    fire(refreshExports());
  }
}

/** 功能分頁。切換只改可見性與 ARIA 狀態，不重建內容，所以播放中的畫面不會被打斷。 */
function showTab(name) {
  for (const btn of document.querySelectorAll('[data-tab]')) {
    const on = btn.dataset.tab === name;
    btn.classList.toggle('active', on);
    btn.setAttribute('aria-selected', String(on));
  }
  for (const panel of document.querySelectorAll('[data-panel]')) {
    panel.hidden = panel.dataset.panel !== name;
  }
  // 回到主頁時把它自己的次分頁還原：每組只有一個可見，標記如實反映現況。
  for (const [group, sub] of activeSubTab) {
    showSubTab(group, sub);
  }
  // 設定值不隨輪詢重載：每 12 秒覆寫會蓋掉正在編輯的欄位，所以只在開啟設定分頁時載入。
  if (name === 'settings') fire(loadSettings());
  if (name === 'settings') fire(refreshAccounts());
  if (name === 'settings') fire(refreshAudit());
  if (name === 'settings') fire(refreshAlertRules());
  if (name === 'settings') fire(refreshBackupRuns());
  if (name === 'settings') fire(refreshNotifications());
  if (name === 'settings') fire(refreshShares());
  if (name === 'settings') fire(refreshLegalHolds());
  if (name === 'settings') fire(refreshPatrols());
  if (name === 'settings') fire(refreshEvidence());
  if (name === 'settings') fire(refreshAuthProviders());
  if (name === 'settings') fire(loadPosEvents());
  if (name === 'settings') fire(loadDetections());
  if (name === 'settings') fire(refreshSchedules());
  if (name === 'settings') fire(refreshRedactions());
  if (name === 'settings') fire(refreshReplication());
  if (name === 'settings') fire(refreshSmartwallBoard());
  if (name === 'settings') fire(refreshCentral());
  if (name === 'access') {
    connectAccessEvents();
    populateAccessSelects();
    populateAccessDatalists();
    bindAccessNav();
    fire(refreshAccessOverview());
    fire(refreshAccessInterlockStatus());
    fire(refreshAccessCards());
    fire(refreshAccessGroups());
    fire(refreshAccessHolidays());
    fire(refreshAccessSwitchCards());
    fire(refreshAccessDepartments());
    fire(refreshAccessEmployees());
    fire(refreshAccessAlarmTimezones());
    fire(refreshAccessPersonDoors());
    fire(refreshAccessBlockCards());
    fire(refreshAccessElevators());
    fire(refreshAccessFloorRelays());
    fire(refreshAccessDoorElevators());
    fire(refreshAccessAutoClasses());
    fire(refreshAccessZones());
    fire(refreshAccessDoors());
    fire(loadAccessIoChannels());
    fire(loadAccessMaps());
    fire(refreshAccessLinks());
    fire(refreshAccessInterlockGroups());
    fire(refreshAccessEmergencyActive());
    fire(refreshAccessEvents());
    fire(refreshAccessAudit());
    fire(refreshAccessDevices());
    fire(loadAccessBackupSnapshots());
    fire(loadAccessAutoBackup());
    fire(loadAccessCardFloors());
    fire(loadAccessDuressCodes());
    fire(loadAccessVisitors());
    fire(loadAccessVisitorSchedule());
    fire(loadAccessReservations());
    fire(queryAccessAnomalies());
    fire(loadAccessAnomalySchedule());
  }
  if (name === 'events') renderEventsDeepLink(currentEventDeepLinkParams());
}

function bindTabs() {
  for (const btn of document.querySelectorAll('[data-tab]')) {
    btn.addEventListener('click', () => showTab(btn.dataset.tab));
  }
  // 次分頁按鈕只知道自己的 group 與 name，群組由它所屬的工具列決定。
  for (const btn of document.querySelectorAll('[data-subtab]')) {
    btn.addEventListener('click', () => {
      const group = btn.closest('[data-subtab-group]')?.dataset.subtabGroup;
      if (group) showSubTab(group, btn.dataset.subtab);
    });
  }
}

const snapshotViewer = createLiveViewer({ apiRaw, t });

/** 目前格線上的每一格各自一條 WHEP 會話；「停止」一次整批收掉。 */
let liveCells = [];

/**
 * 即時監看的聲音開關。預設靜音：多格監看（最多 25 格）同時出聲只會互相蓋掉，
 * 而瀏覽器的自動播放政策也要求使用者手勢才能出聲——所以由工具列的「聲音」鈕開。
 */
let liveSoundOn = false;

/**
 * 唯讀帳號（viewer）的管理員控制項要停用，而不是等他按了才看到「需要管理員權限」。
 * 後端 `WebRbacMiddleware` 會擋，但畫面上按鈕可按本身就是誤導（操作員會以為壞了）。
 * API 金鑰進來時沒有 session → 不受限（機器等級憑證）。
 */
let readOnly = false;

/** 管理員才有的動作按鈕（不含「讀取」類的按鈕：那些是 GET，viewer 照樣能用）。 */
const ADMIN_ONLY_BUTTON_IDS = [
  'ptz-stop',
  'ptz-home',
  'ptz-preset-save',
  'ptz-preset-update',
  'ptz-preset-goto',
  'ptz-preset-delete',
];

/** 依目前工作階段的角色停用寫入類控制項，並在訊息列說明唯讀。 */
function applyRoleGate() {
  readOnly = isReadOnly(readSession());

  for (const id of ADMIN_ONLY_BUTTON_IDS) {
    const el = $(id);
    if (el) el.disabled = readOnly;
  }

  // 方向盤的按鈕是動態產生的（data-move），整組一次停用。
  for (const el of $('ptz-pad')?.querySelectorAll('button') ?? []) {
    el.disabled = readOnly;
  }

  // 匯出與設定只有「送出」是寫入；欄位本身是讀值，保持可用（停用會看不到目前設定）。
  for (const formId of ['export-form', 'settings-form']) {
    const submit = $(formId)?.querySelector('button[type="submit"]');
    if (submit) submit.disabled = readOnly;
  }

  // IO 繼電器按鈕在 renderIoOutputs 產生；第一次進來時清單還是空的，
  // 所以那裡也會依 readOnly 加 disabled。
  for (const el of $('io-outputs')?.querySelectorAll('[data-io-relay]') ?? []) {
    el.disabled = readOnly;
  }

  if (readOnly) {
    for (const id of ['ptz-msg', 'io-msg', 'export-msg', 'settings-msg']) {
      const el = $(id);
      if (el) el.textContent = t('state.readOnly');
    }
  }
}

/** 套用聲音開關到所有即時畫面（格線與截圖頁）；按鈕的 aria-pressed 跟著更新。 */
function setLiveSound(on) {
  liveSoundOn = Boolean(on);
  const muted = !liveSoundOn;
  for (const { video } of liveCells) video.muted = muted;
  const snap = $('snap-video');
  if (snap) snap.muted = muted;
  // 不把這顆鈕取成區域變數：i18n 契約測試會把「腳本取用的元素」視為由腳本擁有，
  // 因而不准它掛 data-i18n——而這顆鈕的文字是翻譯管的，狀態才是腳本管的。
  $('live-sound')?.setAttribute('aria-pressed', String(liveSoundOn));
}

/**
 * 懸浮 PTZ 的狀態。一次只開一格：ONVIF ContinuousMove 是速度命令，同時讓兩台轉
 * 是安全事故，而不是「多工方便」。profile 按頻道快取，ONVIF 探索很慢且結果不變。
 */
const floatingPtzProfiles = new Map();
let activeFloatingPtz = null;

/**
 * 每次收檔或重新開播都遞增；連續按同一版面時，較早那一輪的協商結果不能回來
 * 覆蓋較新批次的訊息列（症狀是畫面是 5–8、文字還寫 1–4）。
 */
let liveOpenGeneration = 0;

const LIVE_LAYOUTS = [1, 4, 9, 16, 25];

/**
 * 目前版面與第幾批頻道。不再有選台清單與「開啟」按鈕：按幾分割就開幾路，
 * 再按同一個版面就往下一批。頁次用模運算循環，到底自然回到第一批。
 */
let liveLayout = 1;
let livePage = 0;

/** 版面值就是格數，開根號即為每列格數。 */
function liveLayoutCount() {
  return LIVE_LAYOUTS.includes(liveLayout) ? liveLayout : 1;
}

/** 依目前版面與頁次取出這一輪的頻道；不足一整批時就少開幾路。 */
function livePageChannels() {
  const size = liveLayoutCount();
  if (localChannels.length === 0 || size < 1) return [];
  const pages = Math.ceil(localChannels.length / size);
  const page = livePage % pages;
  return liveChannelIds(localChannels.slice(page * size, page * size + size));
}

function channelName(channelId) {
  return localChannels.find((c) => Number(c.id) === channelId)?.name || `#${channelId}`;
}

/**
 * 依版面把格線重畫成 N 格空畫面。每格都有自己的 <video> 與角標，開檔時再逐格
 * 建立 WHEP 會話——切版面時不必保留舊連線，直接重畫最單純。
 */
function renderLiveGrid() {
  const grid = $('live-grid');
  if (!grid) return;
  // 整批重畫會把舊的 overlay DOM 丟掉；先把命令停掉，否則鏡頭會在換版面後繼續轉。
  closeFloatingPtz();
  const count = liveLayoutCount();
  const cols = Math.round(Math.sqrt(count));
  grid.style.gridTemplateColumns = `repeat(${cols}, minmax(0, 1fr))`;
  // 版面按鈕同時是分頁器：讓「現在看的是幾分割」在按鈕上直接看得出來。
  // aria-pressed 讓螢幕閱讀器唸得出目前版面，而不是只靠底色。
  for (const btn of $('live-layout')?.querySelectorAll('[data-layout]') ?? []) {
    const active = Number(btn.dataset.layout) === liveLayout;
    btn.classList.toggle('active', active);
    btn.setAttribute('aria-pressed', String(active));
  }
  // 每一格自帶工具列：全螢幕、截圖、PTZ。動作跟著「那一格」而不是面板的某一頁，
  // 否則按了截圖卻抓到另一台。符號只是提示，真正的名稱放在 aria-label 與 title
  // （螢幕閱讀器唸得出「全螢幕」，唸不出「⛶」）。
  grid.innerHTML = Array.from({ length: count }, () =>
    '<div class="live-cell"><video class="player" autoplay muted playsinline></video>'
    + '<span class="live-cell-label"></span>'
    + '<div class="live-cell-actions">'
    + `<button type="button" class="cell-btn" data-cell-action="fullscreen" title="${tx('cell.fullscreen')}" aria-label="${tx('cell.fullscreen')}">⛶</button>`
    + `<button type="button" class="cell-btn" data-cell-action="snapshot" title="${tx('cell.snapshot')}" aria-label="${tx('cell.snapshot')}">⎙</button>`
    + `<button type="button" class="cell-btn" data-cell-action="ptz" title="${tx('cell.ptz')}" aria-label="${tx('cell.ptz')}">⌖</button>`
    + '</div>'
    // 懸浮控制一開始收起來，按 ⌖ 才出現；它蓋在畫面上而不是另開分頁，
    // 操作員才能一邊看畫面一邊調整鏡頭。方向鍵用 data-ptz-move（不是 PTZ 頁的
    // data-move），避免被 bindPtzPad 的全域綁定攔去控制 PTZ 頁那一台。
    + '<div class="live-ptz" hidden>'
    + '<div class="live-ptz-head">'
    + `<span class="live-ptz-title">${tx('ptz.floating')}</span>`
    + `<button type="button" class="live-ptz-close" data-ptz-action="close" title="${tx('ptz.close')}" aria-label="${tx('ptz.close')}">✕</button>`
    + '</div>'
    + '<div class="ptz-pad">'
    + `<button type="button" class="ptz-btn" data-ptz-move="-1,1,0" title="${tx('ptz.upLeft')}" aria-label="${tx('ptz.upLeft')}">↖</button>`
    + `<button type="button" class="ptz-btn" data-ptz-move="0,1,0" title="${tx('ptz.up')}" aria-label="${tx('ptz.up')}">↑</button>`
    + `<button type="button" class="ptz-btn" data-ptz-move="1,1,0" title="${tx('ptz.upRight')}" aria-label="${tx('ptz.upRight')}">↗</button>`
    + `<button type="button" class="ptz-btn" data-ptz-move="-1,0,0" title="${tx('ptz.left')}" aria-label="${tx('ptz.left')}">←</button>`
    // 停止鍵必須排在 ← 與 → 之間，也就是 3×3 的第 5 格（正中央）。
    // 放在 8 顆方向鍵最後會落到右下角；那正是之前「方向看起來錯位」的來源。
    + `<button type="button" class="ptz-btn" data-ptz-action="stop" title="${tx('ptz.stop')}" aria-label="${tx('ptz.stop')}">■</button>`
    + `<button type="button" class="ptz-btn" data-ptz-move="1,0,0" title="${tx('ptz.right')}" aria-label="${tx('ptz.right')}">→</button>`
    + `<button type="button" class="ptz-btn" data-ptz-move="-1,-1,0" title="${tx('ptz.downLeft')}" aria-label="${tx('ptz.downLeft')}">↙</button>`
    + `<button type="button" class="ptz-btn" data-ptz-move="0,-1,0" title="${tx('ptz.down')}" aria-label="${tx('ptz.down')}">↓</button>`
    + `<button type="button" class="ptz-btn" data-ptz-move="1,-1,0" title="${tx('ptz.downRight')}" aria-label="${tx('ptz.downRight')}">↘</button>`
    + '</div>'
    + '<div class="live-ptz-actions">'
    // 變焦與回預設位刻意都不帶 ptz-btn：原本變焦帶了它會被 .live-ptz .ptz-btn
    // 撐成 26px，旁邊的回預設位只有 padding 高度，同一列看起來一高一低。
    + `<button type="button" data-ptz-move="0,0,1" title="${tx('ptz.zoomIn')}" aria-label="${tx('ptz.zoomIn')}">+</button>`
    + `<button type="button" data-ptz-move="0,0,-1" title="${tx('ptz.zoomOut')}" aria-label="${tx('ptz.zoomOut')}">−</button>`
    + `<button type="button" data-ptz-action="home">${tx('ptz.home')}</button>`
    + '</div>'
    + '<div class="live-ptz-status" aria-live="polite"></div>'
    + '</div></div>',
  ).join('');
}

/** 第幾個格子（依畫面上的順序）；找不到回 -1。 */
function liveCellIndex(cell) {
  return [...($('live-grid')?.querySelectorAll('.live-cell') ?? [])].indexOf(cell);
}

/** 把某個格子上目前解碼中的畫面存成 PNG。 */
function captureCellFrame(video, channelId) {
  const msg = $('live-msg');
  if (!video?.videoWidth) {
    msg.textContent = t('state.snapshotFailed');
    return;
  }
  const canvas = document.createElement('canvas');
  canvas.width = video.videoWidth;
  canvas.height = video.videoHeight;
  canvas.getContext('2d').drawImage(video, 0, 0);
  canvas.toBlob((blob) => {
    if (!blob) {
      msg.textContent = t('state.snapshotFailed');
      return;
    }
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = `snapshot-ch${channelId || 0}-${Date.now()}.png`;
    link.click();
    URL.revokeObjectURL(url);
    msg.textContent = t('state.snapshotDone');
  }, 'image/png');
}

/**
 * 監看牆上每一格的工具列（事件代理）。
 *
 * 用代理而不是逐格綁定：格線每次開檔都整批重畫，逐格綁定會漏掉重畫後的按鈕，
 * 症狀是「大格數時有幾格的按鈕沒反應」。
 */
function onLiveGridClick(event) {
  const btn = event.target.closest('[data-cell-action]');
  if (!btn) return;
  const cell = btn.closest('.live-cell');
  const entry = liveCells[liveCellIndex(cell)];
  // 先取這一格自己的頻道；剛換版面還沒開播時退回這一格在目前批次中的位置。
  const channelId = Number(entry?.channelId ?? 0)
    || Number(livePageChannels()[liveCellIndex(cell)] ?? 0);

  if (btn.dataset.cellAction === 'fullscreen') {
    // 全螢幕失敗（瀏覽器政策、非使用者手勢）不該讓畫面壞掉，靜默即可。
    cell?.requestFullscreen?.().catch(() => {});
    return;
  }

  if (btn.dataset.cellAction === 'snapshot') {
    captureCellFrame(entry?.video, channelId);
    return;
  }

  // ⌖ 不再把操作員丟到沒有影像的 PTZ 頁：就在這一格上開懸浮控制。
  fire(toggleCellPtz(cell, channelId));
}

/**
 * 多分割即時監看：版面決定格數、頁次決定看哪一批頻道；每一格各自一條 WHEP 會話。
 *
 * 沒有選台清單：按了幾分割就開幾路，再按同一版面就換下一批。
 * 刻意平行開檔：ICE 收集最長 3 秒，逐格等待會讓 5x5 等到天荒地老。
 */
async function openLiveView() {
  const generation = ++liveOpenGeneration;
  await stopLiveView({ external: false });
  if (generation !== liveOpenGeneration) return;
  const msg = $('live-msg');
  const shown = livePageChannels();

  renderLiveGrid();

  if (shown.length === 0) {
    msg.textContent = t('live.noChannels');
    $('live-meta').textContent = '';
    return;
  }

  const cells = [...$('live-grid').querySelectorAll('.live-cell')];
  const pages = Math.ceil(localChannels.length / liveLayoutCount());
  const page = (livePage % pages) + 1;

  // 一格的畫面佔滿整個監看區（放大看車牌），多格則每一格只有幾百像素寬。
  // 多格要次碼流：主流是 1080p，伺服器端要先解碼再重新編碼，首包實測 2.6–24.3 秒
  // （最慢那台 24 秒＝「有一格一直沒有畫面」），次碼流全部 2.2–3.0 秒。
  // 桌面監看牆用的是同一條規則（單格才用主流）。
  const stream = shown.length > 1 ? 'sub' : 'main';

  msg.textContent = t('state.liveConnecting');

  liveCells = shown.map((channelId, i) => {
    const cell = cells[i];
    const video = cell.querySelector('video');
    const label = cell.querySelector('.live-cell-label');
    label.textContent = channelName(channelId);
    return { channelId, video, label, viewer: createLiveViewer({ apiRaw, t }) };
  });

  // 新格子的 <video> 是 muted 的（HTML 屬性）；聲音鈕開著時要立刻解除，
  // 否則每次換版面都得再按一次「聲音」。
  setLiveSound(liveSoundOn);

  const results = await Promise.all(
    liveCells.map(({ viewer, channelId, video, label }) =>
      viewer.open(channelId, video, (text) => {
        label.textContent = `${channelName(channelId)} · ${text}`;
      }, { stream }),
    ),
  );
  if (generation !== liveOpenGeneration) return;

  const ok = results.filter(Boolean).length;
  // 這裡只證明「協商成功」，第一張影格還沒到；真正的「播放中」由每格自己的
  // waitForFirstFrame 回報（state.liveReady）。把這句寫成「已就緒」會把
  // 連得上卻沒有影像（防火牆擋 UDP）誤報成正常，操作員只看到一片黑。
  msg.textContent = ok === liveCells.length && ok > 0
    ? t('live.connected', { ok })
    : t('live.someFailed', { ok, total: liveCells.length });
  $('live-meta').textContent = `${t('live.gridMeta', {
    count: ok,
    channels: shown.map(channelName).join(t('list.separator')),
  })} · ${t('live.pageMeta', { page, pages })}`;
}

/**
 * 分頁被關掉或換頁時，主動把每一格的 WHEP 會話收掉。
 *
 * 不做這件事的代價不是「等 30 秒就自己回收」——那一條會話永遠不會逾時（媒體還在流，
 * 每個封包都會刷新它的活動時間），於是觀看名額與每一路的 ffmpeg 都被一個不存在的
 * 瀏覽器繼續佔著。`stop()` 的 DELETE 帶 keepalive，所以在文件被丟掉之後仍送得出去。
 */
function releaseLiveSessionsOnUnload() {
  window.addEventListener('pagehide', (event) => {
    // persisted＝這一頁只是進到 back/forward 快取，等一下可能被還原；那不是真的離開，
    // 收掉連線會讓「上一頁」回來時只剩一格死畫面。
    if (event.persisted) return;
    closeFloatingPtz();
    for (const { viewer } of liveCells) fire(viewer.stop());
    liveCells = [];
  });
}

async function stopLiveView({ external = true } = {}) {
  // 懸浮控制必須先停：ContinuousMove 是速度命令，關掉畫面不等於鏡頭停下來。
  closeFloatingPtz();
  // 開播前收掉上一批不算「外部停止」，不能再遞一代，否則自己的結果會被自己作廢。
  if (external) liveOpenGeneration += 1;
  const generation = liveOpenGeneration;
  if (liveCells.length === 0) return;
  const cells = liveCells;
  liveCells = [];
  const results = await Promise.all(cells.map(({ viewer }) => viewer.stop()));
  if (generation !== liveOpenGeneration) return;
  if (results.some(Boolean)) {
    $('live-msg').textContent = t('state.liveStopped');
    $('live-meta').textContent = '';
  }
}

/**
 * 截圖：把即時畫面畫進 canvas 再下載 PNG。
 *
 * 刻意不做伺服器端截圖端點——畫面上已經有解碼完成的影像，前端複製一份是零延遲、
 * 零後端相依，而且抓到的就正是操作員當下看到的那一格。
 */
async function openSnapshotView(event) {
  event.preventDefault();
  const channelId = Number($('snap-channel').value);
  const started = await snapshotViewer.open(channelId, $('snap-video'), (text) => {
    $('snap-msg').textContent = text;
  });
  // 截圖頁的 <video> 也是 muted 的；聲音鈕的狀態要套過來。
  setLiveSound(liveSoundOn);
  $('snap-meta').textContent = started
    ? t('live.viewerCount', { channel: channelId, viewers: 1 })
    : '';
}

async function stopSnapshotView() {
  const stopped = await snapshotViewer.stop();
  if (stopped) {
    $('snap-msg').textContent = t('state.liveStopped');
    $('snap-meta').textContent = '';
  }
}

function captureSnapshot() {
  const video = $('snap-video');
  const msg = $('snap-msg');
  // 沒有尺寸代表根本沒有解碼中的畫面（還沒開、或 WebRTC 失敗）；硬畫只會得到黑圖。
  if (!video.videoWidth || !video.videoHeight) {
    msg.textContent = t('state.snapshotFailed');
    return;
  }
  const canvas = document.createElement('canvas');
  canvas.width = video.videoWidth;
  canvas.height = video.videoHeight;
  canvas.getContext('2d').drawImage(video, 0, 0);
  canvas.toBlob((blob) => {
    if (!blob) {
      msg.textContent = t('state.snapshotFailed');
      return;
    }
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = `snapshot-ch${Number($('snap-channel').value) || 0}-${Date.now()}.png`;
    link.click();
    URL.revokeObjectURL(url);
    msg.textContent = t('state.snapshotDone');
  }, 'image/png');
}

let playChannels = [];

/**
 * 回放來源選單：本機 + 每個已註冊的子節點（M301／M302）。
 * 選子節點時 playRemote 改打跨機代理，體驗與本機相同。單台離線時後端已跳過，這裡最多整份為空。
 */
async function refreshPlaySources() {
  const nodes = await api('/api/central/nodes').catch(() => []);
  const sel = $('play-node');
  if (sel) {
    const current = sel.value;
    sel.innerHTML = [`<option value="">${esc(t('replay.nodeLocal'))}</option>`]
      .concat(nodes.map((n) => `<option value="${Number(n.id)}">${esc(n.name)}</option>`))
      .join('');
    sel.value = current;
  }
  playChannels = centralChannelRows(await api('/api/central/channels').catch(() => []));
  fillPlayChannels();
}

/**
 * 回放頻道下拉：value 是資料庫主鍵，顯示的是攝影機名稱。
 * 原本是 number input + datalist，但瀏覽器的建議清單在數字輸入框只顯示主鍵
 * （115／116／117），操作員得自己記哪個號碼是哪支鏡頭——回放是查證用的，
 * 認錯頻道比多按一下嚴重。
 */
function fillPlayChannels() {
  const list = $('play-channel');
  if (!list) return;
  const current = list.value;
  const nodeValue = $('play-node')?.value ?? '';
  const rows = nodeValue
    ? playChannels
      .filter((c) => c.nodeId === Number(nodeValue))
      .map((c) => ({ value: c.channelId, label: c.channelName || `#${c.channelId}` }))
    : localChannels.map((c) => ({ value: c.id, label: c.name || `#${c.id}` }));

  const options = rows.map((r) => `<option value="${Number(r.value)}">${esc(r.label)}</option>`);
  // 事件／書籤帶進來的頻道可能已停用而不在清單裡；留著它，否則 select 會被清空、
  // required 直接擋下表單，操作員看到的是「點事件沒反應」。
  const keepCurrent = current && !rows.some((r) => String(r.value) === current);
  if (keepCurrent) options.push(`<option value="${Number(current)}">${esc(`#${current}`)}</option>`);
  list.innerHTML = options.join('');

  if (current && (keepCurrent || rows.some((r) => String(r.value) === current))) {
    list.value = current;
  } else if (!nodeValue && rows.length > 0) {
    // 本機時預設第一路可用頻道。實機主鍵通常不是 1，硬寫 value="1" 會載到「沒有錄影」。
    list.value = String(Number(rows[0].value));
  }
}

let localChannels = [];

/**
 * 本機頻道快選：串流端要的是資料庫主鍵（實機上是 91/93/94，不是從 1 起算），
 * 不給清單的話即時／截圖／PTZ 只能靠猜編號，猜錯伺服器只回「找不到這一路攝影機」。
 */
async function refreshLocalChannels() {
  const rows = await api('/api/channels').catch(() => []);
  localChannels = (Array.isArray(rows) ? rows : []).filter((c) => c.enabled !== false);

  // 回放頁的本機頻道建議也來自同一份清單。refreshAll 平行跑 refreshPlaySources，
  // 那支可能先於這裡執行、拿不到 localChannels，所以在這裡補一次。
  fillPlayChannels();

  // 即時監看不再有選單：頻道順序就是分頁順序，輪詢更新 localChannels 後，
  // 下一次按版面就會用到新的清單，不必保留任何選取狀態。

  // 截圖／PTZ／IO 仍是單一數字欄位，用 datalist 提供建議。
  for (const id of ['snap-channel-options', 'ptz-channel-options', 'io-channel-options', 'settings-channel-list']) {
    const options = $(id);
    if (!options) continue;
    options.innerHTML = localChannels
      .map((c) => `<option value="${Number(c.id)}">${esc(c.name)}</option>`)
      .join('');
  }

  // 匯出頁的頻道下拉用同一份清單（保留已選擇的頻道，輪詢不會把選取洗掉）。
  refreshExportSources();
  const first = localChannels[0];
  if (!first) return;
  for (const id of ['snap-channel', 'ptz-channel', 'io-channel']) {
    const input = $(id);
    if (input && !input.value) input.value = String(Number(first.id));
  }
}

/** 目前播放中的遠程回放：換一段或關頁前要停掉，否則舊管線會繼續抓檔案。 */
let activePlayback = null;

/** TimeRanges 只能逐索引取，轉成純陣列才好交給 lib.js 的純函式判斷。 */
function readBufferedRanges(buffer) {
  const ranges = [];
  for (let i = 0; i < buffer.buffered.length; i++) {
    ranges.push({ start: buffer.buffered.start(i), end: buffer.buffered.end(i) });
  }
  return ranges;
}

/** 等 SourceBuffer 空出來：append 與 remove 都以 updateend 收尾，error 就當場判失敗。 */
function whenBufferIdle(buffer, message) {
  return new Promise((resolve, reject) => {
    const cleanup = () => {
      buffer.removeEventListener('updateend', done);
      buffer.removeEventListener('error', fail);
    };
    const done = () => {
      cleanup();
      resolve();
    };
    const fail = () => {
      cleanup();
      reject(new Error(message));
    };
    buffer.addEventListener('updateend', done);
    buffer.addEventListener('error', fail);
  });
}

/**
 * 遠程回放（M239，§14.3 串流 P0）：HLS VOD → MediaSource。
 * 伺服器每個錄影檔自帶 ftyp＋moov，所以初始化段只送第一段的那一份，
 * 之後把每段的 moof/mdat 依序 append 就能在瀏覽器裡播。
 *
 * 每個錄影檔是獨立的 ffmpeg 行程寫的，時間戳都從 0 重新開始；不設 timestampOffset
 * 直接 append，後段的幀會覆蓋到前段的時間軸上，實際只剩第一段能播。所以要以
 * parseFmp4VideoSpan 量出的真實媒體長度累加偏移，把後段接到前段之後。
 *
 * **一次 append 整份清單會撞上 SourceBuffer 的固定配額**（實機：40 分鐘的窗就得到
 * 「The SourceBuffer is full, and cannot free space to append additional buffers」，
 * 畫面黑屏、訊息停在載入中，而即時監看完全正常）。所以改成邊播邊補：只有播放頭
 * 接近已緩衝尾端時才抓下一段，append 前先把播放頭後方的舊資料 remove 掉。
 *
 * 回傳 `{ timeline, ready, done }`：`ready` 在第一段真的 append 完成時 resolve
 * （呼叫端才能把時鐘接上、顯示就緒），`done` 代表整條管線補完或失敗。`timeline`
 * 是活的陣列，每補一段就更新，`options.onTimeline` 會拿到它。
 */
async function attachPlaylist(video, playlist, options = {}) {
  if (!('MediaSource' in window)) {
    throw new Error(t('state.mseUnsupported'));
  }

  const type = mseMimeType(
    video.canPlayType('video/mp4; codecs="avc1.64001f,mp4a.40.2"'),
    video.canPlayType('video/mp4; codecs="avc1.42E01E"'),
  );

  const media = new MediaSource();
  const objectUrl = URL.createObjectURL(media);
  video.src = objectUrl;

  await new Promise((resolve) => media.addEventListener('sourceopen', resolve, { once: true }));
  const buffer = media.addSourceBuffer(type);

  const timeline = [];
  // 每一段的媒體時間軸起點（秒）＝清單 EXTINF 的累計位置。位置一律取這裡，任何一段
  // 都能單獨接上去：拖到還沒抓過的時段時直接跳到那一段，不必從讀取頭逐段補。
  const mediaStarts = playlistMediaStarts(playlist.segments);
  let tracks = null;
  let nextIndex = 0;
  let pumping = false;
  let stopped = false;
  let failure = null;
  let appendedAny = false;

  let resolveReady;
  let rejectReady;
  let resolveDone;
  let rejectDone;
  const ready = new Promise((resolve, reject) => {
    resolveReady = resolve;
    rejectReady = reject;
  });
  const done = new Promise((resolve, reject) => {
    resolveDone = resolve;
    rejectDone = reject;
  });
  // 呼叫端不一定會接住（第一段就失敗時 playRemote 只 await ready），沒有這個 catch
  // 會變成 unhandled rejection，把真正的錯誤訊息埋掉。
  ready.catch(() => {});
  done.catch(() => {});

  const onProgress = () => {
    pump().catch(() => {});
  };

  const stop = () => {
    if (stopped) return;
    stopped = true;
    video.removeEventListener('timeupdate', onProgress);
    video.removeEventListener('seeking', onProgress);
    video.removeEventListener('seeked', onProgress);
    try {
      URL.revokeObjectURL(objectUrl);
    } catch {
      // 已經釋放
    }
  };

  const fail = (err) => {
    if (failure) return;
    failure = err;
    stop();
    rejectReady(err);
    rejectDone(err);
  };

  const fetchBytes = async (uri) => {
    const response = await apiRaw(uri);
    if (!response.ok) {
      // §150：與 api() 同一條規則——403／401 顯示可讀原因，不再顯示「網址 -> 狀態碼」。
      const info = await response.json().catch(() => null);
      const err = new Error(errorLine(info, response.status, t('state.httpFailed', { status: response.status })));
      err.status = response.status;
      throw err;
    }
    return response.arrayBuffer();
  };

  /**
   * 等 SourceBuffer 真的閒下來。
   *
   * <para>
   * `appendBuffer` 與 `remove` 都要求 `updating === false`，否則瀏覽器擲
   * InvalidStateError 而畫面上只看到一行訊息、畫面不再更新（`fail()` 會把整條管線關掉）。
   * `timestampOffset` 的例外更囉嗦——連 `updating` 已經是 false 都可能設不進去，
   * 由 `append` 自己處理。
   * </para>
   */
  const idleNow = () =>
    (buffer.updating ? whenBufferIdle(buffer, t('state.appendFailed')) : Promise.resolve());

  const append = async (bytes, offsetSeconds) => {
    if (stopped) return;
    await idleNow();
    if (offsetSeconds !== null) {
      // 實測：append 排到一半時 append state 是 PARSING_MEDIA_SEGMENT，而 `updating` 已經是
      // false——這時連 timestampOffset 都不能設，等幾個 macrotask 也一樣，只有 abort() 能把
      // 它推回 WAITING_FOR_SEGMENT。撞到就 abort 後重試，否則拖到還沒抓過的段就停在錯誤訊息。
      for (let attempt = 1; ; attempt++) {
        try {
          buffer.timestampOffset = offsetSeconds;
          break;
        } catch (err) {
          if (attempt >= 3) throw err;
          if (buffer.updating) await idleNow();
          else buffer.abort();
        }
      }
    }
    const idle = whenBufferIdle(buffer, t('state.appendFailed'));
    buffer.appendBuffer(bytes);
    await idle;
  };

  const remove = async (range) => {
    if (stopped) return;
    await idleNow();
    const idle = whenBufferIdle(buffer, t('state.appendFailed'));
    buffer.remove(range.start, range.end);
    await idle;
  };

  /**
   * 把第 index 段接到媒體時間軸上。
   *
   * 位置取清單的累計起點（EXTINF）、段內時間戳不從 0 開始時整個平移；解析不出跨度就
   * 當成從 0 開始。任何一段都能單獨接上去，往回拖或跳段都不必重算偏移量（重算等於把
   * 整份清單重新解析一遍）。
   */
  const appendSegment = async (index) => {
    const segment = playlist.segments[index];
    const bytes = await fetchBytes(segment.uri);
    if (stopped) return;
    const span = parseFmp4VideoSpan(tracks, bytes);
    // 接縫只看**前一段**的結尾（不是整條時間軸的最大值）：往回拖之後重新接第 3 段時，
    // 時間軸最大值還在第 27 段的尾端，用最大值會讓 `playbackSeamStart` 永遠走「照清單定位」
    // 那條路，於是在每個接縫又留下那 0.6–12 秒的洞。
    const previousEnd = Number(timeline[index - 1]?.mediaEnd) || 0;
    const mediaStart = playbackSeamStart(mediaStarts[index], previousEnd);
    const mediaDuration = span
      ? span.end - span.start
      : (Number.isFinite(segment.duration) && segment.duration > 0 ? segment.duration : 0);
    await append(bytes, mediaStart - (span ? span.start : 0));
    timeline[index] = {
      index,
      mediaStart,
      mediaEnd: mediaStart + mediaDuration,
      wallStartMs: Number.isFinite(segment.start) ? segment.start : null,
      wallDurS: Number.isFinite(segment.duration) ? segment.duration : null,
    };
    options.onTimeline?.(timeline);
  };

  /** 補資料（必要時先淘汰舊資料）並維護 media.duration。序列化：同時間只有一條管線。 */
  const pump = async () => {
    if (pumping || stopped || failure) return;
    pumping = true;
    try {
      const now = Number(video.currentTime) || 0;

      // 播放頭不在已緩衝的範圍裡（拖到還沒抓過的時段、或往回拖進已淘汰的區間）：直接跳到
      // 播放頭所在的那一段並補上它。舊寫法從讀取頭一段一段往前補，3 小時的窗補到第 10 次
      // append 時 SourceBuffer 就卡在 PARSING_MEDIA_SEGMENT；往回拖更糟——最後一段在播放頭
      // 後面 80 分鐘，「離尾端多近」永遠是「還很遠」，於是什麼都不補，畫面不動而讀數還停在
      // 舊位置（實機回報「往回拖沒反應」）。
      //
      // 「這一段的資料還在緩衝區裡」時不跳：那是播放頭跑到整條時間軸尾端的情況（估算的
      // duration 比媒體結尾多一個暖機量級），跳了只會每一輪重新 append 最後一段；
      // 那時該做的是下面把 duration 收斂到真實結尾。
      const ranges = readBufferedRanges(buffer);
      const covered = ranges.some((range) => now >= range.start - 0.25 && now < range.end);
      const target = playlistSegmentIndexAt(playlist.segments, now);
      if (
        !covered &&
        target !== null &&
        !playbackBufferedFor(ranges, timeline[target])
      ) {
        // 往回拖之後，先前跳過的那一大段還留在緩衝區裡：遠方的資料清掉，否則在同一個窗
        // 來回拖幾次就會把整份清單留在 SourceBuffer 裡（「The SourceBuffer is full」）。
        for (const range of playbackRangesAheadToEvict(ranges, now)) {
          await remove(range);
        }
        nextIndex = target;
        await appendSegment(target);
        if (stopped) return;
        nextIndex = target + 1;
        if (!appendedAny) {
          appendedAny = true;
          resolveReady();
        }
      }

      while (nextIndex < playlist.segments.length) {
        const ranges = readBufferedRanges(buffer);
        if (!playbackNeedsSegment(ranges, now)) break;
        // 配額是固定的，所以每一段 append 前都先丟掉播放頭後方的舊資料。
        for (const range of playbackRangesToEvict(ranges, now)) {
          await remove(range);
        }
        const index = nextIndex;
        await appendSegment(index);
        if (stopped) return;
        nextIndex = index + 1;
        if (!appendedAny) {
          appendedAny = true;
          resolveReady();
        }
      }

      // 全段都補完時把總長度收斂成真正的媒體結尾：估算值（EXTINF 總和）比實際接上的
      // 媒體長度多一個連線暖機量級，留著估算值會讓最後幾秒「怎麼按都不動」。
      if (nextIndex >= playlist.segments.length && media.readyState === 'open' && !buffer.updating) {
        const last = timeline.filter(Boolean).pop();
        if (last) {
          try {
            media.duration = last.mediaEnd;
          } catch {
            // 舊版 Safari 不給設 duration；維持估算值即可。
          }
        }
        resolveDone();
      }
    } catch (err) {
      fail(err);
    } finally {
      pumping = false;
    }
  };

  const initBytes = playlist.initUri ? await fetchBytes(playlist.initUri) : null;
  if (initBytes) await append(initBytes, null);
  tracks = parseFmp4InitTracks(initBytes);

  // 清單的牆鐘總長度先當成播放長度：操作員一拖游標就能跳到還沒抓過的段，
  // 由 seeking 觸發的補資料把內容補上（整份清單一次抓完正是爆配額的原因）。
  const estimated = playlist.segments.reduce(
    (sum, segment) =>
      sum + (Number.isFinite(segment.duration) && segment.duration > 0 ? segment.duration : 0),
    0,
  );
  if (estimated > 0) {
    try {
      media.duration = estimated;
    } catch {
      // 同上：設定不了就讓瀏覽器自己算。
    }
  }

  video.addEventListener('timeupdate', onProgress);
  video.addEventListener('seeking', onProgress);
  video.addEventListener('seeked', onProgress);

  const player = { timeline, ready, done, stop };
  await pump();
  return player;
}

let playInFlight = false;
let playClock = { at: () => null };
let playClockText = '';

/**
 * 回放時鐘：把游標位置換算成錄影牆鐘（操作員要靠它確認畫面是什麼時候錄的）。
 * 只在字串真的改變時才寫 DOM——timeupdate 每秒會來好幾次，但寫入成本集中在
 * 「數字沒變」的那些次，與播放中的影片零爭用。
 */
function renderPlayClock() {
  const el = $('play-clock');
  if (!el) return;
  const at = playClock.at(Number($('play-video')?.currentTime));
  const text = at === null ? '' : t('replay.recordingTime', { time: formatLocalClock(at) });
  if (text === playClockText) return;
  playClockText = text;
  el.textContent = text;
}

function clearPlayClock() {
  playClock = { at: () => null };
  playClockText = '';
  const el = $('play-clock');
  if (el) el.textContent = '';
}

/**
 * 回放工具列的跳躍只動 video.currentTime，不碰 MediaSource 的補段管線。
 * MSE 的 duration 可能是 Infinity，上界改用 seekable 的最後一段，否則 +30 秒
 * 會把游標設到一個不存在的位置並讓播放器停在空白畫面。
 */
function playbackUpperBound(video) {
  let upper = video.duration;
  if (!Number.isFinite(upper) && video.seekable?.length > 0) {
    upper = video.seekable.end(video.seekable.length - 1);
  }
  return Number.isFinite(upper) ? upper : null;
}

function playbackSeekTarget(delta) {
  const video = $('play-video');
  if (!video || !Number.isFinite(video.currentTime)) return null;
  const upper = playbackUpperBound(video) ?? video.currentTime;
  return Math.min(Math.max(video.currentTime + delta, 0), upper);
}

function seekPlayback(delta) {
  const target = playbackSeekTarget(delta);
  if (target !== null) $('play-video').currentTime = target;
}

/**
 * 逐張前進／後退一格（HLS 無逐幀索引，用 1/30 秒做一個小步）。
 * 一定要先暫停：時間軸還在跑時設 currentTime 會被後面的幀蓋過去，操作員看不出差別。
 * 上一張與下一張共用這一個函式，只是步長正負不同——
 * 事件回呼直接傳進來會把 Event 物件當成 delta，所以綁定處必須用箭頭函式。
 */
function stepPlaybackFrame(delta = 1 / 30) {
  const video = $('play-video');
  if (!video) return;
  video.pause();
  const target = playbackSeekTarget(delta);
  if (target !== null) video.currentTime = target;
}

/** 速度改的是本機 video 的 playbackRate，不碰後端也不重新協商串流。 */
function applyPlaybackSpeed() {
  const video = $('play-video');
  const select = $('play-speed');
  if (!video || !select) return;
  const rate = Number.parseFloat(select.value);
  video.playbackRate = Number.isFinite(rate) && rate > 0 ? rate : 1;
}

const PLAY_LOOP_EPSILON_SECONDS = 0.25;
let playLoopArmed = false;

/**
 * 循環不能依賴 ended：MSE 管線故意不呼叫 endOfStream()（往回拖要能再 append），
 * 因此沒有可靠的 ended 事件可用。改用 timeupdate 在游標接近實際媒體結尾時回帶到 0；
 * playLoopArmed 在一次回帶後先關閉，等游標真的回到開頭附近才重新備妥，
 * 否則回帶前的舊 timeupdate 會連續再觸發好幾次，畫面在看起來像「一直在跳」。
 */
function maybeLoopPlayback() {
  if (!$('play-loop')?.checked || !playLoopArmed) return;
  const video = $('play-video');
  if (!video || video.paused || !Number.isFinite(video.currentTime)) return;
  const upper = playbackUpperBound(video);
  if (upper === null || upper <= 0) return;
  if (video.currentTime < upper - PLAY_LOOP_EPSILON_SECONDS) {
    if (video.currentTime <= Math.min(1, upper / 2)) playLoopArmed = true;
    return;
  }
  playLoopArmed = false;
  video.currentTime = 0;
  fire(video.play().catch(() => {}));
}

function togglePlaybackFullscreen() {
  const video = $('play-video');
  if (!video) return;
  if (document.fullscreenElement) {
    document.exitFullscreen?.();
  } else {
    video.requestFullscreen?.();
  }
}

async function playRemote(event) {
  event.preventDefault();
  if (playInFlight) return;
  const msg = $('play-msg');
  const channelId = Number.parseInt($('play-channel').value, 10);
  const from = new Date($('play-from').value);
  const to = new Date($('play-to').value);
  if (!Number.isFinite(channelId) || channelId <= 0) {
    msg.textContent = t('state.channelPositive');
    return;
  }

  if (!Number.isFinite(from.getTime()) || !Number.isFinite(to.getTime()) || to <= from) {
    msg.textContent = t('state.needRange');
    return;
  }

  playInFlight = true;
  msg.textContent = t('state.loading');
  clearPlayClock();
  try {
    const nodeId = $('play-node')?.value ?? '';
    const response = await apiRaw(
      nodeId
        ? buildCentralPlaylistQuery({ nodeId, channelId, stream: 'main', from, to })
        : buildPlaylistQuery({ channelId, stream: 'main', from, to }),
    );
    if (!response.ok) {
      const info = await response.json().catch(() => null);
      msg.textContent = errorLine(info, response.status, t('state.playlistFailed', { status: response.status }));
      return;
    }

    const playlist = parseM3u8(await response.text());
    if (!playlist || playlist.segments.length === 0) {
      msg.textContent = t('state.noSegments');
      return;
    }

    // 舊時段的管線要先停，否則兩條 append 會互搶同一個 video／SourceBuffer。
    activePlayback?.stop();
    activePlayback = null;

    const player = await attachPlaylist($('play-video'), playlist, {
      onTimeline: (timeline) => {
        playClock = buildRecordingClock(timeline);
        renderPlayClock();
      },
    });
    activePlayback = player;
    // 之後的補段與淘汰都在背景進行，err 由 done 回報；這裡只等第一段真的可播。
    player.done.catch((err) => {
      if (activePlayback === player) msg.textContent = err.message;
    });
    await player.ready;
    // 換上新的 MediaSource 後瀏覽器可能重置 playbackRate，用工具列目前的選擇重新套用。
    applyPlaybackSpeed();
    // 上一輪回帶後 playLoopArmed 是關的；新的一段要重新備妥，否則勾著循環也不動。
    playLoopArmed = true;
    renderPlayClock();
    const first = playlist.segments[0];
    const last = playlist.segments[playlist.segments.length - 1];
    // 顯示的是「這批影片涵蓋哪一段錄影時間」，不是「影片長度幾秒」——
    // 操作員要回答的是「這是不是我要的時段」。
    $('play-meta').textContent = Number.isFinite(first?.start) && Number.isFinite(last?.start)
      ? t('replay.playlistWindow', {
        start: formatLocalClock(first.start),
        end: formatLocalClock(last.start + (Number.isFinite(last.duration) ? last.duration : 0) * 1000),
        segments: playlist.segments.length,
      })
      : t('replay.playlistMeta', { segments: playlist.segments.length, seconds: Math.round(playlist.duration) });
    msg.textContent = t('state.ready');
  } catch (err) {
    msg.textContent = err.message;
  } finally {
    playInFlight = false;
  }
}

function defaultPlayWindow() {
  const now = new Date();
  const from = new Date(now);
  from.setUTCHours(Math.max(0, now.getUTCHours() - 1), 0, 0, 0);
  const to = new Date(from.getTime() + 60 * 60 * 1000);
  const local = (d) => new Date(d.getTime() - d.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
  $('play-from').value = local(from);
  $('play-to').value = local(to);
}

/** 事件頁一進來就顯示與原本搜尋相同的「最近 24 小時」，操作員不必先猜要填哪個格式。 */
function defaultEventWindow() {
  const now = new Date();
  const from = new Date(now.getTime() - 24 * 3600 * 1000);
  $('event-from').value = toLocalInputValue(from);
  $('event-to').value = toLocalInputValue(now);
}

let ptzProfileToken = '';

/**
 * PTZ（M310 後端 /api/ptz）：列出設備碼流，之後的移動／預設點都靠 profileToken 定位。
 * 409 代表「這個設備不支援 PTZ」——與 404「頻道不存在」的意義完全不同，所以分開講。
 *
 * PTZ 頁與監看牆的懸浮控制共用這一段：兩邊如果各自判斷 409／空清單，遲早有一邊
 * 把「不支援」講成「連線失敗」，操作員就會往錯的方向查。
 */
async function resolvePtzProfiles(channelId, msg) {
  const resp = await apiRaw(`/api/ptz/${channelId}/profiles`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return null;
  }
  if (!resp.ok) {
    if (resp.status === 409) {
      msg.textContent = t('ptz.notSupported');
      return null;
    }
    const info = await resp.json().catch(() => null);
    msg.textContent = t('ptz.connectFailed', { reason: errorLine(info, resp.status, t('state.failed')) });
    return null;
  }
  const body = await resp.json().catch(() => null);
  const profiles = body?.profiles ?? [];
  if (profiles.length === 0) {
    msg.textContent = t('ptz.noProfiles');
    return null;
  }
  return profiles;
}

/** PTZ 頁所用的命令目標；懸浮控制會傳自己的 target，不覆寫這個全域值。 */
function ptzPageTarget() {
  return { channelId: Number($('ptz-channel').value), token: ptzProfileToken, msg: $('ptz-msg') };
}

async function loadPtz(event) {
  event.preventDefault();
  const channelId = Number($('ptz-channel').value);
  const msg = $('ptz-msg');
  if (!Number.isFinite(channelId) || channelId <= 0) {
    msg.textContent = t('state.needChannel');
    return;
  }
  msg.textContent = t('ptz.connecting');
  const profiles = await resolvePtzProfiles(channelId, msg);
  if (!profiles) return;
  ptzProfileToken = profiles[0].token;
  $('ptz-profile').innerHTML = profiles
    .map((p) => `<option value="${esc(p.token)}">${esc(p.label ?? p.name ?? p.token)}</option>`)
    .join('');
  $('ptz-profile').value = ptzProfileToken;
  msg.textContent = t('ptz.connected');
  await loadPtzPresets(channelId);
}

async function loadPtzPresets(channelId) {
  const resp = await apiRaw(`/api/ptz/${channelId}/presets?profileToken=${encodeURIComponent(ptzProfileToken)}`).catch(() => null);
  if (!resp || !resp.ok) {
    $('ptz-preset-list').innerHTML = '';
    return;
  }
  const list = await resp.json().catch(() => []);
  $('ptz-preset-list').innerHTML = (list ?? [])
    .map((p) => `<option value="${esc(p.token)}">${esc(p.name ?? p.token)}</option>`)
    .join('');
}

/** 共用回應處理：把後端錯誤（含閘門的 403）原文顯示，成功則顯示呼叫端給的字串。 */
async function ptzReport(resp, okText = '', msg = $('ptz-msg')) {
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return false;
  }
  const info = await resp.json().catch(() => null);
  if (!resp.ok) {
    msg.textContent = t('ptz.moveFailed', { reason: errorLine(info, resp.status, t('state.failed')) });
    return false;
  }
  msg.textContent = okText;
  return true;
}

/**
 * PTZ 命令一次只送一道，下一道等前一道回應（參考機 web 面板的 queue + lock）。
 *
 * 這不是為了省流量，是為了**順序**：方向鍵放開時送出的是 Stop，而 Stop 與先前的 Move 是兩個
 * 獨立的 HTTP 請求；相機處理 SOAP 慢的時候，Stop 有可能先到（或兩者交錯），鏡頭就會在操作員
 * 放手之後繼續轉——實機症狀是「放開還會動一下」。序列化之後，相機看到的順序與操作員的手一致。
 *
 * 佇列只保留「最新的一道」：連續拖曳時中間那些已經過時的方向沒有送出的價值。
 */
let ptzQueue = Promise.resolve();
let ptzPending = 0;

/**
 * 「點一下轉一小格」：ContinuousMove 是速度命令，原本按住多久就轉多久，放開才送 Stop
 * 又會被 SOAP 往返拉長，操作員看到的幅度完全不可預期。改成一次固定脈衝：
 * pointerdown 送一道 Move，短時間後自動送 Stop；兩道都進同一條 ptzEnqueue，
 * 相機看到的順序固定，幅度不再跟按住時間或網路快慢走。
 */
const PTZ_PULSE_MS = 80;

function ptzPulse(pan, tilt, zoom, target) {
  fire(ptzMove(pan, tilt, zoom, target));
  window.setTimeout(() => fire(ptzStop(target)), PTZ_PULSE_MS);
}

function ptzEnqueue(task) {
  ptzPending++;
  const run = ptzQueue.then(task, task).finally(() => {
    ptzPending--;
  });
  ptzQueue = run.catch(() => {});
  return run;
}

/**
 * 速度級別（1–8）：參考機的面板是 1–8 滑桿，每一道命令都帶它；我們換算成 ONVIF 的速度向量。
 * 讀不到滑桿時退回最小檔 1，不是全速——懸浮控制也走這裡，全速一按就轉過頭。
 */
function ptzSpeedLevel() {
  const raw = Number($('ptz-speed')?.value);
  return Number.isFinite(raw) ? Math.min(8, Math.max(1, raw)) : 1;
}

/**
 * 速度級別 → ONVIF 速度向量：1＝最小幅度（預設），8＝仍只有全速的 1/10。
 * 不用 ÷8 是因為實機量到「點一下就轉一大段」：ContinuousMove 的幅度被 SOAP 往返拉長，
 * 即使只按 80ms，相機也可能轉了半秒。把整個範圍壓小，才真的是「一小格」。
 */
function ptzVelocityScale() {
  return ptzSpeedLevel() / 80;
}

function setPtzSpeed(level) {
  const next = Math.min(8, Math.max(1, level));
  const slider = $('ptz-speed');
  if (slider) slider.value = String(next);
  const readout = $('ptz-speed-value');
  if (readout) readout.textContent = String(next);
  localStorage.setItem('helivms.ptzSpeed', String(next));
}

/**
 * 三道移動／停止／回預設位命令都接受明確的 target（頻道、profile、狀態列）。
 * 沒傳就用 PTZ 頁的全域值——原有呼叫點不必改，懸浮控制則帶自己的那一格，
 * 不會把 PTZ 頁的 ptzProfileToken 覆寫成別台攝影機。
 */
async function ptzMove(pan, tilt, zoom, target = ptzPageTarget()) {
  if (!target.token) {
    target.msg.textContent = t('ptz.notSupported');
    return;
  }
  const channelId = target.channelId;
  const scale = ptzVelocityScale();
  // 只有非零軸才縮放：0 代表「這一軸不動」，乘上比例還是 0，不必特別處理但寫出來較清楚。
  const body = {
    profileToken: target.token,
    pan: pan * scale,
    tilt: tilt * scale,
    zoom: zoom * scale,
  };
  await ptzEnqueue(async () => {
    const resp = await apiRaw(`/api/ptz/${channelId}/move`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
    }).catch(() => null);
    await ptzReport(resp, '', target.msg);
  });
}

async function ptzStop(target = ptzPageTarget()) {
  if (!target.token) return;
  const channelId = target.channelId;
  await ptzEnqueue(async () => {
    const resp = await apiRaw(`/api/ptz/${channelId}/stop`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ profileToken: target.token }),
    }).catch(() => null);
    await ptzReport(resp, '', target.msg);
  });
}

async function ptzHome(target = ptzPageTarget()) {
  if (!target.token) {
    target.msg.textContent = t('ptz.notSupported');
    return;
  }
  const channelId = target.channelId;
  const resp = await apiRaw(`/api/ptz/${channelId}/home`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ profileToken: target.token }),
  }).catch(() => null);
  await ptzReport(resp, t('ptz.gonePreset'), target.msg);
}

async function savePtzPreset() {
  if (!ptzProfileToken) {
    $('ptz-msg').textContent = t('ptz.notSupported');
    return;
  }
  const channelId = Number($('ptz-channel').value);
  const typed = $('ptz-preset-name').value.trim();
  // 沒命名就用時間戳，與桌機版行為一致：儲存本身不該因為沒打字而失效。
  const name = typed || String(Date.now());
  const resp = await apiRaw(`/api/ptz/${channelId}/presets`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ profileToken: ptzProfileToken, name }),
  }).catch(() => null);
  if (await ptzReport(resp, t('ptz.savedPreset'))) await loadPtzPresets(channelId);
}

/**
 * 把「選取的那一個」預設點的位置更新成目前位置（參考機 PTZ 面板的「儲存位置」）。
 *
 * 與「儲存預設點」的差別在有沒有帶 presetToken：不帶就是新增一個。操作員微調畫面後要更新
 * 原本那一個，否則巡邏／圖控照的還是舊位置，而清單會一直長出新的預設點。
 */
async function updatePtzPreset() {
  const token = $('ptz-preset-list').value;
  if (!ptzProfileToken || !token) {
    $('ptz-msg').textContent = t('ptz.notSupported');
    return;
  }
  const channelId = Number($('ptz-channel').value);
  const selected = $('ptz-preset-list').selectedOptions[0];
  const name = (selected?.textContent ?? '').trim() || token;
  const resp = await apiRaw(`/api/ptz/${channelId}/presets`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ profileToken: ptzProfileToken, name, presetToken: token }),
  }).catch(() => null);
  if (await ptzReport(resp, t('ptz.updatedPreset'))) await loadPtzPresets(channelId);
}

async function gotoPtzPreset() {
  const token = $('ptz-preset-list').value;
  if (!ptzProfileToken || !token) {
    $('ptz-msg').textContent = t('ptz.notSupported');
    return;
  }
  const channelId = Number($('ptz-channel').value);
  const resp = await apiRaw(`/api/ptz/${channelId}/presets/${encodeURIComponent(token)}/goto`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ profileToken: ptzProfileToken }),
  }).catch(() => null);
  await ptzReport(resp, t('ptz.gonePreset'));
}

async function deletePtzPreset() {
  const token = $('ptz-preset-list').value;
  if (!ptzProfileToken || !token) {
    $('ptz-msg').textContent = t('ptz.notSupported');
    return;
  }
  const channelId = Number($('ptz-channel').value);
  const resp = await apiRaw(`/api/ptz/${channelId}/presets/${encodeURIComponent(token)}?profileToken=${encodeURIComponent(ptzProfileToken)}`, {
    method: 'DELETE',
  }).catch(() => null);
  if (await ptzReport(resp, t('ptz.deletedPreset'))) await loadPtzPresets(channelId);
}

/**
 * 方向盤與變焦採「按住移動、放開停止」：ONVIF 的 ContinuousMove 是速度命令，
 * 不是單步位移，點一下就走一步的相機會在放開後持續移動。
 */
function bindPtzPad() {
  for (const btn of document.querySelectorAll('[data-move]')) {
    const issue = (ev) => {
      ev.preventDefault();
      const [pan, tilt, zoom] = btn.dataset.move.split(',').map(Number);
      // 點一下轉一小格：脈衝自己送 Stop，不再等放開（放開只當安全網）。
      ptzPulse(pan, tilt, zoom, ptzPageTarget());
    };
    btn.addEventListener('pointerdown', issue);
    btn.addEventListener('keydown', (ev) => {
      if (ev.key === 'Enter' || ev.key === ' ') {
        ev.preventDefault();
        issue(ev);
      }
    });
  }
  document.addEventListener('pointerup', stopAllPtz);
  $('ptz-stop').addEventListener('click', () => fire(ptzStop()));
  $('ptz-home').addEventListener('click', () => fire(ptzHome()));

  // Esc 與「分頁切走／視窗失焦」一律停止：滑鼠放開的事件不一定會送到（拖到瀏覽器外面、
  // 切到別的視窗、手機上來電），而鏡頭會一直轉到逾時——這是安全問題，不只是體驗問題。
  // 懸浮控制也必須一起停，否則從監看牆切走後那台相機仍會自己轉。
  document.addEventListener('keydown', (ev) => {
    if (ev.key === 'Escape') stopAllPtz();
  });
  document.addEventListener('visibilitychange', () => {
    if (document.hidden) stopAllPtz();
  });
  window.addEventListener('blur', stopAllPtz);

  // 速度：滑桿與慢／快兩顆按鈕（與參考機同一組控制），值存在本機，換頁不會被重置。
  const slider = $('ptz-speed');
  if (slider) {
    const remembered = Number(localStorage.getItem('helivms.ptzSpeed'));
    // 沒有記住過速度時用最小檔；懸浮控制共用這個值，全速會讓操作員一按就轉過頭。
    setPtzSpeed(Number.isFinite(remembered) && remembered > 0 ? remembered : 1);
    slider.addEventListener('input', () => setPtzSpeed(Number(slider.value)));
  }
  $('ptz-slower')?.addEventListener('click', () => setPtzSpeed(ptzSpeedLevel() - 1));
  $('ptz-faster')?.addEventListener('click', () => setPtzSpeed(ptzSpeedLevel() + 1));
  $('ptz-preset-update')?.addEventListener('click', () => fire(updatePtzPreset()));
}

/**
 * 監看牆的懸浮 PTZ。⌖ 只切換這一格的 overlay：不切分頁、不開第二條 WHEP，
 * 所以操作員一邊看畫面一邊控制鏡頭，也不會多佔一個觀看名額。
 */
async function toggleCellPtz(cell, channelId) {
  const overlay = cell?.querySelector?.('.live-ptz');
  if (!overlay || !Number.isInteger(channelId) || channelId <= 0) return;
  if (activeFloatingPtz?.cell === cell) {
    closeFloatingPtz();
    return;
  }
  // 同時只開一格：兩台一起轉無助於比對，反而容易在放開時忘了其中一台還在動。
  closeFloatingPtz();
  const msg = overlay.querySelector('.live-ptz-status');
  overlay.hidden = false;
  activeFloatingPtz = { cell, target: { channelId, token: '', msg } };
  msg.textContent = t('ptz.connecting');
  const token = await ensureFloatingPtz(channelId, msg);
  // 等 ONVIF 回應時操作員可能已換格或關掉；舊的回應不能回來寫新的狀態列。
  if (activeFloatingPtz?.cell !== cell) return;
  if (token) activeFloatingPtz.target.token = token;
}

async function ensureFloatingPtz(channelId, msg) {
  const cached = floatingPtzProfiles.get(channelId);
  if (cached) {
    msg.textContent = t('ptz.connected');
    return cached;
  }
  const profiles = await resolvePtzProfiles(channelId, msg);
  if (!profiles) return null;
  const token = profiles[0].token;
  if (!token) {
    msg.textContent = t('ptz.noProfiles');
    return null;
  }
  floatingPtzProfiles.set(channelId, token);
  msg.textContent = t('ptz.connected');
  return token;
}

/** 收掉懸浮控制；關閉前一定要送 Stop（ContinuousMove 是速度命令，不會自己停）。 */
function closeFloatingPtz() {
  const active = activeFloatingPtz;
  if (!active) return;
  activeFloatingPtz = null;
  active.cell.querySelector('.live-ptz')?.setAttribute('hidden', '');
  if (active.target.token) fire(ptzStop(active.target));
  active.target.msg.textContent = '';
}

function stopAllPtz() {
  fire(ptzStop());
  if (activeFloatingPtz) fire(ptzStop(activeFloatingPtz.target));
}

/** 只接受目前那一格（且已開啟）的按鈕，避免舊格子的殘留事件控制到別台。 */
function floatingTarget(event) {
  const btn = event.target.closest?.('[data-ptz-move]');
  if (!btn || !activeFloatingPtz) return null;
  if (btn.closest('.live-cell') !== activeFloatingPtz.cell) return null;
  return activeFloatingPtz.target;
}

function issueFloatingMove(target, value) {
  if (!target.token) {
    // 還在等 ONVIF 回應，不能誤報「不支援」——那會讓操作員以為設備壞了。
    target.msg.textContent = t('ptz.connecting');
    return;
  }
  const [pan, tilt, zoom] = String(value).split(',').map(Number);
  // 與 PTZ 頁共用同一套「點一下一小格」脈衝，幅度不會因按太久或 SOAP 慢而變大。
  ptzPulse(pan, tilt, zoom, target);
}

function onFloatingPtzDown(event) {
  const target = floatingTarget(event);
  if (!target) return;
  event.preventDefault();
  issueFloatingMove(target, event.target.closest('[data-ptz-move]').dataset.ptzMove);
}

function onFloatingPtzKeyDown(event) {
  if (event.key !== 'Enter' && event.key !== ' ') return;
  const target = floatingTarget(event);
  if (!target) return;
  event.preventDefault();
  issueFloatingMove(target, event.target.closest('[data-ptz-move]').dataset.ptzMove);
}

function onFloatingPtzClick(event) {
  const btn = event.target.closest?.('[data-ptz-action]');
  if (!btn || !activeFloatingPtz) return;
  if (btn.closest('.live-cell') !== activeFloatingPtz.cell) return;
  if (btn.dataset.ptzAction === 'close') closeFloatingPtz();
  else if (btn.dataset.ptzAction === 'stop') fire(ptzStop(activeFloatingPtz.target));
  else if (btn.dataset.ptzAction === 'home') fire(ptzHome(activeFloatingPtz.target));
}

/**
 * 攝影機 IO 接點（乾接點）。DI 只列出端子——ONVIF 沒有「輪詢 DI 目前狀態」的操作，
 * 輸入狀態只在事件中回報；DO 則可以 SetRelayOutputState 直接切換。
 * 「不支援 IO」由後端的 409 表達（與 PTZ 同一套語意），所以這裡要看狀態碼而不是只看 ok。
 */
async function loadIo(event) {
  if (event) event.preventDefault();
  const channelId = Number($('io-channel').value);
  const msg = $('io-msg');
  if (!Number.isInteger(channelId) || channelId <= 0) {
    msg.textContent = t('state.needChannel');
    return;
  }
  msg.textContent = t('state.loading');
  const inputsResp = await apiRaw(`/api/io/${channelId}/inputs`).catch(() => null);
  if (!inputsResp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (inputsResp.status === 409) {
    renderIoInputs([]);
    renderIoOutputs([]);
    msg.textContent = t('io.notSupported');
    return;
  }
  if (!inputsResp.ok) {
    const info = await inputsResp.json().catch(() => null);
    msg.textContent = t('io.loadFailed', { reason: errorLine(info, inputsResp.status, String(inputsResp.status)) });
    return;
  }
  const inputs = (await inputsResp.json()).inputs ?? [];
  const outputsResp = await apiRaw(`/api/io/${channelId}/outputs`).catch(() => null);
  const outputs = outputsResp?.ok ? ((await outputsResp.json()).outputs ?? []) : [];
  renderIoInputs(inputs);
  renderIoOutputs(outputs);
  msg.textContent = t('io.loaded', { inputs: inputs.length, outputs: outputs.length });
}

function renderIoInputs(rows) {
  $('io-inputs').querySelector('tbody').innerHTML = rows
    .map((r) => `<tr><td>${esc(r.token)}</td><td>${esc(r.name || '—')}</td><td>${esc(r.label || '—')}</td></tr>`)
    .join('');
}

function renderIoOutputs(rows) {
  // 唯讀帳號的繼電器按鈕要 disabled（後端會 403，但可按的按鈕本身就是誤導）。
  // 走 esc() 是為了 security 契約（innerHTML 樣板的每個插值都要是 esc/tx/Number）。
  const disabled = esc(readOnly ? ' disabled' : '');
  $('io-outputs').querySelector('tbody').innerHTML = rows
    .map((r) => `<tr><td>${esc(r.token)}</td><td>${esc(r.name || '—')}</td><td>${esc(r.label || '—')}</td><td><button type="button" data-io-relay="${esc(r.token)}" data-io-active="1"${esc(disabled)}>${tx('io.activate')}</button> <button type="button" data-io-relay="${esc(r.token)}" data-io-active="0"${esc(disabled)}>${tx('io.deactivate')}</button></td></tr>`)
    .join('');
}

async function switchIoRelay(button) {
  if (readOnly) return;
  const channelId = Number($('io-channel').value);
  const token = button.dataset.ioRelay;
  const active = button.dataset.ioActive === '1';
  const msg = $('io-msg');
  const resp = await apiRaw(`/api/io/${channelId}/outputs/${encodeURIComponent(token)}/state`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ active }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (resp.ok) {
    msg.textContent = t('io.switched', { token });
    return;
  }
  const info = await resp.json().catch(() => null);
  msg.textContent = t('io.switchFailed', { reason: errorLine(info, resp.status) });
}

// 必須是函式而不是模組層級常數：常數會在 import 時就把譯文定死，切換語言後這張表不會更新。
const FORENSIC_SOURCE_NAMES = { 1: () => t('replay.sourceAlarm'), 2: () => t('replay.source'), 4: () => 'POS', 8: () => t('replay.sourceEdgeAi') };
// 事件頁的來源類型下拉只是一層本機過濾：後端 /api/events/search 仍收同一組 q/from/to/limit，
// 不為了「畫面像参考機」另開端點。0 代表全部，其餘是 ForensicSource 的位元值。
const FORENSIC_SOURCE_FILTERS = { all: 0, alarm: 1, access: 2, pos: 4, edge: 8 };
// 只有警報事件有對應的攝影機錄影；門禁／POS／邊緣 AI 命中沒有 channel，不能假造一個。
const FORENSIC_SOURCE_ALARM = 1;
const FORENSIC_SOURCE_DOOR = 2;
const EVENT_REPLAY_WINDOW_MS = 30_000;
let eventSearchRows = [];

/** 事件中心刷卡紀錄 → 門禁刷卡記錄深連結（帶事件時刻與卡號）。 */
function jumpEventToAccess(button) {
  const at = button.dataset.eventAt || '';
  const card = button.dataset.eventCard || '';
  const params = new URLSearchParams();
  if (at) {
    const d = new Date(at);
    if (!Number.isNaN(d.getTime())) {
      const start = new Date(d);
      start.setSeconds(0, 0);
      const end = new Date(start.getTime() + 60000);
      params.set('from', start.toISOString());
      params.set('to', end.toISOString());
    }
  }
  if (card) {
    params.set('card', card);
  }
  params.set('source', 'access');
  const query = params.toString();
  window.location.hash = `#access/events${query ? `?${query}` : ''}`;
}

/** 解析事件中心 URL hash（#events?source=access&q=...）；不是事件深連結回 null。 */
function eventsHashState() {
  const match = /^#events(?:\?(.*))?$/.exec(window.location.hash || '');
  if (!match) {
    return null;
  }
  return { params: new URLSearchParams(match[1] || '') };
}

/** 目前 hash 上與事件中心有關的條件（#events?... 或 #access/events?...）。 */
function currentEventDeepLinkParams() {
  const events = eventsHashState();
  if (events) {
    return events.params;
  }
  const access = accessHashState();
  return access && access.page === 'events' ? access.params : new URLSearchParams();
}

/** 依事件中心表單目前值組出深連結查詢（§307）：q／source／from／to。 */
function eventsFormParams() {
  const params = new URLSearchParams();
  const q = $('q')?.value.trim();
  if (q) {
    params.set('q', q);
  }
  const source = $('event-type')?.value;
  if (source && source !== 'all') {
    params.set('source', source);
  }
  const from = $('event-from')?.value;
  if (from) {
    params.set('from', new Date(from).toISOString());
  }
  const to = $('event-to')?.value;
  if (to) {
    params.set('to', new Date(to).toISOString());
  }
  return params;
}

/** 在事件中心顯示目前的深連結條件（§307）；沒有條件時隱藏整列。 */
function renderEventsDeepLink(params) {
  const box = $('events-deeplink');
  const text = $('events-deeplink-text');
  if (!box || !text) {
    return;
  }
  const parts = [];
  const source = params.get('source');
  if (source) {
    parts.push(t('access.deepSource', { value: source === 'access' ? t('access.deepSourceAccess') : source }));
  }
  const q = params.get('q');
  if (q) {
    parts.push(t('events.deepKeyword', { value: q }));
  }
  const fromText = params.get('from') ? localDateTimeValue(params.get('from')).replace('T', ' ') : '';
  if (fromText) {
    parts.push(t('access.deepFrom', { value: fromText }));
  }
  const toText = params.get('to') ? localDateTimeValue(params.get('to')).replace('T', ' ') : '';
  if (toText) {
    parts.push(t('access.deepTo', { value: toText }));
  }
  const card = params.get('card');
  if (card) {
    parts.push(t('access.deepCard', { value: card }));
  }
  if (parts.length === 0) {
    box.hidden = true;
    text.textContent = '';
    return;
  }
  text.textContent = t('access.deepConditions', { list: parts.join(' · ') });
  box.hidden = false;
}

/** 把事件中心表單條件寫回 #events?… 並更新條件列（§307）。 */
function syncEventsHash() {
  const params = eventsFormParams();
  const query = params.toString();
  window.history.replaceState(null, '', `#events${query ? `?${query}` : ''}`);
  renderEventsDeepLink(params);
}

/** 套用事件中心深連結（#events?source=access&q=...&from=...&to=...）：切到事件分頁、帶入表單並查詢。 */
function applyEventsHash() {
  const state = eventsHashState();
  if (!state) {
    return false;
  }
  showTab('events');
  const params = state.params;
  const q = params.get('q') ?? '';
  if ($('q')) {
    $('q').value = q;
  }
  const source = params.get('source');
  if (source && $('event-type') && [...$('event-type').options].some((option) => option.value === source)) {
    $('event-type').value = source;
  }
  const from = params.get('from');
  if (from && $('event-from')) {
    $('event-from').value = localDateTimeValue(from);
  }
  const to = params.get('to');
  if (to && $('event-to')) {
    $('event-to').value = localDateTimeValue(to);
  }
  renderEventsDeepLink(params);
  if (q.trim()) {
    fire(searchEvents(q));
  }
  return true;
}

/** 一鍵清除事件中心深連結條件（§307）：欄位回預設、hash 回到 #events、清空結果。 */
function clearEventsDeepLink() {
  if ($('q')) {
    $('q').value = '';
  }
  if ($('event-type')) {
    $('event-type').value = 'all';
  }
  if ($('event-from')) {
    $('event-from').value = '';
  }
  if ($('event-to')) {
    $('event-to').value = '';
  }
  if ($('events')) {
    $('events').querySelector('tbody').innerHTML = '';
  }
  eventSearchRows = [];
  if ($('events-msg')) {
    $('events-msg').textContent = '';
  }
  renderEventsDeepLink(new URLSearchParams());
  window.history.replaceState(null, '', '#events');
}

/** 複製目前深連結（§307／§308／§309）：回傳是否成功；有 messageId 時順便寫訊息。 */
async function copyDeepLink(messageId) {
  const link = window.location.href;
  const msg = messageId ? $(messageId) : null;
  if (!navigator.clipboard?.writeText) {
    if (msg) {
      msg.textContent = t('access.deepLinkCopyFailed');
    }
    return false;
  }
  try {
    await navigator.clipboard.writeText(link);
    if (msg) {
      msg.textContent = t('access.deepLinkCopied');
    }
    return true;
  } catch {
    if (msg) {
      msg.textContent = t('access.deepLinkCopyFailed');
    }
    return false;
  }
}

/** 複製目前的事件中心深連結（§307）。 */
function copyEventsDeepLink() {
  copyDeepLink('events-deeplink-msg');
}

/** 複製目前的刷卡記錄深連結（§308）：沿用事件中心那套。 */
function copyAccessEventsDeepLink() {
  copyDeepLink('access-events-deeplink-msg');
}

/** 把事件頁的可見時間範圍轉成後端要的 UTC；空值沿用原本「最近 24 小時」的行為。 */
function eventQueryWindow() {
  const now = new Date();
  const fromText = $('event-from')?.value;
  const toText = $('event-to')?.value;
  const from = fromText ? new Date(fromText) : new Date(now.getTime() - 24 * 3600 * 1000);
  const to = toText ? new Date(toText) : now;
  if (Number.isNaN(from.getTime()) || Number.isNaN(to.getTime()) || to <= from) {
    $('events-msg').textContent = t('state.needRange');
    return null;
  }
  return { from: from.toISOString(), to: to.toISOString() };
}

/** 事件搜尋列的內容文字（§173）：警報命中帶事件類型標籤（如「刷卡被拒」）再接原文。 */
function eventSearchText(hit, text) {
  const typeLabel = eventTypeLabel(hit?.eventType ?? hit?.EventType ?? '');
  const body = text || '—';
  return typeLabel ? `${typeLabel} · ${body}` : body;
}

async function searchEvents(raw) {
  const q = raw.trim();
  if (!q) {
    $('events-msg').textContent = t('state.needKeyword');
    return;
  }
  const range = eventQueryWindow();
  if (!range) return;
  const limit = 50;
  const sourceValue = $('event-type')?.value;
  const accessAlarmOnly = sourceValue === 'access-alarm';
  const visitorOnly = sourceValue === 'visitor';
  const reservationOnly = sourceValue === 'reservation';
  const sourceFilter = accessAlarmOnly || visitorOnly || reservationOnly ? 0 : (FORENSIC_SOURCE_FILTERS[sourceValue] ?? 0);
  const params = new URLSearchParams({ q, from: range.from, to: range.to, limit: String(limit) });
  const page = await api(`/api/events/search?${params}`).catch(() => null);
  if (!page) {
    $('events-msg').textContent = t('state.disconnected');
    return;
  }
  const rows = (page.items ?? [])
    .map((hit) => ({ hit, row: eventRow(hit) }))
    .filter(({ hit, row }) => (accessAlarmOnly
      ? String(hit.eventType ?? hit.EventType ?? '').startsWith('access_')
      : reservationOnly
        ? String(hit.eventType ?? hit.EventType ?? '').startsWith('access_visitor_reservation_')
        : visitorOnly
          ? String(hit.eventType ?? hit.EventType ?? '').startsWith('access_visitor_')
          : !sourceFilter || (row.source & sourceFilter) !== 0));
  eventSearchRows = rows;
  $('events').querySelector('tbody').innerHTML = rows
    .map(({ hit, row }) => {
      const { id, at, time, source, text, status } = row;
      // 只有警報事件能回到攝影機錄影；門禁／POS／AI 命中沒有 channel，
      // 硬帶一個號碼只會播到別台，所以那些列的按鈕直接隱藏。
      // 用 esc() 包住 hidden 的取值（只會是 '' 或 ' hidden'），讓每一個插值都在
      // innerHTML 安全守護的掃描範圍內，而不是把整顆按鈕藏到區塊外的變數裡。
      const canReplay = source === FORENSIC_SOURCE_ALARM && Boolean(at);
      const canAccessEvents = source === FORENSIC_SOURCE_DOOR && Boolean(at);
      const accessCard = source === FORENSIC_SOURCE_DOOR
        ? (String(hit.text ?? hit.Text ?? '').trim().split(/\s+/)[0] || '')
        : '';
      const displayText = eventSearchText(hit, text);
      return `<tr><td>${esc(id ? '#' + id : '')}</td><td>${esc(time)}</td><td>${esc(FORENSIC_SOURCE_NAMES[source]?.() ?? '—')}</td><td>${esc(displayText)}</td><td>${esc(status || '—')}</td><td><button type="button" class="btn-quiet event-replay"${esc(canReplay ? '' : ' hidden')} data-event-id="${esc(id)}" data-event-at="${esc(at)}" title="${tx('event.toReplay')}">${tx('event.toReplay')}</button> <button type="button" class="btn-quiet event-access"${esc(canAccessEvents ? '' : ' hidden')} data-event-at="${esc(at)}" data-event-card="${esc(accessCard)}" title="${tx('event.toAccessEvents')}">${tx('event.toAccessEvents')}</button></td></tr>`;
    })
    .join('');
  if (rows.length === 0) {
    $('events-msg').textContent = t('state.noResults');
  } else if (rows.length >= limit) {
    $('events-msg').textContent = t('search.foundCapped', { total: rows.length, shown: rows.length });
  } else {
    $('events-msg').textContent = t('search.found', { total: rows.length });
  }
}

/**
 * 從既有的 /api/events 回查警報事件的頻道。
 * /api/events/search 的 ForensicSearchHit 刻意沒有 channel，但 /api/events 的
 * AlarmEventRecord 有；用事件時刻 ±1 秒當視窗、再依 id 比對，不為一顆按鈕新增端點。
 * 查不到就回 0：讓操作員自己確認，也不要猜一個號碼讓證據指到別台攝影機。
 */
async function resolveAlarmChannel(alarmId, at) {
  if (!Number.isFinite(alarmId) || alarmId <= 0) return 0;
  const center = new Date(at).getTime();
  if (!Number.isFinite(center)) return 0;
  const params = new URLSearchParams({
    from: new Date(center - 1000).toISOString(),
    to: new Date(center + 1000).toISOString(),
    limit: '200',
  });
  try {
    const page = await api(`/api/events?${params}`);
    const match = (page.items ?? []).find((item) => Number(item.id) === alarmId);
    return Number(match?.channelId ?? 0);
  } catch {
    return 0;
  }
}

/**
 * 事件 → 回放：把事件時刻前後各 30 秒帶進回放表單並切到播放器。
 * 不自動載入：先讓操作員看到「這段是哪一天、哪一頻道」，確認後按載入才啟動解碼，
 * 避免點一下事件就開一條 ffmpeg 而畫面 Loading 半天。
 */
async function jumpEventToReplay(button) {
  const at = new Date(button.dataset.eventAt);
  if (!Number.isFinite(at.getTime())) {
    $('events-msg').textContent = t('event.replayBadTime');
    return;
  }
  const channelId = await resolveAlarmChannel(Number(button.dataset.eventId), at.toISOString());
  if (channelId > 0) {
    const sel = $('play-channel');
    // 事件頻道可能已停用、不在下拉清單裡；先補一個選項再選，
    // 否則 select.value 設定會失敗，操作員點事件只看到空白的頻道欄。
    if (sel && ![...sel.options].some((o) => o.value === String(channelId))) {
      sel.add(new Option(`#${channelId}`, String(channelId)));
    }
    if (sel) sel.value = String(channelId);
  }
  $('play-from').value = toLocalInputValue(new Date(at.getTime() - EVENT_REPLAY_WINDOW_MS));
  $('play-to').value = toLocalInputValue(new Date(at.getTime() + EVENT_REPLAY_WINDOW_MS));
  showTab('playback');
  showSubTab('playback', 'player');
  $('play-msg').textContent = channelId > 0
    ? t('event.replayReady', { channel: String(channelId) })
    : t('event.replayChannelUnknown');
}

/** 設定頁：GET /api/config 讀回目前值；configCard 正規化欄位大小寫與預設值。 */
async function loadSettings() {
  populateSettingsDatalists();
  const msg = $('settings-msg');
  const devices = await api('/api/devices').catch(() => []);
  fillAccessDatalist('settings-device-list', (Array.isArray(devices) ? devices : []).map((d) => ({ value: d.id, label: d.name || `#${d.id}` })));
  try {
    const card = configCard(await api('/api/config'));
    $('set-auth-enabled').checked = card.authEnabled;
    $('set-lock-threshold').value = String(card.lockoutThreshold);
    $('set-lock-minutes').value = String(card.lockoutMinutes);
    $('set-retention-days').value = String(card.recordingRetentionDays);
    $('set-watermark-gb').value = String(card.recordingWatermarkGb);
    $('set-alarm-retention').value = String(card.alarmRetentionDays);
    $('set-audit-retention').value = String(card.auditRetentionDays);
    $('set-access-retention').value = String(card.accessRetentionDays);
    $('set-access-heartbeat-missed').value = String(card.accessHeartbeatMissed);
    $('set-access-command-dispatch').checked = !!card.accessCommandDispatch;
    $('set-access-card-expiry-days').value = String(card.accessCardExpiryDays);
    $('set-access-denied-notify').checked = !!card.accessDeniedNotify;
    $('set-access-timesync-enabled').checked = !!card.accessTimeSyncEnabled;
    $('set-access-timesync-interval').value = String(card.accessTimeSyncIntervalHours);
    $('set-access-timesync-max-offset').value = String(card.accessTimeSyncMaxOffsetSeconds);
    applyExportPreferences(!!card.exportCommentHeader, !!card.exportFilenameTimestamp);
    if (msg) msg.textContent = '';
  } catch (err) {
    if (msg) msg.textContent = t('setting.loadFailed');
  }
  await refreshUsage();
}

/** 用量唯讀摘要。文字在執行時產生，所以切換語系時也要重繪（見 applyLocale）。 */
async function refreshUsage() {
  const el = $('settings-usage');
  if (!el) return;
  try {
    const usage = await api('/api/config/usage');
    el.textContent = t('setting.usage', { gb: Number(usage.gb ?? 0).toFixed(1), days: usage.retentionDays });
  } catch (err) {
    el.textContent = '';
  }
}

// ── 裝置資訊（對齊 QCV8001 web 的 Info 頁）────────────────────────────────
//
// 雙欄表格：左「系統」（產品／版本／時間／授權）、右「儲存與狀態」（用量／容量／健康）。
// 資料全部來自既有 API；/config/usage 會做資料夾層級對帳（ReconcileUsage）所以只在
// 開啟分頁時載入，不進 12 秒輪詢——每 12 秒掃一次錄影目錄是白花的磁碟成本。

/** 位元組 → 人類可讀；小數一位，避免表格欄寬抖動。 */
function formatBytes(bytes) {
  const value = Number(bytes ?? 0);
  if (!Number.isFinite(value)) return '—';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let unit = 0;
  let size = value;
  while (size >= 1024 && unit < units.length - 1) {
    size /= 1024;
    unit += 1;
  }
  return `${size.toFixed(unit === 0 ? 0 : 1)} ${units[unit]}`;
}

/** 剩餘可錄秒數 → 「N 天 H 小時」；狀態不是 known 時顯示佔位（—），不能印 0。 */
function formatRemaining(seconds, state) {
  if (state !== 'known') return '—';
  const total = Math.max(0, Math.floor(Number(seconds ?? 0) / 60));
  const days = Math.floor(total / 1440);
  const hours = Math.floor((total % 1440) / 60);
  if (days > 0) return t('info.remainDays', { days, hours });
  return t('info.remainHours', { hours, minutes: total % 60 });
}

/** 授權／容量／磁碟健康的狀態字串都來自伺服器，前端只補翻譯；未知值保留原字串。 */
function localizedState(key, state) {
  const value = String(state ?? '');
  const text = t(`${key}.${value}`);
  return text === `${key}.${value}` ? value : text;
}

async function refreshDeviceInfo() {
  const msg = $('info-msg');
  const systemBody = $('info-system')?.querySelector('tbody');
  const storageBody = $('info-storage')?.querySelector('tbody');
  const driveBody = $('info-drives')?.querySelector('tbody');
  if (!systemBody || !storageBody || !driveBody) return;

  // 五個來源各自容錯：任何一個讀不到，其他欄位照常顯示，那一格寫「—」。
  const [health, license, usage, capacity, disks] = await Promise.all([
    api('/api/health').catch(() => null),
    api('/api/license').catch(() => null),
    api('/api/config/usage').catch(() => null),
    api('/api/recording/capacity').catch(() => null),
    api('/api/system/disk-health').catch(() => null),
  ]);

  const session = readSession();
  const dash = '—';
  // 授權拆成兩列：狀態（未授權時附伺服器的說明）與續期提醒（伺服端算好的文案）。
  // 這些先算成「未跳脫」的原文，模板裡一律 esc(...) 一次跳脫（安全測試的規則：
  // innerHTML 模板的每個插值都必須以 esc/tx/Number 開頭，所以不能插變數本身）。
  const licenseState = license
    ? license.decision === 'Valid'
      ? license.decision
      : `${license.decision}${license.message ? ` · ${license.message}` : ''}`
    : dash;
  const licenseExpiry = license?.expiryMessage || dash;
  const channelsRaw = health ? t('info.channelsLine', { count: Number(health.channels) }) : dash;
  const usageRaw = usage ? t('info.usageLine', { gb: Number(usage.gb ?? 0).toFixed(1), days: usage.retentionDays }) : dash;
  const capacityRaw = capacity
    ? t('info.capacityLine', {
        state: localizedState('info.capacityState', capacity.state),
        remain: formatRemaining(capacity.remainingSeconds, capacity.state),
      })
    : dash;
  const diskRaw = disks
    ? t('info.diskHealthLine', {
        state: localizedState('info.diskState', disks.state),
        failing: Number(disks.failing ?? 0),
        warning: Number(disks.warning ?? 0),
      })
    : dash;

  systemBody.innerHTML = [
    `<tr><th scope="row">${esc(t('info.product'))}</th><td>${esc('HeliVMS')}</td></tr>`,
    `<tr><th scope="row">${esc(t('info.database'))}</th><td>${esc(health?.database ?? dash)}</td></tr>`,
    `<tr><th scope="row">${esc(t('info.serverTime'))}</th><td>${esc(`${new Date().toLocaleString()} (${Intl.DateTimeFormat().resolvedOptions().timeZone})`)}</td></tr>`,
    `<tr><th scope="row">${esc(t('info.signedIn'))}</th><td>${esc(session ? `${session.name || ''}`.trim() || session.role : t('state.notSignedIn'))}</td></tr>`,
    `<tr><th scope="row">${esc(t('info.licenseState'))}</th><td>${esc(licenseState)}</td></tr>`,
    `<tr><th scope="row">${esc(t('info.licenseChannels'))}</th><td>${esc(license?.maxCameras != null ? String(license.maxCameras) : dash)}</td></tr>`,
    `<tr><th scope="row">${esc(t('info.licenseExpiry'))}</th><td>${esc(licenseExpiry)}</td></tr>`,
  ].join('');

  storageBody.innerHTML = [
    `<tr><th scope="row">${esc(t('info.channels'))}</th><td>${esc(channelsRaw)}</td></tr>`,
    `<tr><th scope="row">${esc(t('info.usage'))}</th><td>${esc(usageRaw)}</td></tr>`,
    `<tr><th scope="row">${esc(t('info.capacity'))}</th><td>${esc(capacityRaw)}</td></tr>`,
    `<tr><th scope="row">${esc(t('info.diskHealth'))}</th><td>${esc(diskRaw)}</td></tr>`,
  ].join('');

  const drives = disks?.drives ?? [];
  const byRoot = new Map((capacity?.drives ?? []).map((d) => [String(d.root), d]));
  driveBody.innerHTML = drives.length > 0
    ? drives
        .map((d) => {
          const cap = byRoot.get(String(d.root));
          return `<tr><td>${esc(d.root)}</td><td>${esc(d.model || dash)}</td><td>${esc(localizedState('info.diskState', d.state))}</td><td>${esc(d.temperatureC != null ? `${d.temperatureC}°C` : dash)}</td><td>${esc(cap ? formatBytes(cap.freeBytes) : dash)}</td><td>${esc(cap ? formatRemaining(cap.remainingSeconds, cap.state) : dash)}</td></tr>`;
        })
        .join('')
    : `<tr><td colspan="6">${esc(t('state.noResults'))}</td></tr>`;

  if (msg) msg.textContent = t('info.updatedAt', { time: new Date().toLocaleTimeString() });
}

// ── 匯出（對齊 QCV8001 web 的 Export／備份頁）────────────────────────────
//
// 工作清單吃既有 GET /api/exports；建立走 POST /api/exports（伺服器排程 ffmpeg）。
// 狀態徽章隨 12 秒輪詢刷新，操作員不用手動重整就知道工作跑完沒有。

/** 匯出工作的狀態值（伺服器小寫英文）→ 徽章樣式；未知的狀態沿用中性樣式。 */
function exportStatusClass(status) {
  switch (String(status ?? '')) {
    case 'finished':
      return 'export-status ok';
    case 'failed':
      return 'export-status fail';
    case 'running':
      return 'export-status run';
    default:
      return 'export-status';
  }
}

async function refreshExports() {
  const body = $('export-jobs')?.querySelector('tbody');
  if (!body) return;
  const meta = $('export-meta');
  let jobs;
  try {
    jobs = await api('/api/exports');
  } catch (err) {
    // §150：輪詢失敗要說出原因（403 →「需要管理員權限」），不能只顯示「沒有匯出工作」。
    body.innerHTML = `<tr><td colspan="7">${esc(t('export.loadFailed', { reason: err?.message ?? t('state.failed') }))}</td></tr>`;
    if (meta) meta.textContent = '';
    return;
  }
  const rows = Array.isArray(jobs) ? jobs : [];
  body.innerHTML = rows.length > 0
    ? rows
        .map((j) => `<tr><td>${Number(j.id)}</td><td>${esc(channelName(Number(j.channelId)))}</td><td class="wrap">${esc(formatTimestamp(j.startUtc))} – ${esc(formatTimestamp(j.endUtc))}</td><td><span class="${esc(exportStatusClass(j.status))}">${esc(localizedState('export.status', j.status))}</span></td><td>${esc(j.fileSizeBytes != null ? formatBytes(j.fileSizeBytes) : '—')}</td><td>${esc(formatTimestamp(j.createdUtc))}</td><td class="wrap">${esc(j.error || '—')}</td></tr>`)
        .join('')
    : `<tr><td colspan="7">${esc(t('export.empty'))}</td></tr>`;
  if (meta) meta.textContent = rows.length > 0 ? t('export.listMeta', { count: rows.length }) : '';
}

async function submitExport(event) {
  event.preventDefault();
  const msg = $('export-msg');
  const from = $('export-from')?.value;
  const to = $('export-to')?.value;
  const channelId = Number($('export-channel')?.value);
  if (!from || !to || !Number.isInteger(channelId) || channelId < 1) {
    if (msg) msg.textContent = t('export.needFields');
    return;
  }

  // datetime-local 是本地時間；API 收 UTC ISO 字串（與遠程回放的提交同一種換算）。
  const body = {
    channelId,
    stream: 'main',
    fromUtc: new Date(from).toISOString(),
    toUtc: new Date(to).toISOString(),
  };
  try {
    const response = await apiRaw('/api/exports', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
    });
    if (!response.ok) {
      const info = await response.json().catch(() => null);
      if (msg) msg.textContent = errorLine(info, response.status, t('export.createFailed'));
      return;
    }
    if (msg) msg.textContent = t('export.created');
    await refreshExports();
  } catch (err) {
    if (msg) msg.textContent = t('export.createFailed');
  }
}

/** 匯出分頁的頻道下拉與預設時段（今天 00:00 → 現在）。 */
function refreshExportSources() {
  const select = $('export-channel');
  if (select) {
    const current = select.value;
    select.innerHTML = localChannels
      .map((c) => `<option value="${Number(c.id)}">${esc(c.name)}</option>`)
      .join('');
    if (current && localChannels.some((c) => String(c.id) === current)) {
      select.value = current;
    } else if (localChannels.length > 0) {
      select.value = String(Number(localChannels[0].id));
    }
  }
  const from = $('export-from');
  const to = $('export-to');
  if (from && !from.value) {
    const start = new Date();
    start.setHours(0, 0, 0, 0);
    from.value = toLocalInputValue(start);
  }
  if (to && !to.value) to.value = toLocalInputValue(new Date());
}

/** datetime-local 欄位要的是本地時間（YYYY-MM-DDTHH:mm），不是 ISO UTC。 */
function toLocalInputValue(date) {
  const pad = (n) => String(n).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

/** 寫回設定。範圍驗證在伺服器端（各欄上限不同），錯誤訊息照後端回傳顯示。 */
let alertRules = [];
let alertRuleId = null;

let centralNodes = [];
let centralNodeId = null;

/** 中央節點（§215）：GET /api/central/nodes（探測所有啟用節點）＋/central/channels＋/central/alarms；列渲染全走 esc()。 */
async function refreshCentral() {
  const msg = $('central-msg');
  const nodesResp = await apiRaw('/api/central/nodes').catch(() => null);
  if (!nodesResp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!nodesResp.ok) {
    msg.textContent = t('central.failed', { reason: await failureText(nodesResp) });
    return;
  }
  centralNodes = await nodesResp.json().catch(() => null);
  if (!Array.isArray(centralNodes)) {
    centralNodes = [];
  }
  $('central-nodes').querySelector('tbody').innerHTML = centralNodes
    .map((n) => `<tr><td>${esc(n.id)}</td><td>${esc(n.name)}</td><td class="wrap">${esc(n.baseUrl)}</td><td>${esc(n.enabled ? '✓' : '—')}</td><td>${esc(n.online == null ? '—' : n.online ? t('central.onlineYes') : t('central.onlineNo'))}</td><td>${esc(n.version || '—')}</td><td>${esc(n.channels ?? '—')}</td><td>${esc(n.lastSeenUtc ? formatAuditTime(n.lastSeenUtc) : '—')}</td><td class="wrap">${esc(n.lastError || '—')}</td><td><button type="button" data-central-edit="${esc(n.id)}">${tx('central.edit')}</button> <button type="button" data-central-del="${esc(n.id)}">${tx('action.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = centralNodes.length
    ? t('central.loaded', { count: centralNodes.length })
    : t('central.empty');

  const channelsResp = await apiRaw('/api/central/channels').catch(() => null);
  if (channelsResp && channelsResp.ok) {
    const channels = await channelsResp.json().catch(() => null);
    if (Array.isArray(channels)) {
      $('central-channels').querySelector('tbody').innerHTML = channels
        .map((c) => `<tr><td>${esc(c.nodeName)}</td><td>${esc(c.channelId)}</td><td>${esc(c.channelName)}</td><td>${esc(c.enabled ? '✓' : '—')}</td></tr>`)
        .join('');
    }
  }

  const alarmsResp = await apiRaw('/api/central/alarms?take=100').catch(() => null);
  if (alarmsResp && alarmsResp.ok) {
    const alarms = await alarmsResp.json().catch(() => null);
    if (Array.isArray(alarms)) {
      $('central-alarms').querySelector('tbody').innerHTML = alarms
        .map((a) => `<tr><td>${esc(a.nodeName)}</td><td>${esc(a.eventId)}</td><td>${esc(a.channelId)}</td><td>${esc(a.eventType)}</td><td>${esc(a.status)}</td><td>${esc(a.priority)}</td><td>${esc(a.overdue ? '✓' : '—')}</td><td>${esc(formatAuditTime(a.startUtc))}</td></tr>`)
        .join('');
    }
  }
}

function selectCentralNode(id) {
  const node = centralNodes.find((n) => n.id === id);
  if (!node) return;
  centralNodeId = id;
  $('central-name').value = node.name ?? '';
  $('central-url').value = node.baseUrl ?? '';
  $('central-key').value = '';
  $('central-enabled').checked = !!node.enabled;
  $('central-form-msg').textContent = '';
}

/** 設定中心自由欄位格式檢查（§300）：URL 僅接受 http/https，路徑需為絕對路徑。 */
function isHttpUrl(value) {
  try {
    const url = new URL(String(value ?? '').trim());
    return url.protocol === 'http:' || url.protocol === 'https:';
  } catch {
    return false;
  }
}

function isAbsolutePath(value) {
  const text = String(value ?? '').trim();
  return /^[A-Za-z]:[\\/]/.test(text) || text.startsWith('\\\\') || text.startsWith('/');
}

/** 新增或更新中央節點（§215）：名稱與位址必填；金鑰編輯時留空＝不變（PUT 不帶 apiKey）。 */
async function saveCentralNode(event) {
  event.preventDefault();
  const msg = $('central-form-msg');
  const name = $('central-name').value.trim();
  const baseUrl = $('central-url').value.trim();
  if (!name || !baseUrl) {
    msg.textContent = t('central.invalid');
    return;
  }
  if (!isHttpUrl(baseUrl)) {
    msg.textContent = t('central.invalidUrl');
    return;
  }
  const key = $('central-key').value;
  const enabled = $('central-enabled').checked;
  const editing = centralNodeId !== null;
  const body = editing
    ? { name, baseUrl, apiKey: key ? key : null, enabled }
    : { name, baseUrl, apiKey: key || null, enabled };
  const url = editing ? `/api/central/nodes/${encodeURIComponent(centralNodeId)}` : '/api/central/nodes';
  const resp = await apiRaw(url, {
    method: editing ? 'PUT' : 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('central.failed', { reason: await failureText(resp) });
    return;
  }
  centralNodeId = null;
  $('central-key').value = '';
  await refreshCentral();
  $('central-form-msg').textContent = t('central.saved');
}

async function deleteCentralNode(id) {
  const msg = $('central-form-msg');
  const resp = await apiRaw(`/api/central/nodes/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('central.failed', { reason: await failureText(resp) });
    return;
  }
  if (centralNodeId === id) centralNodeId = null;
  await refreshCentral();
  $('central-form-msg').textContent = t('central.deleted');
}

/** 智慧牆看板（§214）：GET /api/smartwall/board（每頻道最新事件、排序、高亮、停留時間）；列渲染全走 esc()。 */
async function refreshSmartwallBoard() {
  const msg = $('smartwall-msg');
  const resp = await apiRaw('/api/smartwall/board').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('smartwall.failed', { reason: await failureText(resp) });
    return;
  }
  const cells = await resp.json().catch(() => null);
  if (!Array.isArray(cells)) return;
  $('smartwall-board').querySelector('tbody').innerHTML = cells
    .map((c) => `<tr><td>${esc(c.rank)}</td><td>${esc(c.channelId)}</td><td>${esc(c.eventType)}</td><td>${esc(c.priority)}</td><td>${esc(c.highlight ? t('smartwall.highlightYes') : t('smartwall.highlightNo'))}</td><td>${esc(c.age ?? '—')}</td></tr>`)
    .join('');
  msg.textContent = cells.length
    ? t('smartwall.loaded', { count: cells.length })
    : t('smartwall.empty');
}

/** 異地複寫狀態（§213）：GET /api/replication（唯讀）；列渲染全走 esc()。 */
async function refreshReplication() {
  const msg = $('replication-msg');
  const resp = await apiRaw('/api/replication').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('replication.failed', { reason: await failureText(resp) });
    return;
  }
  const jobs = await resp.json().catch(() => null);
  if (!Array.isArray(jobs)) return;
  $('replication').querySelector('tbody').innerHTML = jobs
    .map((j) => `<tr><td>${esc(j.id)}</td><td class="wrap">${esc(j.sourcePath)}</td><td class="wrap">${esc(j.destinationPath)}</td><td>${esc(j.intervalMinutes)}</td><td>${esc(j.enabled ? '✓' : '—')}</td><td>${esc(j.due ? t('replication.dueYes') : t('replication.dueNo'))}</td><td>${esc(j.lastRunUtc ? formatAuditTime(j.lastRunUtc) : '—')}</td><td>${esc(j.lastResult || '—')}</td><td>${esc(j.consecutiveFailures ?? 0)}</td><td class="wrap">${esc(j.lastError || '—')}</td></tr>`)
    .join('');
  msg.textContent = jobs.length
    ? t('replication.loaded', { count: jobs.length })
    : t('replication.empty');
}

/** 遮蔽區域查詢（§212）：GET /api/redactions（類型／來源 ID／頻道／起迄／上限 1–500）；列渲染全走 esc()。 */
async function refreshRedactions(event) {
  if (event) event.preventDefault();
  const msg = $('redaction-msg');
  const params = new URLSearchParams();
  const source = $('redaction-filter-source').value;
  if (source) params.set('sourceType', source);
  const refRaw = $('redaction-filter-ref').value.trim();
  if (refRaw !== '') params.set('refId', refRaw);
  const channelRaw = $('redaction-filter-channel').value.trim();
  if (channelRaw !== '') params.set('channelId', channelRaw);
  const fromValue = $('redaction-filter-from').value;
  if (fromValue) params.set('from', new Date(fromValue).toISOString());
  const toValue = $('redaction-filter-to').value;
  if (toValue) params.set('to', new Date(toValue).toISOString());
  const limitRaw = Number($('redaction-filter-limit').value || '200');
  params.set('limit', String(Number.isInteger(limitRaw) && limitRaw > 0 ? Math.min(limitRaw, 500) : 200));
  const query = params.toString();
  const resp = await apiRaw(`/api/redactions?${query}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('redactions.failed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  $('redactions').querySelector('tbody').innerHTML = rows
    .map((r) => `<tr><td>${esc(r.id)}</td><td>${esc(r.sourceType)}</td><td>${esc(r.refId)}</td><td>${esc(r.channelId)}</td><td>${esc(formatAuditTime(r.occurredAtUtc))}</td><td>${esc(redactionBoxText(r))}</td><td>${esc(r.filled ? '✓' : '—')}</td><td>${esc(formatAuditTime(r.createdAtUtc))}</td><td><button type="button" data-redaction-del="${esc(r.id)}">${tx('action.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = rows.length
    ? t('redactions.loaded', { count: rows.length })
    : t('redactions.empty');
}

/** 遮蔽區域文字（§212）：x,y,w,h。 */
function redactionBoxText(r) {
  return `${Number(r.x ?? 0)},${Number(r.y ?? 0)},${Number(r.width ?? 0)},${Number(r.height ?? 0)}`;
}

/** 新增遮蔽區域（§212）：類型 clip/snapshot、來源 ID 與頻道正整數、影像時間必填、面積為正。 */
async function createRedaction(event) {
  event.preventDefault();
  const msg = $('redaction-create-msg');
  const sourceType = $('redaction-source').value;
  const refId = Number($('redaction-ref').value);
  const channelId = Number($('redaction-channel').value);
  const occurredValue = $('redaction-occurred').value;
  const x = Number($('redaction-x').value || '0');
  const y = Number($('redaction-y').value || '0');
  const width = Number($('redaction-width').value);
  const height = Number($('redaction-height').value);
  if ((sourceType !== 'clip' && sourceType !== 'snapshot')
    || !Number.isInteger(refId) || refId < 1
    || !Number.isInteger(channelId) || channelId < 1
    || !occurredValue
    || !Number.isInteger(x) || x < 0 || !Number.isInteger(y) || y < 0
    || !Number.isInteger(width) || width <= 0 || !Number.isInteger(height) || height <= 0) {
    msg.textContent = t('redactions.invalid');
    return;
  }
  const resp = await apiRaw('/api/redactions', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      sourceType,
      refId,
      channelId,
      occurredAtUtc: new Date(occurredValue).toISOString(),
      x,
      y,
      width,
      height,
      filled: $('redaction-filled').checked,
    }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('redactions.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshRedactions();
  $('redaction-create-msg').textContent = t('redactions.created');
}

async function deleteRedaction(id) {
  const msg = $('redaction-msg');
  const resp = await apiRaw(`/api/redactions/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('redactions.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshRedactions();
  $('redaction-msg').textContent = t('redactions.deleted');
}

/** 排程分鐘 → HH:mm（§211）。 */
function formatScheduleMinute(minute) {
  const m = Math.max(0, Number(minute ?? 0));
  const hh = String(Math.floor(m / 60)).padStart(2, '0');
  const mm = String(m % 60).padStart(2, '0');
  return `${hh}:${mm}`;
}

/** HH:mm → 分鐘（§211）：格式錯或超界回 null。 */
function parseScheduleMinute(text) {
  const match = /^([01]\d|2[0-3]):([0-5]\d)$/.exec(String(text ?? '').trim());
  if (!match) return null;
  return Number(match[1]) * 60 + Number(match[2]);
}

/** 錄影排程的星期遮罩預設鈕（§237）：bit0=週日…bit6=週六；0＝自訂（全部清空）。 */
function applySchedulePreset(mask) {
  for (let i = 0; i < 7; i += 1) {
    $(`schedule-day-${i}`).checked = mask !== 0 && (mask & (1 << i)) !== 0;
  }
}

/** 錄影排程（§211）：GET /api/recording/schedules；列渲染全走 esc()／tx()。 */
async function refreshSchedules() {
  const msg = $('schedule-msg');
  const resp = await apiRaw('/api/recording/schedules').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('schedules.failed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  $('schedules').querySelector('tbody').innerHTML = rows
    .map((s) => `<tr><td>${esc(s.id)}</td><td>${esc(s.channelId)}</td><td title="${esc(t('days.maskTip', { mask: s.daysMask }))}">${esc(s.daysText)}</td><td>${esc(`${formatScheduleMinute(s.startMinute)}–${formatScheduleMinute(s.endMinute)}`)}</td><td>${esc(s.enabled ? '✓' : '—')}</td><td><button type="button" data-schedule-del="${esc(s.id)}">${tx('action.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = rows.length
    ? t('schedules.loaded', { count: rows.length })
    : t('schedules.empty');
}

/** 新增錄影排程（§211）：頻道正整數、至少一天、起迄 HH:mm 且結束不早於開始。 */
async function createSchedule(event) {
  event.preventDefault();
  const msg = $('schedule-msg');
  const channelId = Number($('schedule-channel').value);
  let daysMask = 0;
  for (let i = 0; i < 7; i++) {
    if ($(`schedule-day-${i}`).checked) daysMask |= 1 << i;
  }
  const startMinute = parseScheduleMinute($('schedule-start').value);
  const endMinute = parseScheduleMinute($('schedule-end').value);
  if (!Number.isInteger(channelId) || channelId < 1 || daysMask === 0 || startMinute === null || endMinute === null || endMinute < startMinute) {
    msg.textContent = t('schedules.invalid');
    return;
  }
  const resp = await apiRaw('/api/recording/schedules', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      channelId,
      daysMask,
      startMinute,
      endMinute,
      enabled: $('schedule-enabled').checked,
    }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('schedules.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshSchedules();
  $('schedule-msg').textContent = t('schedules.created');
}

async function deleteSchedule(id) {
  const msg = $('schedule-msg');
  const resp = await apiRaw(`/api/recording/schedules/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('schedules.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshSchedules();
  $('schedule-msg').textContent = t('schedules.deleted');
}

/** 偵測查詢時間窗（§210）：欄位空著就填最近 24 小時。 */
function ensureDetectionWindow() {
  const from = $('detection-from');
  const to = $('detection-to');
  if (from && !from.value) from.value = toLocalInputValue(new Date(Date.now() - 24 * 60 * 60 * 1000));
  if (to && !to.value) to.value = toLocalInputValue(new Date());
}

/** 偵測紀錄（§210）：GET /api/detections（明細）＋/api/detections/summary（類別統計）；列渲染全走 esc()。 */
async function loadDetections(event) {
  if (event) event.preventDefault();
  ensureDetectionWindow();
  const msg = $('detection-msg');
  const fromValue = $('detection-from').value;
  const toValue = $('detection-to').value;
  const from = fromValue ? new Date(fromValue) : null;
  const to = toValue ? new Date(toValue) : null;
  if (!from || !to || !(to > from)) {
    msg.textContent = t('detections.needWindow');
    return;
  }
  const params = new URLSearchParams();
  params.set('from', from.toISOString());
  params.set('to', to.toISOString());
  const channelRaw = $('detection-channel').value.trim();
  if (channelRaw !== '') params.set('channelId', channelRaw);
  const cls = $('detection-class').value;
  if (cls) params.set('class', cls);
  const confRaw = $('detection-min-confidence').value.trim();
  if (confRaw !== '') params.set('minConfidence', confRaw);
  const limitRaw = Number($('detection-limit').value || '200');
  params.set('limit', String(Number.isInteger(limitRaw) && limitRaw > 0 ? Math.min(limitRaw, 500) : 200));
  const query = params.toString();
  const listResp = await apiRaw(`/api/detections?${query}`).catch(() => null);
  if (!listResp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!listResp.ok) {
    msg.textContent = t('detections.failed', { reason: await failureText(listResp) });
    return;
  }
  const items = await listResp.json().catch(() => null);
  if (!Array.isArray(items)) return;
  $('detection-list').querySelector('tbody').innerHTML = items
    .map((d) => `<tr><td>${esc(d.id)}</td><td>${esc(d.channelId)}</td><td>${esc(d.class)}</td><td>${esc(Number(d.confidence ?? 0).toFixed(2))}</td><td>${esc(detectionBoxText(d))}</td><td>${esc(formatAuditTime(d.detectedUtc))}</td></tr>`)
    .join('');

  const summaryResp = await apiRaw(`/api/detections/summary?${query}`).catch(() => null);
  if (summaryResp && summaryResp.ok) {
    const summary = await summaryResp.json().catch(() => null);
    if (Array.isArray(summary)) {
      $('detection-summary').querySelector('tbody').innerHTML = summary
        .map((c) => `<tr><td>${esc(c.class)}</td><td>${esc(c.count ?? 0)}</td></tr>`)
        .join('');
    }
  }
  msg.textContent = items.length
    ? t('detections.loaded', { count: items.length })
    : t('detections.empty');
}

/** 偵測框文字（§210）：x,y,w,h 各兩位小數。 */
function detectionBoxText(d) {
  const f = (v) => Number(v ?? 0).toFixed(2);
  return `${f(d.x)},${f(d.y)},${f(d.w)},${f(d.h)}`;
}

/** POS 查詢時間窗（§209）：欄位空著就填最近 24 小時（本地 datetime-local 值）。 */
function ensurePosWindow() {
  const from = $('pos-from');
  const to = $('pos-to');
  if (from && !from.value) from.value = toLocalInputValue(new Date(Date.now() - 24 * 60 * 60 * 1000));
  if (to && !to.value) to.value = toLocalInputValue(new Date());
}

/** 金額（分）→ 顯示字串（§209）：兩位小數。 */
function formatPosAmount(cents) {
  return (Number(cents ?? 0) / 100).toFixed(2);
}

/** POS 交易清單（§209）：GET /api/pos?from=&to=&deviceId=&limit=（Paged 回應）；列渲染全走 esc()。 */
async function loadPosEvents(event) {
  if (event) event.preventDefault();
  ensurePosWindow();
  const msg = $('pos-msg');
  const fromValue = $('pos-from').value;
  const toValue = $('pos-to').value;
  const from = fromValue ? new Date(fromValue) : null;
  const to = toValue ? new Date(toValue) : null;
  if (!from || !to || !(to > from)) {
    msg.textContent = t('pos.needWindow');
    return;
  }
  const params = new URLSearchParams();
  params.set('from', from.toISOString());
  params.set('to', to.toISOString());
  const deviceRaw = $('pos-device').value.trim();
  if (deviceRaw !== '') params.set('deviceId', deviceRaw);
  const limitRaw = Number($('pos-limit').value || '200');
  params.set('limit', String(Number.isInteger(limitRaw) && limitRaw > 0 ? Math.min(limitRaw, 1000) : 200));
  const resp = await apiRaw(`/api/pos?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('pos.failed', { reason: await failureText(resp) });
    return;
  }
  const page = await resp.json().catch(() => null);
  if (!page) return;
  const items = page.items ?? [];
  $('pos-events').querySelector('tbody').innerHTML = items
    .map((p) => `<tr><td>${esc(p.id)}</td><td>${esc(p.deviceId)}</td><td>${esc(p.registerId)}</td><td>${esc(p.transactionNo)}</td><td>${esc(formatPosAmount(p.amountCents))}</td><td>${esc(formatAuditTime(p.occurredAtUtc))}</td></tr>`)
    .join('');
  msg.textContent = items.length
    ? t('pos.loaded', { count: items.length })
    : t('pos.empty');
}

/** POS 對帳（§209）：GET /api/pos/recon?deviceId=&registerId=&from=&to= → 總數／相符／未符／重複。 */
async function runPosRecon() {
  const msg = $('pos-recon-msg');
  const result = $('pos-recon-result');
  ensurePosWindow();
  const deviceId = Number($('pos-device').value);
  const registerId = $('pos-register').value.trim();
  const from = $('pos-from').value ? new Date($('pos-from').value) : null;
  const to = $('pos-to').value ? new Date($('pos-to').value) : null;
  if (!Number.isInteger(deviceId) || deviceId < 1 || !registerId || !from || !to || !(to > from)) {
    msg.textContent = t('pos.needReconFields');
    return;
  }
  const params = new URLSearchParams();
  params.set('deviceId', String(deviceId));
  params.set('registerId', registerId);
  params.set('from', from.toISOString());
  params.set('to', to.toISOString());
  const resp = await apiRaw(`/api/pos/recon?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('pos.failed', { reason: await failureText(resp) });
    return;
  }
  const r = await resp.json().catch(() => null);
  if (!r) return;
  result.textContent = t('pos.reconResult', {
    total: r.total ?? 0,
    matched: r.matched ?? 0,
    unmatched: r.unmatched ?? 0,
    duplicates: r.duplicates ?? 0,
  });
  msg.textContent = t('pos.reconDone');
}

/** POS 異常偵測（§209）：GET /api/pos/anomalies?from=&to=&deviceId= → 摘要＋逐筆異常表。 */
async function runPosAnomalies() {
  const msg = $('pos-anomalies-msg');
  const summary = $('pos-anomalies-summary');
  ensurePosWindow();
  const from = $('pos-from').value ? new Date($('pos-from').value) : null;
  const to = $('pos-to').value ? new Date($('pos-to').value) : null;
  if (!from || !to || !(to > from)) {
    msg.textContent = t('pos.needWindow');
    return;
  }
  const params = new URLSearchParams();
  params.set('from', from.toISOString());
  params.set('to', to.toISOString());
  const deviceRaw = $('pos-device').value.trim();
  if (deviceRaw !== '') params.set('deviceId', deviceRaw);
  const resp = await apiRaw(`/api/pos/anomalies?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('pos.failed', { reason: await failureText(resp) });
    return;
  }
  const report = await resp.json().catch(() => null);
  if (!report) return;
  const anomalies = report.anomalies ?? [];
  summary.textContent = t('pos.anomaliesSummary', {
    total: report.total ?? 0,
    outliers: report.amountOutliers ?? 0,
    repeats: report.rapidRepeats ?? 0,
  });
  $('pos-anomalies').querySelector('tbody').innerHTML = anomalies
    .map((a) => `<tr><td>${esc(posAnomalyKindText(a.kind))}</td><td>${esc(a.id)}</td><td>${esc(a.registerId)}</td><td>${esc(formatPosAmount(a.amountCents))}</td><td>${esc(formatAuditTime(a.occurredAtUtc))}</td><td>${esc(Number(a.score ?? 0).toFixed(2))}</td><td>${esc(a.peerMedianCents == null ? '—' : formatPosAmount(a.peerMedianCents))}</td></tr>`)
    .join('');
  msg.textContent = anomalies.length ? t('pos.anomaliesLoaded', { count: anomalies.length }) : t('pos.anomaliesEmpty');
}

/** 異常種類（§209）：後端列舉序列化可能是數字（0/1）或名稱字串，兩種都認。 */
function posAnomalyKindText(kind) {
  const key = String(kind ?? '');
  if (key === '0' || key === 'AmountOutlier') return t('pos.kindOutlier');
  if (key === '1' || key === 'RapidRepeat') return t('pos.kindRepeat');
  return key || '—';
}

/** 認證提供者（§208）：GET /api/auth/providers；列渲染全走 esc()／tx()。 */
async function refreshAuthProviders() {
  const msg = $('auth-provider-msg');
  const resp = await apiRaw('/api/auth/providers').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('authProviders.failed', { reason: await failureText(resp) });
    return;
  }
  const providers = await resp.json().catch(() => null);
  if (!Array.isArray(providers)) return;
  $('auth-providers').querySelector('tbody').innerHTML = providers
    .map((p) => `<tr><td>${esc(p.id)}</td><td>${esc(p.name)}</td><td>${esc(p.kind)}</td><td>${esc(p.enabled ? '✓' : '—')}</td><td class="wrap">${esc(p.configJson || '—')}</td><td>${esc(formatAuditTime(p.createdAt))}</td><td><button type="button" data-auth-provider-toggle="${esc(p.id)}" data-auth-provider-enabled="${esc(p.enabled ? 'true' : 'false')}">${esc(p.enabled ? t('authProviders.disable') : t('authProviders.enable'))}</button> <button type="button" data-auth-provider-del="${esc(p.id)}">${tx('action.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = providers.length
    ? t('authProviders.loaded', { count: providers.length })
    : t('authProviders.empty');
}

/** 新增認證提供者（§208）：名稱、類型（ldap／oidc）與合法 JSON 設定必填。 */
async function createAuthProvider(event) {
  event.preventDefault();
  const msg = $('auth-provider-msg');
  const name = $('auth-provider-name').value.trim();
  const kind = $('auth-provider-kind').value;
  const configJson = $('auth-provider-config').value.trim();
  if (!name || !kind || !configJson) {
    msg.textContent = t('authProviders.needFields');
    return;
  }
  try {
    JSON.parse(configJson);
  } catch {
    msg.textContent = t('authProviders.invalidJson');
    return;
  }
  const resp = await apiRaw('/api/auth/providers', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ name, kind, configJson, enabled: $('auth-provider-enabled').checked }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('authProviders.failed', { reason: await failureText(resp) });
    return;
  }
  $('auth-provider-name').value = '';
  $('auth-provider-config').value = '{}';
  await refreshAuthProviders();
  $('auth-provider-msg').textContent = t('authProviders.created');
}

async function toggleAuthProvider(id, enabled) {
  const msg = $('auth-provider-msg');
  const resp = await apiRaw(`/api/auth/providers/${encodeURIComponent(id)}`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ enabled }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('authProviders.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAuthProviders();
  $('auth-provider-msg').textContent = t('authProviders.toggled');
}

async function deleteAuthProvider(id) {
  const msg = $('auth-provider-msg');
  const resp = await apiRaw(`/api/auth/providers/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('authProviders.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAuthProviders();
  $('auth-provider-msg').textContent = t('authProviders.deleted');
}

/** 證據中心（§207）：GET /api/evidence 清單＋GET /api/evidence/signing-keys 金鑰現況；列渲染全走 esc()。 */
async function refreshEvidence() {
  const msg = $('evidence-msg');
  const keys = $('evidence-keys');
  const resp = await apiRaw('/api/evidence').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('evidence.failed', { reason: await failureText(resp) });
    return;
  }
  const items = await resp.json().catch(() => null);
  if (!Array.isArray(items)) return;
  $('evidence-list').querySelector('tbody').innerHTML = items
    .map((m) => `<tr><td>${esc(m.id)}</td><td>${esc(m.status)}</td><td>${esc(m.items ?? 0)}</td><td>${esc(formatAuditTime(m.createdAt))}</td><td>${esc(m.lastVerifiedAt ? formatAuditTime(m.lastVerifiedAt) : '—')}</td></tr>`)
    .join('');
  msg.textContent = items.length
    ? t('evidence.loaded', { count: items.length })
    : t('evidence.empty');

  const keyResp = await apiRaw('/api/evidence/signing-keys').catch(() => null);
  if (!keyResp || !keyResp.ok) {
    keys.textContent = '';
    return;
  }
  const status = await keyResp.json().catch(() => null);
  if (!status) return;
  keys.textContent = t('evidence.keysSummary', {
    current: status.currentFingerprint || '—',
    trusted: (status.trustedFingerprints ?? []).length,
    history: (status.history ?? []).length,
  });
}

/** 封裝證據包（§207）：包名必填、來源檔至少一個（每行一路徑）、密碼選填。 */
async function packageEvidence(event) {
  event.preventDefault();
  const msg = $('evidence-package-msg');
  const result = $('evidence-package-result');
  const bundleName = $('evidence-bundle-name').value.trim();
  const files = $('evidence-files').value
    .split('\n')
    .map((line) => line.trim())
    .filter((line) => line.length > 0);
  if (!bundleName || files.length === 0) {
    msg.textContent = t('evidence.invalid');
    return;
  }
  if (files.some((file) => !isAbsolutePath(file))) {
    msg.textContent = t('evidence.invalidPath');
    return;
  }
  const password = $('evidence-password').value;
  const resp = await apiRaw('/api/evidence/package', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ bundleName, files, password: password || null }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('evidence.failed', { reason: await failureText(resp) });
    return;
  }
  const created = await resp.json().catch(() => null);
  if (!created) return;
  result.textContent = t('evidence.packaged', {
    path: created.bundlePath || '—',
    sha: created.bundleSha256 || '—',
    items: created.items ?? 0,
  });
  msg.textContent = t('evidence.packagedDone');
  await refreshEvidence();
}

/** 驗證證據包（§207）：包檔路徑必填，密碼選填；結果寫進文字列（有效／無效＋失敗原因）。 */
async function verifyEvidence(event) {
  event.preventDefault();
  const msg = $('evidence-verify-msg');
  const result = $('evidence-verify-result');
  const bundlePath = $('evidence-verify-path').value.trim();
  if (!bundlePath) {
    msg.textContent = t('evidence.invalid');
    return;
  }
  if (!isAbsolutePath(bundlePath)) {
    msg.textContent = t('evidence.invalidPath');
    return;
  }
  const password = $('evidence-verify-password').value;
  const resp = await apiRaw('/api/evidence/verify', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ bundlePath, password: password || null }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('evidence.failed', { reason: await failureText(resp) });
    return;
  }
  const report = await resp.json().catch(() => null);
  if (!report) return;
  const failures = (report.failures ?? []).join('; ');
  result.textContent = report.valid
    ? t('evidence.verifyValid', { items: (report.items ?? []).length })
    : t('evidence.verifyInvalid', { reason: failures || '—' });
  msg.textContent = report.expired ? t('evidence.expired') : t('evidence.verified');
}

/** 換發簽章金鑰（§207）：操作者必填（可歸責），成功後重讀金鑰現況。 */
async function rotateSigningKey(event) {
  event.preventDefault();
  const msg = $('evidence-keys-msg');
  const actor = $('evidence-rotate-actor').value.trim();
  if (!actor) {
    msg.textContent = t('evidence.needActor');
    return;
  }
  const resp = await apiRaw('/api/evidence/signing-keys/rotate', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ actor }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('evidence.failed', { reason: await failureText(resp) });
    return;
  }
  const rotated = await resp.json().catch(() => null);
  if (!rotated) return;
  await refreshEvidence();
  $('evidence-keys-msg').textContent = t('evidence.rotated', {
    previous: rotated.previousFingerprint || '—',
    current: rotated.newFingerprint || '—',
  });
}

let patrols = [];
let patrolId = null;

/** 巡邏（§206）：GET /api/patrols；列渲染全走 esc()／tx()。 */
async function refreshPatrols() {
  const msg = $('patrol-msg');
  const resp = await apiRaw('/api/patrols').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('patrols.failed', { reason: await failureText(resp) });
    return;
  }
  patrols = await resp.json().catch(() => null);
  if (!Array.isArray(patrols)) {
    patrols = [];
    return;
  }
  $('patrols').querySelector('tbody').innerHTML = patrols
    .map((p) => `<tr><td>${esc(p.id)}</td><td>${esc(p.name)}</td><td>${esc(p.channelId)}</td><td>${esc(`${p.windowStart}–${p.windowEnd}`)}</td><td>${esc(p.enabled ? '✓' : '—')}</td><td>${esc(t('patrols.stepsValue', { count: (p.steps ?? []).length }))}</td><td>${esc(formatAuditTime(p.updatedAtUtc))}</td><td><button type="button" data-patrol-edit="${esc(p.id)}">${tx('patrols.edit')}</button> <button type="button" data-patrol-del="${esc(p.id)}">${tx('action.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = patrols.length
    ? t('patrols.loaded', { count: patrols.length })
    : t('patrols.empty');
}

/** 步驟文字解析（§206）：每行「preset,dwell秒」；空行略過，秒數非正整數或欄位不足回 null。 */
function parsePatrolSteps(text) {
  const steps = [];
  for (const rawLine of String(text ?? '').split('\n')) {
    const line = rawLine.trim();
    if (!line) continue;
    const parts = line.split(',');
    if (parts.length < 2) return null;
    const dwell = Number(parts[1].trim());
    if (!Number.isInteger(dwell) || dwell < 1) return null;
    steps.push({ presetName: parts[0].trim(), dwellSeconds: dwell });
  }
  return steps;
}

function selectPatrol(id) {
  const patrol = patrols.find((p) => p.id === id);
  if (!patrol) return;
  patrolId = id;
  $('patrol-name').value = patrol.name ?? '';
  $('patrol-channel').value = String(patrol.channelId ?? '');
  $('patrol-window-start').value = patrol.windowStart ?? '00:00';
  $('patrol-window-end').value = patrol.windowEnd ?? '23:59';
  $('patrol-enabled').checked = !!patrol.enabled;
  $('patrol-steps').value = (patrol.steps ?? [])
    .map((s) => `${s.presetName ?? ''},${s.dwellSeconds ?? 5}`)
    .join('\n');
  $('patrol-msg').textContent = '';
}

/** 新增或更新巡邏（§206）：patrolId 為 null 走 POST、否則 PUT；驗名稱／頻道／時窗／步驟。 */
async function savePatrol(event) {
  event.preventDefault();
  const msg = $('patrol-msg');
  const name = $('patrol-name').value.trim();
  const channelId = Number($('patrol-channel').value);
  const windowStart = $('patrol-window-start').value.trim() || '00:00';
  const windowEnd = $('patrol-window-end').value.trim() || '23:59';
  const steps = parsePatrolSteps($('patrol-steps').value);
  const timeOk = (v) => /^([01]\d|2[0-3]):[0-5]\d$/.test(v);
  if (!name || !Number.isInteger(channelId) || channelId < 1 || !timeOk(windowStart) || !timeOk(windowEnd) || steps === null) {
    msg.textContent = t('patrols.invalid');
    return;
  }
  const body = {
    name,
    channelId,
    enabled: $('patrol-enabled').checked,
    windowStart,
    windowEnd,
    steps,
  };
  const url = patrolId === null ? '/api/patrols' : `/api/patrols/${encodeURIComponent(patrolId)}`;
  const resp = await apiRaw(url, {
    method: patrolId === null ? 'POST' : 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('patrols.failed', { reason: await failureText(resp) });
    return;
  }
  patrolId = null;
  await refreshPatrols();
  $('patrol-msg').textContent = t('patrols.saved');
}

async function deletePatrol(id) {
  const msg = $('patrol-msg');
  const resp = await apiRaw(`/api/patrols/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('patrols.failed', { reason: await failureText(resp) });
    return;
  }
  if (patrolId === id) patrolId = null;
  await refreshPatrols();
  $('patrol-msg').textContent = t('patrols.deleted');
}

/** 法務保留（§205）：GET /api/legal-holds；列渲染全走 esc()／tx()。 */
async function refreshLegalHolds() {
  const msg = $('legal-hold-msg');
  const resp = await apiRaw('/api/legal-holds').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('legalHolds.failed', { reason: await failureText(resp) });
    return;
  }
  const holds = await resp.json().catch(() => null);
  if (!Array.isArray(holds)) return;
  $('legal-holds').querySelector('tbody').innerHTML = holds
    .map((h) => `<tr><td>${esc(h.id)}</td><td>${esc(h.channelId)}</td><td>${esc(formatAuditTime(h.fromUtc))}</td><td>${esc(formatAuditTime(h.toUtc))}</td><td>${esc(h.reason)}</td><td>${esc(h.createdBy || '—')}</td><td>${esc(h.active ? t('legalHolds.active') : t('legalHolds.revoked'))}</td><td><button type="button" data-legal-hold-revoke="${esc(h.id)}">${tx('legalHolds.revoke')}</button></td></tr>`)
    .join('');
  msg.textContent = holds.length
    ? t('legalHolds.loaded', { count: holds.length })
    : t('legalHolds.empty');
}

/** 建立法務保留（§205）：頻道 ≥1、起迄必填且迄晚於起、原因必填；時間轉 UTC ISO。 */
async function createLegalHold(event) {
  event.preventDefault();
  const msg = $('legal-hold-msg');
  const channelId = Number($('legal-hold-channel').value);
  const fromValue = $('legal-hold-from').value;
  const toValue = $('legal-hold-to').value;
  const reason = $('legal-hold-reason').value.trim();
  const from = fromValue ? new Date(fromValue) : null;
  const to = toValue ? new Date(toValue) : null;
  if (!Number.isInteger(channelId) || channelId < 1 || !from || !to || !(to > from) || !reason) {
    msg.textContent = t('legalHolds.invalid');
    return;
  }
  const body = {
    channelId,
    fromUtc: from.toISOString(),
    toUtc: to.toISOString(),
    reason,
    createdBy: $('legal-hold-by').value.trim() || 'operator',
  };
  const resp = await apiRaw('/api/legal-holds', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('legalHolds.failed', { reason: await failureText(resp) });
    return;
  }
  $('legal-hold-reason').value = '';
  await refreshLegalHolds();
  $('legal-hold-msg').textContent = t('legalHolds.created');
}

async function revokeLegalHold(id) {
  const msg = $('legal-hold-msg');
  const resp = await apiRaw(`/api/legal-holds/${encodeURIComponent(id)}/revoke`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ by: 'operator', reason: t('legalHolds.revokeReason') }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('legalHolds.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshLegalHolds();
  $('legal-hold-msg').textContent = t('legalHolds.revokedDone');
}

/** 分享連結（§204）：GET /api/shares；列渲染全走 esc()／tx()。 */
async function refreshShares() {
  const msg = $('share-msg');
  const resp = await apiRaw('/api/shares').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('shares.failed', { reason: await failureText(resp) });
    return;
  }
  const shares = await resp.json().catch(() => null);
  if (!Array.isArray(shares)) return;
  $('shares').querySelector('tbody').innerHTML = shares
    .map((s) => `<tr><td>${esc(s.id)}</td><td>${esc(s.kind)}</td><td>${esc(s.resourcePath)}</td><td>${esc(s.label || '—')}</td><td>${esc(s.createdBy || '—')}</td><td>${esc(s.expiresAt || t('shares.noExpiry'))}</td><td>${esc(shareUsesText(s))}</td><td>${esc(s.active ? t('shares.active') : t('shares.inactive'))}</td><td><button type="button" data-share-revoke="${esc(s.id)}">${tx('shares.revoke')}</button> <button type="button" data-share-del="${esc(s.id)}">${tx('shares.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = shares.length
    ? t('shares.loaded', { count: shares.length })
    : t('shares.empty');
}

/** 使用次數欄（§204）：maxUses 為 0 顯示「已用 N 次（不限）」。 */
function shareUsesText(s) {
  const used = Number(s.useCount ?? 0);
  const max = Number(s.maxUses ?? 0);
  return max > 0
    ? t('shares.usesOf', { used, max })
    : t('shares.usesUnlimited', { used });
}

/** 建立分享連結（§204）：POST /api/shares（類型／資源路徑必填、到期選填轉 UTC ISO、使用上限 0＝不限）。 */
async function createShare(event) {
  event.preventDefault();
  const msg = $('share-msg');
  const resourcePath = $('share-path').value.trim();
  if (!resourcePath) {
    msg.textContent = t('shares.needPath');
    return;
  }
  if (!isAbsolutePath(resourcePath)) {
    msg.textContent = t('shares.invalidPath');
    return;
  }
  const expiresValue = $('share-expires').value;
  const maxUsesRaw = Number($('share-max-uses').value || '0');
  const body = {
    kind: $('share-kind').value,
    resourcePath,
    label: $('share-label').value.trim() || null,
    expiresAt: expiresValue ? new Date(expiresValue).toISOString() : null,
    maxUses: Number.isInteger(maxUsesRaw) && maxUsesRaw > 0 ? maxUsesRaw : 0,
  };
  const resp = await apiRaw('/api/shares', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('shares.failed', { reason: await failureText(resp) });
    return;
  }
  $('share-path').value = '';
  $('share-label').value = '';
  $('share-expires').value = '';
  await refreshShares();
  $('share-msg').textContent = t('shares.created');
}

async function revokeShare(id) {
  const msg = $('share-msg');
  const resp = await apiRaw(`/api/shares/${encodeURIComponent(id)}/revoke`, { method: 'PUT' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('shares.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshShares();
  $('share-msg').textContent = t('shares.revoked');
}

async function deleteShare(id) {
  const msg = $('share-msg');
  const resp = await apiRaw(`/api/shares/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('shares.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshShares();
  $('share-msg').textContent = t('shares.deleted');
}

/** 通知紀錄（§203）：GET /api/notifications?limit=（1–500），列渲染全走 esc()。 */
async function refreshNotifications() {
  const msg = $('notif-msg');
  const rawLimit = Number($('notif-limit').value || '50');
  const limit = Number.isInteger(rawLimit) && rawLimit > 0 ? Math.min(rawLimit, 500) : 50;
  const resp = await apiRaw(`/api/notifications?limit=${limit}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('reports.notifyFailed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  $('notif-log').querySelector('tbody').innerHTML = rows
    .map((n) => `<tr><td>${esc(formatAuditTime(n.tsUtc))}</td><td>${esc(n.channelId)}</td><td>${esc(n.eventType)}</td><td>${esc(n.route || '—')}</td><td>${esc(n.ok ? t('reports.okYes') : t('reports.okNo'))}</td><td>${esc(n.attempts ?? 0)}</td><td>${esc(n.detail || '—')}</td></tr>`)
    .join('');
  msg.textContent = rows.length
    ? t('reports.notifyLoaded', { count: rows.length })
    : t('reports.notifyEmpty');
}

/** 每日報表（§203）：GET /api/reports/daily?from=&to=（起日 00:00 含、迄日隔日 00:00 不含，本地轉 UTC）。 */
async function loadDailyReport(event) {
  if (event) event.preventDefault();
  const msg = $('daily-msg');
  const params = new URLSearchParams();
  const fromValue = $('daily-from').value;
  const toValue = $('daily-to').value;
  if (fromValue) params.set('from', new Date(`${fromValue}T00:00:00`).toISOString());
  if (toValue) {
    const to = new Date(`${toValue}T00:00:00`);
    to.setDate(to.getDate() + 1);
    params.set('to', to.toISOString());
  }
  const resp = await apiRaw(`/api/reports/daily?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('reports.dailyFailed', { reason: await failureText(resp) });
    return;
  }
  const report = await resp.json().catch(() => null);
  if (!report) return;
  const recording = report.recording ?? [];
  const capacity = report.capacity ?? [];
  const events = report.events ?? [];
  $('daily-disconnects').textContent = t('reports.dailyDisconnects', { count: report.disconnects ?? 0 });
  $('daily-recording').querySelector('tbody').innerHTML = recording
    .map((r) => `<tr><td>${esc(r.channelId)}</td><td>${esc(r.channelName)}</td><td>${esc(Number(r.hours ?? 0).toFixed(2))}</td><td>${esc(r.bytes ?? 0)}</td></tr>`)
    .join('');
  $('daily-capacity').querySelector('tbody').innerHTML = capacity
    .map((c) => `<tr><td>${esc(c.day)}</td><td>${esc(c.bytes ?? 0)}</td><td>${esc(Number(c.hours ?? 0).toFixed(2))}</td></tr>`)
    .join('');
  $('daily-events').querySelector('tbody').innerHTML = events
    .map((e) => `<tr><td>${esc(e.eventType)}</td><td>${esc(e.count ?? 0)}</td></tr>`)
    .join('');
  msg.textContent = recording.length + capacity.length + events.length > 0
    ? t('reports.dailyLoaded')
    : t('reports.dailyEmpty');
}

/** 保留清理（§202）：POST /api/retention/run，結果寫進文字列（各類清理筆數與釋放位元組）。 */
async function runRetentionPurge() {
  const msg = $('retention-run-msg');
  const result = $('retention-run-result');
  msg.textContent = t('maintenance.working');
  const resp = await apiRaw('/api/retention/run', { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('maintenance.retentionFailed', { reason: await failureText(resp) });
    return;
  }
  const r = await resp.json().catch(() => null);
  if (!r) return;
  result.textContent = t('maintenance.retentionResult', {
    age: r.agePurged ?? 0,
    watermark: r.watermarkPurged ?? 0,
    alarm: r.alarmPurged ?? 0,
    audit: r.auditPurged ?? 0,
    doorEvent: r.doorEventPurged ?? 0,
    heartbeat: r.heartbeatPurged ?? 0,
    skipped: r.skipped ?? 0,
    gb: ((r.bytesFreed ?? 0) / (1024 * 1024 * 1024)).toFixed(2),
  });
  msg.textContent = t('maintenance.retentionDone');
}

/** 最近備份紀錄（§202）：GET /api/backup/runs，列渲染全走 esc()。 */
async function refreshBackupRuns() {
  const msg = $('backup-msg');
  const resp = await apiRaw('/api/backup/runs').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('maintenance.backupFailed', { reason: await failureText(resp) });
    return;
  }
  const runs = await resp.json().catch(() => null);
  if (!Array.isArray(runs)) return;
  $('backup-runs').querySelector('tbody').innerHTML = runs
    .map((r) => `<tr><td>${esc(formatAuditTime(r.runAt))}</td><td>${esc(r.sourceRoot)}</td><td>${esc(r.targetRoot)}</td><td>${esc(r.copiedCount ?? 0)}</td><td>${esc(r.failedCount ?? 0)}</td><td>${esc(r.detail || '—')}</td></tr>`)
    .join('');
  msg.textContent = runs.length
    ? t('maintenance.runsLoaded', { count: runs.length })
    : t('maintenance.runsEmpty');
}

/** 立即備份（§202）：POST /api/backup/run（來源／目標目錄必填），成功後重讀紀錄。 */
async function runBackup(event) {
  event.preventDefault();
  const msg = $('backup-msg');
  const sourceRoot = $('backup-source').value.trim();
  const targetRoot = $('backup-target').value.trim();
  if (!sourceRoot || !targetRoot) {
    msg.textContent = t('maintenance.backupNeedRoots');
    return;
  }
  if (!isAbsolutePath(sourceRoot) || !isAbsolutePath(targetRoot)) {
    msg.textContent = t('maintenance.invalidPath');
    return;
  }
  msg.textContent = t('maintenance.working');
  const resp = await apiRaw('/api/backup/run', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ sourceRoot, targetRoot }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('maintenance.backupFailed', { reason: await failureText(resp) });
    return;
  }
  const r = await resp.json().catch(() => null);
  if (!r) return;
  await refreshBackupRuns();
  $('backup-msg').textContent = t('maintenance.backupDone', {
    copied: r.copied ?? 0,
    failed: r.failed ?? 0,
    advanced: r.advanced ? t('maintenance.yes') : t('maintenance.no'),
  });
}

/** 警報規則（§201）：GET /api/alert-rules；列渲染全走 esc()／tx()。 */
async function refreshAlertRules() {
  const msg = $('alert-rule-msg');
  const resp = await apiRaw('/api/alert-rules').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('alertRules.failed', { reason: await failureText(resp) });
    return;
  }
  alertRules = await resp.json();
  $('alert-rules').querySelector('tbody').innerHTML = alertRules
    .map((r) => `<tr><td>${esc(r.id)}</td><td>${esc(r.name)}</td><td>${esc(r.eventType || '—')}</td><td>${esc(r.channelId ?? '—')}</td><td>${esc(r.keyword || '—')}</td><td>${esc(r.channels || '—')}</td><td>${esc(alertRuleWindowText(r))}</td><td>${esc(r.enabled ? '✓' : '—')}</td><td><button type="button" data-alert-rule-edit="${esc(r.id)}">${tx('alertRules.edit')}</button> <button type="button" data-alert-rule-toggle="${esc(r.id)}" data-alert-rule-enabled="${esc(r.enabled ? 'true' : 'false')}">${esc(r.enabled ? t('alertRules.disable') : t('alertRules.enable'))}</button> <button type="button" data-alert-rule-del="${esc(r.id)}">${tx('action.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = alertRules.length
    ? t('alertRules.loaded', { count: alertRules.length })
    : t('alertRules.empty');
}

/** 彙整條件欄（§201）：frameMinutes 為 0 時顯示「—」，否則「每 N 分至少 M 筆」。 */
function alertRuleWindowText(r) {
  const minutes = Number(r.frameMinutes ?? 0);
  if (!(minutes > 0)) {
    return '—';
  }
  return t('alertRules.windowValue', { minutes, min: Number(r.minEventsInWindow ?? 1) });
}

function selectAlertRule(id) {
  const rule = alertRules.find((r) => r.id === id);
  if (!rule) return;
  alertRuleId = id;
  $('alert-rule-name').value = rule.name ?? '';
  $('alert-rule-event-type').value = rule.eventType ?? '';
  $('alert-rule-channel').value = rule.channelId == null ? '' : String(rule.channelId);
  $('alert-rule-keyword').value = rule.keyword ?? '';
  $('alert-rule-channels').value = rule.channels ?? '';
  $('alert-rule-match-types').value = rule.matchEventTypes ?? '';
  $('alert-rule-frame-minutes').value = String(rule.frameMinutes ?? 0);
  $('alert-rule-min-events').value = String(rule.minEventsInWindow ?? 1);
  $('alert-rule-msg').textContent = '';
}

/** 新增或更新警報規則（§201）：alertRuleId 為 null 走 POST、否則 PUT；成功後清狀態並重讀。 */
async function saveAlertRule(event) {
  event.preventDefault();
  const msg = $('alert-rule-msg');
  const name = $('alert-rule-name').value.trim();
  if (!name) {
    msg.textContent = t('alertRules.needName');
    return;
  }
  const channelText = $('alert-rule-channel').value.trim();
  const body = {
    name,
    eventType: $('alert-rule-event-type').value.trim() || null,
    channelId: channelText === '' ? null : Number(channelText),
    keyword: $('alert-rule-keyword').value.trim() || null,
    channels: $('alert-rule-channels').value.trim() || null,
    matchEventTypes: $('alert-rule-match-types').value.trim() || null,
    frameMinutes: Number($('alert-rule-frame-minutes').value || '0'),
    minEventsInWindow: Number($('alert-rule-min-events').value || '1'),
  };
  const url = alertRuleId === null ? '/api/alert-rules' : `/api/alert-rules/${encodeURIComponent(alertRuleId)}`;
  const resp = await apiRaw(url, {
    method: alertRuleId === null ? 'POST' : 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('alertRules.failed', { reason: await failureText(resp) });
    return;
  }
  alertRuleId = null;
  await refreshAlertRules();
  $('alert-rule-msg').textContent = t('alertRules.saved');
}

async function toggleAlertRule(id, enabled) {
  const msg = $('alert-rule-msg');
  const resp = await apiRaw(`/api/alert-rules/${encodeURIComponent(id)}/enabled`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ enabled }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('alertRules.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAlertRules();
  $('alert-rule-msg').textContent = t(enabled ? 'alertRules.enabledDone' : 'alertRules.disabledDone');
}

async function deleteAlertRule(id) {
  const msg = $('alert-rule-msg');
  const resp = await apiRaw(`/api/alert-rules/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('alertRules.failed', { reason: await failureText(resp) });
    return;
  }
  if (alertRuleId === id) alertRuleId = null;
  await refreshAlertRules();
  $('alert-rule-msg').textContent = t('alertRules.deleted');
}

let accounts = [];
let accountId = null;

/** 稽核日誌查詢條件（§200）：類別／操作者／動作／起迄（轉 UTC ISO）／上限（1–500）。 */
function auditQuery() {
  const params = new URLSearchParams();
  const category = $('audit-category').value.trim();
  if (category) params.set('category', category);
  const actor = $('audit-actor').value.trim();
  if (actor) params.set('actor', actor);
  const action = $('audit-action').value.trim();
  if (action) params.set('action', action);
  const from = $('audit-from').value;
  if (from) params.set('from', new Date(from).toISOString());
  const to = $('audit-to').value;
  if (to) params.set('to', new Date(to).toISOString());
  const limit = Number($('audit-limit').value || '100');
  params.set('limit', String(Number.isInteger(limit) && limit > 0 ? Math.min(limit, 500) : 100));
  return params.toString();
}

/** 稽核目標欄（§200）：targetType／targetId 有值才顯示，否則「—」。 */
function auditTarget(a) {
  if (!a.targetType && a.targetId == null) {
    return '—';
  }
  return `${a.targetType ?? ''}${a.targetId != null ? `#${a.targetId}` : ''}`;
}

/** 稽核日誌（§200，唯讀）：GET /api/audit（Paged 回應），列渲染全走 esc()。 */
async function refreshAudit() {
  const msg = $('audit-msg');
  const resp = await apiRaw(`/api/audit?${auditQuery()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('audit.failed', { reason: await failureText(resp) });
    return;
  }
  const result = await resp.json().catch(() => null);
  if (!result) {
    return;
  }
  const items = result.items ?? [];
  $('audit-log').querySelector('tbody').innerHTML = items
    .map((a) => `<tr><td>${esc(formatAuditTime(a.occurredAtUtc))}</td><td>${esc(a.actor)}</td><td>${esc(a.action)}</td><td>${esc(a.category)}</td><td>${esc(auditTarget(a))}</td><td>${esc(a.detail || '—')}</td></tr>`)
    .join('');
  msg.textContent = items.length
    ? t('audit.loaded', { count: items.length, total: result.total ?? items.length })
    : t('audit.empty');
}

/** 稽核 CSV 匯出（§200）：走 /api/audit/export.csv（同一組篩選、全量、UTF-8 BOM），Blob 下載。 */
async function exportAuditCsv() {
  const msg = $('audit-msg');
  const resp = await apiRaw(`/api/audit/export.csv?${auditQuery()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('audit.exportFailed', { reason: await failureText(resp) });
    return;
  }
  const text = await resp.text();
  const blob = new Blob([`\uFEFF${withCsvComment(text)}`], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = stampedCsvName('audit');
  link.click();
  URL.revokeObjectURL(url);
  const lines = text.split(/\r?\n/).filter((line) => line.length > 0).length;
  msg.textContent = t('audit.exported', { count: Math.max(0, lines - 1) });
}

/** 帳號管理（§199）：GET /api/accounts（admin 才能寫入；viewer 讀清單仍可看）。 */
async function refreshAccounts() {
  const msg = $('accounts-msg');
  const resp = await apiRaw('/api/accounts').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('accounts.failed', { reason: await failureText(resp) });
    return;
  }
  accounts = await resp.json();
  $('accounts').querySelector('tbody').innerHTML = accounts
    .map((a) => `<tr><td>${esc(a.id)}</td><td>${esc(a.username)}</td><td>${esc(a.displayName || '—')}</td><td>${esc(a.role)}</td><td>${esc(a.enabled ? '✓' : '—')}</td><td>${esc(a.locked ? '✓' : '—')}</td><td><button type="button" data-account-edit="${esc(a.id)}">${tx('accounts.edit')}</button> <button type="button" data-account-del="${esc(a.id)}">${tx('action.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = t('accounts.loaded', { count: accounts.length });
}

function selectAccount(id) {
  const account = accounts.find((a) => a.id === id);
  if (!account) return;
  accountId = id;
  $('account-edit-current').textContent = account.username;
  $('account-edit-role').value = account.role;
  $('account-edit-display').value = account.displayName ?? '';
  $('account-edit-enabled').checked = !!account.enabled;
  $('account-edit-msg').textContent = '';
}

async function addAccount(event) {
  event.preventDefault();
  const msg = $('accounts-msg');
  const username = $('account-username').value.trim();
  const password = $('account-password').value;
  const displayName = $('account-display').value.trim();
  const role = $('account-role').value;
  const resp = await apiRaw('/api/accounts', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ username, password, displayName: displayName || null, role }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('accounts.failed', { reason: await failureText(resp) });
    return;
  }
  $('account-username').value = '';
  $('account-password').value = '';
  $('account-display').value = '';
  await refreshAccounts();
  $('accounts-msg').textContent = t('accounts.added');
}

async function saveAccount(event) {
  event.preventDefault();
  const msg = $('account-edit-msg');
  if (accountId === null) {
    msg.textContent = t('accounts.needSelect');
    return;
  }
  const resp = await apiRaw(`/api/accounts/${encodeURIComponent(accountId)}`, {
    method: 'PATCH',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      role: $('account-edit-role').value,
      enabled: $('account-edit-enabled').checked,
      displayName: $('account-edit-display').value.trim(),
    }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('accounts.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccounts();
  $('account-edit-msg').textContent = t('accounts.saved');
}

async function deleteAccount(id) {
  const msg = $('accounts-msg');
  const resp = await apiRaw(`/api/accounts/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('accounts.failed', { reason: await failureText(resp) });
    return;
  }
  if (accountId === id) accountId = null;
  await refreshAccounts();
  $('accounts-msg').textContent = t('accounts.deleted');
}

async function saveSettings(event) {
  event.preventDefault();
  const msg = $('settings-msg');
  const body = {
    authEnabled: $('set-auth-enabled').checked,
    lockoutThreshold: Number($('set-lock-threshold').value),
    lockoutMinutes: Number($('set-lock-minutes').value),
    recordingRetentionDays: Number($('set-retention-days').value),
    recordingWatermarkGb: Number($('set-watermark-gb').value),
    alarmRetentionDays: Number($('set-alarm-retention').value),
    auditRetentionDays: Number($('set-audit-retention').value),
    accessRetentionDays: Number($('set-access-retention').value),
    accessHeartbeatMissed: Number($('set-access-heartbeat-missed').value),
    accessCommandDispatch: $('set-access-command-dispatch').checked,
    accessCardExpiryDays: Number($('set-access-card-expiry-days').value),
    accessDeniedNotify: $('set-access-denied-notify').checked,
    accessTimeSyncEnabled: $('set-access-timesync-enabled').checked,
    accessTimeSyncIntervalHours: Number($('set-access-timesync-interval').value),
    accessTimeSyncMaxOffsetSeconds: Number($('set-access-timesync-max-offset').value),
    exportCommentHeader: $('settings-export-comment').checked,
    exportFilenameTimestamp: $('settings-export-stamp').checked,
  };
  try {
    const response = await apiRaw('/api/config', {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
    });
    if (!response.ok) {
      const info = await response.json().catch(() => null);
      if (msg) msg.textContent = errorLine(info, response.status, t('setting.saveFailed'));
      return;
    }
    if (msg) msg.textContent = t('setting.saved');
    await loadSettings();
  } catch (err) {
    if (msg) msg.textContent = t('setting.saveFailed');
  }
}

let alertSocket = null;
let accessEventSocket = null;
const ACCESS_EXPORT_SCOPE_KEY = 'helivms.accessExportScope';
const ACCESS_EVENTS_LIMIT_KEY = 'helivms.accessEventsLimit';
const ACCESS_LIVE_COUNT_KEY = 'helivms.accessLiveCount';
const ACCESS_LIVE_PAUSED_KEY = 'helivms.accessLivePaused';
let accessEventsLivePaused = false;
let accessEventsLiveCount = 0;
/** 暫停期間收到的即時事件（§358）：記憶體保留最近 200 筆，供「匯出未讀事件」使用。 */
let accessEventsUnread = [];

/** 事件中心即時更新徽章、暫停／恢復按鈕與分頁標題未讀數（§355–§356）。 */
function updateAccessEventsLiveBadge() {
  const badge = $('access-events-live-count');
  if (badge) badge.textContent = t('access.eventsLiveCount', { count: accessEventsLiveCount });
  const toggle = $('access-events-live-toggle');
  if (toggle) {
    toggle.textContent = t(accessEventsLivePaused ? 'access.eventsLiveResume' : 'access.eventsLivePause');
    toggle.setAttribute('aria-pressed', accessEventsLivePaused ? 'true' : 'false');
  }
  updateAccessEventsTitle();
}

/** 分頁標題未讀事件數（§356）：有未讀時顯示，恢復或清零後還原為 app.title。 */
function updateAccessEventsTitle() {
  document.title = accessEventsLiveCount > 0
    ? t('access.eventsUnreadTitle', { count: accessEventsLiveCount })
    : t('app.title');
}

/** 讀取事件中心即時更新狀態（§356）：重整後沿用上次的暫停狀態與未讀計數。 */
function restoreAccessEventsLiveState() {
  try {
    accessEventsLivePaused = window.localStorage.getItem(ACCESS_LIVE_PAUSED_KEY) === '1';
    const stored = Number(window.localStorage.getItem(ACCESS_LIVE_COUNT_KEY));
    accessEventsLiveCount = Number.isFinite(stored) && stored > 0 ? Math.floor(stored) : 0;
  } catch {
    accessEventsLivePaused = false;
    accessEventsLiveCount = 0;
  }
  updateAccessEventsLiveBadge();
}

/** 寫入事件中心即時更新狀態（§356）：未讀為 0 時清掉 key，避免殘留舊值。 */
function persistAccessEventsLiveState() {
  try {
    window.localStorage.setItem(ACCESS_LIVE_PAUSED_KEY, accessEventsLivePaused ? '1' : '0');
    if (accessEventsLiveCount > 0) {
      window.localStorage.setItem(ACCESS_LIVE_COUNT_KEY, String(accessEventsLiveCount));
    } else {
      window.localStorage.removeItem(ACCESS_LIVE_COUNT_KEY);
    }
  } catch {
    // 無痕模式或配額已滿時忽略，狀態只留在記憶體。
  }
}

/** 未讀事件清零（§356）：清空計數、提示與分頁標題未讀數，並寫回 localStorage。 */
function clearAccessEventsLiveCount() {
  accessEventsLiveCount = 0;
  accessEventsUnread = [];
  const msg = $('access-events-msg');
  if (msg) msg.textContent = '';
  persistAccessEventsLiveState();
  updateAccessEventsLiveBadge();
}

/** 暫停／恢復刷卡記錄頁的即時更新（§355–§356）：暫停期間仍計數，恢復時清零並重新載入補齊。 */
function toggleAccessEventsLive() {
  accessEventsLivePaused = !accessEventsLivePaused;
  const msg = $('access-events-msg');
  if (accessEventsLivePaused) {
    if (msg) msg.textContent = t('access.eventsLivePausedHint');
  } else {
    accessEventsLiveCount = 0;
    accessEventsUnread = [];
    if (msg) msg.textContent = '';
    fire(refreshAccessEvents());
  }
  persistAccessEventsLiveState();
  updateAccessEventsLiveBadge();
}

function connectLive() {
  const proto = location.protocol === 'https:' ? 'wss' : 'ws';
  // 走 createAlertSocket 而不是直接 new WebSocket：斷線要自己接回來。
  // 現場症狀是「伺服器重開機之後主控台再也不跳告警」，畫面上只有一個 WS off 的小字。
  alertSocket = createAlertSocket({
    url: () => `${proto}://${location.host}/api/alerts/ws?key=${encodeURIComponent(key())}`,
    onMessage: (data) => {
      const msg = parseWsMessage(data);
      if (!msg) return;
      const li = document.createElement('li');
      li.textContent = `${formatTimestamp(new Date().toISOString())} ${eventTypeLabel(msg.kind)} #${msg.eventId} ${msg.priority ?? msg.status ?? ''}`;
      $('live-log').prepend(li);
    },
    onStatus: ({ online }) => {
      $('live').textContent = online ? 'WS on' : 'WS off';
      $('live').classList.toggle('off', !online);
      $('live').classList.toggle('on', online);
    },
  });
  alertSocket.connect();
}

/** 登出或離開頁面時停掉重連，否則會在背景繼續嘗試。 */
function disconnectLive() {
  alertSocket?.close();
  alertSocket = null;
  accessEventSocket?.close();
  accessEventSocket = null;
}

/**
 * 即時門禁事件（§187）：開門禁頁時連上 /api/access/events/ws，新事件逐筆插入清單最前面並重畫表格；
 * 沿用 createAlertSocket 的自動重連，狀態顯示在 #access-events-live。
 */
function connectAccessEvents() {
  restoreAccessEventsLiveState();
  if (accessEventSocket) return;
  const proto = location.protocol === 'https:' ? 'wss' : 'ws';
  accessEventSocket = createAlertSocket({
    url: () => `${proto}://${location.host}/api/access/events/ws?key=${encodeURIComponent(key())}`,
    onMessage: (data) => {
      const msg = parseWsMessage(data);
      if (!msg || typeof msg.id !== 'number') return;
      if (accessEventsLivePaused) {
        accessEventsLiveCount += 1;
        accessEventsUnread = [msg, ...accessEventsUnread].slice(0, 200);
        persistAccessEventsLiveState();
        updateAccessEventsLiveBadge();
        $('access-events-msg').textContent = t('access.eventsLivePausedNew', { count: accessEventsLiveCount });
        return;
      }
      if (accessEvents.some((e) => e.id === msg.id)) return;
      accessEventsLiveCount += 1;
      persistAccessEventsLiveState();
      updateAccessEventsLiveBadge();
      accessEvents = [msg, ...accessEvents].slice(0, 200);
      renderAccessEvents();
      $('access-events-msg').textContent = t('access.eventsLiveNew', { count: accessEvents.length });
      applyLiveAccessEvent(msg);
    },
    onStatus: ({ online }) => {
      const label = t(online ? 'access.liveOn' : 'access.liveOff');
      const el = $('access-events-live');
      if (el) el.textContent = label;
      const monitorLive = $('access-monitor-live');
      if (monitorLive) monitorLive.textContent = label;
    },
  });
  accessEventSocket.connect();
}

function wire() {
  // 先依角色停用寫入控制項：之後任何渲染（例如 IO 輸出）都看得到 readOnly。
  applyRoleGate();

  $('logout').addEventListener('click', (e) => {
    e.preventDefault();
    logout();
  });

  bindTabs();
  showTab('live');

  $('live-stop').addEventListener('click', stopLiveView);
  $('live-sound').addEventListener('click', () => setLiveSound(!liveSoundOn));
  releaseLiveSessionsOnUnload();
  // 版面按鈕同時是開播與分頁：不同格數回到第一批，同一格數換下一批。
  // 用按鈕而不是 select，是因為再選一次相同的值不會觸發 change。
  $('live-layout').addEventListener('click', (event) => {
    const btn = event.target.closest('[data-layout]');
    if (!btn) return;
    const next = Number(btn.dataset.layout);
    if (!LIVE_LAYOUTS.includes(next)) return;
    if (next === liveLayout) livePage += 1;
    else {
      liveLayout = next;
      livePage = 0;
    }
    fire(openLiveView());
  });
  renderLiveGrid();
  // 每格的工具列（全螢幕／截圖／PTZ）：委派給格線容器，重畫後不必重新綁定。
  const liveGrid = $('live-grid');
  liveGrid.addEventListener('click', onLiveGridClick);
  // 懸浮 PTZ 的方向鍵是「按住移動、放開停止」，和 PTZ 頁一樣用委派配合重畫的格子。
  // data-ptz-move 刻意與 PTZ 頁的 data-move 分開，兩邊的命令目標不能混。
  liveGrid.addEventListener('pointerdown', onFloatingPtzDown);
  liveGrid.addEventListener('keydown', onFloatingPtzKeyDown);
  liveGrid.addEventListener('click', onFloatingPtzClick);

  $('snap-form').addEventListener('submit', openSnapshotView);
  $('snap-stop').addEventListener('click', stopSnapshotView);
  $('snap-capture').addEventListener('click', captureSnapshot);

  $('ptz-form').addEventListener('submit', loadPtz);
  $('ptz-preset-save').addEventListener('click', savePtzPreset);
  $('ptz-preset-goto').addEventListener('click', gotoPtzPreset);
  $('ptz-preset-delete').addEventListener('click', deletePtzPreset);
  bindPtzPad();

  $('io-form').addEventListener('submit', loadIo);
  // 每一列都是動態產生的，用事件委派才不會在重繪後漏掉監聽。
  $('io-outputs').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-io-relay]');
    if (btn) switchIoRelay(btn).catch(console.error);
  });

  $('settings-form').addEventListener('submit', saveSettings);
  $('account-form').addEventListener('submit', addAccount);
  $('accounts-refresh').addEventListener('click', () => {
    fire(refreshAccounts());
  });
  $('accounts').addEventListener('click', (e) => {
    const del = e.target.closest('[data-account-del]');
    if (del) fire(deleteAccount(Number(del.dataset.accountDel)));
    const edit = e.target.closest('[data-account-edit]');
    if (edit) selectAccount(Number(edit.dataset.accountEdit));
  });
  $('account-edit-form').addEventListener('submit', saveAccount);
  $('audit-form').addEventListener('submit', (e) => {
    e.preventDefault();
    fire(refreshAudit());
  });
  $('audit-export').addEventListener('click', () => {
    fire(exportAuditCsv());
  });
  $('alert-rule-form').addEventListener('submit', saveAlertRule);
  $('alert-rules-refresh').addEventListener('click', () => {
    fire(refreshAlertRules());
  });
  $('retention-run').addEventListener('click', () => {
    fire(runRetentionPurge());
  });
  $('backup-form').addEventListener('submit', runBackup);
  $('backup-runs-refresh').addEventListener('click', () => {
    fire(refreshBackupRuns());
  });
  $('dbmaint-summary').addEventListener('click', () => fire(loadDbMaintenanceSummary()));
  $('dbmaint-clear-events').addEventListener('click', () => fire(runDbMaintenanceClear('clear-door-events', 'dbmaint-action-msg')));
  $('dbmaint-clear-history').addEventListener('click', () => fire(runDbMaintenanceClear('clear-history', 'dbmaint-action-msg')));
  $('dbmaint-vacuum').addEventListener('click', () => fire(runDbMaintenanceVacuum()));
  $('dbmaint-export').addEventListener('click', () => fire(exportDbMaintenanceEvents()));
  $('dbmaint-import-form').addEventListener('submit', submitDbMaintenanceImport);
  $('dbmaint-legacy-form').addEventListener('submit', submitDbMaintenanceLegacy);
  $('notif-refresh').addEventListener('click', () => {
    fire(refreshNotifications());
  });
  $('daily-report-form').addEventListener('submit', loadDailyReport);
  $('share-form').addEventListener('submit', createShare);
  $('shares-refresh').addEventListener('click', () => {
    fire(refreshShares());
  });
  $('legal-hold-form').addEventListener('submit', createLegalHold);
  $('legal-holds-refresh').addEventListener('click', () => {
    fire(refreshLegalHolds());
  });
  $('patrol-form').addEventListener('submit', savePatrol);
  $('patrols-refresh').addEventListener('click', () => {
    fire(refreshPatrols());
  });
  $('evidence-refresh').addEventListener('click', () => {
    fire(refreshEvidence());
  });
  $('evidence-package-form').addEventListener('submit', packageEvidence);
  $('evidence-verify-form').addEventListener('submit', verifyEvidence);
  $('evidence-rotate-form').addEventListener('submit', rotateSigningKey);
  $('auth-provider-form').addEventListener('submit', createAuthProvider);
  $('auth-providers-refresh').addEventListener('click', () => {
    fire(refreshAuthProviders());
  });
  $('pos-form').addEventListener('submit', loadPosEvents);
  $('pos-recon-run').addEventListener('click', () => {
    fire(runPosRecon());
  });
  $('pos-anomalies-run').addEventListener('click', () => {
    fire(runPosAnomalies());
  });
  $('detection-form').addEventListener('submit', loadDetections);
  $('schedule-form').addEventListener('submit', createSchedule);
  $('schedule-form').addEventListener('click', (e) => {
    const preset = e.target.closest('[data-schedule-preset]');
    if (preset) applySchedulePreset(Number(preset.dataset.schedulePreset));
  });
  $('schedules-refresh').addEventListener('click', () => {
    fire(refreshSchedules());
  });
  $('redaction-filter-form').addEventListener('submit', refreshRedactions);
  $('redactions-refresh').addEventListener('click', () => {
    fire(refreshRedactions());
  });
  $('redaction-create-form').addEventListener('submit', createRedaction);
  $('replication-refresh').addEventListener('click', () => {
    fire(refreshReplication());
  });
  $('smartwall-refresh').addEventListener('click', () => {
    fire(refreshSmartwallBoard());
  });
  $('central-refresh').addEventListener('click', () => {
    fire(refreshCentral());
  });
  $('central-form').addEventListener('submit', saveCentralNode);
  $('central-nodes').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-central-edit]');
    if (edit) selectCentralNode(Number(edit.dataset.centralEdit));
    const del = e.target.closest('[data-central-del]');
    if (del) fire(deleteCentralNode(Number(del.dataset.centralDel)));
  });
  $('redactions').addEventListener('click', (e) => {
    const del = e.target.closest('[data-redaction-del]');
    if (del) fire(deleteRedaction(Number(del.dataset.redactionDel)));
  });
  $('schedules').addEventListener('click', (e) => {
    const del = e.target.closest('[data-schedule-del]');
    if (del) fire(deleteSchedule(Number(del.dataset.scheduleDel)));
  });
  $('auth-providers').addEventListener('click', (e) => {
    const toggle = e.target.closest('[data-auth-provider-toggle]');
    if (toggle) fire(toggleAuthProvider(Number(toggle.dataset.authProviderToggle), toggle.dataset.authProviderEnabled !== 'true'));
    const del = e.target.closest('[data-auth-provider-del]');
    if (del) fire(deleteAuthProvider(Number(del.dataset.authProviderDel)));
  });
  $('patrols').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-patrol-edit]');
    if (edit) selectPatrol(Number(edit.dataset.patrolEdit));
    const del = e.target.closest('[data-patrol-del]');
    if (del) fire(deletePatrol(Number(del.dataset.patrolDel)));
  });
  $('legal-holds').addEventListener('click', (e) => {
    const revoke = e.target.closest('[data-legal-hold-revoke]');
    if (revoke) fire(revokeLegalHold(Number(revoke.dataset.legalHoldRevoke)));
  });
  $('shares').addEventListener('click', (e) => {
    const revoke = e.target.closest('[data-share-revoke]');
    if (revoke) fire(revokeShare(Number(revoke.dataset.shareRevoke)));
    const del = e.target.closest('[data-share-del]');
    if (del) fire(deleteShare(Number(del.dataset.shareDel)));
  });
  $('alert-rules').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-alert-rule-edit]');
    if (edit) selectAlertRule(Number(edit.dataset.alertRuleEdit));
    const toggle = e.target.closest('[data-alert-rule-toggle]');
    if (toggle) fire(toggleAlertRule(Number(toggle.dataset.alertRuleToggle), toggle.dataset.alertRuleEnabled !== 'true'));
    const del = e.target.closest('[data-alert-rule-del]');
    if (del) fire(deleteAlertRule(Number(del.dataset.alertRuleDel)));
  });

  $('access-card-form').addEventListener('submit', addAccessCard);
  $('access-cards-permissions-refresh').addEventListener('click', () => {
    fire(refreshCardsPermissions());
  });
  $('access-permission-group-form').addEventListener('submit', (event) => {
    event.preventDefault();
    fire(addAccessPermissionGroup());
  });
  $('access-pg-member-form').addEventListener('submit', (event) => {
    event.preventDefault();
    fire(addAccessPermissionGroupMember());
  });
  $('access-pg-upload').addEventListener('click', () => {
    fire(uploadAccessPermissionGroup());
  });
  $('access-tz-add').addEventListener('click', () => {
    fire(addAccessTimezone());
  });
  $('access-tz-select').addEventListener('change', () => {
    renderAccessTimezoneWindows();
  });
  $('access-tz-save-windows').addEventListener('click', () => {
    fire(saveAccessTimezoneWindows());
  });
  $('access-tz-rows').addEventListener('change', (event) => {
    const select = event.target.closest('[data-access-tz-type]');
    if (select) {
      fire(changeAccessTimezoneType(select));
    }
  });
  $('access-tz-rows').addEventListener('click', (event) => {
    const btn = event.target.closest('[data-access-tz-upload]');
    if (btn) {
      fire(uploadAccessTimezone(Number(btn.dataset.accessTzUpload)));
    }
  });
  $('access-holiday-month').addEventListener('change', () => {
    if ($('access-holiday-month').value) {
      fire(loadAccessHolidayCalendar());
    }
  });
  $('access-holiday-prev').addEventListener('click', () => {
    shiftHolidayMonth(-1);
  });
  $('access-holiday-next').addEventListener('click', () => {
    shiftHolidayMonth(1);
  });
  $('access-holiday-upload').addEventListener('click', () => {
    fire(uploadAccessHolidays());
  });
  $('access-holiday-grid').addEventListener('click', (event) => {
    const cell = event.target.closest('[data-holiday-day]');
    if (cell) {
      fire(toggleAccessHoliday(cell));
    }
  });
  $('access-modes-device').addEventListener('change', () => {
    fire(loadAccessModesForDevice());
  });
  $('access-modes-form').addEventListener('submit', (event) => {
    event.preventDefault();
    fire(saveAccessModes());
  });
  $('access-modes-upload').addEventListener('click', () => {
    fire(uploadAccessModes());
  });
  $('access-permission-groups').addEventListener('click', (event) => {
    const select = event.target.closest('[data-access-pg-select]');
    if (select) {
      fire(selectAccessPermissionGroup(Number(select.dataset.accessPgSelect)));
      return;
    }
    const del = event.target.closest('[data-access-pg-del]');
    if (del) {
      fire(deleteAccessPermissionGroup(Number(del.dataset.accessPgDel)));
    }
  });
  $('access-pg-members').addEventListener('click', (event) => {
    const remove = event.target.closest('[data-access-pg-member-remove]');
    if (remove) {
      fire(removeAccessPermissionGroupMember(remove.dataset.accessPgMemberRemove));
    }
  });
  $('access-pg-matrix').addEventListener('change', (event) => {
    const box = event.target.closest('[data-access-pg-cell]');
    if (box) {
      fire(toggleAccessPermissionGroupCell(box));
    }
  });
  $('access-records-form').addEventListener('submit', (event) => {
    event.preventDefault();
    fire(loadAccessRecordsQuery());
  });
  $('access-format-form').addEventListener('submit', (event) => {
    event.preventDefault();
    fire(saveAccessRecordFormat());
  });
  $('access-format-rows').addEventListener('click', (event) => {
    const btn = event.target.closest('[data-access-format-delete]');
    if (btn) {
      fire(deleteAccessRecordFormat(Number(btn.dataset.accessFormatDelete)));
    }
  });
  $('access-schedule-form').addEventListener('submit', (event) => {
    event.preventDefault();
    fire(saveAccessRecordSchedule());
  });
  $('access-schedule-rows').addEventListener('click', (event) => {
    const run = event.target.closest('[data-access-schedule-run]');
    if (run) {
      fire(runAccessRecordSchedule(Number(run.dataset.accessScheduleRun)));
      return;
    }
    const del = event.target.closest('[data-access-schedule-delete]');
    if (del) {
      fire(deleteAccessRecordSchedule(Number(del.dataset.accessScheduleDelete)));
    }
  });
  $('access-attendance-refresh').addEventListener('click', () => {
    fire(loadAccessAttendanceRecords());
  });
  $('access-record-import').addEventListener('click', () => {
    fire(importAccessRecords());
  });
  $('access-record-export').addEventListener('click', () => {
    fire(exportAccessRecords());
  });
  $('access-elevator-upload').addEventListener('click', () => {
    fire(uploadAccessFloor('elevators'));
  });
  $('access-floor-relay-upload').addEventListener('click', () => {
    fire(uploadAccessFloor('floor-relays'));
  });
  $('access-door-elevator-upload').addEventListener('click', () => {
    fire(uploadAccessFloor('door-elevators'));
  });
  $('access-floor-plan-apply').addEventListener('click', () => {
    fire(applyAccessFloorPlan());
  });
  $('access-device-cmd-actions').addEventListener('click', (event) => {
    const btn = event.target.closest('[data-command]');
    if (btn) {
      fire(runAccessDeviceCommand(btn.dataset.command));
    }
  });
  $('access-health-refresh').addEventListener('click', () => {
    fire(loadAccessHealth());
  });
  $('access-monitor-refresh').addEventListener('click', () => {
    fire(loadAccessMonitor());
  });
  $('access-monitor-login-refresh').addEventListener('click', () => {
    fire(loadAccessMonitorLogin());
  });
  $('access-monitor-login-auto').addEventListener('change', (event) => {
    setAccessMonitorLoginPolling(event.target.checked);
  });
  $('access-overview-refresh').addEventListener('click', () => {
    fire(refreshAccessOverview());
    fire(refreshAccessInterlockStatus());
  });
  $('access-cards-refresh').addEventListener('click', () => {
    fire(refreshAccessCards());
  });
  $('access-cards-search').addEventListener('input', () => {
    renderAccessCards();
    syncAccessCardsHash();
  });
  $('access-cards-search-clear').addEventListener('click', () => {
    $('access-cards-search').value = '';
    renderAccessCards();
    syncAccessCardsHash();
  });
  // 每一列都是動態產生的，用事件委派才不會在重繪後漏掉監聽。
  $('access-cards').addEventListener('click', (e) => {
    const del = e.target.closest('[data-access-card-del]');
    if (del) deleteAccessCard(del).catch(console.error);
    const edit = e.target.closest('[data-access-card-edit]');
    if (edit) selectAccessCard(Number(edit.dataset.accessCardEdit));
  });
  $('access-card-edit-form').addEventListener('submit', saveAccessCard);
  $('access-cards-import').addEventListener('click', () => {
    fire(importAccessCards());
  });
  $('access-cards-select-all').addEventListener('change', (e) => {
    const checked = e.target.checked === true;
    for (const box of $('access-cards').querySelectorAll('[data-access-card-check]')) {
      box.checked = checked;
    }
  });
  $('access-cards-batch-enable').addEventListener('click', () => {
    fire(batchAccessCards('enable'));
  });
  $('access-cards-batch-disable').addEventListener('click', () => {
    fire(batchAccessCards('disable'));
  });
  $('access-cards-batch-extend').addEventListener('click', () => {
    fire(batchAccessCards('extend'));
  });
  $('access-cards-batch-delete').addEventListener('click', () => {
    fire(batchAccessCards('delete'));
  });
  $('access-cards-export').addEventListener('click', exportAccessCardsCsv);
  $('access-cards-import-file').addEventListener('change', (e) => {
    fire(loadAccessCardsCsvFile(e));
  });
  $('access-eval-form').addEventListener('submit', evaluateAccess);
  $('access-stats-form').addEventListener('submit', loadAccessStats);
  $('access-attendance-form').addEventListener('submit', loadAccessAttendance);
  $('access-attendance-export-days').addEventListener('click', () => {
    fire(exportAccessAttendanceCsv('days'));
  });
  $('access-attendance-export-cards').addEventListener('click', () => {
    fire(exportAccessAttendanceCsv('cards'));
  });
  $('access-group-form').addEventListener('submit', addAccessGroup);
  $('access-groups-refresh').addEventListener('click', () => {
    fire(refreshAccessGroups());
  });
  $('access-doors-refresh').addEventListener('click', () => {
    fire(refreshAccessDoors());
  });
  $('access-doors').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-access-door-edit]');
    if (btn) selectAccessDoor(Number(btn.dataset.accessDoorEdit));
  });
  $('access-door-form').addEventListener('submit', saveAccessDoorSettings);
  $('access-reader-params-form').addEventListener('submit', saveReaderParams);
  $('access-advanced-form').addEventListener('submit', saveAdvancedSettings);
  $('access-inquiry-form').addEventListener('submit', queryAccessInquiry);
  $('access-inquiry-csv').addEventListener('click', () => fire(exportAccessInquiryCsv()));
  $('access-report-form').addEventListener('submit', exportAccessReportCsv);
  $('access-report-daily').addEventListener('click', () => fire(exportAccessReportDaily()));
  $('access-anomaly-form').addEventListener('submit', queryAccessAnomalies);
  $('access-anomaly-csv').addEventListener('click', () => fire(exportAccessAnomaliesCsv()));
  $('access-anomaly-schedule-form').addEventListener('submit', saveAccessAnomalySchedule);
  $('access-anomaly-auto-run').addEventListener('click', () => fire(runAccessAnomalySchedule()));
  $('access-backup-export').addEventListener('click', () => fire(exportAccessConfigBackup()));
  $('access-backup-snapshot').addEventListener('click', () => fire(createAccessBackupSnapshot()));
  $('access-backup-form').addEventListener('submit', importAccessConfigBackup);
  $('access-auto-backup-form').addEventListener('submit', saveAccessAutoBackup);
  $('access-auto-backup-run').addEventListener('click', () => fire(runAccessAutoBackup()));
  $('access-diff-form').addEventListener('submit', runAccessConfigDiff);
  $('access-backup-snapshots').addEventListener('click', (e) => {
    const del = e.target.closest('[data-backup-delete]');
    if (del) {
      fire(deleteAccessConfigBackupSnapshot(del.dataset.backupDelete));
      return;
    }
    const btn = e.target.closest('[data-backup-rollback]');
    if (btn) fire(previewAccessConfigBackupRollback(btn.dataset.backupRollback));
  });
  $('access-backup-rollback-confirm').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-backup-rollback-confirm]');
    if (btn) fire(rollbackAccessConfigBackup(btn.dataset.backupRollbackConfirm));
  });
  $('access-door-pins-form').addEventListener('submit', saveDoorPins);
  $('door-pins-clear').addEventListener('click', () => fire(clearDoorPins()));
  $('access-door-io-form').addEventListener('submit', saveDoorIoLinks);
  $('door-io-clear').addEventListener('click', () => fire(clearDoorIoLinks()));
  $('access-door-trigger-form').addEventListener('submit', addDoorTrigger);
  $('door-trigger-update').addEventListener('click', () => fire(updateDoorTrigger()));
  $('door-trigger-delete').addEventListener('click', () => fire(deleteDoorTrigger()));
  $('door-trigger-test').addEventListener('click', () => fire(testDoorTrigger()));
  $('access-door-triggers').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-door-trigger-edit]');
    if (edit) fillDoorTriggerForm(Number(edit.dataset.doorTriggerEdit));
    const del = e.target.closest('[data-door-trigger-del]');
    if (del) fire(deleteDoorTrigger(Number(del.dataset.doorTriggerDel)));
  });
  $('access-map-form').addEventListener('submit', (e) => { e.preventDefault(); fire(loadAccessMaps()); });
  $('access-map-select').addEventListener('change', () => {
    accessMapId = Number($('access-map-select').value || 0) || null;
    fire(loadAccessMapData());
  });
  $('access-map-link-form').addEventListener('submit', addMapLink);
  $('access-map-links').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-map-link-del]');
    if (btn) fire(deleteMapLink(Number(btn.dataset.mapLinkDel)));
  });
  $('access-map-zone-form').addEventListener('submit', addMapZone);
  $('map-zone-update').addEventListener('click', () => fire(updateMapZone()));
  $('map-zone-clear').addEventListener('click', () => fire(deleteMapZone()));
  $('access-map-zones').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-map-zone-edit]');
    if (edit) fillMapZoneForm(Number(edit.dataset.mapZoneEdit));
    const del = e.target.closest('[data-map-zone-del]');
    if (del) fire(deleteMapZone(Number(del.dataset.mapZoneDel)));
  });
  $('access-device-form').addEventListener('submit', addAccessDevice);
  $('access-devices').addEventListener('click', (e) => {
    const del = e.target.closest('[data-access-device-del]');
    if (del) fire(deleteAccessDevice(Number(del.dataset.accessDeviceDel)));
    const edit = e.target.closest('[data-access-device-edit]');
    if (edit) selectAccessDevice(Number(edit.dataset.accessDeviceEdit));
  });
  $('access-device-edit-form').addEventListener('submit', saveAccessDevice);
  $('access-command-form').addEventListener('submit', sendAccessControllerCommand);
  $('access-door-new-form').addEventListener('submit', addAccessDoor);
  $('access-doors').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-access-door-del]');
    if (btn) fire(deleteAccessDoor(Number(btn.dataset.accessDoorDel)));
  });
  $('access-doors').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-access-door-open]');
    if (btn) fire(openAccessDoor(Number(btn.dataset.accessDoorOpen)));
  });
  $('access-doors').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-access-door-sync]');
    if (btn) fire(syncAccessDoor(Number(btn.dataset.accessDoorSync)));
  });
  $('access-timesync-all').addEventListener('click', () => {
    fire(syncAllAccessDoors());
  });
  $('access-link-form').addEventListener('submit', addAccessLink);
  $('access-links-refresh').addEventListener('click', () => {
    fire(refreshAccessLinks());
  });
  $('access-links').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-access-link-del]');
    if (btn) fire(deleteAccessLink(Number(btn.dataset.accessLinkDel)));
  });
  $('access-interlock-form').addEventListener('submit', addAccessInterlockGroup);
  $('access-interlocks-refresh').addEventListener('click', () => {
    fire(refreshAccessInterlockGroups());
  });
  $('access-interlocks').addEventListener('click', (e) => {
    const del = e.target.closest('[data-access-interlock-del]');
    if (del) fire(deleteAccessInterlockGroup(Number(del.dataset.accessInterlockDel)));
  });
  $('access-interlock-door-form').addEventListener('submit', addAccessInterlockDoor);
  restoreAccessEventsExportScope();
  $('access-events-export-scope').addEventListener('change', saveAccessEventsExportScope);
  restoreAccessEventsLimit();
  $('access-events-limit').addEventListener('change', saveAccessEventsLimit);
  document.addEventListener('keydown', onCsvExportShortcut);
  document.addEventListener('keydown', onAccessEscapeKey);
  $('access-events-live-toggle').addEventListener('click', toggleAccessEventsLive);
  $('access-events-live-clear').addEventListener('click', clearAccessEventsLiveCount);
  $('access-events-form').addEventListener('submit', (e) => {
    e.preventDefault();
    syncAccessEventsHash();
    fire(refreshAccessEvents());
  });
  $('access-events-export').addEventListener('click', exportAccessEventsCsv);
  $('access-events-deeplink-clear').addEventListener('click', clearAccessEventsDeepLink);
  $('access-events-deeplink-copy').addEventListener('click', copyAccessEventsDeepLink);
  for (const id of ['access-events-comment', 'events-comment', 'settings-export-comment']) {
    const box = $(id);
    if (!box) continue;
    box.checked = exportCommentEnabled();
    box.addEventListener('change', () => setExportComment(box.checked));
  }
  renderExportCommentState();
  const stampBox = $('settings-export-stamp');
  if (stampBox) {
    stampBox.checked = exportStampEnabled();
    stampBox.addEventListener('change', () => setExportStamp(stampBox.checked));
  }
  renderExportStampState();
  $('access-emergency-form').addEventListener('submit', triggerAccessEmergency);
  $('access-emergency-refresh').addEventListener('click', () => {
    fire(refreshAccessEmergencyActive());
  });
  $('access-emergency-release-all').addEventListener('click', () => {
    fire(releaseAccessEmergency(null));
  });
  $('access-emergency-active').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-access-emergency-release]');
    if (btn) fire(releaseAccessEmergency(Number(btn.dataset.accessEmergencyRelease)));
  });
  $('access-interlock-remove-door').addEventListener('click', () => {
    const groupId = Number($('access-interlock-group-select').value);
    const doorId = Number($('access-interlock-door-select').value);
    if (!groupId || !doorId) {
      $('access-interlock-door-msg').textContent = t('access.interlockNeedGroup');
      return;
    }
    fire(removeAccessInterlockDoor(groupId, doorId));
  });
  $('access-audit-refresh').addEventListener('click', () => {
    fire(refreshAccessAudit());
  });
  $('access-groups').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-access-group-edit]');
    if (edit) selectAccessGroup(Number(edit.dataset.accessGroupEdit));
    const del = e.target.closest('[data-access-group-del]');
    if (del) fire(deleteAccessGroup(Number(del.dataset.accessGroupDel)));
  });
  $('access-group-zone-form').addEventListener('submit', addZoneToGroup);
  $('access-group-zones').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-access-group-zone-del]');
    if (btn) fire(removeZoneFromGroup(Number(btn.dataset.accessGroupZoneDel)));
  });
  $('access-holiday-form').addEventListener('submit', addAccessHoliday);
  $('access-switch-card-form').addEventListener('submit', addAccessSwitchCard);
  $('access-department-form').addEventListener('submit', addAccessDepartment);
  $('access-alarm-tz-form').addEventListener('submit', addAccessAlarmTimezone);
  $('access-person-door-form').addEventListener('submit', addAccessPersonDoor);
  $('access-block-card-form').addEventListener('submit', addAccessBlockCard);
  $('access-elevator-form').addEventListener('submit', addAccessElevator);
  $('access-auto-class-form').addEventListener('submit', addAccessAutoClass);
  $('access-auto-class-edit-form').addEventListener('submit', saveAccessAutoClass);
  $('access-auto-classes').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-access-auto-class-edit]');
    if (edit) selectAccessAutoClass(Number(edit.dataset.accessAutoClassEdit));
    const del = e.target.closest('[data-access-auto-class-del]');
    if (del) fire(deleteAccessAutoClass(Number(del.dataset.accessAutoClassDel)));
  });
  $('access-elevator-edit-form').addEventListener('submit', saveAccessElevator);
  $('access-floor-relay-form').addEventListener('submit', saveAccessFloorRelay);
  $('access-card-floor-form').addEventListener('submit', saveAccessCardFloors);
  $('access-duress-form').addEventListener('submit', saveAccessDuressCode);
  $('access-visitor-form').addEventListener('submit', issueAccessVisitor);
  $('access-visitor-schedule-form').addEventListener('submit', saveAccessVisitorSchedule);
  $('visitor-auto-run').addEventListener('click', () => fire(runAccessVisitorSchedule()));
  $('visitor-reservation-form').addEventListener('submit', addAccessReservation);
  $('visitor-reservations').addEventListener('click', (e) => {
    const convert = e.target.closest('[data-reservation-convert]');
    if (convert) fire(convertAccessReservation(convert.dataset.reservationConvert));
    const cancel = e.target.closest('[data-reservation-cancel]');
    if (cancel) fire(cancelAccessReservation(cancel.dataset.reservationCancel));
  });
  $('visitor-csv').addEventListener('click', () => fire(exportAccessVisitorsCsv()));
  $('access-visitors').addEventListener('click', (e) => {
    const checkin = e.target.closest('[data-visitor-checkin]');
    if (checkin) fire(visitorAction(checkin.dataset.visitorCheckin, 'check-in'));
    const checkout = e.target.closest('[data-visitor-checkout]');
    if (checkout) fire(visitorAction(checkout.dataset.visitorCheckout, 'check-out'));
    const revoke = e.target.closest('[data-visitor-revoke]');
    if (revoke) fire(visitorAction(revoke.dataset.visitorRevoke, 'revoke'));
    const del = e.target.closest('[data-visitor-delete]');
    if (del) fire(deleteAccessVisitor(del.dataset.visitorDelete));
  });
  $('access-duress-codes').addEventListener('click', (e) => {
    const clear = e.target.closest('[data-duress-clear]');
    if (clear) fire(deleteAccessDuressCode(clear.dataset.duressClear));
  });
  $('card-floor-group').addEventListener('change', () => renderAccessCardFloorChecks());
  $('access-elevator-relay-form').addEventListener('submit', saveElevatorRelays);
  $('access-elevator-relays').addEventListener('click', (e) => {
    const clear = e.target.closest('[data-elevator-relay-clear]');
    if (clear) fire(clearElevatorRelays(clear.dataset.elevatorRelayClear));
  });
  $('card-floor-card').addEventListener('change', () => fire(reloadAccessCardFloorChecks()));
  $('access-card-floors').addEventListener('click', (e) => {
    const clear = e.target.closest('[data-card-floor-clear]');
    if (clear) fire(clearAccessCardFloors(clear.dataset.cardFloorClear));
  });
  $('access-door-elevator-form').addEventListener('submit', bindAccessDoorElevator);
  $('access-elevators').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-access-elevator-edit]');
    if (edit) selectAccessElevator(Number(edit.dataset.accessElevatorEdit));
    const del = e.target.closest('[data-access-elevator-del]');
    if (del) fire(deleteAccessElevator(Number(del.dataset.accessElevatorDel)));
  });
  $('access-floor-relays').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-access-relay-edit]');
    if (edit) selectAccessFloorRelay(Number(edit.dataset.accessRelayEdit));
  });
  $('access-reader-inquiry-form').addEventListener('submit', queryReaderInquiry);
  $('access-block-card-edit-form').addEventListener('submit', saveAccessBlockCard);
  $('access-block-cards').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-access-block-card-edit]');
    if (edit) selectAccessBlockCard(Number(edit.dataset.accessBlockCardEdit));
    const del = e.target.closest('[data-access-block-card-del]');
    if (del) fire(deleteAccessBlockCard(Number(del.dataset.accessBlockCardDel)));
  });
  $('access-person-door-edit-form').addEventListener('submit', saveAccessPersonDoor);
  $('person-door-clear').addEventListener('click', () => fire(clearAccessPersonDoors()));
  $('access-person-doors').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-access-person-door-edit]');
    if (edit) selectAccessPersonDoor(Number(edit.dataset.accessPersonDoorEdit));
    const del = e.target.closest('[data-access-person-door-del]');
    if (del) fire(deleteAccessPersonDoor(Number(del.dataset.accessPersonDoorDel)));
  });
  $('access-alarm-tz-edit-form').addEventListener('submit', saveAccessAlarmTimezone);
  $('access-alarm-tzs').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-access-alarm-tz-edit]');
    if (edit) selectAccessAlarmTimezone(Number(edit.dataset.accessAlarmTzEdit));
    const del = e.target.closest('[data-access-alarm-tz-del]');
    if (del) fire(deleteAccessAlarmTimezone(Number(del.dataset.accessAlarmTzDel)));
  });
  $('access-departments').addEventListener('click', (e) => {
    const del = e.target.closest('[data-access-department-del]');
    if (del) fire(deleteAccessDepartment(Number(del.dataset.accessDepartmentDel)));
  });
  $('access-employee-form').addEventListener('submit', addAccessEmployee);
  $('access-employee-edit-form').addEventListener('submit', saveAccessEmployee);
  $('access-employees').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-access-employee-edit]');
    if (edit) selectAccessEmployee(Number(edit.dataset.accessEmployeeEdit));
    const del = e.target.closest('[data-access-employee-del]');
    if (del) fire(deleteAccessEmployee(Number(del.dataset.accessEmployeeDel)));
  });
  $('access-switch-card-edit-form').addEventListener('submit', saveAccessSwitchCard);
  $('access-switch-cards').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-access-switch-card-edit]');
    if (edit) selectAccessSwitchCard(Number(edit.dataset.accessSwitchCardEdit));
    const del = e.target.closest('[data-access-switch-card-del]');
    if (del) fire(deleteAccessSwitchCard(Number(del.dataset.accessSwitchCardDel)));
  });
  $('access-holidays').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-access-holiday-del]');
    if (btn) deleteAccessHoliday(btn).catch(console.error);
  });
  $('access-perm-form').addEventListener('submit', (e) => {
    e.preventDefault();
    fire(saveAccessPermission(true));
  });
  $('access-perm-revoke').addEventListener('click', () => {
    fire(saveAccessPermission(false));
  });
  $('access-decode-form').addEventListener('submit', decodeAccessPreview);
  $('access-zone-form').addEventListener('submit', addAccessZone);
  $('access-zones-refresh').addEventListener('click', () => {
    fire(refreshAccessZones());
  });
  $('access-zones').addEventListener('click', (e) => {
    const edit = e.target.closest('[data-access-zone-edit]');
    if (edit) selectAccessZone(Number(edit.dataset.accessZoneEdit));
    const del = e.target.closest('[data-access-zone-del]');
    if (del) fire(deleteAccessZone(Number(del.dataset.accessZoneDel)));
  });
  $('access-segment-form').addEventListener('submit', addAccessSegment);
  $('access-segment-days').addEventListener('click', (e) => {
    const preset = e.target.closest('[data-access-preset]');
    if (preset) applyAccessPreset(Number(preset.dataset.accessPreset));
  });
  $('access-segment-clear').addEventListener('click', () => {
    fire(clearAccessSegments());
  });
  $('access-segments').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-access-segment-del]');
    if (btn) {
      accessSegments.splice(Number(btn.dataset.accessSegmentDel), 1);
      fire(saveAccessSegments());
    }
  });

  $('export-form').addEventListener('submit', submitExport);
  $('export-refresh').addEventListener('click', () => {
    fire(refreshExports());
  });
  $('info-refresh').addEventListener('click', () => {
    fire(refreshDeviceInfo());
  });

  $('play-form').addEventListener('submit', playRemote);
  // 換來源節點時同步換頻道建議（M302），否則會留著上一台節點的頻道清單。
  $('play-node')?.addEventListener('change', fillPlayChannels);
  // 拖動游標只發 seeked、播放才發 timeupdate，兩個都聽時鐘才不會停在舊位置。
  $('play-video').addEventListener('timeupdate', renderPlayClock);
  $('play-video').addEventListener('seeked', renderPlayClock);
  // 迴圈只看 timeupdate：這條 MSE 管線刻意不收尾（往回拖要再 append），沒有 ended 可用。
  $('play-video').addEventListener('timeupdate', maybeLoopPlayback);
  // 回放工具列（上一張／下一張／±30 秒／速度／循環／全螢幕）：對齊參考機 player 的控制項，
  // 全部只動本機 video。逐張一定要用箭頭函式傳步長，直接傳 stepPlaybackFrame 會把
  // click 的 Event 物件當成 delta，上一張／下一張都變成無效的數值。
  $('play-prev-frame')?.addEventListener('click', () => stepPlaybackFrame(-1 / 30));
  $('play-next-frame')?.addEventListener('click', () => stepPlaybackFrame(1 / 30));
  $('play-back30')?.addEventListener('click', () => seekPlayback(-30));
  $('play-forward30')?.addEventListener('click', () => seekPlayback(30));
  $('play-speed')?.addEventListener('change', applyPlaybackSpeed);
  $('play-loop')?.addEventListener('change', () => {
    if ($('play-loop').checked) playLoopArmed = true;
  });
  $('play-fullscreen')?.addEventListener('click', togglePlaybackFullscreen);
  defaultPlayWindow();
  defaultEventWindow();

  $('search-form').addEventListener('submit', (e) => {
    e.preventDefault();
    syncEventsHash();
    searchEvents($('q').value).catch(console.error);
  });
  $('events-deeplink-copy').addEventListener('click', copyEventsDeepLink);
  $('events-deeplink-clear').addEventListener('click', clearEventsDeepLink);
  $('events-export').addEventListener('click', exportEventsSearchCsv);
  window.addEventListener('hashchange', () => {
    applyEventsHash();
  });
  window.addEventListener('popstate', () => {
    applyEventsHash();
  });
  // 事件列是搜尋後才產生的：用事件委派，不必每次 innerHTML 重繪就重綁每一顆按鈕。
  $('events').querySelector('tbody').addEventListener('click', (ev) => {
    const accessButton = ev.target.closest?.('.event-access');
    if (accessButton) {
      jumpEventToAccess(accessButton);
      return;
    }
    const button = ev.target.closest?.('.event-replay');
    if (button) fire(jumpEventToReplay(button).catch(console.error));
  });
}

/** 語系切換（M243）。選擇記在 localStorage，重載後沿用。 */
const LOCALE_KEY = 'helivms.locale';

function storedLocale() {
  try {
    return window.localStorage.getItem(LOCALE_KEY) ?? DEFAULT_LOCALE;
  } catch {
    // 隱私模式或被停用儲存時仍要能正常操作，只是每次重載回到預設語系。
    return DEFAULT_LOCALE;
  }
}

/**
 * 套用語系。除了靜態標記（applyDom），訊息列與動態清單也必須重繪——
 * 它們是執行時用 t() 產生的，不會因為 applyDom 而改變。
 */
async function applyLocale(next, { persist = true } = {}) {
  const applied = setLocale(next);
  if (persist) {
    try {
      window.localStorage.setItem(LOCALE_KEY, applied);
    } catch {
      /* 儲存不可用時忽略：語系仍然生效，只是不會被記住 */
    }
  }

  applyDom(document);
  syncAccessPageHeader(currentAccessPageId);
  renderExportCommentState();
  renderExportStampState();
  for (const id of ['locale']) {
    const pick = $(id);
    if (pick) pick.value = applied;
  }

  updateChrome();
  await refreshLicense();
  await refreshAll();
  await refreshUsage();
  return applied;
}

function bindLocalePicker() {
  for (const id of ['locale']) {
    const pick = $(id);
    if (!pick) continue;
    pick.value = locale();
    pick.addEventListener('change', () => {
      fire(applyLocale(pick.value));
    });
  }
}

async function boot() {
  setLocale(storedLocale());
  applyDom(document);
  for (const id of ['locale']) {
    const pick = $(id);
    if (pick) pick.value = locale();
  }

  wire();
  updateChrome();
  bindLocalePicker();

  // 登入頁是完全獨立的 login.html。這裡不再自己畫一個登入框：憑證不可用就直接導向，
  // 避免舊版「主介面亮著、每一支 API 默默回 401」的症狀，也讓兩頁共用一份 transport。
  if (!(await hasAccess())) {
    window.location.replace('login.html');
    return;
  }
  await enterApp();
  applyAccessHash();
  applyEventsHash();

  // 離開頁面時明確停掉重連。沒有這行的話 pagehide 之後重連計時器還在跑，
  // 會在背景不斷嘗試連線直到分頁被回收。
  window.addEventListener('pagehide', disconnectLive);
  scheduleAccessHeartbeatPoll();
  setInterval(() => {
    if ($('app-shell').hidden) return;
    if (pollGate(document.activeElement?.tagName, document.hidden)) {
      refreshLicense();
      refreshAll();
    }
  }, POLL_MS);
}

/**
 * 授權狀態徽章（M210）。旗標閘門對未授權端點回 403，而 HTTP 錯誤不會觸發面板的 .catch，
 * 未裝示的話使用者只會看到一片空面板。改由這裡主動取一次狀態並說明缺哪幾項。
 * 一律用 textContent，授權訊息不得以 innerHTML 插入。
 */
// 門禁管理（§104）：卡號清單／模擬判定／統計——資料全部走 /api/access/*（§99–§103）。
let accessCards = [];
let accessCardId = null;

/** 卡片到期狀態文字（§165）：expired＝已過期、expiring＝即將到期（N 天）、其餘—。 */
function accessExpiryLabel(card) {
  if (card.expiryState === 'expired') {
    return t('access.expiryExpired');
  }
  if (card.expiryState === 'expiring') {
    return t('access.expiryExpiring', { days: card.expiryDaysLeft ?? 0 });
  }
  return '—';
}

/** 依卡片搜尋字串重繪卡片表（§306）：卡號或姓名包含關鍵字才顯示。 */
function renderAccessCards() {
  const q = ($('access-cards-search')?.value ?? '').trim().toLowerCase();
  const cards = q
    ? accessCards.filter((c) => `${c.cardNo ?? ''} ${c.name ?? ''}`.toLowerCase().includes(q))
    : accessCards;
  $('access-cards').querySelector('tbody').innerHTML = cards
    .map((c) => `<tr><td><input type="checkbox" data-access-card-check="${esc(c.id)}" aria-label="${esc(t('access.selectCard'))}" /></td><td>${esc(c.id)}</td><td>${esc(c.cardNo)}</td><td>${esc(c.name || '—')}</td><td>${esc(c.validFromUtc || '—')}</td><td>${esc(c.validToUtc || '—')}</td><td>${esc(accessExpiryLabel(c))}</td><td><button type="button" data-access-card-edit="${esc(c.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-access-card-del="${esc(c.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  $('access-msg').textContent = q
    ? t('access.cardsFiltered', { shown: cards.length, total: accessCards.length })
    : t('access.cardsLoaded', { count: accessCards.length });
}

async function refreshAccessCards() {
  const msg = $('access-msg');
  const resp = await apiRaw('/api/access/cards').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  accessCards = await resp.json();
  renderAccessCards();
}

/** 選取一張卡號帶入編輯表單（§164）：日期只取 yyyy-MM-dd 給 date 欄位。 */
/** 卡片批次動作（§183）：勾選的卡一次送 enable／disable／extend／delete，逐筆回報成功與失敗。 */
async function batchAccessCards(action) {
  const msg = $('access-cards-batch-msg');
  const ids = [...$('access-cards').querySelectorAll('[data-access-card-check]:checked')]
    .map((box) => Number(box.dataset.accessCardCheck))
    .filter((id) => Number.isInteger(id) && id > 0);
  if (ids.length === 0) {
    msg.textContent = t('access.batchNeedSelect');
    return;
  }
  const payload = { action, cardIds: ids };
  if (action === 'extend') {
    payload.days = Number($('access-cards-batch-days').value);
  }
  const resp = await apiRaw('/api/access/cards/batch', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.batchFailed', { reason: await failureText(resp) });
    return;
  }
  const result = await resp.json().catch(() => null);
  if (!result) {
    return;
  }
  msg.textContent = t('access.batchDone', { ok: result.succeeded ?? 0, failed: result.failed ?? 0 });
  await refreshAccessCards();
}

function selectAccessCard(id) {
  const card = accessCards.find((c) => c.id === id);
  if (!card) {
    return;
  }
  accessCardId = id;
  $('access-card-edit-current').textContent = `#${card.id} ${card.cardNo}`;
  $('access-card-edit-no').value = card.cardNo;
  $('access-card-edit-name').value = card.name ?? '';
  $('access-card-edit-from').value = card.validFromUtc ? String(card.validFromUtc).slice(0, 10) : '';
  $('access-card-edit-to').value = card.validToUtc ? String(card.validToUtc).slice(0, 10) : '';
  $('access-card-edit-enabled').checked = !!card.enabled;
  $('access-card-edit-msg').textContent = card.cardNo;
}

/** 儲存卡號編輯（§164）：有效起迄留空＝清空（送空字串）、有填轉 UTC ISO。 */
async function saveAccessCard(event) {
  event.preventDefault();
  const msg = $('access-card-edit-msg');
  if (accessCardId === null) {
    msg.textContent = t('access.cardNeedSelect');
    return;
  }
  const cardNo = $('access-card-edit-no').value.trim();
  if (!cardNo) {
    msg.textContent = t('access.needCardNo');
    return;
  }
  const from = $('access-card-edit-from').value;
  const to = $('access-card-edit-to').value;
  const body = {
    cardNo,
    name: $('access-card-edit-name').value.trim(),
    validFromUtc: from ? new Date(from).toISOString() : '',
    validToUtc: to ? new Date(to).toISOString() : '',
    enabled: $('access-card-edit-enabled').checked,
  };
  const resp = await apiRaw(`/api/access/cards/${encodeURIComponent(accessCardId)}`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.cardUpdateFailed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessCards();
  msg.textContent = t('access.cardUpdated');
}

async function addAccessCard(event) {
  event.preventDefault();
  const msg = $('access-msg');
  const cardNo = $('access-card-no').value.trim();
  if (!cardNo) {
    msg.textContent = t('access.needCardNo');
    return;
  }
  const resp = await apiRaw('/api/access/cards', {
    method: 'POST',
    body: JSON.stringify({ cardNo, name: $('access-card-name').value.trim() }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  $('access-card-no').value = '';
  $('access-card-name').value = '';
  await refreshAccessCards();
  $('access-msg').textContent = t('access.cardAdded');
}

/** 選檔後把內容帶進 CSV 文字框（§171）：可直接修改再匯入。 */
async function loadAccessCardsCsvFile(event) {
  const file = event.target.files?.[0];
  const msg = $('access-cards-import-msg');
  if (!file) {
    return;
  }
  try {
    $('access-cards-import-csv').value = await file.text();
    msg.textContent = t('access.importFileLoaded', { name: file.name });
  } catch {
    msg.textContent = t('access.importFailed', { reason: t('state.disconnected') });
  }
}

/** 批次匯入卡號（§171）：POST /api/access/cards/import，顯示成功／失敗筆數與前 20 筆錯誤。 */
async function importAccessCards() {
  const msg = $('access-cards-import-msg');
  const csv = $('access-cards-import-csv').value;
  if (!csv.trim()) {
    msg.textContent = t('access.importEmpty');
    return;
  }
  const resp = await apiRaw('/api/access/cards/import', {
    method: 'POST',
    body: JSON.stringify({ csv }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.importFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  const body = await resp.json().catch(() => null);
  const errors = body?.errors ?? [];
  const parts = [t('access.importDone', { imported: body?.imported ?? 0, failed: body?.failed ?? 0 })];
  for (const e of errors.slice(0, 20)) {
    parts.push(t('access.importErrorLine', { line: e.line, cardNo: e.cardNo || '—', error: e.error }));
  }
  if (errors.length > 20) {
    parts.push(t('access.importMoreErrors', { count: errors.length - 20 }));
  }
  await refreshAccessCards();
  msg.textContent = parts.join('; ');
}

/** 匯出目前卡號清單 CSV（§171）：欄位同卡號表＋到期狀態，UTF-8 BOM。 */
function exportAccessCardsCsv() {
  const msg = $('access-cards-import-msg');
  if (accessCards.length === 0) {
    msg.textContent = t('access.exportCardsEmpty');
    return;
  }
  const header = [
    t('access.cardNo'),
    t('access.cardName'),
    t('access.validFrom'),
    t('access.validTo'),
    t('access.cardEnabled'),
    t('access.expiryState'),
  ];
  const lines = [header.map(csvField).join(',')];
  for (const c of accessCards) {
    lines.push([
      c.cardNo,
      c.name ?? '',
      c.validFromUtc ? String(c.validFromUtc).slice(0, 10) : '',
      c.validToUtc ? String(c.validToUtc).slice(0, 10) : '',
      c.enabled ? 1 : 0,
      accessExpiryLabel(c),
    ].map(csvField).join(','));
  }
  const blob = new Blob([`\uFEFF${withCsvComment(lines.join('\r\n'))}`], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = stampedCsvName('access-cards');
  link.click();
  URL.revokeObjectURL(url);
  msg.textContent = t('access.exportCardsDone', { count: accessCards.length });
}

async function deleteAccessCard(btn) {
  const id = btn.dataset.accessCardDel;
  const resp = await apiRaw(`/api/access/cards/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    $('access-msg').textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    $('access-msg').textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessCards();
  $('access-msg').textContent = t('access.cardDeleted');
}

async function evaluateAccess(event) {
  event.preventDefault();
  const msg = $('access-eval-msg');
  const doorId = Number($('access-eval-door').value);
  if (!Number.isInteger(doorId) || doorId <= 0) {
    msg.textContent = t('access.needDoor');
    return;
  }
  const cardNo = $('access-eval-card').value.trim();
  const direction = $('access-eval-direction')?.value ?? '';
  const record = $('access-eval-record')?.checked === true;
  const floorValue = $('access-eval-floor')?.value ?? '';
  const relayId = floorValue ? Number(floorValue) : null;
  const resp = await apiRaw('/api/access/evaluate', {
    method: 'POST',
    body: JSON.stringify({ doorId, cardNo: cardNo || null, direction: direction || null, record, relayId }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  const result = await resp.json();
  const reason = result.recorded ? `${result.reasonCode} · ${t('access.evalRecorded')}` : result.reasonCode;
  msg.textContent = t('access.evalResult', {
    granted: result.granted ? t('access.evalGranted') : t('access.evalDenied'),
    reason,
  });
}

async function loadAccessStats(event) {
  if (event) event.preventDefault();
  const msg = $('access-stats-msg');
  const bucket = $('access-stats-bucket').value === 'hour' ? 'hour' : 'day';
  const resp = await apiRaw(`/api/access/stats?bucket=${bucket}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.statsFailed', { reason: await failureText(resp) });
    return;
  }
  const stats = await resp.json();
  $('access-stats').querySelector('tbody').innerHTML = (stats.buckets ?? [])
    .map((b) => `<tr><td>${esc(b.key)}</td><td>${esc(b.total)}</td><td>${esc(b.granted)}</td><td>${esc(b.denied)}</td></tr>`)
    .join('');
  $('access-top-cards').querySelector('tbody').innerHTML = (stats.topCards ?? [])
    .map((c) => `<tr><td>${esc(c.cardId)}</td><td>${esc(c.total)}</td><td>${esc(c.denied)}</td></tr>`)
    .join('');
  renderAccessStatsChart(stats.buckets ?? []);
  msg.textContent = t('access.statsLoaded', { total: stats.total, granted: stats.granted, denied: stats.denied });
}

/**
 * 門禁統計長條圖（§186）：放行／拒絕比例條與最近 24 個分桶的堆疊長條。
 * 純前端畫在既有 DOM 上（尺寸用 element.style 設定，文字一律 textContent，不組 HTML 字串）。
 */
function renderAccessStatsChart(buckets) {
  const ratio = $('access-stats-ratio');
  const bars = $('access-stats-bars');
  ratio.textContent = '';
  bars.textContent = '';
  if (!Array.isArray(buckets) || buckets.length === 0) {
    const empty = document.createElement('span');
    empty.className = 'muted';
    empty.textContent = t('access.chartEmpty');
    bars.appendChild(empty);
    return;
  }
  const recent = buckets.slice(-24);
  let total = 0;
  let granted = 0;
  let denied = 0;
  for (const b of recent) {
    total += Number(b.total ?? 0);
    granted += Number(b.granted ?? 0);
    denied += Number(b.denied ?? 0);
  }
  const grantedPct = total > 0 ? Math.round((granted / total) * 100) : 0;
  const deniedPct = total > 0 ? 100 - grantedPct : 0;
  const okLegend = document.createElement('span');
  okLegend.className = 'stats-legend stats-legend-granted';
  okLegend.textContent = `${t('access.granted')} ${grantedPct}%`;
  const badLegend = document.createElement('span');
  badLegend.className = 'stats-legend stats-legend-denied';
  badLegend.textContent = `${t('access.denied')} ${deniedPct}%`;
  ratio.appendChild(okLegend);
  ratio.appendChild(badLegend);
  const max = Math.max(1, ...recent.map((b) => Number(b.total ?? 0)));
  for (const b of recent) {
    const col = document.createElement('div');
    col.className = 'stats-bar';
    col.title = t('access.chartBarTitle', {
      key: b.key,
      total: b.total ?? 0,
      granted: b.granted ?? 0,
      denied: b.denied ?? 0,
    });
    const stack = document.createElement('div');
    stack.className = 'stats-bar-stack';
    stack.style.height = `${Math.round((Number(b.total ?? 0) / max) * 100)}%`;
    const ok = document.createElement('div');
    ok.className = 'stats-bar-granted';
    ok.style.flexGrow = String(Number(b.granted ?? 0));
    const bad = document.createElement('div');
    bad.className = 'stats-bar-denied';
    bad.style.flexGrow = String(Number(b.denied ?? 0));
    stack.appendChild(ok);
    stack.appendChild(bad);
    const label = document.createElement('span');
    label.className = 'stats-bar-label';
    label.textContent = String(b.key ?? '');
    col.appendChild(stack);
    col.appendChild(label);
    bars.appendChild(col);
  }
}

/** 進出報表（§179）：把區間內刷卡事件依「本地日期＋卡號」彙總（首次進／最後出／進出次數／被拒／在場分鐘）。 */
async function loadAccessAttendance(event) {
  if (event) event.preventDefault();
  const msg = $('access-attendance-msg');
  const from = $('access-attendance-from').value;
  const to = $('access-attendance-to').value;
  const params = new URLSearchParams();
  if (from) params.set('from', from);
  if (to) params.set('to', to);
  const query = params.toString();
  const resp = await apiRaw(`/api/access/attendance${query ? `?${query}` : ''}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.attendanceFailed', { reason: await failureText(resp) });
    return;
  }
  const body = await resp.json().catch(() => null);
  if (!body) {
    return;
  }
  const days = body.days ?? [];
  $('access-attendance').querySelector('tbody').innerHTML = days
    .map((d) => `<tr><td>${esc(d.date)}</td><td>${esc(d.cardId)}</td><td>${esc(d.firstInUtc ?? '—')}</td><td>${esc(d.lastOutUtc ?? '—')}</td><td>${esc(d.inCount)}</td><td>${esc(d.outCount)}</td><td>${esc(d.deniedCount)}</td><td>${esc(d.spanMinutes ?? '—')}</td></tr>`)
    .join('');
  $('access-attendance-cards').querySelector('tbody').innerHTML = (body.cards ?? [])
    .map((c) => `<tr><td>${esc(c.cardId)}</td><td>${esc(c.firstInUtc ?? '—')}</td><td>${esc(c.lastOutUtc ?? '—')}</td><td>${esc(c.inCount)}</td><td>${esc(c.outCount)}</td><td>${esc(c.deniedCount)}</td><td>${esc(c.totalSpanMinutes ?? '—')}</td><td>${esc(c.days)}</td></tr>`)
    .join('');
  msg.textContent = t('access.attendanceLoaded', { rows: days.length, denied: body.deniedTotal ?? 0 });
}

function fillAccessInquiryDeviceSelect() {
  const select = $('access-inquiry-device');
  if (!select) {
    return;
  }
  const current = select.value;
  select.innerHTML = `<option value="">${esc(t('inquiry.all'))}</option>` + accessDevices
    .map((d) => `<option value="${esc(d.id)}">${esc(d.name)}</option>`)
    .join('');
  if (current !== '' && accessDevices.some((d) => String(d.id) === current)) {
    select.value = current;
  }
}

function inquiryQueryParams() {
  const params = new URLSearchParams();
  const add = (key, value) => {
    if (value !== null && value !== undefined && String(value).trim() !== '') params.set(key, String(value).trim());
  };
  add('departmentId', $('access-inquiry-department').value);
  add('employee', $('access-inquiry-employee').value);
  add('empId', $('access-inquiry-empid').value);
  add('cardNo', $('access-inquiry-cardno').value);
  const from = $('access-inquiry-from').value;
  const to = $('access-inquiry-to').value;
  if (from) add('from', new Date(from).toISOString());
  if (to) add('to', new Date(to).toISOString());
  add('deviceId', $('access-inquiry-device').value);
  add('granted', $('access-inquiry-granted').value);
  add('direction', $('access-inquiry-direction').value);
  add('limit', $('access-inquiry-limit').value);
  return params;
}

async function loadAccessAnomalySchedule() {
  const msg = $('access-anomaly-auto-msg');
  const resp = await apiRaw('/api/access/anomalies/schedule').catch(() => null);
  if (!resp || !resp.ok) {
    return;
  }
  const s = await resp.json().catch(() => null);
  if (!s) {
    return;
  }
  $('access-anomaly-auto-enabled').checked = !!s.enabled;
  $('access-anomaly-auto-interval').value = String(s.intervalHours);
  $('access-anomaly-auto-threshold').value = String(s.notifyThreshold);
  msg.textContent = s.lastRunUtc
    ? t('anomaly.autoLastRun', { time: s.lastRunUtc, count: s.lastCount ?? 0 })
    : t('anomaly.autoNever');
}

async function saveAccessAnomalySchedule(event) {
  event.preventDefault();
  const msg = $('access-anomaly-auto-msg');
  const resp = await apiRaw('/api/access/anomalies/schedule', {
    method: 'PUT',
    body: JSON.stringify({
      enabled: $('access-anomaly-auto-enabled').checked,
      intervalHours: Number($('access-anomaly-auto-interval').value),
      days: Number($('access-anomaly-days').value),
      notifyThreshold: Number($('access-anomaly-auto-threshold').value),
    }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('anomaly.autoFailed', { reason: await failureText(resp) });
    return;
  }
  await loadAccessAnomalySchedule();
  msg.textContent = t('anomaly.autoSaved');
}

async function runAccessAnomalySchedule() {
  const msg = $('access-anomaly-auto-msg');
  const resp = await apiRaw('/api/access/anomalies/schedule/run', { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('anomaly.autoFailed', { reason: await failureText(resp) });
    return;
  }
  const body = await resp.json().catch(() => null);
  await loadAccessAnomalySchedule();
  msg.textContent = t('anomaly.autoRan', { findings: body?.findings ?? 0, notified: body?.notifiedKinds ?? 0 });
}

async function queryAccessAnomalies(event) {
  if (event) {
    event.preventDefault();
    syncAccessAnomalyHash();
  }
  const msg = $('access-anomaly-msg');
  const body = $('access-anomalies').querySelector('tbody');
  const days = Number($('access-anomaly-days').value);
  const offset = -new Date().getTimezoneOffset();
  const resp = await apiRaw(`/api/access/anomalies?days=${encodeURIComponent(days)}&utcOffsetMinutes=${encodeURIComponent(offset)}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  const report = await resp.json().catch(() => null);
  if (!resp.ok || !report) {
    msg.textContent = t('anomaly.failed', { reason: report?.error ?? String(resp.status) });
    return;
  }
  body.textContent = '';
  const findings = report.findings ?? [];
  if (findings.length === 0) {
    msg.textContent = t('anomaly.none');
    return;
  }
  msg.textContent = t('anomaly.loaded', { count: report.count ?? findings.length, days: report.days ?? days });
  for (const finding of findings) {
    const row = document.createElement('tr');
    for (const value of [
      finding.kindLabel ?? finding.kind,
      finding.cardId,
      finding.doorName ?? finding.doorId,
      finding.firstAtUtc,
      finding.count,
      finding.detail,
    ]) {
      const cell = document.createElement('td');
      cell.textContent = String(value ?? '');
      row.appendChild(cell);
    }
    body.appendChild(row);
  }
}

async function exportAccessAnomaliesCsv() {
  const msg = $('access-anomaly-msg');
  const days = Number($('access-anomaly-days').value);
  const offset = -new Date().getTimezoneOffset();
  const resp = await apiRaw(`/api/access/anomalies/csv?days=${encodeURIComponent(days)}&utcOffsetMinutes=${encodeURIComponent(offset)}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('anomaly.failed', { reason: await failureText(resp) });
    return;
  }
  const text = await resp.text();
  const blob = new Blob([withCsvComment(text)], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = stampedCsvName('access-anomalies');
  link.click();
  URL.revokeObjectURL(url);
  msg.textContent = t('anomaly.exported', { size: text.length });
}

async function queryAccessInquiry(event) {
  if (event) event.preventDefault();
  const msg = $('access-inquiry-msg');
  const params = inquiryQueryParams();
  const resp = await apiRaw(`/api/access/inquiry?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('inquiry.failed', { reason: await failureText(resp) });
    return;
  }
  const body = await resp.json().catch(() => null);
  const rows = body?.rows ?? [];
  $('access-inquiry').querySelector('tbody').innerHTML = rows
    .map((r) => `<tr><td>${esc(r.occurredAtUtc)}</td><td>${esc(r.cardNo)}</td><td>${esc(r.direction)}</td><td>${esc(r.granted ? t('inquiry.grantedYes') : t('inquiry.grantedNo'))}</td><td>${esc(r.reason)}</td><td>${esc(r.doorName ?? '—')}</td><td>${esc(r.deviceName ?? '—')}</td><td>${esc(r.empId ?? '—')}</td><td>${esc(r.employeeName ?? '—')}</td><td>${esc(r.departmentName ?? '—')}</td></tr>`)
    .join('');
  msg.textContent = body?.truncated
    ? t('inquiry.truncated', { count: rows.length, limit: body.limit ?? 500 })
    : t('inquiry.loaded', { count: rows.length });
}

function accessReportCols() {
  const checked = Array.from(document.querySelectorAll('[data-report-col]'))
    .filter((el) => el.checked)
    .map((el) => el.dataset.reportCol);
  return checked.join(',');
}

function accessReportParams() {
  const params = new URLSearchParams();
  const from = $('access-report-from').value;
  const to = $('access-report-to').value;
  if (from) params.set('from', new Date(`${from}T00:00:00`).toISOString());
  if (to) params.set('to', new Date(new Date(`${to}T00:00:00`).getTime() + 86400000).toISOString());
  const cols = accessReportCols();
  if (cols) params.set('cols', cols);
  return params;
}

async function exportAccessReportCsv(event) {
  if (event) event.preventDefault();
  const msg = $('access-report-msg');
  const params = accessReportParams();
  const resp = await apiRaw(`/api/access/report/csv?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('report.failed', { reason: await failureText(resp) });
    return;
  }
  const text = await resp.text();
  const blob = new Blob([`\uFEFF${withCsvComment(text)}`], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = stampedCsvName('access-report');
  link.click();
  URL.revokeObjectURL(url);
  const lines = text.split(/\r?\n/).filter((line) => line.length > 0).length;
  msg.textContent = t('report.exported', { count: Math.max(0, lines - 1) });
}

let accessReportDailyUrls = [];

async function exportAccessReportDaily() {
  const msg = $('access-report-msg');
  const params = accessReportParams();
  params.set('utcOffsetMinutes', String(-new Date().getTimezoneOffset()));
  const resp = await apiRaw(`/api/access/report/daily?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('report.failed', { reason: await failureText(resp) });
    return;
  }
  const body = await resp.json().catch(() => null);
  const files = body?.files ?? [];
  for (const url of accessReportDailyUrls) URL.revokeObjectURL(url);
  accessReportDailyUrls = [];
  const host = $('access-report-daily-files');
  host.innerHTML = '';
  for (const file of files) {
    const blob = new Blob([`\uFEFF${withCsvComment(file.content)}`], { type: 'text/plain;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    accessReportDailyUrls.push(url);
    const link = document.createElement('a');
    link.href = url;
    link.download = stampedFileName(file.fileName);
    link.textContent = `${file.fileName} (${file.date})`;
    link.className = 'muted';
    host.appendChild(link);
    host.appendChild(document.createTextNode(' '));
  }
  msg.textContent = t('report.dailyLoaded', { count: files.length });
}

async function exportAccessConfigBackup() {
  const msg = $('access-backup-msg');
  const resp = await apiRaw('/api/access/config-backup').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('backup.failed', { reason: await failureText(resp) });
    return;
  }
  const text = await resp.text();
  const blob = new Blob([text], { type: 'application/json;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = stampedFileName('access-config-backup.json');
  link.click();
  URL.revokeObjectURL(url);
  msg.textContent = t('backup.exported', { size: text.length });
}

/** §459：手動建立一份門禁設定快照（與自動備份同資料夾，走 /api/access/config-backup/auto/run）。 */
async function createAccessBackupSnapshot() {
  const msg = $('access-backup-msg');
  const resp = await apiRaw('/api/access/config-backup/auto/run', { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('backup.snapshotFailed', { reason: await failureText(resp) });
    return;
  }
  const body = await resp.json().catch(() => null);
  await loadAccessBackupSnapshots();
  await loadAccessAutoBackup();
  msg.textContent = t('backup.snapshotCreated', { file: body?.fileName ?? '—', count: body?.snapshotCount ?? 0 });
}

async function importAccessConfigBackup(event) {
  event.preventDefault();
  const msg = $('access-backup-msg');
  const input = $('access-backup-file');
  const file = input.files && input.files[0];
  if (!file) {
    msg.textContent = t('backup.needFile');
    return;
  }
  const json = await file.text();
  const dryRun = $('access-backup-dryrun').checked;
  const mode = $('access-backup-mode').value;
  const resp = await apiRaw('/api/access/config-backup/import', {
    method: 'POST',
    body: JSON.stringify({ json, dryRun, mode }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  const report = await resp.json().catch(() => null);
  if (!report) {
    msg.textContent = t('backup.failed', { reason: String(resp.status) });
    return;
  }
  if (!resp.ok || report.ok === false) {
    const errors = (report.errors ?? []).join('; ');
    msg.textContent = t('backup.invalid', { reason: errors || String(resp.status) });
    return;
  }
  msg.textContent = report.dryRun
    ? t('backup.dryRunOk', { total: report.totalRows ?? 0, tables: (report.tables ?? []).length })
    : t('backup.imported', { total: report.totalRows ?? 0, imported: report.importedRows ?? 0, skipped: report.skippedRows ?? 0, snapshot: report.snapshot ?? '—' });
  if (!report.dryRun) {
    await loadAccessBackupSnapshots();
  }
}

async function loadAccessAutoBackup() {
  const msg = $('access-auto-backup-msg');
  const resp = await apiRaw('/api/access/config-backup/auto').catch(() => null);
  if (!resp || !resp.ok) {
    return;
  }
  const s = await resp.json().catch(() => null);
  if (!s) {
    return;
  }
  $('access-auto-backup-enabled').checked = !!s.enabled;
  $('access-auto-backup-interval').value = String(s.intervalHours);
  $('access-auto-backup-daily').value = s.dailyTime || '';
  $('access-auto-backup-keep').value = String(s.keepCount);
  $('access-auto-backup-keepdays').value = String(s.keepDays ?? 0);
  msg.textContent = s.lastRunUtc
    ? t('autoBackup.lastRun', { time: s.lastRunUtc, file: s.lastFile || '—', snapshots: s.snapshots ?? 0 })
    : t('autoBackup.never', { snapshots: s.snapshots ?? 0 });
}

async function saveAccessAutoBackup(event) {
  event.preventDefault();
  const msg = $('access-auto-backup-msg');
  const resp = await apiRaw('/api/access/config-backup/auto', {
    method: 'PUT',
    body: JSON.stringify({
      enabled: $('access-auto-backup-enabled').checked,
      intervalHours: Number($('access-auto-backup-interval').value),
      dailyTime: $('access-auto-backup-daily').value.trim(),
      keepCount: Number($('access-auto-backup-keep').value),
      keepDays: Number($('access-auto-backup-keepdays').value),
    }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('autoBackup.failed', { reason: await failureText(resp) });
    return;
  }
  await loadAccessAutoBackup();
  msg.textContent = t('autoBackup.saved');
}

async function runAccessAutoBackup() {
  const msg = $('access-auto-backup-msg');
  const resp = await apiRaw('/api/access/config-backup/auto/run', { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('autoBackup.failed', { reason: await failureText(resp) });
    return;
  }
  const body = await resp.json().catch(() => null);
  await loadAccessBackupSnapshots();
  await loadAccessAutoBackup();
  msg.textContent = t('autoBackup.ran', { file: body?.fileName ?? '—', snapshots: body?.snapshotCount ?? 0 });
}

/** §459：差異報表的新表顯示名稱（未列出的表沿用原始表名）。 */
const ACCESS_DIFF_TABLE_LABELS = {
  access_door_io_links: 'diff.tableDoorIoLinks',
  access_io_triggers: 'diff.tableIoTriggers',
  map_links: 'diff.tableMapLinks',
  map_zones: 'diff.tableMapZones',
};

function fillAccessDiffSelects(snapshots) {
  const names = ['current', ...snapshots.map((s) => s.name)];
  for (const [id, fallback] of [['access-diff-from', 'current'], ['access-diff-to', '']]) {
    const select = $(id);
    if (!select) {
      continue;
    }
    const previous = select.value;
    select.textContent = '';
    for (const name of names) {
      const option = document.createElement('option');
      option.value = name;
      option.textContent = name === 'current' ? t('diff.current') : name;
      select.appendChild(option);
    }
    if (previous && names.includes(previous)) {
      select.value = previous;
    } else if (fallback) {
      select.value = fallback;
    }
  }
}

async function runAccessConfigDiff(event) {
  event.preventDefault();
  const msg = $('access-diff-msg');
  const host = $('access-diff-result');
  const params = new URLSearchParams();
  const from = $('access-diff-from').value;
  const to = $('access-diff-to').value;
  if (from) {
    params.set('from', from);
  }
  if (to) {
    params.set('to', to);
  }
  const resp = await apiRaw(`/api/access/config-backup/diff?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  host.textContent = '';
  const report = await resp.json().catch(() => null);
  if (!resp.ok || !report) {
    msg.textContent = t('diff.failed', { reason: report?.error ?? String(resp.status) });
    return;
  }
  if (!report.hasChanges) {
    msg.textContent = t('diff.noChanges');
    return;
  }
  msg.textContent = t('diff.summary', {
    added: report.totalAdded ?? 0,
    modified: report.totalModified ?? 0,
    removed: report.totalRemoved ?? 0,
  });
  for (const table of report.tables ?? []) {
    const line = document.createElement('div');
    const added = (table.added ?? []).join(', ');
    const removed = (table.removed ?? []).join(', ');
    const modified = (table.modified ?? []).map((m) => `${m.key}(${(m.changedColumns ?? []).join('/')})`).join(', ');
    const labelKey = ACCESS_DIFF_TABLE_LABELS[table.table];
    const label = labelKey ? t(labelKey) : table.table;
    line.textContent = `${label}: +${(table.added ?? []).length} -${(table.removed ?? []).length} ~${(table.modified ?? []).length}`
      + (added ? ` [+${added}]` : '')
      + (modified ? ` [~${modified}]` : '')
      + (removed ? ` [-${removed}]` : '');
    host.appendChild(line);
  }
}

async function loadAccessBackupSnapshots() {
  const host = $('access-backup-snapshots');
  if (!host) {
    return;
  }
  const resp = await apiRaw('/api/access/config-backup/snapshots').catch(() => null);
  if (!resp || !resp.ok) {
    host.textContent = '';
    return;
  }
  const list = await resp.json().catch(() => null);
  fillAccessDiffSelects(Array.isArray(list) ? list : []);
  await loadAccessBackupUsage();
  if (!Array.isArray(list) || list.length === 0) {
    host.textContent = t('backup.snapshotNone');
    return;
  }
  host.textContent = '';
  const label = document.createElement('span');
  label.className = 'muted';
  label.textContent = t('backup.snapshots');
  host.appendChild(label);
  for (const snapshot of list) {
    const row = document.createElement('div');
    const meta = document.createElement('span');
    meta.textContent = `${snapshot.name} · ${t('backup.snapshotMeta', {
      rows: snapshot.rowCount ?? 0,
      size: formatSnapshotBytes(snapshot.sizeBytes),
      time: snapshot.createdAtUtc,
    })} `;
    row.appendChild(meta);
    const rollback = document.createElement('button');
    rollback.type = 'button';
    rollback.className = 'btn-quiet';
    rollback.dataset.backupRollback = snapshot.name;
    rollback.textContent = t('backup.rollback');
    row.appendChild(rollback);
    row.appendChild(document.createTextNode(' '));
    const remove = document.createElement('button');
    remove.type = 'button';
    remove.className = 'btn-quiet';
    remove.dataset.backupDelete = snapshot.name;
    remove.textContent = t('backup.delete');
    row.appendChild(remove);
    host.appendChild(row);
  }
}

function formatSnapshotBytes(bytes) {
  const value = Number(bytes) || 0;
  if (value >= 1024 * 1024) {
    return `${(value / (1024 * 1024)).toFixed(1)} MiB`;
  }
  if (value >= 1024) {
    return `${(value / 1024).toFixed(1)} KiB`;
  }
  return `${value} B`;
}

async function loadAccessBackupUsage() {
  const host = $('access-backup-usage');
  if (!host) {
    return;
  }
  const resp = await apiRaw('/api/access/config-backup/snapshots/usage').catch(() => null);
  if (!resp || !resp.ok) {
    return;
  }
  const usage = await resp.json().catch(() => null);
  if (!usage) {
    return;
  }
  host.textContent = usage.overLimit
    ? t('backup.usageOver', { used: formatSnapshotBytes(usage.totalBytes), max: formatSnapshotBytes(usage.maxTotalBytes) })
    : t('backup.usage', {
      count: usage.count ?? 0,
      used: formatSnapshotBytes(usage.totalBytes),
      max: formatSnapshotBytes(usage.maxTotalBytes),
    });
}

async function deleteAccessConfigBackupSnapshot(name) {
  const msg = $('access-backup-msg');
  if (!window.confirm(t('backup.deleteConfirm', { name }))) {
    return;
  }
  const resp = await apiRaw(`/api/access/config-backup/snapshots/${encodeURIComponent(name)}`, {
    method: 'DELETE',
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('backup.deleteFailed', { reason: await failureText(resp) });
    return;
  }
  msg.textContent = t('backup.deleted', { name });
  $('access-backup-rollback-confirm').textContent = '';
  await loadAccessBackupSnapshots();
}

async function previewAccessConfigBackupRollback(name) {
  const msg = $('access-backup-msg');
  const host = $('access-backup-rollback-confirm');
  host.textContent = '';
  const params = new URLSearchParams({ from: 'current', to: name });
  const resp = await apiRaw(`/api/access/config-backup/diff?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  const report = await resp.json().catch(() => null);
  if (!resp.ok || !report) {
    msg.textContent = t('backup.rollbackPreviewFailed', { reason: report?.error ?? String(resp.status) });
    return;
  }
  const text = document.createElement('span');
  text.textContent = report.hasChanges
    ? t('backup.rollbackPreview', {
      name,
      added: report.totalAdded ?? 0,
      modified: report.totalModified ?? 0,
      removed: report.totalRemoved ?? 0,
      tables: (report.tables ?? []).length,
    })
    : t('backup.rollbackNoDiff', { name });
  host.appendChild(text);
  host.appendChild(document.createTextNode(' '));
  const button = document.createElement('button');
  button.type = 'button';
  button.dataset.backupRollbackConfirm = name;
  button.textContent = t('backup.rollbackConfirm');
  host.appendChild(button);
  msg.textContent = '';
}

async function rollbackAccessConfigBackup(name) {
  const msg = $('access-backup-msg');
  const resp = await apiRaw('/api/access/config-backup/rollback', {
    method: 'POST',
    body: JSON.stringify({ name }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  const report = await resp.json().catch(() => null);
  if (!resp.ok || !report) {
    msg.textContent = t('backup.rollbackFailed', { reason: report?.error ?? String(resp.status) });
    return;
  }
  msg.textContent = t('backup.rolledBack', { name, imported: report.importedRows ?? 0 });
  $('access-backup-rollback-confirm').textContent = '';
  await loadAccessBackupSnapshots();
}



async function exportAccessInquiryCsv() {
  const msg = $('access-inquiry-msg');
  const params = inquiryQueryParams();
  const resp = await apiRaw(`/api/access/inquiry/csv?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('inquiry.exportFailed', { reason: await failureText(resp) });
    return;
  }
  const text = await resp.text();
  const blob = new Blob([`\uFEFF${withCsvComment(text)}`], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = stampedCsvName('access-inquiry');
  link.click();
  URL.revokeObjectURL(url);
  const lines = text.split(/\r?\n/).filter((line) => line.length > 0).length;
  msg.textContent = t('inquiry.exported', { count: Math.max(0, lines - 1) });
}

/** 進出報表 CSV 匯出（§180）：part=days 日明細、part=cards 依卡彙總；帶目前表單的起迄日。 */
async function exportAccessAttendanceCsv(part) {
  const msg = $('access-attendance-msg');
  const params = new URLSearchParams();
  const from = $('access-attendance-from').value;
  const to = $('access-attendance-to').value;
  if (from) params.set('from', from);
  if (to) params.set('to', to);
  params.set('part', part === 'cards' ? 'cards' : 'days');
  const resp = await apiRaw(`/api/access/attendance/csv?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.attendanceExportFailed', { reason: await failureText(resp) });
    return;
  }
  const text = await resp.text();
  const blob = new Blob([`\uFEFF${withCsvComment(text)}`], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = stampedCsvName(`access-attendance-${params.get('part')}`);
  link.click();
  URL.revokeObjectURL(url);
  const lines = text.split(/\r?\n/).filter((line) => line.length > 0).length;
  msg.textContent = t('access.attendanceExported', { count: Math.max(0, lines - 1) });
}

let accessGroups = [];
let accessGroupId = null;

function accessZoneName(id) {
  const zone = accessZones.find((z) => z.id === id);
  return zone ? zone.name : `#${id}`;
}

function renderAccessGroups() {
  $('access-groups').querySelector('tbody').innerHTML = accessGroups
    .map((g) => {
      const zones = (g.zones ?? []).map((id) => accessZoneName(id)).join(', ');
      return `<tr><td>${esc(g.id)}</td><td>${esc(g.name)}</td><td>${esc(g.windows)}</td><td>${esc(zones || '—')}</td><td><button type="button" data-access-group-edit="${esc(g.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-access-group-del="${esc(g.id)}">${tx('access.delete')}</button></td></tr>`;
    })
    .join('');
  renderAccessGroupZones();
}

function renderAccessGroupZones() {
  const group = accessGroups.find((g) => g.id === accessGroupId);
  const zones = group ? (group.zones ?? []).map((id) => ({ id, name: accessZoneName(id) })) : [];
  $('access-group-zones').querySelector('tbody').innerHTML = zones
    .map((z) => `<tr><td>${esc(z.id)}</td><td>${esc(z.name)}</td><td><button type="button" data-access-group-zone-del="${esc(z.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  const select = $('access-group-zone-select');
  if (select) {
    const taken = new Set(zones.map((z) => z.id));
    select.innerHTML = accessZones
      .filter((z) => !taken.has(z.id))
      .map((z) => `<option value="${esc(z.id)}">${esc(z.name)}</option>`)
      .join('');
  }
}

/** 刪除時段群組（§170）：仍被門引用時 API 回 409，訊息照後端顯示（請先解除綁定）。 */
async function deleteAccessGroup(id) {
  const msg = $('access-group-msg');
  const resp = await apiRaw(`/api/access/time-groups/${id}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.groupDeleteFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  if (accessGroupId === id) {
    accessGroupId = null;
  }
  await refreshAccessGroups();
  msg.textContent = t('access.groupDeleted');
}

async function refreshAccessGroups() {
  const msg = $('access-group-msg');
  const resp = await apiRaw('/api/access/time-groups').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  accessGroups = await resp.json();
  renderAccessGroups();
  renderAccessDoors();
  msg.textContent = t('access.groupsLoaded', { count: accessGroups.length });
}

function selectAccessGroup(id) {
  const group = accessGroups.find((g) => g.id === id);
  if (!group) {
    return;
  }
  accessGroupId = id;
  renderAccessGroupZones();
  $('access-group-zone-msg').textContent = group.name;
}

async function addZoneToGroup(event) {
  event.preventDefault();
  const msg = $('access-group-zone-msg');
  if (accessGroupId === null) {
    msg.textContent = t('access.groupNeedSelect');
    return;
  }
  const zoneId = Number($('access-group-zone-select').value);
  if (!zoneId) {
    msg.textContent = t('access.needZone');
    return;
  }
  const resp = await apiRaw(`/api/access/time-groups/${accessGroupId}/zones`, {
    method: 'POST',
    body: JSON.stringify({ timezoneId: zoneId }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.groupZoneFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  await refreshAccessGroups();
  msg.textContent = t('access.groupZoneAdded');
}

async function removeZoneFromGroup(zoneId) {
  const msg = $('access-group-zone-msg');
  if (accessGroupId === null) {
    msg.textContent = t('access.groupNeedSelect');
    return;
  }
  const resp = await apiRaw(`/api/access/time-groups/${accessGroupId}/zones/${zoneId}`, {
    method: 'DELETE',
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.groupZoneFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  await refreshAccessGroups();
  msg.textContent = t('access.groupZoneRemoved');
}

async function addAccessGroup(event) {
  event.preventDefault();
  const msg = $('access-group-msg');
  const name = $('access-group-name').value.trim();
  if (!name) {
    msg.textContent = t('access.needGroupName');
    return;
  }
  const resp = await apiRaw('/api/access/time-groups', { method: 'POST', body: JSON.stringify({ name }) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  $('access-group-name').value = '';
  await refreshAccessGroups();
  $('access-group-msg').textContent = t('access.groupAdded');
}

let accessDevices = [];
let accessDeviceId = null;
let accessHeartbeats = new Map();

function accessHeartbeatKey(kind, id) {
  return `${kind}:${id}`;
}

/** 心跳狀態文字（§154）：沒有紀錄＝未知，online＝在線，其餘＝離線。 */
function accessHeartbeatText(kind, id) {
  const hb = accessHeartbeats.get(accessHeartbeatKey(kind, id));
  if (!hb) return t('access.heartbeatUnknown');
  return hb.online ? t('access.heartbeatOnline') : t('access.heartbeatOffline');
}

async function refreshAccessHeartbeats() {
  const resp = await apiRaw('/api/access/heartbeats').catch(() => null);
  if (!resp || !resp.ok) return;
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  accessHeartbeats = new Map(rows.map((h) => [accessHeartbeatKey(h.kind, h.targetId), h]));
}

/**
 * 只更新心跳欄位文字（§158）：每 5 秒輪詢時不重建整張表，免得蓋掉操作員正在編輯的門設定。
 */
function updateAccessHeartbeatCells() {
  for (const cell of document.querySelectorAll('[data-access-heartbeat-kind]')) {
    const kind = cell.dataset.accessHeartbeatKind;
    const id = Number(cell.dataset.accessHeartbeatId);
    cell.textContent = accessHeartbeatText(kind, id);
  }
}

/** 門禁頁心跳輪詢間隔（§158）；用 setTimeout 鏈，不再多一個 setInterval。 */
const ACCESS_HEARTBEAT_POLL_MS = 5000;
let accessHeartbeatTimer = null;

/** 門禁頁開著時每 5 秒更新心跳欄（§158）；分頁隱藏或其他分頁時略過。 */
function scheduleAccessHeartbeatPoll() {
  if (accessHeartbeatTimer !== null) return;
  accessHeartbeatTimer = window.setTimeout(() => {
    accessHeartbeatTimer = null;
    if (!document.hidden && !$('panel-access')?.hidden) {
      fire(refreshAccessHeartbeats().then(updateAccessHeartbeatCells));
    }
    scheduleAccessHeartbeatPoll();
  }, ACCESS_HEARTBEAT_POLL_MS);
}

function accessDeviceName(id) {
  const device = accessDevices.find((d) => d.id === id);
  return device ? device.name : `#${id}`;
}

function renderAccessDevices() {
  $('access-devices').querySelector('tbody').innerHTML = accessDevices
    .map((d) => `<tr><td>${esc(d.id)}</td><td>${esc(d.name)}</td><td>${esc(d.transport === 'serial' ? `${d.serialPort ?? '—'} · ${d.interfaceMode ?? 'rs232'}` : d.host)}</td><td>${esc(d.transport === 'serial' ? d.baudRate : d.port)}</td><td data-access-heartbeat-kind="device" data-access-heartbeat-id="${esc(d.id)}">${esc(accessHeartbeatText('device', d.id))}</td><td><button type="button" data-access-device-edit="${esc(d.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-access-device-del="${esc(d.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  fillAccessDoorNewDeviceSelect();
}

function fillAccessSelect(select, values, options = {}) {
  if (!select) {
    return;
  }
  const current = select.value;
  const keepFirst = options.keepFirst ? select.options[0]?.cloneNode(true) : null;
  select.textContent = '';
  if (keepFirst) {
    select.appendChild(keepFirst);
  }
  for (const item of values) {
    const value = typeof item === 'object' ? item.value : item;
    const label = typeof item === 'object' ? item.label : (options.pad ? String(item).padStart(options.pad, '0') : String(item));
    const opt = document.createElement('option');
    opt.value = String(value);
    opt.textContent = label;
    select.appendChild(opt);
  }
  if (current !== '' && !Array.from(select.options).some((o) => o.value === current)) {
    const opt = document.createElement('option');
    opt.value = current;
    opt.textContent = current;
    select.appendChild(opt);
  }
  if (current !== '') {
    select.value = current;
  } else if (select.options.length > 0 && select.options[0].value !== '') {
    // §423：沒有目前值時明確選第一項；有 placeholder（value=""）的保留下拉預設空值。
    select.selectedIndex = 0;
  }
}

/** §423：門禁面板所有下拉若仍沒有選取（selectedIndex < 0）就選第一項。 */
function ensureAccessSelectDefaults() {
  document.querySelectorAll('#panel-access select').forEach((select) => {
    if (select.options.length > 0 && select.selectedIndex < 0) {
      select.selectedIndex = 0;
    }
  });
}

/** 下拉選單若沒有目前值就補一個選項（編輯既有資料時保留非預設值）。 */
function ensureAccessSelectValue(select, value, label) {
  if (!select) {
    return;
  }
  const text = value === null || value === undefined ? '' : String(value);
  if (text === '') {
    return;
  }
  if (!Array.from(select.options).some((o) => o.value === text)) {
    const opt = document.createElement('option');
    opt.value = text;
    opt.textContent = label ?? text;
    select.appendChild(opt);
  }
}

function rangeValues(min, max) {
  const out = [];
  for (let i = min; i <= max; i += 1) {
    out.push(i);
  }
  return out;
}

/** 門禁表單的選項清單（§289）：可枚舉的欄位一律用下拉選單，避免手打錯值。 */
function populateAccessSelects() {
  const serialPorts = rangeValues(1, 256).map((n) => ({ value: `COM${n}`, label: `COM${n}` }));
  for (const id of ['access-device-serial-port', 'access-device-edit-serial-port']) {
    fillAccessSelect($(id), serialPorts);
  }
  const stationValues = rangeValues(0, 99);
  for (const id of ['access-device-station', 'access-device-edit-station', 'access-door-new-address', 'access-command-address']) {
    fillAccessSelect($(id), stationValues, { pad: 2, keepFirst: id === 'access-command-address' });
  }
  fillAccessSelect($('access-door-edit-open-seconds'), [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 15, 20, 30, 45, 60, 90, 120, 180, 300, 600]);
  fillAccessSelect($('access-door-clock-offset'),
    [-3600, -1800, -900, -600, -300, -60, -30, 0, 30, 60, 300, 600, 900, 1800, 3600]);
  fillAccessSelect($('access-door-repeat-card'), rangeValues(0, 60));
  for (const id of ['access-command-first', 'access-command-second']) {
    fillAccessSelect($(id), rangeValues(0, 255), { keepFirst: true });
  }
  for (const [id, fallback] of [
    ['access-device-serial-port', 'COM1'],
    ['access-device-station', '0'],
    ['access-door-new-address', '0'],
  ]) {
    const select = $(id);
    if (select && !select.value) {
      select.value = fallback;
    }
  }
  ensureAccessSelectDefaults();
}

function fillAccessDatalist(id, values) {
  let list = $(id);
  if (!list) {
    list = document.createElement('datalist');
    list.id = id;
    document.body.appendChild(list);
  }
  list.textContent = '';
  for (const item of values) {
    const opt = document.createElement('option');
    if (typeof item === 'object') {
      opt.value = String(item.value);
      if (item.label) {
        opt.label = String(item.label);
      }
    } else {
      opt.value = String(item);
    }
    list.appendChild(opt);
  }
}

let accessDatalistsReady = false;

/** 門禁數字／密碼欄位的下拉建議（§290）：用 datalist，選單可挑也可自訂輸入。 */
function populateAccessDatalists() {
  if (accessDatalistsReady) {
    return;
  }
  accessDatalistsReady = true;
  const seconds = rangeValues(0, 99);
  fillAccessDatalist('reader-open-sec-code-list', seconds);
  fillAccessDatalist('reader-repeat-card-list', seconds);
  fillAccessDatalist('reader-trial-error-list', seconds);
  fillAccessDatalist('reader-anti-collision-list', rangeValues(0, 80));
  fillAccessDatalist('reader-watch-seconds-list',
    [0, 1, 2, 3, 5, 10, 15, 20, 30, 45, 60, 90, 120, 180, 300, 600, 900, 1200, 1800, 3600, 7200, 9999]);
  fillAccessDatalist('reader-card-digits-list', rangeValues(1, 16));
  fillAccessDatalist('reader-channel-list', rangeValues(0, 255));
  const timeouts = [0, 100, 200, 500, 1000, 2000, 3000, 5000, 10000, 15000, 30000, 60000];
  fillAccessDatalist('reader-upload-timeout-list', timeouts);
  fillAccessDatalist('reader-rev-timeout-list', timeouts);
  const clearHours = [0, 1, 2, 3, 4, 6, 8, 12, 24, 48, 72, 168, 720, 999];
  fillAccessDatalist('reader-auto-clear-hours-list', clearHours);
  fillAccessDatalist('advanced-auto-clear-hours-list', clearHours);
  fillAccessDatalist('door-pin-list', rangeValues(1, 9999).map((n) => ({ value: String(n).padStart(4, '0') })));
  fillAccessDatalist('alarm-tz-no-list', rangeValues(0, 15));
  fillAccessDatalist('alarm-tz-duration-list', [0, 1, 5, 10, 30, 60, 120, 300, 600, 1800, 3600, 7200, 65535]);
  fillAccessDatalist('person-door-mode-list', rangeValues(0, 99));
  fillAccessDatalist('floor-relay-id-list', rangeValues(1, 96));
  fillAccessDatalist('visitor-hours-list', [1, 2, 4, 8, 12, 24, 48, 72, 168, 720, 2160]);
  fillAccessDatalist('visitor-warn-hours-list', rangeValues(1, 24));
  fillAccessDatalist('visitor-retain-days-list', [7, 14, 30, 60, 90, 180, 365, 3650]);
  fillAccessDatalist('access-cards-batch-days-list', [1, 7, 14, 30, 60, 90, 180, 365, 730, 3650]);
  const limits = [10, 20, 50, 100, 200, 500];
  fillAccessDatalist('access-inquiry-limit-list', limits);
  fillAccessDatalist('access-events-limit-list', limits);
  fillAccessDatalist('access-anomaly-days-list', [1, 3, 7, 14, 30, 31]);
  const intervals = [1, 2, 4, 6, 8, 12, 24, 48, 72, 168];
  fillAccessDatalist('access-anomaly-auto-interval-list', intervals);
  fillAccessDatalist('access-auto-backup-interval-list', intervals);
  fillAccessDatalist('access-anomaly-auto-threshold-list', [1, 2, 3, 5, 10, 20, 50, 100]);
  fillAccessDatalist('access-auto-backup-keep-list', [1, 2, 3, 5, 10, 20, 50, 100]);
  fillAccessDatalist('access-auto-backup-keepdays-list', [0, 7, 14, 30, 60, 90, 180, 365, 3650]);
}


let settingsDatalistsReady = false;

/** 設定中心全部子分頁的可枚舉欄位下拉建議（§297）：list+datalist 保留自訂輸入。 */
function populateSettingsDatalists() {
  if (settingsDatalistsReady) {
    return;
  }
  settingsDatalistsReady = true;
  fillAccessDatalist('set-lock-threshold-list', [1, 3, 5, 10, 20, 50, 99]);
  fillAccessDatalist('set-lock-minutes-list', [1, 5, 10, 15, 30, 60, 120, 240, 480, 720, 1440]);
  fillAccessDatalist('set-retention-days-list', [1, 7, 14, 30, 60, 90, 180, 365, 730, 1825, 3650]);
  fillAccessDatalist('set-watermark-gb-list', [0, 10, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 99999]);
  fillAccessDatalist('set-alarm-retention-list', [1, 7, 30, 90, 180, 365, 730, 1825, 3650, 36500]);
  fillAccessDatalist('set-audit-retention-list', [0, 7, 30, 90, 180, 365, 730, 1825, 3650, 36500]);
  fillAccessDatalist('set-access-retention-list', [0, 7, 30, 90, 180, 365, 730, 1825, 3650, 36500]);
  fillAccessDatalist('set-access-heartbeat-missed-list', [1, 2, 3, 5, 10, 20]);
  fillAccessDatalist('set-access-card-expiry-days-list', [1, 3, 7, 14, 30, 60, 90, 180, 365]);
  fillAccessDatalist('set-access-timesync-interval-list', [1, 2, 4, 6, 8, 12, 24, 48, 72, 168]);
  fillAccessDatalist('set-access-timesync-max-offset-list', [30, 60, 120, 300, 600, 1800, 3600, 43200, 86400]);
  fillAccessDatalist('audit-category-list', ['auth', 'config', 'export', 'evidence', 'share', 'retention', 'legal_hold', 'license', 'recording', 'access', 'alarm']);
  fillAccessDatalist('audit-limit-list', [10, 20, 50, 100, 200, 500]);
  fillAccessDatalist('alert-rule-event-type-list', ['motion', 'sensor', 'tripwire', 'perimeter', 'smart_motion', 'shelter', 'offline', 'online', 'manual', 'schedule', 'system', 'access_denied', 'access_coercion', 'access_clock_drift', 'access_config_backup_failed', 'access_floor_denied', 'access_anomaly_detected']);
  fillAccessDatalist('alert-rule-frame-minutes-list', [0, 1, 5, 10, 30, 60, 360, 1440]);
  fillAccessDatalist('alert-rule-min-events-list', [1, 2, 3, 5, 10, 20, 50, 100]);
  fillAccessDatalist('notif-limit-list', [10, 20, 50, 100, 200, 500]);
  fillAccessDatalist('share-max-uses-list', [0, 1, 3, 5, 10, 20, 50, 100, 500]);
  fillAccessDatalist('pos-limit-list', [10, 50, 100, 200, 500, 1000]);
  fillAccessDatalist('detection-min-confidence-list', [0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1]);
  fillAccessDatalist('detection-limit-list', [10, 50, 100, 200, 500]);
  fillAccessDatalist('redaction-filter-limit-list', [10, 50, 100, 200, 500]);
  const times = [];
  for (let h = 0; h < 24; h++) {
    for (const m of ['00', '30']) {
      times.push(`${String(h).padStart(2, '0')}:${m}`);
    }
  }
  fillAccessDatalist('settings-time-list', times);
}

function selectAccessDevice(id) {
  const device = accessDevices.find((d) => d.id === id);
  if (!device) {
    return;
  }
  accessDeviceId = id;
  $('access-device-edit-name').value = device.name ?? '';
  $('access-device-edit-host').value = device.host ?? '';
  ensureAccessSelectValue($('access-device-edit-port'), device.port ?? 4001);
  $('access-device-edit-port').value = String(device.port ?? 4001);
  ensureAccessSelectValue($('access-device-edit-poll'), device.pollMs ?? 500);
  $('access-device-edit-poll').value = String(device.pollMs ?? 500);
  ensureAccessSelectValue($('access-device-edit-timeout'), device.timeoutMs ?? 2000);
  $('access-device-edit-timeout').value = String(device.timeoutMs ?? 2000);
  $('access-device-edit-enabled').checked = !!device.enabled;
  $('access-device-edit-transport').value = device.transport === 'serial' ? 'serial' : 'tcp';
  ensureAccessSelectValue($('access-device-edit-serial-port'), device.serialPort ?? '');
  $('access-device-edit-serial-port').value = device.serialPort ?? '';
  $('access-device-edit-baud').value = String(device.baudRate ?? 4800);
  $('access-device-edit-databits').value = String(device.dataBits ?? 8);
  $('access-device-edit-parity').value = device.parity ?? 'N';
  $('access-device-edit-stopbits').value = String(device.stopBits ?? 1);
  $('access-device-edit-interface').value = device.interfaceMode ?? 'rs232';
  ensureAccessSelectValue($('access-device-edit-station'), device.stationAddress ?? 0);
  $('access-device-edit-station').value = String(device.stationAddress ?? 0);
  $('access-device-current').textContent = `${device.name} (#${device.id})`;
  $('access-device-edit-msg').textContent = device.name;
}

async function saveAccessDevice(event) {
  event.preventDefault();
  const msg = $('access-device-edit-msg');
  if (accessDeviceId === null) {
    msg.textContent = t('access.deviceNeedSelect');
    return;
  }
  const name = $('access-device-edit-name').value.trim();
  const host = $('access-device-edit-host').value.trim();
  const transport = $('access-device-edit-transport').value === 'serial' ? 'serial' : 'tcp';
  const serialPort = $('access-device-edit-serial-port').value.trim();
  if (!name || (transport === 'tcp' && !host) || (transport === 'serial' && !serialPort)) {
    msg.textContent = t('access.deviceNeedName');
    return;
  }
  const body = {
    name,
    host,
    port: Number($('access-device-edit-port').value) || 4001,
    pollMs: Number($('access-device-edit-poll').value) || 500,
    timeoutMs: Number($('access-device-edit-timeout').value) || 2000,
    enabled: $('access-device-edit-enabled').checked,
    transport,
    serialPort,
    baudRate: Number($('access-device-edit-baud').value) || 4800,
    dataBits: Number($('access-device-edit-databits').value) || 8,
    parity: $('access-device-edit-parity').value || 'N',
    stopBits: Number($('access-device-edit-stopbits').value) || 1,
    interfaceMode: $('access-device-edit-interface').value || 'rs232',
    stationAddress: Number($('access-device-edit-station').value) || 0,
  };
  const resp = await apiRaw(`/api/access/devices/${accessDeviceId}`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.deviceFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  await refreshAccessDevices();
  msg.textContent = t('access.deviceSaved');
}

async function refreshAccessDevices() {
  const msg = $('access-device-msg');
  const resp = await apiRaw('/api/access/devices').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  accessDevices = await resp.json();
  await refreshAccessHeartbeats();
  renderAccessDevices();
  renderAccessDoors();
  fillAccessCommandDeviceSelect();
  fillAccessInquiryDeviceSelect();
  msg.textContent = t('access.devicesLoaded', { count: accessDevices.length });
}

async function addAccessDevice(event) {
  event.preventDefault();
  const msg = $('access-device-msg');
  const name = $('access-device-name').value.trim();
  const host = $('access-device-host').value.trim();
  const transport = $('access-device-transport').value === 'serial' ? 'serial' : 'tcp';
  const serialPort = $('access-device-serial-port').value.trim();
  if (!name || (transport === 'tcp' && !host) || (transport === 'serial' && !serialPort)) {
    msg.textContent = t('access.deviceNeedName');
    return;
  }
  const port = Number($('access-device-port').value);
  const body = {
    name,
    host,
    port: port > 0 ? port : 4001,
    transport,
    serialPort,
    baudRate: Number($('access-device-baud').value) || 4800,
    interfaceMode: $('access-device-interface').value || 'rs232',
    stationAddress: Number($('access-device-station').value) || 0,
  };
  const resp = await apiRaw('/api/access/devices', {
    method: 'POST',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.deviceFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  $('access-device-name').value = '';
  $('access-device-host').value = '';
  $('access-device-serial-port').value = 'COM1';
  await refreshAccessDevices();
  msg.textContent = t('access.deviceAdded');
}

async function deleteAccessDevice(id) {
  const msg = $('access-device-msg');
  const resp = await apiRaw(`/api/access/devices/${id}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.deviceFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  await refreshAccessDevices();
  msg.textContent = t('access.deviceDeleted');
}

async function addAccessDoor(event) {
  event.preventDefault();
  const msg = $('access-door-new-msg');
  const deviceId = Number($('access-door-new-device').value);
  const address = Number($('access-door-new-address').value);
  const name = $('access-door-new-name').value.trim();
  if (!deviceId) {
    msg.textContent = t('access.doorNeedDevice');
    return;
  }
  if (!Number.isInteger(address) || address < 0 || address > 99) {
    msg.textContent = t('access.doorNeedAddress');
    return;
  }
  if (!name) {
    msg.textContent = t('access.doorNeedName');
    return;
  }
  const defaultDirection = $('access-door-new-direction').value;
  const resp = await apiRaw('/api/access/doors', {
    method: 'POST',
    body: JSON.stringify({ deviceId, address, name, defaultDirection }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.doorCreateFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  $('access-door-new-name').value = '';
  await refreshAccessDoors();
  msg.textContent = t('access.doorAdded');
}

/**
 * 遠端開門（§148）：POST /api/access/doors/{id}/open，成功時顯示「將於 N 秒後復歸」。
 */
async function openAccessDoor(id) {
  const msg = $('access-door-msg');
  // 開門原因（§181）：有填才帶 JSON body 寫進稽核；沒填維持不帶 body 的 POST。
  const reason = ($('access-door-open-reason')?.value ?? '').trim();
  const resp = reason
    ? await apiRaw(`/api/access/doors/${id}/open`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ reason }),
      }).catch(() => null)
    : await apiRaw(`/api/access/doors/${id}/open`, { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  const body = await resp.json().catch(() => null);
  if (!resp.ok || !body?.opened) {
    msg.textContent = t('access.doorOpenFailed', { reason: errorLine(body, resp.status, body?.outcome ?? String(resp.status)) });
    return;
  }
  msg.textContent = t('access.doorOpenedReverts', { seconds: body.openSeconds ?? 0 });
}

/** 對時（§161）：以主機 UTC 為基準記錄這道門的對時時刻（沿用目前時鐘偏移）。 */
async function syncAccessDoor(id) {
  const msg = $('access-door-msg');
  const resp = await apiRaw(`/api/access/doors/${id}/time-sync`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: '{}',
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.timeSyncFailed', { reason: await failureText(resp) });
    return;
  }
  const body = await resp.json().catch(() => null);
  msg.textContent = t('access.timeSynced', {
    device: body?.deviceUtc ?? '',
    offset: body?.offsetSeconds ?? 0,
  });
}

/** 全部對時（§161）：把所有門的對時時刻記為主機現在時間（各自偏移保留）。 */
async function syncAllAccessDoors() {
  const msg = $('access-door-msg');
  const resp = await apiRaw('/api/access/time-sync', { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.timeSyncFailed', { reason: await failureText(resp) });
    return;
  }
  const body = await resp.json().catch(() => null);
  msg.textContent = t('access.timeSyncAllDone', { count: body?.doors ?? 0 });
}

async function deleteAccessDoor(id) {
  const msg = $('access-door-msg');
  const resp = await apiRaw(`/api/access/doors/${id}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.doorDeleteFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  await refreshAccessDoors();
  msg.textContent = t('access.doorDeleted');
}

let accessDoors = [];
let accessDoorId = null;

/** 讀卡機參數（§238）：只存與顯示、不下發。欄位清單集中一份，載入與儲存都照它跑。 */
const READER_PARAM_NUMBERS = [
  ['reader-open-sec-code', 'openSecCode'],
  ['reader-repeat-card', 'repeatCardTime'],
  ['reader-trial-error', 'trialError'],
  ['reader-anti-collision', 'antiCollision'],
  ['reader-watch-seconds', 'watchSeconds'],
  ['reader-card-digits', 'cardDigits'],
  ['reader-channel', 'channel'],
  ['reader-upload-timeout', 'uploadTimeoutMs'],
  ['reader-rev-timeout', 'revTimeoutMs'],
  ['reader-auto-clear-hours', 'autoClearHours'],
];

const READER_PARAM_TEXTS = [
  ['reader-card-format', 'cardFormat'],
  ['reader-card-switch-tz', 'cardSwitchTimezone'],
  ['reader-ip-phone', 'ipPhone'],
  ['reader-ip-address', 'ipAddress'],
];

const READER_PARAM_CHECKS = [
  ['reader-watch', 'watch'],
  ['reader-safety', 'safety'],
  ['reader-support24g', 'support24G'],
  ['reader-person-mode', 'personMode'],
  ['reader-duress-person', 'duressPerson'],
  ['reader-duress-door', 'duressDoor'],
  ['reader-no-auto-clear', 'noAutoClear8700'],
  ['reader-error-save', 'errorSave'],
  ['reader-auto-time-signal', 'autoTimeSignal'],
  ['reader-save-push-button', 'savePushButton'],
  ['reader-show-name', 'showName'],
  ['reader-multi-controller', 'multiController'],
  ['reader-keypad-lock', 'keypadLock'],
  ['reader-custom-message', 'customMessage'],
  ['reader-anti-passback-clear', 'antiPassbackClear'],
  ['reader-lcd-show-emp-id', 'lcdShowEmpId'],
  ['reader-advanced-time-signal', 'advancedTimeSignal'],
];

const READER_PARAM_SELECTS = [
  ['reader-op-card', 'opCard'],
  ['reader-polling', 'polling'],
  ['reader-connect-mode', 'connectMode'],
  ['reader-reader-type', 'readerType'],
];

function readerOpenSecText(p) {
  if (p.openSecCode === 0) return t('readerParams.openSecOff');
  if (p.openSecCode >= 99) return t('readerParams.openSecContinuous');
  return t('readerParams.openSecText', { seconds: p.openSeconds ?? p.openSecCode / 2 });
}

async function loadReaderParams() {
  const msg = $('reader-params-msg');
  if (accessDoorId === null) {
    msg.textContent = t('readerParams.needDoor');
    return;
  }
  const resp = await apiRaw(`/api/access/doors/${encodeURIComponent(accessDoorId)}/params`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('readerParams.failed', { reason: await failureText(resp) });
    return;
  }
  const p = await resp.json().catch(() => null);
  if (!p) return;
  for (const [id, field] of READER_PARAM_NUMBERS) $(id).value = String(p[field] ?? 0);
  for (const [id, field] of READER_PARAM_TEXTS) $(id).value = p[field] ?? '';
  for (const [id, field] of READER_PARAM_CHECKS) $(id).checked = Number(p[field] ?? 0) !== 0;
  for (const [id, field] of READER_PARAM_SELECTS) {
    const value = p[field] === null || p[field] === undefined ? '' : String(p[field]);
    $(id).value = value;
  }
  msg.textContent = readerOpenSecText(p);
}

/** 門密碼（§240）：DoorKey 的 Pincode1..8，只存與顯示、不下發。欄位清單集中一份。 */
const DOOR_PIN_FIELDS = [
  ['door-pin-1', 'pin1'],
  ['door-pin-2', 'pin2'],
  ['door-pin-3', 'pin3'],
  ['door-pin-4', 'pin4'],
  ['door-pin-5', 'pin5'],
  ['door-pin-6', 'pin6'],
  ['door-pin-7', 'pin7'],
  ['door-pin-8', 'pin8'],
];

async function loadDoorPins() {
  const msg = $('door-pins-msg');
  if (accessDoorId === null) {
    msg.textContent = t('doorPins.needDoor');
    return;
  }
  const resp = await apiRaw(`/api/access/doors/${encodeURIComponent(accessDoorId)}/pins`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('doorPins.failed', { reason: await failureText(resp) });
    return;
  }
  const p = await resp.json().catch(() => null);
  if (!p) return;
  for (const [id, field] of DOOR_PIN_FIELDS) $(id).value = p[field] ?? '';
  msg.textContent = t('doorPins.count', { count: Number(p.count ?? 0) });
}

async function saveDoorPins(event) {
  event.preventDefault();
  const msg = $('door-pins-msg');
  if (accessDoorId === null) {
    msg.textContent = t('doorPins.needDoor');
    return;
  }
  const body = {};
  for (const [id, field] of DOOR_PIN_FIELDS) body[field] = $(id).value.trim();
  const resp = await apiRaw(`/api/access/doors/${encodeURIComponent(accessDoorId)}/pins`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('doorPins.failed', { reason: await failureText(resp) });
    return;
  }
  const saved = await resp.json().catch(() => null);
  if (saved) {
    for (const [id, field] of DOOR_PIN_FIELDS) $(id).value = saved[field] ?? '';
    msg.textContent = t('doorPins.saved', { count: Number(saved.count ?? 0) });
  } else {
    msg.textContent = t('doorPins.saved', { count: 0 });
  }
}

async function clearDoorPins() {
  const msg = $('door-pins-msg');
  if (accessDoorId === null) {
    msg.textContent = t('doorPins.needDoor');
    return;
  }
  const resp = await apiRaw(`/api/access/doors/${encodeURIComponent(accessDoorId)}/pins`, {
    method: 'DELETE',
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('doorPins.failed', { reason: await failureText(resp) });
    return;
  }
  for (const [id] of DOOR_PIN_FIELDS) $(id).value = '';
  msg.textContent = t('doorPins.cleared');
}

/** §452：門禁 IO 角色（五種）與欄位 id 對應。 */
const DOOR_IO_ROLES = [
  ['door-io-sensor', 'door_sensor'],
  ['door-io-exit', 'exit_button'],
  ['door-io-lock', 'lock_relay'],
  ['door-io-alarm', 'alarm_relay'],
  ['door-io-beep', 'reader_beep'],
];

let accessIoChannels = [];
let accessDoorTriggers = [];
let accessTriggerId = null;
let accessMaps = [];
let accessMapId = null;
let accessMapLinks = [];
let accessMapZones = [];
let accessMapZoneId = null;
let accessMapTimelineTimer = null;
const ACCESS_MAP_TIMELINE_INTERVAL_MS = 15000;

/** §452：把 /api/io/channels 的清單填進五個角色下拉與觸發器通道下拉（第一項 0＝無）。 */
async function loadAccessIoChannels() {
  const resp = await apiRaw('/api/io/channels').catch(() => null);
  if (!resp || !resp.ok) return;
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  accessIoChannels = rows;
  const options = [{ value: '0', label: t('access.ioNone') }];
  for (const c of rows) {
    options.push({ value: String(c.id), label: `${c.direction} ${c.name} (#${c.id})` });
  }
  for (const [id] of DOOR_IO_ROLES) fillAccessSelect($(id), options);
  fillAccessSelect($('door-trigger-channel'), options);
}

/** §452：讀取目前門的 IO 角色（GET io-links）並帶入表單。 */
async function loadDoorIoLinks() {
  const msg = $('door-io-msg');
  if (accessDoorId === null) {
    msg.textContent = t('access.ioNeedDoor');
    return;
  }
  const resp = await apiRaw(`/api/access/doors/${encodeURIComponent(accessDoorId)}/io-links`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.ioFailed', { reason: await failureText(resp) });
    return;
  }
  const data = await resp.json().catch(() => null);
  if (!data) return;
  const links = Array.isArray(data.links) ? data.links : [];
  const byRole = new Map(links.map((l) => [l.role, l]));
  for (const [id, role] of DOOR_IO_ROLES) {
    const link = byRole.get(role);
    const value = link && link.ioChannelId !== null && link.ioChannelId !== undefined ? String(link.ioChannelId) : '0';
    ensureAccessSelectValue($(id), value);
    $(id).value = value;
  }
  const sensor = byRole.get('door_sensor');
  const exit = byRole.get('exit_button');
  const lock = byRole.get('lock_relay');
  $('door-io-active-low').checked = Boolean((sensor && sensor.activeLow) || (exit && exit.activeLow));
  $('door-io-pulse').value = String(lock?.pulseSeconds ?? 0);
  msg.textContent = t('access.ioLoaded', { count: links.length });
}

/** §452：收集五個角色下拉，寫成 PUT io-links 的 links 陣列（未選通道＝不送＝清除）。 */
function doorIoLinksPayload() {
  const activeLow = $('door-io-active-low').checked;
  const pulseSeconds = Math.max(0, Number($('door-io-pulse').value || 0) || 0);
  const links = [];
  for (const [id, role] of DOOR_IO_ROLES) {
    const channelId = Number($(id).value || 0);
    if (channelId > 0) {
      links.push({ role, ioChannelId: channelId, activeLow, pulseSeconds });
    }
  }
  return { links };
}

async function saveDoorIoLinks(event) {
  event.preventDefault();
  const msg = $('door-io-msg');
  if (accessDoorId === null) {
    msg.textContent = t('access.ioNeedDoor');
    return;
  }
  const resp = await apiRaw(`/api/access/doors/${encodeURIComponent(accessDoorId)}/io-links`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(doorIoLinksPayload()),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.ioFailed', { reason: await failureText(resp) });
    return;
  }
  const saved = await resp.json().catch(() => null);
  msg.textContent = t('access.ioSaved', { count: Array.isArray(saved?.links) ? saved.links.length : 0 });
}

async function clearDoorIoLinks() {
  const msg = $('door-io-msg');
  if (accessDoorId === null) {
    msg.textContent = t('access.ioNeedDoor');
    return;
  }
  const resp = await apiRaw(`/api/access/doors/${encodeURIComponent(accessDoorId)}/io-links`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ links: [] }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.ioFailed', { reason: await failureText(resp) });
    return;
  }
  for (const [id] of DOOR_IO_ROLES) $(id).value = '0';
  $('door-io-active-low').checked = false;
  $('door-io-pulse').value = '0';
  msg.textContent = t('access.ioCleared');
}

/** §452：讀取目前門的觸發器清單（GET /api/access/io-triggers?doorId=）。 */
async function loadDoorTriggers() {
  const msg = $('door-trigger-msg');
  if (accessDoorId === null) {
    msg.textContent = t('access.triggerNeedDoor');
    return;
  }
  const resp = await apiRaw(`/api/access/io-triggers?doorId=${encodeURIComponent(accessDoorId)}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.triggerFailed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  accessDoorTriggers = Array.isArray(rows) ? rows : [];
  renderDoorTriggers();
  msg.textContent = t('access.triggerLoaded', { count: accessDoorTriggers.length });
}

function renderDoorTriggers() {
  const tbody = $('access-door-triggers')?.querySelector('tbody');
  if (!tbody) return;
  tbody.innerHTML = accessDoorTriggers.map((tr) => `<tr><td>${esc(tr.id)}</td><td>${esc(tr.name)}</td><td>${esc(tr.eventType)}</td><td>${esc(tr.action)}</td><td>${esc(tr.ioChannelId ?? '')}</td><td>${esc(tr.pulseSeconds)}</td><td>${esc(tr.delayMs)}</td><td>${esc(tr.cooldownSec)}</td><td>${esc(tr.enabled ? t('common.enabled') : t('common.disabled'))}</td><td><button type="button" data-door-trigger-edit="${esc(tr.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-door-trigger-del="${esc(tr.id)}">${tx('access.delete')}</button></td></tr>`).join('');
}

function fillDoorTriggerForm(id) {
  const tr = accessDoorTriggers.find((x) => x.id === id);
  if (!tr) return;
  accessTriggerId = tr.id;
  $('door-trigger-name').value = tr.name ?? '';
  ensureAccessSelectValue($('door-trigger-event'), tr.eventType);
  $('door-trigger-event').value = tr.eventType ?? '';
  ensureAccessSelectValue($('door-trigger-action'), tr.action);
  $('door-trigger-action').value = tr.action ?? '';
  ensureAccessSelectValue($('door-trigger-channel'), tr.ioChannelId === null || tr.ioChannelId === undefined ? '0' : String(tr.ioChannelId));
  $('door-trigger-channel').value = tr.ioChannelId === null || tr.ioChannelId === undefined ? '0' : String(tr.ioChannelId);
  $('door-trigger-pulse').value = String(tr.pulseSeconds ?? 0);
  $('door-trigger-delay').value = String(tr.delayMs ?? 0);
  $('door-trigger-cooldown').value = String(tr.cooldownSec ?? 0);
  $('door-trigger-enabled').checked = Boolean(tr.enabled);
}

/** §452：觸發器表單 → POST/PUT 的請求內容。 */
function doorTriggerPayload() {
  const channelId = Number($('door-trigger-channel').value || 0);
  return {
    name: ($('door-trigger-name').value || '').trim(),
    doorId: accessDoorId,
    eventType: $('door-trigger-event').value,
    action: $('door-trigger-action').value,
    ioChannelId: channelId > 0 ? channelId : null,
    pulseSeconds: Math.max(0, Number($('door-trigger-pulse').value || 0) || 0),
    delayMs: Math.max(0, Number($('door-trigger-delay').value || 0) || 0),
    cooldownSec: Math.max(0, Number($('door-trigger-cooldown').value || 0) || 0),
    enabled: $('door-trigger-enabled').checked,
  };
}

async function addDoorTrigger(event) {
  event.preventDefault();
  const msg = $('door-trigger-msg');
  if (accessDoorId === null) {
    msg.textContent = t('access.triggerNeedDoor');
    return;
  }
  const resp = await apiRaw('/api/access/io-triggers', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(doorTriggerPayload()),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.triggerFailed', { reason: await failureText(resp) });
    return;
  }
  const saved = await resp.json().catch(() => null);
  await loadDoorTriggers();
  msg.textContent = t('access.triggerSaved', { id: saved?.id ?? '?' });
}

async function updateDoorTrigger() {
  const msg = $('door-trigger-msg');
  if (accessTriggerId === null) {
    msg.textContent = t('access.triggerPick');
    return;
  }
  const resp = await apiRaw(`/api/access/io-triggers/${encodeURIComponent(accessTriggerId)}`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(doorTriggerPayload()),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.triggerFailed', { reason: await failureText(resp) });
    return;
  }
  await loadDoorTriggers();
  msg.textContent = t('access.triggerSaved', { id: accessTriggerId });
}

async function deleteDoorTrigger(id) {
  const msg = $('door-trigger-msg');
  const target = id ?? accessTriggerId;
  if (target === null || target === undefined) {
    msg.textContent = t('access.triggerPick');
    return;
  }
  const resp = await apiRaw(`/api/access/io-triggers/${encodeURIComponent(target)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.triggerFailed', { reason: await failureText(resp) });
    return;
  }
  if (accessTriggerId === target) accessTriggerId = null;
  await loadDoorTriggers();
  msg.textContent = t('access.triggerDeleted', { id: target });
}

/** §452：乾跑匹配（POST /api/access/io-triggers/{id}/test），不真的寫 DO。 */
async function testDoorTrigger() {
  const msg = $('door-trigger-msg');
  if (accessTriggerId === null) {
    msg.textContent = t('access.triggerPick');
    return;
  }
  const resp = await apiRaw(`/api/access/io-triggers/${encodeURIComponent(accessTriggerId)}/test`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ doorId: accessDoorId }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.triggerFailed', { reason: await failureText(resp) });
    return;
  }
  const result = await resp.json().catch(() => null);
  const outcome = result?.matched ? t('access.triggerMatched') : t('access.triggerNotMatched');
  msg.textContent = t('access.triggerTestResult', {
    id: accessTriggerId,
    outcome,
    skip: result?.skip ?? '',
  });
}

/** §452：地圖清單（GET /api/maps）→ 地圖下拉，選定後載入關聯線／分區／時間軸。 */
async function loadAccessMaps() {
  const msg = $('access-map-msg');
  const resp = await apiRaw('/api/maps').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.mapFailed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  accessMaps = Array.isArray(rows) ? rows : [];
  const select = $('access-map-select');
  if (select) {
    fillAccessSelect(select, accessMaps.map((m) => ({ value: String(m.id), label: `${m.name} (#${m.id})` })));
    if (accessMaps.length > 0) {
      if (!accessMaps.some((m) => m.id === accessMapId)) accessMapId = accessMaps[0].id;
      select.value = String(accessMapId);
    } else {
      accessMapId = null;
    }
  }
  msg.textContent = t('access.mapLoaded', { count: accessMaps.length });
  await loadAccessMapData();
}

async function loadAccessMapData() {
  if (accessMapId === null) {
    $('access-map-link-msg').textContent = t('access.mapNeedMap');
    $('access-map-zone-msg').textContent = t('access.mapNeedMap');
    $('access-map-timeline-msg').textContent = t('access.mapNeedMap');
    return;
  }
  await Promise.all([loadAccessMapLinks(), loadAccessMapZones(), loadAccessMapTimeline()]);
}

async function loadAccessMapLinks() {
  const msg = $('access-map-link-msg');
  const resp = await apiRaw(`/api/maps/${encodeURIComponent(accessMapId)}/links`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.mapLinkFailed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  accessMapLinks = Array.isArray(rows) ? rows : [];
  const tbody = $('access-map-links')?.querySelector('tbody');
  if (tbody) {
    tbody.innerHTML = accessMapLinks.map((l) => `<tr><td>${esc(l.id)}</td><td>${esc(l.sourceKind)}</td><td>${esc(l.sourceId)}</td><td>${esc(l.targetKind)}</td><td>${esc(l.targetId)}</td><td>${esc(l.linkType)}</td><td>${esc(l.label)}</td><td><button type="button" data-map-link-del="${esc(l.id)}">${tx('access.delete')}</button></td></tr>`).join('');
  }
  msg.textContent = t('access.mapLinkLoaded', { count: accessMapLinks.length });
}

async function addMapLink(event) {
  event.preventDefault();
  const msg = $('access-map-link-msg');
  if (accessMapId === null) {
    msg.textContent = t('access.mapNeedMap');
    return;
  }
  const body = {
    sourceKind: $('map-link-source-kind').value,
    sourceId: Number($('map-link-source-id').value || 0),
    targetKind: $('map-link-target-kind').value,
    targetId: Number($('map-link-target-id').value || 0),
    linkType: $('map-link-type').value,
    label: ($('map-link-label').value || '').trim(),
  };
  const resp = await apiRaw(`/api/maps/${encodeURIComponent(accessMapId)}/links`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.mapLinkFailed', { reason: await failureText(resp) });
    return;
  }
  const saved = await resp.json().catch(() => null);
  await loadAccessMapLinks();
  msg.textContent = t('access.mapLinkSaved', { id: saved?.id ?? '?' });
}

async function deleteMapLink(id) {
  const msg = $('access-map-link-msg');
  if (accessMapId === null) {
    msg.textContent = t('access.mapNeedMap');
    return;
  }
  const resp = await apiRaw(`/api/maps/${encodeURIComponent(accessMapId)}/links/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.mapLinkFailed', { reason: await failureText(resp) });
    return;
  }
  await loadAccessMapLinks();
  msg.textContent = t('access.mapLinkDeleted', { id });
}

async function loadAccessMapZones() {
  const msg = $('access-map-zone-msg');
  const resp = await apiRaw(`/api/maps/${encodeURIComponent(accessMapId)}/zones`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.mapZoneFailed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  accessMapZones = Array.isArray(rows) ? rows : [];
  const tbody = $('access-map-zones')?.querySelector('tbody');
  if (tbody) {
    tbody.innerHTML = accessMapZones.map((z) => `<tr><td>${esc(z.id)}</td><td>${esc(z.name)}</td><td>${esc(z.kind)}</td><td>${esc(z.color)}</td><td>${esc(z.polygonJson)}</td><td><button type="button" data-map-zone-edit="${esc(z.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-map-zone-del="${esc(z.id)}">${tx('access.delete')}</button></td></tr>`).join('');
  }
  msg.textContent = t('access.mapZoneLoaded', { count: accessMapZones.length });
}

function fillMapZoneForm(id) {
  const zone = accessMapZones.find((z) => z.id === id);
  if (!zone) return;
  accessMapZoneId = zone.id;
  $('map-zone-name').value = zone.name ?? '';
  ensureAccessSelectValue($('map-zone-kind'), zone.kind);
  $('map-zone-kind').value = zone.kind ?? 'area';
  $('map-zone-color').value = zone.color ?? '';
  $('map-zone-opacity').value = String(zone.opacity ?? 0);
  $('map-zone-polygon').value = zone.polygonJson ?? '';
  $('map-zone-door-ids').value = zone.doorIdsJson ?? '';
  $('map-zone-io-port-ids').value = zone.ioPortIdsJson ?? '';
  $('access-map-zone-msg').textContent = t('access.mapZoneEdit');
}

function mapZonePayload() {
  return {
    name: ($('map-zone-name').value || '').trim(),
    kind: $('map-zone-kind').value,
    color: ($('map-zone-color').value || '').trim(),
    opacity: Number($('map-zone-opacity').value || 0) || 0,
    polygonJson: ($('map-zone-polygon').value || '').trim(),
    doorIdsJson: ($('map-zone-door-ids').value || '').trim(),
    ioPortIdsJson: ($('map-zone-io-port-ids').value || '').trim(),
  };
}

async function addMapZone(event) {
  event.preventDefault();
  const msg = $('access-map-zone-msg');
  if (accessMapId === null) {
    msg.textContent = t('access.mapNeedMap');
    return;
  }
  const resp = await apiRaw(`/api/maps/${encodeURIComponent(accessMapId)}/zones`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(mapZonePayload()),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.mapZoneFailed', { reason: await failureText(resp) });
    return;
  }
  const saved = await resp.json().catch(() => null);
  await loadAccessMapZones();
  msg.textContent = t('access.mapZoneSaved', { id: saved?.id ?? '?' });
}

async function updateMapZone() {
  const msg = $('access-map-zone-msg');
  if (accessMapId === null) {
    msg.textContent = t('access.mapNeedMap');
    return;
  }
  if (accessMapZoneId === null) {
    msg.textContent = t('access.mapZoneNeedPick');
    return;
  }
  const resp = await apiRaw(`/api/maps/${encodeURIComponent(accessMapId)}/zones/${encodeURIComponent(accessMapZoneId)}`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(mapZonePayload()),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.mapZoneFailed', { reason: await failureText(resp) });
    return;
  }
  await loadAccessMapZones();
  msg.textContent = t('access.mapZoneSaved', { id: accessMapZoneId });
}

async function deleteMapZone(id) {
  const msg = $('access-map-zone-msg');
  if (accessMapId === null) {
    msg.textContent = t('access.mapNeedMap');
    return;
  }
  const target = id ?? accessMapZoneId;
  if (target === null || target === undefined) {
    msg.textContent = t('access.mapZoneNeedPick');
    return;
  }
  const resp = await apiRaw(`/api/maps/${encodeURIComponent(accessMapId)}/zones/${encodeURIComponent(target)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.mapZoneFailed', { reason: await failureText(resp) });
    return;
  }
  if (accessMapZoneId === target) accessMapZoneId = null;
  await loadAccessMapZones();
  msg.textContent = t('access.mapZoneDeleted', { id: target });
}

async function loadAccessMapTimeline() {
  const msg = $('access-map-timeline-msg');
  if (accessMapId === null) {
    msg.textContent = t('access.mapNeedMap');
    return;
  }
  const limit = Math.min(200, Math.max(1, Number($('map-timeline-limit')?.value || 50) || 50));
  const resp = await apiRaw(`/api/maps/${encodeURIComponent(accessMapId)}/timeline?limit=${limit}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.mapTimelineFailed', { reason: await failureText(resp) });
    return;
  }
  const data = await resp.json().catch(() => null);
  const items = Array.isArray(data?.items) ? data.items : [];
  const tbody = $('access-map-timeline')?.querySelector('tbody');
  if (tbody) {
    tbody.innerHTML = items.map((it) => {
      const kind = it.kind === 'alarm' ? t('access.mapTimelineKindAlarm') : t('access.mapTimelineKindDoor');
      return `<tr><td>${esc(formatTimestamp(it.atUtc))}</td><td>${esc(kind)}</td><td>${esc(it.name)}</td><td>${esc(it.status)}</td><td>${esc(it.detail)}</td></tr>`;
    }).join('');
  }
  msg.textContent = t('access.mapTimelineLoaded', { count: items.length });
}

function scheduleAccessMapTimelinePolling() {
  stopAccessMapTimelinePolling();
  accessMapTimelineTimer = setTimeout(() => {
    accessMapTimelineTimer = null;
    if (currentAccessPageId !== 'map') return;
    fire(loadAccessMapTimeline());
    scheduleAccessMapTimelinePolling();
  }, ACCESS_MAP_TIMELINE_INTERVAL_MS);
}

function startAccessMapTimelinePolling() {
  scheduleAccessMapTimelinePolling();
}

function stopAccessMapTimelinePolling() {
  if (accessMapTimelineTimer !== null) {
    clearTimeout(accessMapTimelineTimer);
    accessMapTimelineTimer = null;
  }
}

async function loadAdvancedSettings() {
  const msg = $('advanced-msg');
  if (accessDoorId === null) {
    msg.textContent = t('advanced.needDoor');
    return;
  }
  const resp = await apiRaw(`/api/access/doors/${encodeURIComponent(accessDoorId)}/params`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('advanced.failed', { reason: await failureText(resp) });
    return;
  }
  const p = await resp.json().catch(() => null);
  if (!p) return;
  $('advanced-keypad-lock').value = Number(p.keypadLock ?? 0) !== 0 ? '1' : '0';
  $('advanced-custom-message').value = Number(p.customMessage ?? 0) !== 0 ? '1' : '0';
  $('advanced-anti-passback-clear').checked = Number(p.antiPassbackClear ?? 0) !== 0;
  $('advanced-auto-clear-hours').value = String(p.autoClearHours ?? 0);
  $('advanced-lcd-show-emp-id').checked = Number(p.lcdShowEmpId ?? 0) !== 0;
  $('advanced-time-signal').checked = Number(p.advancedTimeSignal ?? 0) !== 0;
  msg.textContent = t('advanced.loaded');
}

async function saveAdvancedSettings(event) {
  event.preventDefault();
  const msg = $('advanced-msg');
  if (accessDoorId === null) {
    msg.textContent = t('advanced.needDoor');
    return;
  }
  const body = {
    keypadLock: $('advanced-keypad-lock').value === '1' ? 1 : 0,
    customMessage: $('advanced-custom-message').value === '1' ? 1 : 0,
    antiPassbackClear: $('advanced-anti-passback-clear').checked ? 1 : 0,
    autoClearHours: Number($('advanced-auto-clear-hours').value) || 0,
    lcdShowEmpId: $('advanced-lcd-show-emp-id').checked ? 1 : 0,
    advancedTimeSignal: $('advanced-time-signal').checked ? 1 : 0,
  };
  const resp = await apiRaw(`/api/access/doors/${encodeURIComponent(accessDoorId)}/params`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('advanced.failed', { reason: await failureText(resp) });
    return;
  }
  msg.textContent = t('advanced.saved');
  await loadAdvancedSettings();
}

async function saveReaderParams(event) {
  event.preventDefault();
  const msg = $('reader-params-msg');
  if (accessDoorId === null) {
    msg.textContent = t('readerParams.needDoor');
    return;
  }
  const body = {};
  for (const [id, field] of READER_PARAM_NUMBERS) body[field] = Number($(id).value || 0);
  for (const [id, field] of READER_PARAM_TEXTS) body[field] = $(id).value;
  for (const [id, field] of READER_PARAM_CHECKS) body[field] = $(id).checked ? 1 : 0;
  for (const [id, field] of READER_PARAM_SELECTS) body[field] = $(id).value;
  const resp = await apiRaw(`/api/access/doors/${encodeURIComponent(accessDoorId)}/params`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('readerParams.failed', { reason: await failureText(resp) });
    return;
  }
  const saved = await resp.json().catch(() => null);
  if (saved) {
    for (const [id, field] of READER_PARAM_NUMBERS) $(id).value = String(saved[field] ?? 0);
    for (const [id, field] of READER_PARAM_CHECKS) $(id).checked = Number(saved[field] ?? 0) !== 0;
    msg.textContent = t('readerParams.savedDetail', { detail: readerOpenSecText(saved) });
  } else {
    msg.textContent = t('readerParams.saved');
  }
}


function accessGroupName(id) {
  const group = accessGroups.find((g) => g.id === id);
  return group ? group.name : `#${id}`;
}

function accessCompareFlags(door) {
  const flags = [];
  if (door.compareCard) {
    flags.push(t('access.compareCard'));
  }
  if (door.compareTimezone) {
    flags.push(t('access.compareTimezone'));
  }
  if (door.compareValidity) {
    flags.push(t('access.compareValidity'));
  }
  if (door.antiPassbackMode && door.antiPassbackMode !== 'off') {
    const mode = door.antiPassbackMode === 'multi' ? t('access.antiPassbackMulti') : t('access.antiPassbackSingle');
    flags.push(`${t('access.antiPassback')}(${mode})`);
  }
  if (door.repeatCardSeconds > 0) {
    flags.push(`${t('access.repeatCard')} ${door.repeatCardSeconds}s`);
  }
  return flags.join(', ');
}

function fillAccessDoorSelects() {
  const door = accessDoors.find((d) => d.id === accessDoorId);
  for (const [id, current] of [['access-door-timegroup', door?.timeGroupId], ['access-door-freegroup', door?.freeAccessGroupId]]) {
    const select = $(id);
    if (!select) {
      continue;
    }
    select.innerHTML = `<option value="">${esc(t('access.doorNone'))}</option>` + accessGroups
      .map((g) => `<option value="${esc(g.id)}">${esc(g.name)}</option>`)
      .join('');
    select.value = current == null ? '' : String(current);
  }

  // 自動開門排程（§166）：進入時段時自動送一次開門命令；空值＝不自動開門（送出時轉 0）。
  const autoOpen = $('access-door-auto-open');
  if (autoOpen) {
    autoOpen.innerHTML = `<option value="">${esc(t('access.autoOpenNone'))}</option>` + accessGroups
      .map((g) => `<option value="${esc(g.id)}">${esc(g.name)}</option>`)
      .join('');
    autoOpen.value = door?.autoOpenGroupId == null ? '' : String(door.autoOpenGroupId);
  }

  // 一進一出／重複讀卡（§174）。
  const antiPassback = $('access-door-anti-passback');
  if (antiPassback) {
    antiPassback.value = door?.antiPassbackMode ?? 'off';
  }
  const repeatCard = $('access-door-repeat-card');
  if (repeatCard) {
    ensureAccessSelectValue(repeatCard, door?.repeatCardSeconds ?? 0);
    repeatCard.value = String(door?.repeatCardSeconds ?? 0);
  }

  // 門→攝影機頻道綁定（§157）：刷卡事件連動該頻道的事件錄影、截圖與回放書籤。
  const camera = $('access-door-camera');
  if (camera) {
    camera.innerHTML = `<option value="">${esc(t('access.cameraNone'))}</option>` + localChannels
      .map((c) => `<option value="${esc(c.id)}">${esc(c.name)}</option>`)
      .join('');
    camera.value = door?.cameraChannelId == null ? '' : String(door.cameraChannelId);
  }
}

/** 自動開門欄位文字（§166）：未綁群組＝—；活動中加註「開門中」。 */
function accessAutoOpenLabel(door) {
  if (door.autoOpenGroupId == null) {
    return '—';
  }
  const name = accessGroupName(door.autoOpenGroupId);
  return door.autoOpenActive ? `${name} (${t('access.autoOpenActive')})` : name;
}

function renderAccessDoors() {
  $('access-doors').querySelector('tbody').innerHTML = accessDoors
    .map((d) => {
      const tg = d.timeGroupId == null ? '—' : accessGroupName(d.timeGroupId);
      const fg = d.freeAccessGroupId == null ? '—' : accessGroupName(d.freeAccessGroupId);
      return `<tr><td>${esc(d.id)}</td><td>${esc(d.name)}</td><td>${esc(accessDeviceName(d.deviceId))}</td><td>${esc(d.address)}</td><td>${esc(d.openSeconds)}</td><td data-access-heartbeat-kind="door" data-access-heartbeat-id="${esc(d.id)}">${esc(accessHeartbeatText('door', d.id))}</td><td>${esc(tg)}</td><td>${esc(fg)}</td><td>${esc(accessAutoOpenLabel(d))}</td><td>${esc(accessCompareFlags(d) || '—')}</td><td><button type="button" data-access-door-sync="${esc(d.id)}">${tx('access.timeSync')}</button> <button type="button" data-access-door-open="${esc(d.id)}">${tx('access.openDoor')}</button> <button type="button" data-access-door-edit="${esc(d.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-access-door-del="${esc(d.id)}">${tx('access.delete')}</button></td></tr>`;
    })
    .join('');
  fillAccessDoorSelects();
  if (typeof fillEmployeeSelects === 'function') fillEmployeeSelects();
  if (typeof fillReaderInquirySelects === 'function') fillReaderInquirySelects();
  if (typeof fillDoorElevatorSelects === 'function') fillDoorElevatorSelects();
  fillAccessEventDoorSelect();
}

function fillAccessCommandDeviceSelect() {
  const select = $('access-command-device');
  if (!select) {
    return;
  }
  const current = select.value;
  select.innerHTML = accessDevices
    .map((d) => `<option value="${esc(d.id)}">${esc(d.name)}</option>`)
    .join('');
  if (current !== '' && accessDevices.some((d) => String(d.id) === current)) {
    select.value = current;
  }
}

async function sendAccessControllerCommand(event) {
  event.preventDefault();
  const msg = $('access-command-msg');
  const deviceId = Number($('access-command-device').value);
  if (!deviceId) {
    msg.textContent = t('access.commandNeedDevice');
    return;
  }
  const command = $('access-command-kind').value;
  const addressText = $('access-command-address').value.trim();
  const valueText = $('access-command-value').value.trim();
  const firstText = $('access-command-first').value.trim();
  const secondText = $('access-command-second').value.trim();
  const body = {
    command,
    address: addressText === '' ? null : Number(addressText),
    value: valueText === '' ? null : valueText,
    first: firstText === '' ? null : Number(firstText),
    second: secondText === '' ? null : Number(secondText),
  };
  const resp = await apiRaw(`/api/access/devices/${deviceId}/command`, {
    method: 'POST',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  const info = await resp.json().catch(() => null);
  if (info && typeof info.outcome === 'string') {
    msg.textContent = t('access.commandResult', {
      outcome: info.outcome,
      raw: info.rawResponse ?? '—',
    });
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.commandFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  msg.textContent = t('access.commandResult', { outcome: 'Sent', raw: '—' });
}

function fillAccessDoorNewDeviceSelect() {
  const select = $('access-door-new-device');
  if (!select) {
    return;
  }
  const current = select.value;
  select.innerHTML = accessDevices
    .map((d) => `<option value="${esc(d.id)}">${esc(d.name)}</option>`)
    .join('');
  if (current !== '') {
    select.value = current;
  }
}

async function refreshAccessDoors() {
  const msg = $('access-door-msg');
  const resp = await apiRaw('/api/access/doors').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  accessDoors = await resp.json();
  await refreshAccessHeartbeats();
  renderAccessDoors();
  fire(loadAccessIoChannels());
  renderAccessLinks();
  renderAccessInterlockGroups();
  msg.textContent = t('access.doorsLoaded', { count: accessDoors.length });
}

function selectAccessDoor(id) {
  const door = accessDoors.find((d) => d.id === id);
  if (!door) {
    return;
  }
  accessDoorId = id;
  $('access-door-edit-name').value = door.name ?? '';
  $('access-door-edit-direction').value = door.defaultDirection === 'Out' ? 'Out' : 'In';
  $('access-door-edit-enabled').checked = !!door.enabled;
  ensureAccessSelectValue($('access-door-edit-open-seconds'), door.openSeconds ?? 5);
  $('access-door-edit-open-seconds').value = String(door.openSeconds ?? 5);
  ensureAccessSelectValue($('access-door-clock-offset'), door.clockOffsetSeconds ?? 0);
  $('access-door-clock-offset').value = String(door.clockOffsetSeconds ?? 0);
  $('access-door-compare-card').checked = !!door.compareCard;
  $('access-door-compare-timezone').checked = !!door.compareTimezone;
  $('access-door-compare-validity').checked = !!door.compareValidity;
  fillAccessDoorSelects();
  fire(loadAccessDoorSchedule(door.id));
  fire(loadReaderParams());
  fire(loadAdvancedSettings());
  fire(loadDoorPins());
  fire(loadDoorIoLinks());
  fire(loadDoorTriggers());
  $('access-door-current').textContent = `${door.name} (#${door.id})`;
  $('access-door-msg').textContent = door.name;
}

/** 一週七天的翻譯鍵（§159）：0＝週一 … 6＝週日，與 API 的 weekday 一致。 */
const ACCESS_WEEKDAY_KEYS = [
  'access.weekday0',
  'access.weekday1',
  'access.weekday2',
  'access.weekday3',
  'access.weekday4',
  'access.weekday5',
  'access.weekday6',
];

/** 把一週時段展開成每天一行（§159）：星期＋起迄時間＋跨午夜／承接前一日標示。 */
function formatWeeklyLines(windows) {
  const lines = [];
  for (let day = 0; day < 7; day += 1) {
    const entries = (windows ?? []).filter((w) => w.weekday === day);
    if (entries.length === 0) continue;
    const parts = entries.map((w) => {
      const flags = [];
      if (w.crossesMidnight) flags.push(t('access.crossesMidnight'));
      if (w.continuesFromPreviousDay) flags.push(t('access.continuedFromPrevious'));
      return flags.length > 0 ? `${w.start}-${w.end} ${flags.join(' ')}` : `${w.start}-${w.end}`;
    });
    lines.push(`${t(ACCESS_WEEKDAY_KEYS[day])} ${parts.join(t('list.separator'))}`);
  }
  return lines;
}

/** 顯示某道門的一週時段（§159）：唯讀查詢 /api/access/doors/{id}/schedule，以 textContent 輸出。 */
async function loadAccessDoorSchedule(id) {
  const el = $('access-door-schedule');
  if (!el) return;
  const resp = await apiRaw(`/api/access/doors/${id}/schedule`).catch(() => null);
  if (!resp) {
    el.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    el.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  const schedule = await resp.json().catch(() => null);
  if (!schedule) {
    el.textContent = t('access.scheduleEmpty');
    return;
  }
  const lines = [];
  if (schedule.timeGroupId == null) {
    lines.push(t('access.scheduleNoGroup'));
  } else {
    const windows = formatWeeklyLines(schedule.windows);
    lines.push(...(windows.length > 0 ? windows : [t('access.scheduleEmpty')]));
  }
  const freeWindows = formatWeeklyLines(schedule.freeWindows);
  if (freeWindows.length > 0) {
    lines.push(t('access.scheduleFreeTitle'));
    lines.push(...freeWindows);
  }
  el.textContent = lines.join('\n');
}

async function saveAccessDoorSettings(event) {
  event.preventDefault();
  const msg = $('access-door-msg');
  if (accessDoorId === null) {
    msg.textContent = t('access.doorNeedSelect');
    return;
  }
  const name = $('access-door-edit-name').value.trim();
  if (!name) {
    msg.textContent = t('access.doorNeedName');
    return;
  }
  const openSeconds = Number($('access-door-edit-open-seconds').value);
  if (!Number.isInteger(openSeconds) || openSeconds < 1 || openSeconds > 600) {
    msg.textContent = t('access.openSecondsRange');
    return;
  }
  const clockOffset = Number($('access-door-clock-offset').value || '0');
  if (!Number.isInteger(clockOffset) || clockOffset < -86400 || clockOffset > 86400) {
    msg.textContent = t('access.clockOffsetRange');
    return;
  }
  const repeatCardSeconds = Number($('access-door-repeat-card').value || '0');
  if (!Number.isInteger(repeatCardSeconds) || repeatCardSeconds < 0 || repeatCardSeconds > 600) {
    msg.textContent = t('access.repeatCardRange');
    return;
  }
  const antiPassbackMode = $('access-door-anti-passback').value;
  const timeGroup = $('access-door-timegroup').value;
  const freeGroup = $('access-door-freegroup').value;
  const autoOpenGroup = $('access-door-auto-open')?.value ?? '';
  const camera = $('access-door-camera')?.value ?? '';
  const body = {
    name,
    defaultDirection: $('access-door-edit-direction').value,
    enabled: $('access-door-edit-enabled').checked,
    openSeconds,
    compareCard: $('access-door-compare-card').checked,
    compareTimezone: $('access-door-compare-timezone').checked,
    compareValidity: $('access-door-compare-validity').checked,
    timeGroupId: timeGroup === '' ? null : Number(timeGroup),
    freeAccessGroupId: freeGroup === '' ? null : Number(freeGroup),
    autoOpenGroupId: autoOpenGroup === '' ? 0 : Number(autoOpenGroup),
    cameraChannelId: camera === '' ? null : Number(camera),
    clockOffsetSeconds: clockOffset,
    antiPassbackMode,
    repeatCardSeconds,
  };
  const resp = await apiRaw(`/api/access/doors/${accessDoorId}`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.doorSettingsFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  await refreshAccessDoors();
  fire(loadAccessDoorSchedule(accessDoorId));
  msg.textContent = t('access.doorSettingsSaved');
}

let accessLinks = [];
let accessInterlockGroups = [];
let accessInterlockState = {};
let accessEvents = [];

function accessDoorName(id) {
  const door = accessDoors.find((d) => d.id === id);
  return door ? door.name : `#${id}`;
}

function accessLinkModeLabel(mode) {
  return mode === 'lock' ? t('access.linkModeLock') : t('access.linkModeUnlock');
}

function fillAccessLinkSelects() {
  const options = accessDoors
    .map((d) => `<option value="${esc(d.id)}">${esc(d.name)}</option>`)
    .join('');
  for (const id of ['access-link-source', 'access-link-target']) {
    const select = $(id);
    if (!select) {
      continue;
    }
    const current = select.value;
    select.innerHTML = options;
    if (current !== '') {
      select.value = current;
    }
  }
}

function renderAccessLinks() {
  $('access-links').querySelector('tbody').innerHTML = accessLinks
    .map((l) => {
      const source = l.sourceName ?? accessDoorName(l.sourceDoorId);
      const target = l.targetName ?? accessDoorName(l.targetDoorId);
      return `<tr><td>${esc(l.id)}</td><td>${esc(source)}</td><td>${esc(target)}</td><td>${esc(accessLinkModeLabel(l.mode))}</td><td>${esc(l.enabled ? '✓' : '—')}</td><td><button type="button" data-access-link-del="${esc(l.id)}">${tx('access.delete')}</button></td></tr>`;
    })
    .join('');
  fillAccessLinkSelects();
}

async function refreshAccessLinks() {
  const msg = $('access-link-msg');
  const resp = await apiRaw('/api/access/door-links').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  accessLinks = await resp.json();
  renderAccessLinks();
  msg.textContent = t('access.linksLoaded', { count: accessLinks.length });
}

async function addAccessLink(event) {
  event.preventDefault();
  const msg = $('access-link-msg');
  const sourceDoorId = Number($('access-link-source').value);
  const targetDoorId = Number($('access-link-target').value);
  if (!sourceDoorId || !targetDoorId) {
    msg.textContent = t('access.linkNeedDoors');
    return;
  }
  if (sourceDoorId === targetDoorId) {
    msg.textContent = t('access.linkSameDoor');
    return;
  }
  const mode = $('access-link-mode').value;
  const resp = await apiRaw('/api/access/door-links', {
    method: 'POST',
    body: JSON.stringify({ sourceDoorId, targetDoorId, mode }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.linkFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  await refreshAccessLinks();
  msg.textContent = t('access.linkAdded');
}

async function deleteAccessLink(id) {
  const msg = $('access-link-msg');
  const resp = await apiRaw(`/api/access/door-links/${id}`, {
    method: 'DELETE',
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.linkFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  await refreshAccessLinks();
  msg.textContent = t('access.linkDeleted');
}

function fillAccessInterlockSelects() {
  const groupSelect = $('access-interlock-group-select');
  if (groupSelect) {
    const current = groupSelect.value;
    groupSelect.innerHTML = accessInterlockGroups
      .map((g) => `<option value="${esc(g.id)}">${esc(g.name)}</option>`)
      .join('');
    if (current !== '') {
      groupSelect.value = current;
    }
  }
  const doorSelect = $('access-interlock-door-select');
  if (doorSelect) {
    const current = doorSelect.value;
    doorSelect.innerHTML = accessDoors
      .map((d) => `<option value="${esc(d.id)}">${esc(d.name)}</option>`)
      .join('');
    if (current !== '') {
      doorSelect.value = current;
    }
  }
}

let accessNavBound = false;
let currentAccessPageId = 'overview';

/** 解析門禁 URL hash（#access/doors 或 #access/events?from=...&card=...）。 */
function accessHashState() {
  const match = /^#access\/([a-z0-9-]+)(?:\?(.*))?$/.exec(window.location.hash || '');
  if (!match) {
    return null;
  }
  const target = match[1];
  if (!document.querySelector(`#panel-access [data-access-target="${target}"]`)) {
    return null;
  }
  return { page: target, params: new URLSearchParams(match[2] || '') };
}

/** 從 URL hash 取出門禁頁面 id（#access/doors）；不認識的 id 回 null。 */
function accessPageFromHash() {
  return accessHashState()?.page ?? null;
}

/** 把門禁頁面的篩選條件寫回 URL hash（§306）：replaceState，不新增歷史紀錄。 */
function writeAccessHash(page, params) {
  const query = params.toString();
  window.history.replaceState(null, '', `#access/${page}${query ? `?${query}` : ''}`);
}

/** 把 ISO 時刻轉成 datetime-local 欄位可接受的本地時間字串。 */
function localDateTimeValue(iso) {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) {
    return '';
  }
  const pad = (n) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** 套用刷卡記錄深連結的篩選條件（from／to／card／doorId／granted／limit）。 */
function applyAccessEventsDeepLink(params) {
  const setValue = (id, value) => {
    const el = $(id);
    if (el && value !== null && value !== undefined) {
      el.value = String(value);
    }
  };
  const from = params.get('from');
  if (from) setValue('access-events-from', localDateTimeValue(from));
  const to = params.get('to');
  if (to) setValue('access-events-to', localDateTimeValue(to));
  const card = params.get('card');
  if (card !== null) setValue('access-events-card', card);
  const granted = params.get('granted');
  if (granted !== null) setValue('access-events-granted', granted);
  const limit = params.get('limit');
  if (limit !== null) setValue('access-events-limit', limit);
  const doorId = params.get('doorId');
  if (doorId !== null && doorId !== '') {
    const select = $('access-events-door');
    if (select && [...select.options].some((option) => option.value === doorId)) {
      select.value = doorId;
    } else {
      pendingAccessEventDoor = doorId;
    }
  }
  accessEventsDeepSource = params.get('source') || '';
  renderAccessEventsDeepLink(params);
  fire(refreshAccessEvents());
}

let accessEventsDeepSource = '';

/** 依刷卡記錄表單目前值組出深連結查詢（§306）：供 hash 與條件列共用。 */
function accessEventsFormParams() {
  const params = new URLSearchParams();
  if (accessEventsDeepSource) {
    params.set('source', accessEventsDeepSource);
  }
  const from = $('access-events-from')?.value;
  if (from) {
    params.set('from', new Date(from).toISOString());
  }
  const to = $('access-events-to')?.value;
  if (to) {
    params.set('to', new Date(to).toISOString());
  }
  const doorId = $('access-events-door')?.value;
  if (doorId) {
    params.set('doorId', doorId);
  }
  const card = $('access-events-card')?.value.trim();
  if (card) {
    params.set('card', card);
  }
  const granted = $('access-events-granted')?.value;
  if (granted) {
    params.set('granted', granted);
  }
  const limit = $('access-events-limit')?.value;
  if (limit && limit !== '100') {
    params.set('limit', limit);
  }
  return params;
}

/** 在刷卡記錄頁顯示目前的深連結條件（§306）；沒有條件時隱藏整列。 */
function renderAccessEventsDeepLink(params) {
  const box = $('access-events-deeplink');
  const text = $('access-events-deeplink-text');
  if (!box || !text) {
    return;
  }
  const parts = [];
  const source = params.get('source');
  if (source) {
    parts.push(t('access.deepSource', { value: source === 'access' ? t('access.deepSourceAccess') : source }));
  }
  const fromText = params.get('from') ? localDateTimeValue(params.get('from')).replace('T', ' ') : '';
  if (fromText) {
    parts.push(t('access.deepFrom', { value: fromText }));
  }
  const toText = params.get('to') ? localDateTimeValue(params.get('to')).replace('T', ' ') : '';
  if (toText) {
    parts.push(t('access.deepTo', { value: toText }));
  }
  const doorId = params.get('doorId');
  if (doorId) {
    const id = Number(doorId);
    parts.push(t('access.deepDoor', { value: accessDoorName(Number.isFinite(id) ? id : doorId) }));
  }
  const card = params.get('card');
  if (card) {
    parts.push(t('access.deepCard', { value: card }));
  }
  const granted = params.get('granted');
  if (granted) {
    parts.push(t('access.deepGranted', {
      value: granted === 'true' ? t('access.eventsGrantedYes') : t('access.eventsGrantedNo'),
    }));
  }
  const limit = params.get('limit');
  if (limit && limit !== '100') {
    parts.push(t('access.deepLimit', { value: limit }));
  }
  if (parts.length === 0) {
    box.hidden = true;
    text.textContent = '';
    return;
  }
  text.textContent = t('access.deepConditions', { list: parts.join(' · ') });
  box.hidden = false;
}

/** 把刷卡記錄表單條件寫回 hash 並更新條件列（§306）。 */
function syncAccessEventsHash() {
  const params = accessEventsFormParams();
  if (currentAccessPageId === 'events') {
    writeAccessHash('events', params);
  }
  renderAccessEventsDeepLink(params);
}

/** 一鍵清除刷卡記錄深連結條件（§306）：欄位回預設、hash 去掉查詢、重新查詢。 */
function clearAccessEventsDeepLink() {
  accessEventsDeepSource = '';
  pendingAccessEventDoor = '';
  for (const id of ['access-events-from', 'access-events-to', 'access-events-card', 'access-events-door']) {
    const el = $(id);
    if (el) {
      el.value = '';
    }
  }
  if ($('access-events-granted')) {
    $('access-events-granted').value = '';
  }
  if ($('access-events-limit')) {
    $('access-events-limit').value = '100';
  }
  renderAccessEventsDeepLink(new URLSearchParams());
  if (currentAccessPageId === 'events') {
    writeAccessHash('events', new URLSearchParams());
  }
  fire(refreshAccessEvents());
}

/** 套用卡片頁深連結的搜尋字串（§306）：#access/cards?q=...。 */
function applyAccessCardsDeepLink(params) {
  const input = $('access-cards-search');
  if (input) {
    input.value = params.get('q') ?? '';
  }
  renderAccessCards();
}

/** 把卡片搜尋字串寫回 hash（§306）：只在卡片頁改寫，避免蓋掉其他頁的查詢。 */
function syncAccessCardsHash() {
  const q = ($('access-cards-search')?.value ?? '').trim();
  const params = new URLSearchParams();
  if (q) {
    params.set('q', q);
  }
  if (currentAccessPageId === 'cards') {
    writeAccessHash('cards', params);
  }
}

/** 套用異常偵測頁深連結的天數（§306）：#access/anomaly?days=N。 */
function applyAccessAnomalyDeepLink(params) {
  const days = params.get('days');
  const input = $('access-anomaly-days');
  if (days && input && /^\d+$/.test(days)) {
    input.value = days;
  }
  fire(queryAccessAnomalies());
}

/** 把異常偵測天數寫回 hash（§306）：只在異常偵測頁改寫。 */
function syncAccessAnomalyHash() {
  const days = $('access-anomaly-days')?.value;
  const params = new URLSearchParams();
  if (days) {
    params.set('days', days);
  }
  if (currentAccessPageId === 'anomaly') {
    writeAccessHash('anomaly', params);
  }
}

/** 門禁左側導覽（§303／§304／§305／§306）：切換分類頁面，只顯示目前選取的區塊，並寫入 URL hash。 */
function showAccessPage(pageId, options = {}) {
  const panel = $('panel-access');
  if (!panel) {
    return;
  }
  const target = pageId || 'overview';
  currentAccessPageId = target;
  if (target !== 'monitor') {
    stopAccessMonitorLoginPolling();
    accessMonitorLoginLastMaxId = 0;
    const auto = $('access-monitor-login-auto');
    if (auto) auto.checked = false;
  }
  if (target !== 'map') {
    stopAccessMapTimelinePolling();
  }
  panel.querySelectorAll('[data-access-page]').forEach((block) => {
    block.hidden = block.dataset.accessPage !== target;
  });
  panel.querySelectorAll('[data-access-target]').forEach((btn) => {
    const active = btn.dataset.accessTarget === target;
    btn.classList.toggle('active', active);
    btn.setAttribute('aria-pressed', active ? 'true' : 'false');
    if (active) {
      btn.setAttribute('aria-current', 'page');
    } else {
      btn.removeAttribute('aria-current');
    }
  });
  expandAccessNavGroupFor(target);
  syncAccessPageHeader(target);
  syncAccessNavTabStops();
  if (options.updateHash !== false) {
    const existing = accessHashState();
    const keepQuery = !options.push && existing && existing.page === target ? existing.params.toString() : '';
    const hash = `#access/${target}${keepQuery ? `?${keepQuery}` : ''}`;
    if (options.push) {
      window.history.pushState(null, '', hash);
    } else {
      window.history.replaceState(null, '', hash);
    }
  }
  if (options.push) {
    if (target === 'events') {
      syncAccessEventsHash();
    } else if (target === 'cards') {
      syncAccessCardsHash();
    }
  }
  if (target === 'monitor') {
    fire(loadAccessMonitor());
    fire(loadAccessMonitorLogin());
    if ($('access-monitor-login-auto')?.checked) {
      setAccessMonitorLoginPolling(true);
    }
  } else if (target === 'records-query') {
    fire(loadAccessRecordsQuery());
  } else if (target === 'cards-permissions') {
    fire(refreshCardsPermissions());
  } else if (target === 'permission-groups') {
    fire(loadAccessPermissionGroups());
  } else if (target === 'time-calendar') {
    fire(loadAccessTimeCalendar());
  } else if (target === 'access-modes') {
    fire(loadAccessModes());
  } else if (target === 'attendance-records') {
    fire(loadAccessAttendanceRecords());
  } else if (target === 'elevator') {
    fire(loadAccessFloorUpload());
  } else if (target === 'devices') {
    fire(loadAccessDeviceCommands());
  } else if (target === 'maintenance') {
    fire(loadAccessHealth());
  } else if (target === 'map') {
    fire(loadAccessMaps());
    startAccessMapTimelinePolling();
  }
  if (options.push) {
    focusAccessPageHeading(target);
  }
}

/** 門禁頁首（§397）：把目前頁面所屬群組名與頁碼寫進共用頁首，對齊桌面右側抽屜的標題列。
 *  §398：群組名改用 t() 取目前語系的分組鍵（語言切換時 applyLocale 會重繪），
 *  只有一個可見區塊時把網格標成 is-single 讓該區塊跨整列。 */
function syncAccessPageHeader(pageId) {
  const panel = $('panel-access');
  const heading = $('access-page-heading');
  const meta = $('access-page-meta');
  const grid = $('access-page-grid');
  if (!panel || !heading || !meta) {
    return;
  }
  const blocks = [...panel.querySelectorAll('[data-access-page]')];
  const order = [...new Set(blocks.map((block) => block.dataset.accessPage))];
  const index = order.indexOf(pageId);
  const navBtn = panel.querySelector(`#access-nav [data-access-target="${pageId}"]`);
  const groupTitle = navBtn?.closest('.access-nav-group')?.querySelector('.access-nav-title');
  const groupKey = groupTitle?.dataset.i18n;
  heading.textContent = groupKey ? t(groupKey) : (groupTitle?.textContent ?? '');
  meta.textContent = `${index >= 0 ? index + 1 : 1} / ${order.length}`;
  if (grid) {
    const visible = blocks.filter((block) => !block.hidden && block.dataset.accessPage === pageId);
    grid.classList.toggle('is-single', visible.length === 1);
  }
}

/** 門禁頁焦點管理（§388）：切頁後把焦點移到該頁第一個標題（tabindex="-1"），與桌面抽屜開啟後聚焦一致。 */
function focusAccessPageHeading(pageId) {
  const panel = $('panel-access');
  if (!panel) {
    return;
  }
  const block = panel.querySelector(`[data-access-page="${pageId}"]`);
  const heading = block ? block.querySelector('h2, h3') : null;
  if (!heading) {
    return;
  }
  if (!heading.hasAttribute('tabindex')) {
    heading.setAttribute('tabindex', '-1');
  }
  heading.focus();
}

/** 門禁頁 Esc（§388）：收合深連結面板並把焦點還給匯出鈕（對齊桌面 Esc 關閉抽屜）。 */
function onAccessEscapeKey(ev) {
  if (ev.key !== 'Escape') {
    return;
  }
  const panel = $('panel-access');
  if (!panel || panel.hidden) {
    return;
  }
  const deeplink = $('access-events-deeplink');
  if (deeplink && !deeplink.hidden) {
    deeplink.hidden = true;
    ev.preventDefault();
    $('access-events-export')?.focus();
  }
}

/** 套用 URL hash 的門禁深連結：切到門禁分頁並顯示指定頁面與篩選條件。 */
function applyAccessHash() {
  const state = accessHashState();
  if (!state) {
    return false;
  }
  showTab('access');
  showAccessPage(state.page, { updateHash: false });
  if (state.page === 'events') {
    applyAccessEventsDeepLink(state.params);
  } else if (state.page === 'cards') {
    applyAccessCardsDeepLink(state.params);
  } else if (state.page === 'anomaly') {
    applyAccessAnomalyDeepLink(state.params);
  }
  return true;
}

const ACCESS_NAV_COLLAPSED_KEY = 'helivms.accessNavCollapsed';

/** 群組摺疊狀態（§390）：localStorage 記被收合的群組鍵（JSON 字串陣列）。 */
function accessNavCollapsedGroups() {
  try {
    const raw = window.localStorage.getItem(ACCESS_NAV_COLLAPSED_KEY);
    const list = raw ? JSON.parse(raw) : [];
    return Array.isArray(list) ? list.filter((key) => typeof key === 'string') : [];
  } catch {
    return [];
  }
}

/** 寫回群組摺疊狀態（§390）：localStorage 不可用時忽略。 */
function saveAccessNavCollapsed(list) {
  try {
    window.localStorage.setItem(ACCESS_NAV_COLLAPSED_KEY, JSON.stringify(list));
  } catch {
    // 無痕模式或配額已滿時忽略，狀態只留在記憶體。
  }
}

/** 套用群組摺疊（§390）：aria-expanded 與該組按鈕的 hidden。 */
function applyAccessNavCollapsed() {
  const nav = $('access-nav');
  if (!nav) {
    return;
  }
  const collapsed = accessNavCollapsedGroups();
  nav.querySelectorAll('.access-nav-group').forEach((group) => {
    const title = group.querySelector('.access-nav-title');
    if (!title) {
      return;
    }
    const key = title.dataset.navGroup || '';
    const isCollapsed = collapsed.includes(key);
    title.setAttribute('aria-expanded', isCollapsed ? 'false' : 'true');
    group.querySelectorAll('[data-access-target]').forEach((btn) => {
      btn.hidden = isCollapsed;
    });
  });
  syncAccessNavTabStops();
}

/** 切換群組摺疊（§390）：收合後焦點留在群組標題，避免焦點掉到被藏起來的按鈕。 */
function toggleAccessNavGroup(title) {
  const key = title.dataset.navGroup || '';
  const collapsed = accessNavCollapsedGroups();
  const next = collapsed.includes(key) ? collapsed.filter((item) => item !== key) : [...collapsed, key];
  saveAccessNavCollapsed(next);
  applyAccessNavCollapsed();
  if (title.getAttribute('aria-expanded') === 'false') {
    title.focus();
  }
}

/** 展開指定頁面所屬群組（§390）：切頁或深連結時避免目標頁被收合。 */
function expandAccessNavGroupFor(pageId) {
  const nav = $('access-nav');
  if (!nav) {
    return;
  }
  const btn = nav.querySelector(`[data-access-target="${pageId}"]`);
  const title = btn?.closest('.access-nav-group')?.querySelector('.access-nav-title');
  const key = title?.dataset.navGroup;
  if (!key) {
    return;
  }
  const collapsed = accessNavCollapsedGroups();
  if (collapsed.includes(key)) {
    saveAccessNavCollapsed(collapsed.filter((item) => item !== key));
    applyAccessNavCollapsed();
  }
}

/** 左側欄 roving tabindex（§389）：只有目前頁面的按鈕留在 Tab 順序（tabindex=0），其餘 -1；收合的群組不進 Tab 順序。 */
function syncAccessNavTabStops() {
  const nav = $('access-nav');
  if (!nav) {
    return;
  }
  const buttons = [...nav.querySelectorAll('[data-access-target]')];
  const visible = buttons.filter((btn) => !btn.hidden);
  const active = visible.find((btn) => btn.classList.contains('active')) ?? visible[0];
  buttons.forEach((btn) => btn.setAttribute('tabindex', btn === active ? '0' : '-1'));
}

/** 左側欄方向鍵導覽（§389–§390）：上下／Home／End 在可見頁面間環狀移動，左右在 3 個群組間切換。 */
function onAccessNavKeyDown(event) {
  if (!['ArrowUp', 'ArrowDown', 'Home', 'End', 'ArrowLeft', 'ArrowRight'].includes(event.key)) {
    return;
  }
  const nav = $('access-nav');
  if (!nav) {
    return;
  }
  const buttons = [...nav.querySelectorAll('[data-access-target]')].filter((btn) => !btn.hidden);
  const current = buttons.indexOf(document.activeElement);
  if (current < 0) {
    return;
  }
  event.preventDefault();
  if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
    const groups = [...nav.querySelectorAll('.access-nav-group')]
      .map((group) => [...group.querySelectorAll('[data-access-target]')].filter((btn) => !btn.hidden))
      .filter((list) => list.length > 0);
    const index = groups.findIndex((list) => list.includes(document.activeElement));
    if (index < 0 || groups.length === 0) {
      return;
    }
    const step = event.key === 'ArrowRight' ? 1 : -1;
    groups[(index + step + groups.length) % groups.length][0].focus();
    return;
  }
  let next = current;
  if (event.key === 'ArrowUp') {
    next = (current - 1 + buttons.length) % buttons.length;
  } else if (event.key === 'ArrowDown') {
    next = (current + 1) % buttons.length;
  } else if (event.key === 'Home') {
    next = 0;
  } else {
    next = buttons.length - 1;
  }
  buttons[next].focus();
}

function bindAccessNav() {
  if (accessNavBound) {
    return;
  }
  const nav = $('access-nav');
  if (!nav) {
    return;
  }
  accessNavBound = true;
  nav.addEventListener('click', (event) => {
    const btn = event.target.closest('[data-access-target]');
    if (!btn) {
      return;
    }
    showAccessPage(btn.dataset.accessTarget, { push: true });
  });
  nav.addEventListener('keydown', onAccessNavKeyDown);
  nav.querySelectorAll('.access-nav-title').forEach((title) => {
    title.addEventListener('click', () => toggleAccessNavGroup(title));
    title.addEventListener('keydown', (event) => {
      if (event.key === 'Enter' || event.key === ' ') {
        event.preventDefault();
        toggleAccessNavGroup(title);
      }
    });
  });
  applyAccessNavCollapsed();
  window.addEventListener('hashchange', () => {
    applyAccessHash();
  });
  window.addEventListener('popstate', () => {
    applyAccessHash();
  });
  showAccessPage(accessPageFromHash() ?? 'overview');
}

/** 時間區與假日月曆（§332 門禁重設計）：四類型時間區、時1–時8×星期編輯、假日月曆與上傳佔位。 */
let accessTimezones = [];
let accessHolidayCalendar = { year: 0, month: 0, daysInMonth: 0, holidays: [] };

function timeMinutesToText(minutes) {
  const h = Math.floor(minutes / 60);
  const m = minutes % 60;
  return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}`;
}

function timeTextToMinutes(text) {
  const match = /^(\d{1,2}):(\d{2})$/.exec(String(text ?? '').trim());
  if (!match) return 0;
  return Math.min(1440, Number(match[1]) * 60 + Number(match[2]));
}

function accessTimezoneTypeLabel(type) {
  return type === 'auto_switch' ? t('access.tzTypeAutoSwitch')
    : type === 'chime' ? t('access.tzTypeChime')
      : type === 'free' ? t('access.tzTypeFree')
        : t('access.tzTypeAccess');
}

async function loadAccessTimeCalendar() {
  const msg = $('access-tz-msg');
  const resp = await apiRaw('/api/access/time-zones').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  accessTimezones = await resp.json().catch(() => []);
  $('access-tz-rows').querySelector('tbody').innerHTML = (accessTimezones || [])
    .map((z) => `<tr><td>${esc(z.name)}</td><td><select data-access-tz-type="${esc(z.id)}"></select></td><td>${esc((z.windows || []).length)}</td><td><button type="button" data-access-tz-upload="${esc(z.id)}">${esc(t('access.tzUpload'))}</button></td></tr>`)
    .join('');
  $('access-tz-rows').querySelectorAll('select[data-access-tz-type]').forEach((select) => {
    const zone = (accessTimezones || []).find((z) => String(z.id) === select.dataset.accessTzType);
    for (const type of ['access', 'auto_switch', 'chime', 'free']) {
      const option = document.createElement('option');
      option.value = type;
      option.textContent = accessTimezoneTypeLabel(type);
      if (type === zone?.zoneType) option.selected = true;
      select.appendChild(option);
    }
  });
  const select = $('access-tz-select');
  const current = select.value;
  select.innerHTML = (accessTimezones || [])
    .map((z) => `<option value="${esc(z.id)}">${esc(z.name)} (${esc(accessTimezoneTypeLabel(z.zoneType))})</option>`)
    .join('');
  if (current && (accessTimezones || []).some((z) => String(z.id) === current)) {
    select.value = current;
  }
  renderAccessTimezoneWindows();
  const holidayMonth = $('access-holiday-month');
  if (holidayMonth && !holidayMonth.value) {
    const now = new Date();
    setHolidayMonth(now.getFullYear(), now.getMonth() + 1);
  }
  await loadAccessHolidayCalendar();
}

async function addAccessTimezone() {
  const msg = $('access-tz-msg');
  const name = $('access-tz-name').value.trim();
  const zoneType = $('access-tz-type').value;
  const resp = await apiRaw('/api/access/timezones', { method: 'POST', body: JSON.stringify({ name }) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const created = await resp.json().catch(() => null);
  if (created?.id) {
    await apiRaw(`/api/access/time-zones/${created.id}/type`, { method: 'PUT', body: JSON.stringify({ zoneType }) }).catch(() => null);
  }
  $('access-tz-name').value = '';
  await loadAccessTimeCalendar();
}

async function changeAccessTimezoneType(select) {
  const id = Number(select.dataset.accessTzType);
  const resp = await apiRaw(`/api/access/time-zones/${id}/type`, {
    method: 'PUT',
    body: JSON.stringify({ zoneType: select.value }),
  }).catch(() => null);
  if (!resp || !resp.ok) {
    $('access-tz-msg').textContent = resp ? await failureText(resp) : t('state.disconnected');
    return;
  }
  await loadAccessTimeCalendar();
}

async function uploadAccessTimezone(id) {
  const msg = $('access-tz-msg');
  const resp = await apiRaw(`/api/access/time-zones/${id}/upload`, { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const body = await resp.json().catch(() => null);
  msg.textContent = body?.message ?? '';
}

const ACCESS_SLOT_KEYS = ['access.slot1', 'access.slot2', 'access.slot3', 'access.slot4', 'access.slot5', 'access.slot6', 'access.slot7', 'access.slot8'];

function renderAccessTimezoneWindows() {
  const id = Number($('access-tz-select').value);
  const zone = (accessTimezones || []).find((z) => z.id === id);
  const windows = zone?.windows ?? [];
  const rows = [];
  for (let slot = 0; slot < 8; slot++) {
    const w = windows[slot] ?? { daysMask: 0, startMinute: 0, endMinute: 0 };
    const boxes = [];
    for (let day = 0; day < 7; day++) {
      const bit = 1 << day;
      boxes.push(`<td><input type="checkbox" data-tz-day="${esc(bit)}" ${esc((w.daysMask & bit) ? 'checked' : '')} /></td>`);
    }
    rows.push(`<tr data-tz-row="${esc(slot)}"><td>${esc(t(ACCESS_SLOT_KEYS[slot]))}</td><td><input type="time" data-tz-start value="${esc(timeMinutesToText(w.startMinute))}" /></td><td><input type="time" data-tz-end value="${esc(timeMinutesToText(w.endMinute))}" /></td>${esc(boxes.join(''))}</tr>`);
  }
  $('access-tz-windows').querySelector('tbody').innerHTML = rows.join('');
}

async function saveAccessTimezoneWindows() {
  const msg = $('access-tz-window-msg');
  const id = Number($('access-tz-select').value);
  if (!id) return;
  const segments = [];
  $('access-tz-windows').querySelectorAll('tbody tr').forEach((row) => {
    let daysMask = 0;
    row.querySelectorAll('[data-tz-day]').forEach((box) => {
      if (box.checked) daysMask |= Number(box.dataset.tzDay);
    });
    const startMinute = timeTextToMinutes(row.querySelector('[data-tz-start]')?.value);
    const endMinute = timeTextToMinutes(row.querySelector('[data-tz-end]')?.value);
    if (daysMask !== 0 || startMinute !== 0 || endMinute !== 0) {
      segments.push({ daysMask, startMinute, endMinute });
    }
  });
  const resp = await apiRaw(`/api/access/timezones/${id}/segments`, {
    method: 'PUT',
    body: JSON.stringify({ segments }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  msg.textContent = t('access.recordsLoaded', { count: segments.length });
  await loadAccessTimeCalendar();
}

/** §425：假日月曆的「年月」改用 type="month"（YYYY-MM）單一輸入。 */
function holidayMonthValue() {
  const value = $('access-holiday-month')?.value ?? '';
  const match = /^(\d{4})-(\d{2})$/.exec(value);
  if (match) {
    return { year: Number(match[1]), month: Number(match[2]) };
  }
  const now = new Date();
  return { year: now.getFullYear(), month: now.getMonth() + 1 };
}

function setHolidayMonth(year, month) {
  const el = $('access-holiday-month');
  if (el) {
    el.value = `${String(year).padStart(4, '0')}-${String(month).padStart(2, '0')}`;
  }
}

async function loadAccessHolidayCalendar() {
  const { year, month } = holidayMonthValue();
  const msg = $('access-holiday-cal-msg');
  const resp = await apiRaw(`/api/access/holidays/calendar?year=${year}&month=${month}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  accessHolidayCalendar = await resp.json().catch(() => null) ?? { year, month, daysInMonth: 0, holidays: [] };
  const byDay = new Map((accessHolidayCalendar.holidays || []).map((h) => [h.day, h]));
  const first = new Date(year, month - 1, 1);
  const offset = (first.getDay() + 6) % 7;
  const rows = [];
  let row = [];
  for (let i = 0; i < offset; i++) row.push('<td></td>');
  for (let day = 1; day <= accessHolidayCalendar.daysInMonth; day++) {
    const iso = `${year}-${String(month).padStart(2, '0')}-${String(day).padStart(2, '0')}`;
    const hit = byDay.get(iso);
    const kind = hit ? hit.kind : '';
    const cls = hit ? (kind === 'flexible' ? 'holiday-flexible' : 'holiday-day') : '';
    row.push(`<td><button type="button" data-holiday-day="${esc(iso)}" data-holiday-id="${esc(hit ? hit.id : '')}" data-holiday-kind="${esc(kind)}" class="${esc(cls)}">${esc(day)}${esc(hit ? '*' : '')}</button></td>`);
    if ((offset + day) % 7 === 0) {
      rows.push(row.join(''));
      row = [];
    }
  }
  if (row.length) rows.push(row.join(''));
  $('access-holiday-grid').querySelector('tbody').innerHTML = rows
    .map((r) => `<tr>${esc(r)}</tr>`)
    .join('');
  msg.textContent = t('access.recordsLoaded', { count: (accessHolidayCalendar.holidays || []).length });
}

function shiftHolidayMonth(delta) {
  let { year, month } = holidayMonthValue();
  month += delta;
  if (month < 1) { month = 12; year--; }
  if (month > 12) { month = 1; year++; }
  setHolidayMonth(year, month);
  fire(loadAccessHolidayCalendar());
}

async function toggleAccessHoliday(cell) {
  const day = cell.dataset.holidayDay;
  const id = cell.dataset.holidayId;
  if (id) {
    await apiRaw(`/api/access/holidays/${id}`, { method: 'DELETE' }).catch(() => null);
  } else {
    await apiRaw('/api/access/holidays', {
      method: 'POST',
      body: JSON.stringify({ day, kind: $('access-holiday-kind').value }),
    }).catch(() => null);
  }
  await loadAccessHolidayCalendar();
}

async function uploadAccessHolidays() {
  const msg = $('access-holiday-cal-msg');
  const resp = await apiRaw('/api/access/holidays/upload', { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const body = await resp.json().catch(() => null);
  msg.textContent = body?.message ?? '';
}

/** 進出模式／讀卡模式／密碼管制／樓層管制／卡號比對模式（§332）。 */
let accessDevicesCache = [];

async function loadAccessModes() {
  const msg = $('access-modes-msg');
  const resp = await apiRaw('/api/access/devices').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  accessDevicesCache = await resp.json().catch(() => []);
  const select = $('access-modes-device');
  const current = select.value;
  select.innerHTML = (accessDevicesCache || [])
    .map((d) => `<option value="${esc(d.id)}">${esc(d.name)}</option>`)
    .join('');
  if (current && (accessDevicesCache || []).some((d) => String(d.id) === current)) {
    select.value = current;
  }
  await loadAccessModesForDevice();
}

async function loadAccessModesForDevice() {
  const id = Number($('access-modes-device').value);
  if (!id) return;
  const resp = await apiRaw(`/api/access/devices/${id}/modes`).catch(() => null);
  if (!resp || !resp.ok) return;
  const modes = await resp.json().catch(() => null);
  if (!modes) return;
  $('access-modes-direction').value = modes.directionMode;
  $('access-modes-card').value = modes.cardMode;
  $('access-modes-compare').value = modes.compareMode;
  $('access-modes-password').checked = !!modes.passwordControl;
  $('access-modes-floor').checked = !!modes.floorControl;
}

async function saveAccessModes() {
  const msg = $('access-modes-msg');
  const id = Number($('access-modes-device').value);
  if (!id) return;
  const resp = await apiRaw(`/api/access/devices/${id}/modes`, {
    method: 'PUT',
    body: JSON.stringify({
      directionMode: $('access-modes-direction').value,
      cardMode: $('access-modes-card').value,
      compareMode: $('access-modes-compare').value,
      passwordControl: $('access-modes-password').checked,
      floorControl: $('access-modes-floor').checked,
    }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  msg.textContent = t('access.modesSave');
}

async function uploadAccessModes() {
  const msg = $('access-modes-msg');
  const id = Number($('access-modes-device').value);
  if (!id) return;
  const resp = await apiRaw(`/api/access/devices/${id}/modes/upload`, { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const body = await resp.json().catch(() => null);
  msg.textContent = body?.message ?? '';
}

/** 出勤記錄與接收排程（§336 門禁重設計 P6 Web）：格式編輯、排程管理、匯入／匯出與出勤彙總。 */
let accessRecordFormats = [];
let accessRecordSchedules = [];
let accessAttendanceDevices = [];

async function loadAccessAttendanceRecords() {
  await loadAccessAttendanceDevices();
  await Promise.all([loadAccessRecordFormats(), loadAccessRecordSchedules(), loadAccessAttendanceSummary()]);
}

async function loadAccessAttendanceDevices() {
  const resp = await apiRaw('/api/access/devices').catch(() => null);
  if (!resp || !resp.ok) {
    return;
  }
  accessAttendanceDevices = await resp.json().catch(() => []) ?? [];
  fillAccessDeviceSelect($('access-schedule-device'), true);
  fillAccessDeviceSelect($('access-record-device'), false);
}

function fillAccessDeviceSelect(select, allowEmpty) {
  if (!select) return;
  const current = select.value;
  select.innerHTML = '';
  if (allowEmpty) {
    const none = document.createElement('option');
    none.value = '';
    none.textContent = '—';
    select.appendChild(none);
  }
  for (const d of accessAttendanceDevices || []) {
    const option = document.createElement('option');
    option.value = String(d.id);
    option.textContent = d.name;
    select.appendChild(option);
  }
  if (current && (accessAttendanceDevices || []).some((d) => String(d.id) === current)) {
    select.value = current;
  }
}

function fillAccessFormatSelect(select) {
  if (!select) return;
  const current = select.value;
  select.innerHTML = '';
  const none = document.createElement('option');
  none.value = '';
  none.textContent = t('access.recordFormatDefault');
  select.appendChild(none);
  for (const f of accessRecordFormats || []) {
    const option = document.createElement('option');
    option.value = String(f.id);
    option.textContent = f.name;
    if (f.isDefault) option.selected = true;
    select.appendChild(option);
  }
  if (current && (accessRecordFormats || []).some((f) => String(f.id) === current)) {
    select.value = current;
  }
}

async function loadAccessRecordFormats() {
  const msg = $('access-format-msg');
  const resp = await apiRaw('/api/access/record-formats').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  accessRecordFormats = await resp.json().catch(() => []) ?? [];
  $('access-format-rows').querySelector('tbody').innerHTML = (accessRecordFormats || [])
    .map((f) => `<tr><td>${esc(f.name)}</td><td>${esc(f.delimiter)}</td><td>${esc(f.fieldOrder)}</td><td>${esc(f.dateFormat)}</td><td>${esc(f.isDefault ? '✓' : '')}</td><td><button type="button" data-access-format-delete="${esc(f.id)}">${esc(t('access.recordFormatDelete'))}</button></td></tr>`)
    .join('');
  fillAccessFormatSelect($('access-schedule-format'));
  fillAccessFormatSelect($('access-record-format'));
  msg.textContent = (accessRecordFormats || []).length === 0 ? t('access.recordFormatEmpty') : '';
}

async function saveAccessRecordFormat() {
  const msg = $('access-format-msg');
  const resp = await apiRaw('/api/access/record-formats', {
    method: 'POST',
    body: JSON.stringify({
      name: $('access-format-name').value.trim(),
      delimiter: $('access-format-delimiter').value,
      fieldOrder: $('access-format-fields').value.trim(),
      dateFormat: $('access-format-date').value.trim(),
      isDefault: $('access-format-default').checked,
    }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  $('access-format-name').value = '';
  msg.textContent = t('access.recordFormatSaved');
  await loadAccessRecordFormats();
}

async function deleteAccessRecordFormat(id) {
  const msg = $('access-format-msg');
  const resp = await apiRaw(`/api/access/record-formats/${id}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  await loadAccessRecordFormats();
}

async function loadAccessRecordSchedules() {
  const msg = $('access-schedule-msg');
  const resp = await apiRaw('/api/access/record-schedules').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  accessRecordSchedules = await resp.json().catch(() => []) ?? [];
  const deviceName = (id) => (accessAttendanceDevices || []).find((d) => d.id === id)?.name ?? '—';
  $('access-schedule-rows').querySelector('tbody').innerHTML = (accessRecordSchedules || [])
    .map((s) => `<tr><td>${esc(s.deviceId == null ? '—' : deviceName(s.deviceId))}</td><td>${esc(s.intervalMinutes)}</td><td>${esc(s.enabled ? '✓' : '')}</td><td>${esc(s.lastRunUtc ?? '—')}</td><td>${esc(s.lastStatus || '—')}</td><td><button type="button" data-access-schedule-run="${esc(s.id)}">${esc(t('access.scheduleRun'))}</button> <button type="button" data-access-schedule-delete="${esc(s.id)}">${esc(t('access.scheduleDelete'))}</button></td></tr>`)
    .join('');
  msg.textContent = (accessRecordSchedules || []).length === 0 ? t('access.recordScheduleEmpty') : '';
}

async function saveAccessRecordSchedule() {
  const msg = $('access-schedule-msg');
  const deviceValue = $('access-schedule-device').value;
  const formatValue = $('access-schedule-format').value;
  const resp = await apiRaw('/api/access/record-schedules', {
    method: 'POST',
    body: JSON.stringify({
      deviceId: deviceValue ? Number(deviceValue) : null,
      formatId: formatValue ? Number(formatValue) : null,
      intervalMinutes: Number($('access-schedule-interval').value),
      enabled: $('access-schedule-enabled').checked,
    }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  msg.textContent = t('access.scheduleSaved');
  await loadAccessRecordSchedules();
}

async function runAccessRecordSchedule(id) {
  const msg = $('access-schedule-msg');
  const resp = await apiRaw(`/api/access/record-schedules/${id}/run`, {
    method: 'POST',
    body: JSON.stringify({}),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const result = await resp.json().catch(() => null);
  msg.textContent = t('access.scheduleRan', { status: result?.status ?? '', count: result?.imported ?? 0 });
  await Promise.all([loadAccessRecordSchedules(), loadAccessAttendanceSummary()]);
}

async function deleteAccessRecordSchedule(id) {
  const msg = $('access-schedule-msg');
  const resp = await apiRaw(`/api/access/record-schedules/${id}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  await loadAccessRecordSchedules();
}

async function loadAccessAttendanceSummary() {
  const msg = $('access-attendance-summary-msg');
  const resp = await apiRaw('/api/access/login-records/attendance?limit=200').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const rows = await resp.json().catch(() => []) ?? [];
  $('access-attendance-rows').querySelector('tbody').innerHTML = (rows || [])
    .map((r) => `<tr><td>${esc(r.cardNo)}</td><td>${esc(r.date)}</td><td>${esc(r.inCount)}</td><td>${esc(r.outCount)}</td><td>${esc(r.firstInUtc ?? '—')}</td><td>${esc(r.lastOutUtc ?? '—')}</td></tr>`)
    .join('');
  msg.textContent = (rows || []).length === 0
    ? t('access.attendanceEmpty')
    : t('access.attendanceSummaryLoaded', { count: rows.length });
}

async function importAccessRecords() {
  const msg = $('access-record-io-msg');
  const deviceId = Number($('access-record-device').value);
  if (!deviceId) {
    msg.textContent = t('access.recordNeedDevice');
    return;
  }
  const formatValue = $('access-record-format').value;
  const resp = await apiRaw('/api/access/login-records/import', {
    method: 'POST',
    body: JSON.stringify({
      deviceId,
      formatId: formatValue ? Number(formatValue) : null,
      text: $('access-record-import-text').value,
    }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const body = await resp.json().catch(() => null);
  msg.textContent = t('access.recordImported', { count: body?.imported ?? 0 });
  await loadAccessAttendanceSummary();
}

async function exportAccessRecords() {
  const msg = $('access-record-io-msg');
  const params = new URLSearchParams();
  const deviceValue = $('access-record-device').value;
  const formatValue = $('access-record-format').value;
  if (deviceValue) params.set('deviceId', deviceValue);
  if (formatValue) params.set('formatId', formatValue);
  const resp = await apiRaw(`/api/access/login-records/export?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const text = await resp.text();
  $('access-record-export-text').textContent = text;
  msg.textContent = text.trim().length === 0 ? t('access.recordExportEmpty') : '';
}

/** 樓層參數上傳與樓層參數規劃（§338）：需實機封包者回 pending-hardware 佔位。 */
async function loadAccessFloorUpload() {
  const resp = await apiRaw('/api/access/devices').catch(() => null);
  if (!resp || !resp.ok) return;
  const devices = await resp.json().catch(() => []) ?? [];
  const select = $('access-floor-plan-device');
  if (!select) return;
  const current = select.value;
  select.innerHTML = '';
  for (const d of devices || []) {
    const option = document.createElement('option');
    option.value = String(d.id);
    option.textContent = d.name;
    select.appendChild(option);
  }
  if (current && (devices || []).some((d) => String(d.id) === current)) {
    select.value = current;
  }
}

async function uploadAccessFloor(kind) {
  const msg = $('access-floor-upload-msg');
  const resp = await apiRaw(`/api/access/${kind}/upload`, { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const body = await resp.json().catch(() => null);
  msg.textContent = body?.message ?? '';
}

async function applyAccessFloorPlan() {
  const msg = $('access-floor-plan-msg');
  const deviceId = Number($('access-floor-plan-device').value);
  if (!deviceId) {
    msg.textContent = t('access.recordNeedDevice');
    return;
  }
  const resp = await apiRaw(`/api/access/devices/${deviceId}/floor-plan/apply`, { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const body = await resp.json().catch(() => null);
  msg.textContent = t('access.floorPlanApplied', {
    status: body?.status ?? '',
    floors: body?.floorCount ?? 0,
    doors: body?.doorCount ?? 0,
  });
}

/** 控制器命令佔位（§339）：逐項走 §333 parameter-apply（pending-hardware，不送硬體）。 */
async function loadAccessDeviceCommands() {
  const resp = await apiRaw('/api/access/devices').catch(() => null);
  if (!resp || !resp.ok) return;
  const devices = await resp.json().catch(() => []) ?? [];
  const select = $('access-device-cmd-device');
  if (!select) return;
  const current = select.value;
  select.innerHTML = '';
  for (const d of devices || []) {
    const option = document.createElement('option');
    option.value = String(d.id);
    option.textContent = d.name;
    select.appendChild(option);
  }
  if (current && (devices || []).some((d) => String(d.id) === current)) {
    select.value = current;
  }
}

async function runAccessDeviceCommand(command) {
  const msg = $('access-device-cmd-msg');
  const deviceId = Number($('access-device-cmd-device').value);
  if (!deviceId) {
    msg.textContent = t('access.recordNeedDevice');
    return;
  }
  const resp = await apiRaw(`/api/access/devices/${deviceId}/parameter-apply`, {
    method: 'POST',
    body: JSON.stringify({ command }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const body = await resp.json().catch(() => null);
  msg.textContent = t('access.deviceCommandResult', {
    command,
    job: body?.job?.id ?? '',
    status: body?.job?.status ?? '',
  });
}

/** 系統健康檢查（§347）：GET /api/health，顯示 DB 大小／磁碟／錄影保留／最近錯誤事件。 */
async function loadAccessHealth() {
  const msg = $('access-health-msg');
  const resp = await apiRaw('/api/health').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const h = await resp.json().catch(() => null);
  if (!h) {
    msg.textContent = t('access.healthFailed');
    return;
  }
  const gb = (bytes) => `${((Number(bytes) || 0) / (1024 * 1024 * 1024)).toFixed(2)} GB`;
  const kb = (bytes) => `${((Number(bytes) || 0) / 1024).toFixed(1)} KB`;
  $('access-health-summary').textContent = t('access.healthSummary', {
    status: h.status ?? '',
    db: kb(h.databaseBytes),
    free: gb(h.disk?.freeBytes ?? 0),
    freePct: Number(h.disk?.freePercent ?? 0).toFixed(1),
    recordings: gb(h.recording?.recordingsBytes ?? 0),
    files: h.recording?.recordingsFiles ?? 0,
    errors: (h.recentErrors || []).length,
  });
  const errors = h.recentErrors || [];
  $('access-health-errors').querySelector('tbody').innerHTML = errors
    .map((e) => `<tr><td>${esc(e.occurredAtUtc)}</td><td>${esc(e.eventType)}</td><td>${esc(e.priority || '—')}</td><td>${esc(e.detail || '—')}</td></tr>`)
    .join('');
  msg.textContent = errors.length === 0
    ? `${t('access.healthErrorsEmpty')} | ${t('access.healthCheckedAt', { time: h.checkedAtUtc ?? '' })}`
    : t('access.healthCheckedAt', { time: h.checkedAtUtc ?? '' });
}

/** 人員／卡片權限（§331 門禁重設計）：整合卡片、人員、樓層權限與個人門禁對應的摘要。 */
async function refreshCardsPermissions() {
  const msg = $('access-cards-permissions-msg');
  const [cardsResp, empResp, floorsResp, personResp] = await Promise.all([
    apiRaw('/api/access/cards').catch(() => null),
    apiRaw('/api/access/employees').catch(() => null),
    apiRaw('/api/access/card-floors').catch(() => null),
    apiRaw('/api/access/person-doors').catch(() => null),
  ]);
  if (!cardsResp || !empResp || !floorsResp || !personResp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!cardsResp.ok || !empResp.ok || !floorsResp.ok || !personResp.ok) {
    msg.textContent = await failureText(!cardsResp.ok ? cardsResp : !empResp.ok ? empResp : !floorsResp.ok ? floorsResp : personResp);
    return;
  }
  const cards = await cardsResp.json().catch(() => []);
  const employees = await empResp.json().catch(() => []);
  const floors = await floorsResp.json().catch(() => []);
  const personDoors = await personResp.json().catch(() => []);
  const empByCard = new Map((employees || []).map((e) => [String(e.cardNo ?? ''), e]));
  const floorCount = new Map();
  for (const f of floors || []) {
    if (f.enabled === false) continue;
    const key = String(f.cardNo ?? '');
    floorCount.set(key, (floorCount.get(key) ?? 0) + 1);
  }
  const personCount = new Map();
  for (const p of personDoors || []) {
    const key = String(p.cardNo ?? '');
    personCount.set(key, (personCount.get(key) ?? 0) + 1);
  }
  $('access-cards-permissions-rows').querySelector('tbody').innerHTML = (cards || [])
    .map((c) => {
      const emp = empByCard.get(String(c.cardNo ?? '')) ?? {};
      return `<tr><td>${esc(c.cardNo)}</td><td>${esc(c.name ?? emp.name ?? '—')}</td><td>${esc(emp.empId ?? '—')}</td><td>${esc(emp.departmentName ?? '—')}</td><td>${esc(String(c.validToUtc ?? '—').slice(0, 10))}</td><td>${esc(c.expiryState ?? 'none')}</td><td>${esc(floorCount.get(String(c.cardNo ?? '')) ?? 0)}</td><td>${esc(personCount.get(String(c.cardNo ?? '')) ?? 0)}</td></tr>`;
    })
    .join('');
  msg.textContent = t('access.recordsLoaded', { count: (cards || []).length });
}

/** 權限群組 TG1–TG10（§331）：群組、成員、門×時段矩陣與上傳佔位。 */
let accessPermissionGroups = [];
let accessPermissionGroupId = null;

function accessPermissionGroupRowHtml(g) {
  return `<tr><td>${esc(g.code)}</td><td>${esc(g.name)}</td><td>${esc(g.floorGroupNo ?? '—')}</td><td>${esc(g.multiDoorOneOut ? '✓' : '—')}</td><td>${esc(g.legal ? '✓' : '—')}</td><td>${esc(g.allTime ? '✓' : '—')}</td><td>${esc(g.memberCount)}</td><td>${esc(g.matrixCount)}</td><td><button type="button" data-access-pg-select="${esc(g.id)}">${esc(t('access.groupSelected'))}</button> <button type="button" data-access-pg-del="${esc(g.id)}">${esc(t('access.delete'))}</button></td></tr>`;
}

async function loadAccessPermissionGroups() {
  const msg = $('access-pg-msg');
  const resp = await apiRaw('/api/access/permission-groups').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  accessPermissionGroups = await resp.json().catch(() => []);
  $('access-permission-groups').querySelector('tbody').innerHTML = accessPermissionGroups.map(accessPermissionGroupRowHtml).join('');
  msg.textContent = t('access.recordsLoaded', { count: accessPermissionGroups.length });
  if (accessPermissionGroupId !== null && accessPermissionGroups.some((g) => g.id === accessPermissionGroupId)) {
    await selectAccessPermissionGroup(accessPermissionGroupId);
  }
}

async function addAccessPermissionGroup() {
  const msg = $('access-pg-msg');
  const body = {
    code: $('access-pg-code').value.trim(),
    name: $('access-pg-name').value.trim(),
    floorGroupNo: $('access-pg-floor').value.trim() || null,
    multiDoorOneOut: $('access-pg-multi').checked,
    legal: $('access-pg-legal').checked,
    allTime: $('access-pg-alltime').checked,
  };
  const resp = await apiRaw('/api/access/permission-groups', { method: 'POST', body: JSON.stringify(body) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  $('access-pg-code').value = '';
  $('access-pg-name').value = '';
  await loadAccessPermissionGroups();
}

async function deleteAccessPermissionGroup(id) {
  const resp = await apiRaw(`/api/access/permission-groups/${id}`, { method: 'DELETE' }).catch(() => null);
  if (!resp || !resp.ok) {
    $('access-pg-msg').textContent = resp ? await failureText(resp) : t('state.disconnected');
    return;
  }
  if (accessPermissionGroupId === id) accessPermissionGroupId = null;
  await loadAccessPermissionGroups();
}

async function selectAccessPermissionGroup(id) {
  accessPermissionGroupId = id;
  const group = accessPermissionGroups.find((g) => g.id === id);
  $('access-pg-selected').textContent = group ? `${group.code} ${group.name}` : '—';
  await Promise.all([loadAccessPermissionGroupMembers(id), loadAccessPermissionGroupMatrix(id)]);
}

async function loadAccessPermissionGroupMembers(id) {
  const resp = await apiRaw(`/api/access/permission-groups/${id}/members`).catch(() => null);
  if (!resp || !resp.ok) return;
  const members = await resp.json().catch(() => []);
  $('access-pg-members').querySelector('tbody').innerHTML = (members || [])
    .map((m) => `<tr><td>${esc(m.cardNo)}</td><td>${esc(m.employeeNo ?? '—')}</td><td>${esc(m.name ?? '—')}</td><td>${esc(m.department ?? '—')}</td><td><button type="button" data-access-pg-member-remove="${esc(m.cardNo)}">${esc(t('access.delete'))}</button></td></tr>`)
    .join('');
}

async function addAccessPermissionGroupMember() {
  const msg = $('access-pg-member-msg');
  if (accessPermissionGroupId === null) {
    msg.textContent = t('access.recordsEmpty');
    return;
  }
  const body = {
    cardNo: $('access-pg-member-card').value.trim(),
    employeeNo: $('access-pg-member-emp').value.trim() || null,
    name: $('access-pg-member-name').value.trim() || null,
    department: $('access-pg-member-dept').value.trim() || null,
    password: $('access-pg-member-password').value || null,
  };
  const resp = await apiRaw(`/api/access/permission-groups/${accessPermissionGroupId}/members`, { method: 'POST', body: JSON.stringify(body) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  $('access-pg-member-card').value = '';
  msg.textContent = '';
  await loadAccessPermissionGroupMembers(accessPermissionGroupId);
  await loadAccessPermissionGroups();
}

async function removeAccessPermissionGroupMember(cardNo) {
  if (accessPermissionGroupId === null) return;
  await apiRaw(`/api/access/permission-groups/${accessPermissionGroupId}/members/${encodeURIComponent(cardNo)}`, { method: 'DELETE' }).catch(() => null);
  await loadAccessPermissionGroupMembers(accessPermissionGroupId);
  await loadAccessPermissionGroups();
}

async function loadAccessPermissionGroupMatrix(id) {
  const resp = await apiRaw(`/api/access/permission-groups/${id}/matrix`).catch(() => null);
  const cells = resp && resp.ok ? await resp.json().catch(() => []) : [];
  const enabled = new Set((cells || []).map((c) => `${c.doorNo}:${c.slot}`));
  const rows = [];
  for (let door = 1; door <= 4; door++) {
    const tds = [`<td>${esc(t('access.matrixDoor'))}${door}</td>`];
    for (let slot = 0; slot <= 8; slot++) {
      const key = `${door}:${slot}`;
      tds.push(`<td><input type="checkbox" data-access-pg-cell="${key}" data-door="${door}" data-slot="${slot}" ${enabled.has(key) ? 'checked' : ''} /></td>`);
    }
    rows.push(`<tr>${tds.join('')}</tr>`);
  }
  $('access-pg-matrix').querySelector('tbody').innerHTML = rows.join('');
}

async function toggleAccessPermissionGroupCell(box) {
  if (accessPermissionGroupId === null) return;
  const doorNo = Number(box.dataset.door);
  const slot = Number(box.dataset.slot);
  await apiRaw(`/api/access/permission-groups/${accessPermissionGroupId}/matrix/${doorNo}/${slot}`, {
    method: 'PUT',
    body: JSON.stringify({ enabled: box.checked }),
  }).catch(() => null);
  await loadAccessPermissionGroups();
  await loadAccessPermissionGroupMatrix(accessPermissionGroupId);
}

async function uploadAccessPermissionGroup() {
  const msg = $('access-pg-upload-msg');
  if (accessPermissionGroupId === null) {
    msg.textContent = t('access.recordsEmpty');
    return;
  }
  const resp = await apiRaw(`/api/access/permission-groups/${accessPermissionGroupId}/upload`, { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const body = await resp.json().catch(() => null);
  msg.textContent = body?.message ?? '';
}

/** 記錄查詢（§330 門禁重設計）：共用 /api/access/records/query，回傳含開門狀態與進出狀況的列。 */
function accessRecordOpenStatusLabel(openStatus) {
  return openStatus === 'open' ? t('access.recordOpen') : t('access.recordDenied');
}

function accessRecordDirectionLabel(direction) {
  return direction === 'Out' ? t('access.recordOut') : t('access.recordIn');
}

function accessRecordRowHtml(r) {
  const date = String(r.occurredAtUtc ?? '').replace('T', ' ').slice(0, 19);
  return `<tr><td>${esc(r.employeeName ?? '—')}</td><td>${esc(r.empId ?? '—')}</td><td>${esc(r.cardNo)}</td><td>${esc(date)}</td><td>${esc(r.doorName ?? '—')}</td><td>${esc(accessRecordOpenStatusLabel(r.openStatus))}</td><td>${esc(accessRecordDirectionLabel(r.direction))}</td><td>${esc(r.departmentName ?? '—')}</td></tr>`;
}

async function fetchAccessRecords(params) {
  const query = new URLSearchParams(params);
  const resp = await apiRaw(`/api/access/records/query?${query.toString()}`).catch(() => null);
  if (!resp) {
    return { error: t('state.disconnected') };
  }
  if (!resp.ok) {
    return { error: await failureText(resp) };
  }
  return { result: await resp.json().catch(() => null) };
}

async function loadAccessRecordsQuery() {
  const msg = $('access-records-msg');
  const params = { limit: '100' };
  params.scope = $('access-records-scope')?.value || 'today';
  const card = $('access-records-card')?.value.trim();
  const dept = $('access-records-dept')?.value.trim();
  if (dept) params.departmentId = dept;
  const from = $('access-records-from')?.value;
  const to = $('access-records-to')?.value;
  if (card) params.card = card;
  if (from) params.from = new Date(from).toISOString();
  if (to) params.to = new Date(to).toISOString();
  const out = await fetchAccessRecords(params);
  if (out.error) {
    msg.textContent = out.error;
    return;
  }
  const rows = Array.isArray(out.result?.rows) ? out.result.rows : [];
  $('access-records-rows').querySelector('tbody').innerHTML = rows.map(accessRecordRowHtml).join('');
  msg.textContent = rows.length === 0
    ? t('access.recordsEmpty')
    : t('access.recordsLoaded', { count: rows.length }) + (out.result?.truncated ? t('access.recordsTruncated', { count: rows.length }) : '');
}

let accessMonitorLiveNewCount = 0;

function buildLiveMonitorRow(msg) {
  const tr = document.createElement('tr');
  tr.dataset.accessMonitorRow = String(msg.id);
  const date = String(msg.occurredAtUtc ?? '').replace('T', ' ').slice(0, 19);
  const cells = [
    msg.cardId ?? '',
    '—',
    '—',
    msg.doorId != null ? `#${msg.doorId}` : '—',
    accessRecordOpenStatusLabel(msg.granted ? 'open' : 'denied'),
    accessRecordDirectionLabel(msg.direction),
    date,
    '—',
  ];
  for (const text of cells) {
    const td = document.createElement('td');
    td.textContent = String(text);
    tr.appendChild(td);
  }
  return tr;
}

/** 即時事件進來時直接更新「即時監看」表格與明細（§349），不必等下一次輪詢或手動更新。 */
function applyLiveAccessEvent(msg) {
  const tbody = $('access-monitor-rows')?.querySelector('tbody');
  if (!tbody) return;
  tbody.prepend(buildLiveMonitorRow(msg));
  while (tbody.children.length > 50) {
    tbody.removeChild(tbody.lastElementChild);
  }
  accessMonitorLiveNewCount += 1;
  const msgEl = $('access-monitor-msg');
  if (msgEl) msgEl.textContent = t('access.monitorLiveNew', { count: accessMonitorLiveNewCount });
  const card = $('access-monitor-detail-card');
  if (card) card.textContent = msg.cardId ?? '—';
  const name = $('access-monitor-detail-name');
  if (name) name.textContent = '—';
  const door = $('access-monitor-detail-door');
  if (door) door.textContent = msg.doorId != null ? `#${msg.doorId}` : '—';
  const status = $('access-monitor-detail-status');
  if (status) status.textContent = accessRecordOpenStatusLabel(msg.granted ? 'open' : 'denied');
  const time = $('access-monitor-detail-time');
  if (time) time.textContent = String(msg.occurredAtUtc ?? '').replace('T', ' ').slice(0, 19);
}

async function loadAccessMonitor() {
  const msg = $('access-monitor-msg');
  accessMonitorLiveNewCount = 0;
  const out = await fetchAccessRecords({ scope: 'today', limit: '50' });
  if (out.error) {
    msg.textContent = out.error;
    return;
  }
  const rows = Array.isArray(out.result?.rows) ? out.result.rows : [];
  const tbody = $('access-monitor-rows').querySelector('tbody');
  tbody.innerHTML = rows
    .map((r) => `<tr data-access-monitor-row="${esc(r.eventId)}"><td>${esc(r.cardNo)}</td><td>${esc(r.empId ?? '—')}</td><td>${esc(r.employeeName ?? '—')}</td><td>${esc(r.doorName ?? '—')}</td><td>${esc(accessRecordOpenStatusLabel(r.openStatus))}</td><td>${esc(accessRecordDirectionLabel(r.direction))}</td><td>${esc(String(r.occurredAtUtc ?? '').replace('T', ' ').slice(0, 19))}</td><td>${esc(r.departmentName ?? '—')}</td></tr>`)
    .join('');
  msg.textContent = rows.length === 0 ? t('access.recordsEmpty') : t('access.recordsLoaded', { count: rows.length });
  const first = rows[0];
  $('access-monitor-detail-card').textContent = first ? first.cardNo : '—';
  $('access-monitor-detail-name').textContent = first ? (first.employeeName ?? '—') : '—';
  $('access-monitor-detail-door').textContent = first ? (first.doorName ?? '—') : '—';
  $('access-monitor-detail-status').textContent = first ? accessRecordOpenStatusLabel(first.openStatus) : '—';
  $('access-monitor-detail-time').textContent = first ? String(first.occurredAtUtc ?? '').replace('T', ' ').slice(0, 19) : '—';
}

/** 即時進出記錄輪詢（§345）：接 /api/access/login-records，可切換自動更新（3 秒）並提示新記錄。 */
const ACCESS_MONITOR_LOGIN_POLL_MS = 3000;
let accessMonitorLoginTimer = null;
let accessMonitorLoginPolling = false;
let accessMonitorLoginLastMaxId = 0;

function stopAccessMonitorLoginPolling() {
  accessMonitorLoginPolling = false;
  if (accessMonitorLoginTimer !== null) {
    clearTimeout(accessMonitorLoginTimer);
    accessMonitorLoginTimer = null;
  }
}

function setAccessMonitorLoginPolling(enabled) {
  stopAccessMonitorLoginPolling();
  const msg = $('access-monitor-login-msg');
  if (enabled) {
    accessMonitorLoginPolling = true;
    accessMonitorLoginTimer = setTimeout(runAccessMonitorLoginPoll, ACCESS_MONITOR_LOGIN_POLL_MS);
    if (msg) {
      msg.textContent = t('access.monitorLoginPollingOn', { seconds: ACCESS_MONITOR_LOGIN_POLL_MS / 1000 });
    }
  } else if (msg) {
    msg.textContent = t('access.monitorLoginPollingOff');
  }
}

async function runAccessMonitorLoginPoll() {
  if (!accessMonitorLoginPolling) return;
  await loadAccessMonitorLogin();
  if (!accessMonitorLoginPolling) return;
  accessMonitorLoginTimer = setTimeout(runAccessMonitorLoginPoll, ACCESS_MONITOR_LOGIN_POLL_MS);
}

async function loadAccessMonitorLogin() {
  const msg = $('access-monitor-login-msg');
  const resp = await apiRaw('/api/access/login-records?limit=50').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = await failureText(resp);
    return;
  }
  const rows = await resp.json().catch(() => []) ?? [];
  $('access-monitor-login-rows').querySelector('tbody').innerHTML = (rows || [])
    .map((r) => `<tr><td>${esc(r.occurredAtUtc)}</td><td>${esc(r.cardNo)}</td><td>${esc(r.direction)}</td><td>${esc(r.doorNo ?? '—')}</td></tr>`)
    .join('');
  const maxId = (rows || []).reduce((acc, r) => Math.max(acc, Number(r.id) || 0), 0);
  const fresh = accessMonitorLoginLastMaxId > 0
    ? (rows || []).filter((r) => Number(r.id) > accessMonitorLoginLastMaxId).length
    : 0;
  accessMonitorLoginLastMaxId = Math.max(accessMonitorLoginLastMaxId, maxId);
  if (fresh > 0) {
    msg.textContent = t('access.monitorLoginNew', { count: fresh });
  } else if ((rows || []).length === 0) {
    msg.textContent = t('access.monitorLoginEmpty');
  } else {
    msg.textContent = t('access.monitorLoginLoaded', { count: (rows || []).length });
  }
}

/** 門禁總覽（§178）：控制器／門線上數、作用中互鎖、緊急全開、自動開門中、卡片到期、今日放行／拒絕。 */
async function refreshAccessOverview() {
  const msg = $('access-overview-msg');
  const resp = await apiRaw('/api/access/overview').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.ovFailed', { reason: await failureText(resp) });
    return;
  }
  const o = await resp.json().catch(() => null);
  if (!o) {
    return;
  }
  $('access-ov-devices').textContent = t('access.ovOnlineValue', { online: o.devicesOnline ?? 0, total: o.devices ?? 0 });
  $('access-ov-doors').textContent = t('access.ovOnlineValue', { online: o.doorsOnline ?? 0, total: o.doors ?? 0 });
  $('access-ov-interlock').textContent = String(o.activeInterlocks ?? 0);
  $('access-ov-emergency').textContent = String(o.activeEmergencyReleases ?? 0);
  $('access-ov-autoopen').textContent = String(o.autoOpenActive ?? 0);
  $('access-ov-cards').textContent = t('access.ovCardsValue', { expiring: o.cardsExpiringSoon ?? 0, expired: o.cardsExpired ?? 0 });
  $('access-ov-today').textContent = t('access.ovTodayValue', { granted: o.grantedToday ?? 0, denied: o.deniedToday ?? 0 });
  msg.textContent = t('access.ovLoaded');
}

/** 互鎖狀態（§178）：哪個互鎖門組目前有門開著（剩餘秒），供互鎖表狀態欄顯示。 */
async function refreshAccessInterlockStatus() {
  const resp = await apiRaw('/api/access/interlock-status').catch(() => null);
  if (!resp || !resp.ok) {
    return;
  }
  const body = await resp.json().catch(() => null);
  const map = {};
  for (const g of body?.groups ?? []) {
    map[g.groupId] = { active: !!g.active, remainingSeconds: g.remainingSeconds ?? 0 };
  }
  accessInterlockState = map;
  renderAccessInterlockGroups();
}

function renderAccessInterlockGroups() {
  $('access-interlocks').querySelector('tbody').innerHTML = accessInterlockGroups
    .map((g) => {
      const members = (g.doorIds ?? []).map((id) => accessDoorName(id)).join(', ');
      const state = accessInterlockState[g.id];
      const stateText = state?.active ? t('access.interlockActive', { seconds: state.remainingSeconds }) : '—';
      return `<tr><td>${esc(g.id)}</td><td>${esc(g.name)}</td><td>${esc(members || '—')}</td><td>${esc(stateText)}</td><td><button type="button" data-access-interlock-del="${esc(g.id)}">${tx('access.delete')}</button></td></tr>`;
    })
    .join('');
  fillAccessInterlockSelects();
  fillAccessEmergencyGroupSelect();
}

async function refreshAccessInterlockGroups() {
  const msg = $('access-interlock-msg');
  const resp = await apiRaw('/api/access/interlock-groups').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  accessInterlockGroups = await resp.json();
  renderAccessInterlockGroups();
  msg.textContent = t('access.interlocksLoaded', { count: accessInterlockGroups.length });
}

async function addAccessInterlockGroup(event) {
  event.preventDefault();
  const msg = $('access-interlock-msg');
  const name = $('access-interlock-name').value.trim();
  if (!name) {
    msg.textContent = t('access.interlockNeedName');
    return;
  }
  const resp = await apiRaw('/api/access/interlock-groups', {
    method: 'POST',
    body: JSON.stringify({ name }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.interlockFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  $('access-interlock-name').value = '';
  await refreshAccessInterlockGroups();
  $('access-interlock-msg').textContent = t('access.interlockAdded');
}

async function deleteAccessInterlockGroup(id) {
  const msg = $('access-interlock-msg');
  const resp = await apiRaw(`/api/access/interlock-groups/${id}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.interlockFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  await refreshAccessInterlockGroups();
  msg.textContent = t('access.interlockDeleted');
}

async function addAccessInterlockDoor(event) {
  event.preventDefault();
  const msg = $('access-interlock-door-msg');
  const groupId = Number($('access-interlock-group-select').value);
  const doorId = Number($('access-interlock-door-select').value);
  if (!groupId || !doorId) {
    msg.textContent = t('access.interlockNeedGroup');
    return;
  }
  const resp = await apiRaw(`/api/access/interlock-groups/${groupId}/doors`, {
    method: 'POST',
    body: JSON.stringify({ doorId }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.interlockFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  await refreshAccessInterlockGroups();
  msg.textContent = t('access.interlockDoorAdded');
}

let accessEmergencyActive = [];

function accessInterlockGroupName(id) {
  const group = accessInterlockGroups.find((g) => g.id === id);
  return group ? group.name : `#${id}`;
}

function fillAccessEmergencyGroupSelect() {
  const select = $('access-emergency-group');
  if (!select) {
    return;
  }
  const current = select.value;
  select.innerHTML = accessInterlockGroups
    .map((g) => `<option value="${esc(g.id)}">${esc(g.name)}</option>`)
    .join('');
  if (current !== '') {
    select.value = current;
  }
}

/** 緊急全開範圍文字（§169）：all＝全部門、group＝互鎖門組。 */
function accessEmergencyScopeLabel(scope) {
  return scope === 'group' ? t('access.emergencyScopeGroup') : t('access.emergencyScopeAll');
}

function renderAccessEmergencyActive() {
  $('access-emergency-active').querySelector('tbody').innerHTML = accessEmergencyActive
    .map((r) => {
      const group = r.groupId == null ? '—' : accessInterlockGroupName(r.groupId);
      return `<tr><td>${esc(r.id)}</td><td>${esc(accessEmergencyScopeLabel(r.scope))}</td><td>${esc(group)}</td><td>${esc(formatAuditTime(r.triggeredUtc))}</td><td>${esc(r.source)}</td><td><button type="button" data-access-emergency-release="${esc(r.id)}">${tx('access.emergencyRelease')}</button></td></tr>`;
    })
    .join('');
  fillAccessEmergencyGroupSelect();
}

async function refreshAccessEmergencyActive() {
  const msg = $('access-emergency-msg');
  const resp = await apiRaw('/api/access/emergency').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.emergencyFailed', { reason: await failureText(resp) });
    return;
  }
  accessEmergencyActive = await resp.json();
  renderAccessEmergencyActive();
  msg.textContent = accessEmergencyActive.length
    ? t('access.emergencyLoaded', { count: accessEmergencyActive.length })
    : t('access.emergencyNone');
}

/** 觸發緊急全開（§169）：scope=all 或 group（需選互鎖門組）；成功顯示開了幾道門。 */
async function triggerAccessEmergency(event) {
  event.preventDefault();
  const msg = $('access-emergency-msg');
  const scope = $('access-emergency-scope').value === 'group' ? 'group' : 'all';
  const groupId = scope === 'group' ? Number($('access-emergency-group').value) : null;
  if (scope === 'group' && !groupId) {
    msg.textContent = t('access.emergencyNeedGroup');
    return;
  }
  const resp = await apiRaw('/api/access/emergency', {
    method: 'POST',
    body: JSON.stringify({ scope, groupId }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.emergencyFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  const body = await resp.json().catch(() => null);
  await refreshAccessEmergencyActive();
  $('access-emergency-msg').textContent = body?.alreadyActive
    ? t('access.emergencyAlreadyActive', { id: body.releaseId })
    : t('access.emergencyDone', { opened: body?.opened ?? 0, doors: body?.doors ?? 0, failed: body?.failed ?? 0 });
}

/** 解除緊急全開（§169）：releaseId=null 解除全部作用中。 */
async function releaseAccessEmergency(releaseId) {
  const msg = $('access-emergency-msg');
  const resp = await apiRaw('/api/access/emergency/release', {
    method: 'POST',
    body: JSON.stringify(releaseId == null ? {} : { releaseId }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.emergencyFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  const body = await resp.json().catch(() => null);
  await refreshAccessEmergencyActive();
  $('access-emergency-msg').textContent = t('access.emergencyReleased', { count: body?.released ?? 0 });
}

async function removeAccessInterlockDoor(groupId, doorId) {
  const msg = $('access-interlock-door-msg');
  const resp = await apiRaw(`/api/access/interlock-groups/${groupId}/doors/${doorId}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.interlockFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  await refreshAccessInterlockGroups();
  msg.textContent = t('access.interlockDoorRemoved');
}

let pendingAccessEventDoor = '';

function fillAccessEventDoorSelect() {
  const select = $('access-events-door');
  if (!select) {
    return;
  }
  const current = select.value;
  select.innerHTML = `<option value="">${esc(t('access.eventsAllDoors'))}</option>` + accessDoors
    .map((d) => `<option value="${esc(d.id)}">${esc(d.name)}</option>`)
    .join('');
  if (current !== '') {
    select.value = current;
  }
  if (pendingAccessEventDoor) {
    const wanted = pendingAccessEventDoor;
    pendingAccessEventDoor = '';
    if ([...select.options].some((option) => option.value === wanted)) {
      select.value = wanted;
      fire(refreshAccessEvents());
    }
  }
}

/** 控制器原始回應轉十六進位（§163）：UTF-8 位元組逐個補零成兩位大寫 hex，以空白分隔。 */
function rawHex(raw) {
  if (!raw) {
    return '';
  }
  const bytes = new TextEncoder().encode(String(raw));
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0').toUpperCase()).join(' ');
}

function renderAccessEvents() {
  $('access-events').querySelector('tbody').innerHTML = accessEvents
    .map((e) => {
      const raw = rawHex(e.raw);
      return `<tr><td>${esc(formatAuditTime(e.occurredAtUtc))}</td><td>${esc(accessDoorName(e.doorId))}</td><td>${esc(e.cardId)}</td><td>${esc(e.direction)}</td><td>${tx(e.granted ? 'access.eventsGrantedYes' : 'access.eventsGrantedNo')}</td><td>${esc(e.reason || '—')}</td><td title="${esc(e.raw)}">${esc(raw || '—')}</td></tr>`;
    })
    .join('');
}

/** 刷卡記錄查詢條件（§163）：時間轉 UTC ISO、門/卡號/放行/上限照 API 參數名。 */
function accessEventsQuery() {
  const params = new URLSearchParams();
  const from = $('access-events-from').value;
  const to = $('access-events-to').value;
  if (from) params.set('from', new Date(from).toISOString());
  if (to) params.set('to', new Date(to).toISOString());
  const doorId = $('access-events-door').value;
  if (doorId !== '') params.set('doorId', doorId);
  const card = $('access-events-card').value.trim();
  if (card) params.set('card', card);
  const granted = $('access-events-granted').value;
  if (granted !== '') params.set('granted', granted);
  const limit = Number($('access-events-limit').value || '100');
  params.set('limit', String(Number.isInteger(limit) && limit > 0 ? Math.min(limit, 500) : 100));
  return params.toString();
}

async function refreshAccessEvents() {
  const msg = $('access-events-msg');
  const resp = await apiRaw(`/api/door/events?${accessEventsQuery()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.eventsFailed', { reason: await failureText(resp) });
    return;
  }
  accessEvents = await resp.json();
  renderAccessEvents();
  msg.textContent = accessEvents.length
    ? t('access.eventsLoaded', { count: accessEvents.length })
    : t('access.eventsEmpty');
}

function csvField(value) {
  const text = String(value ?? '');
  return /[",\r\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
}

/** 深連結條件摘要（§308）：把 params 排成檔名可用的短字串；無條件回空字串。 */
function deepLinkFileSummary(params) {
  const parts = [];
  const push = (label, value) => {
    if (value !== null && value !== undefined && value !== '') {
      parts.push(`${label}-${value}`);
    }
  };
  push('src', params.get('source'));
  push('q', params.get('q'));
  push('card', params.get('card'));
  push('door', params.get('doorId'));
  push('granted', params.get('granted'));
  const from = params.get('from');
  if (from) {
    push('from', String(from).slice(0, 16).replace(/[:T]/g, ''));
  }
  const to = params.get('to');
  if (to) {
    push('to', String(to).slice(0, 16).replace(/[:T]/g, ''));
  }
  return parts.join('_').replace(/[^A-Za-z0-9_-]+/g, '-');
}

/** 匯出時間戳（§309）：檔名用 YYYYMMDD-HHMMSS（本地時間），避免同名覆蓋。 */
function exportTimestamp(now = new Date()) {
  const pad = (n) => String(n).padStart(2, '0');
  return `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}-${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`;
}

const EXPORT_STAMP_KEY = 'helivms.export.timestamp';

/** 匯出檔名時間戳開關（§314）：預設開；狀態記在 localStorage。 */
function exportStampEnabled() {
  try {
    return window.localStorage.getItem(EXPORT_STAMP_KEY) !== '0';
  } catch {
    return true;
  }
}

/** 切換匯出檔名時間戳（§314）：寫入 localStorage 並同步核取方塊與狀態文字。 */
function setExportStamp(enabled) {
  try {
    window.localStorage.setItem(EXPORT_STAMP_KEY, enabled ? '1' : '0');
  } catch {
    /* 儲存不可用時忽略：本次仍生效 */
  }
  const box = $('settings-export-stamp');
  if (box) {
    box.checked = Boolean(enabled);
  }
  renderExportStampState();
  fire(persistExportPreferences());
}

/** 設定中心「匯出設定」時間戳狀態（§314）：顯示目前是否在檔名加時間戳。 */
function renderExportStampState() {
  const state = $('settings-export-stamp-state');
  if (!state) {
    return;
  }
  state.textContent = exportStampEnabled()
    ? t('settings.exportStampOn')
    : t('settings.exportStampOff');
}

/** 匯出檔名（§308／§309／§314）：檔名帶深連結條件摘要與時間戳；時間戳開關關閉時不加。 */
function exportFileName(base, params, stamp = '') {
  const summary = deepLinkFileSummary(params);
  const parts = [base];
  if (summary) {
    parts.push(summary);
  }
  if (stamp && exportStampEnabled()) {
    parts.push(stamp);
  }
  return `${parts.join('-')}.csv`;
}

/** 其他 CSV 檔名（§314）：時間戳開關開啟時在檔名後加 YYYYMMDD-HHMMSS。 */
function stampedCsvName(base) {
  return exportStampEnabled() ? `${base}-${exportTimestamp()}.csv` : `${base}.csv`;
}

/** 伺服器提供檔名（§315）：時間戳開關開啟時在副檔名前插入 YYYYMMDD-HHMMSS。 */
function stampedFileName(name) {
  if (!exportStampEnabled()) {
    return name;
  }
  const dot = name.lastIndexOf('.');
  const base = dot > 0 ? name.slice(0, dot) : name;
  const ext = dot > 0 ? name.slice(dot) : '';
  return `${base}-${exportTimestamp()}${ext}`;
}

const EXPORT_COMMENT_KEY = 'helivms.export.comment';

/** 匯出 CSV 首行註解開關（§312）：預設開；狀態記在 localStorage。 */
function exportCommentEnabled() {
  try {
    return window.localStorage.getItem(EXPORT_COMMENT_KEY) !== '0';
  } catch {
    return true;
  }
}

/** 切換匯出首行註解（§312）：寫入 localStorage 並同步兩個核取方塊。 */
function setExportComment(enabled) {
  try {
    window.localStorage.setItem(EXPORT_COMMENT_KEY, enabled ? '1' : '0');
  } catch {
    /* 儲存不可用時忽略：本次仍生效 */
  }
  for (const id of ['access-events-comment', 'events-comment', 'settings-export-comment']) {
    const box = $(id);
    if (box) {
      box.checked = Boolean(enabled);
    }
  }
  renderExportCommentState();
  fire(persistExportPreferences());
}

/** 套用後端回傳的匯出偏好（§316）：寫回 localStorage 並同步核取方塊與狀態文字，不反向打 API。 */
function applyExportPreferences(commentEnabled, stampEnabled) {
  try {
    window.localStorage.setItem(EXPORT_COMMENT_KEY, commentEnabled ? '1' : '0');
    window.localStorage.setItem(EXPORT_STAMP_KEY, stampEnabled ? '1' : '0');
  } catch {
    /* 儲存不可用時忽略：本次仍生效 */
  }
  for (const id of ['access-events-comment', 'events-comment', 'settings-export-comment']) {
    const box = $(id);
    if (box) {
      box.checked = Boolean(commentEnabled);
    }
  }
  const stampBox = $('settings-export-stamp');
  if (stampBox) {
    stampBox.checked = Boolean(stampEnabled);
  }
  renderExportCommentState();
  renderExportStampState();
}

/** 把兩個匯出偏好寫回後端 /api/config（§316）：Web 與桌面共用 app_settings 的 export.* 設定鍵。 */
async function persistExportPreferences() {
  const resp = await apiRaw('/api/config', {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      exportCommentHeader: exportCommentEnabled(),
      exportFilenameTimestamp: exportStampEnabled(),
    }),
  }).catch(() => null);
  return Boolean(resp && resp.ok);
}

/** 設定中心「匯出設定」目前狀態（§313）：顯示首行註解開關是否開啟。 */
function renderExportCommentState() {
  const state = $('settings-export-comment-state');
  if (!state) {
    return;
  }
  state.textContent = exportCommentEnabled()
    ? t('settings.exportCommentOn')
    : t('settings.exportCommentOff');
}

/** CSV 首行註解（§309／§310／§311／§312）：整行套 csvField() 做 RFC 4180 跳脫（逗號／引號／換行），無條件時仍輸出連結與匯出時間。 */
function csvConditionsLine(params, exportedAt) {
  const summary = deepLinkFileSummary(params);
  const link = window.location.href;
  const parts = [];
  if (summary) {
    parts.push(t('export.conditionsLine', { summary }));
  }
  parts.push(t('export.deepLinkLine', { url: link }));
  if (exportedAt) {
    parts.push(t('export.exportedAtLine', { time: exportedAt }));
  }
  return csvField(`# ${parts.join(' · ')}`);
}

/** 為伺服器產生的 CSV 加上首行註解（§313）：開關關閉時原樣回傳。 */
function withCsvComment(text, params = new URLSearchParams()) {
  if (!exportCommentEnabled()) {
    return text;
  }
  const comment = csvConditionsLine(params, formatAuditTime(new Date().toISOString()));
  return comment ? `${comment}\r\n${text}` : text;
}

/** 刷卡記錄 CSV（§163）：欄位順序與表格一致，原始回應輸出 hex。 */
function accessEventsCsv() {
  return accessEventsCsvFor(accessEvents);
}

/** 指定列的刷卡記錄 CSV（§358）：供「匯出表格列／匯出未讀事件」共用。 */
function accessEventsCsvFor(rows) {
  const header = [
    t('access.eventsTime'),
    t('access.eventsDoor'),
    t('access.cardNo'),
    t('access.eventsDirection'),
    t('access.eventsGranted'),
    t('access.eventsReason'),
    t('access.eventsRaw'),
  ];
  const lines = [header.map(csvField).join(',')];
  for (const e of rows) {
    lines.push([
      formatAuditTime(e.occurredAtUtc),
      accessDoorName(e.doorId),
      e.cardId,
      e.direction,
      t(e.granted ? 'access.eventsGrantedYes' : 'access.eventsGrantedNo'),
      e.reason,
      rawHex(e.raw),
    ].map(csvField).join(','));
  }
  const conditions = exportCommentEnabled()
    ? csvConditionsLine(accessEventsFormParams(), formatAuditTime(new Date().toISOString()))
    : '';
  if (conditions) {
    lines.unshift(conditions);
  }
  return lines.join('\r\n');
}

/** 匯出範圍下拉記憶（§359）：讀取上次選擇（只認 rows／unread，其餘一律 rows）。 */
function restoreAccessEventsExportScope() {
  const scopeEl = $('access-events-export-scope');
  if (!scopeEl) return;
  try {
    scopeEl.value = window.localStorage.getItem(ACCESS_EXPORT_SCOPE_KEY) === 'unread' ? 'unread' : 'rows';
  } catch {
    scopeEl.value = 'rows';
  }
}

/** 匯出範圍下拉記憶（§359）：選擇變更時寫入 localStorage。 */
function saveAccessEventsExportScope() {
  const scopeEl = $('access-events-export-scope');
  if (!scopeEl) return;
  try {
    window.localStorage.setItem(ACCESS_EXPORT_SCOPE_KEY, scopeEl.value === 'unread' ? 'unread' : 'rows');
  } catch {
    // 無痕模式或配額已滿時忽略。
  }
}

/** 目前可見的 CSV 匯出鈕（§360）：依 DOM 順序找第一個不在 hidden 區塊內的 [data-csv-export]。 */
function visibleCsvExportButton() {
  for (const btn of document.querySelectorAll('[data-csv-export]')) {
    if (!btn.closest('[hidden]')) return btn;
  }
  return null;
}

/** CSV 匯出快速鍵（§359–§360）：Ctrl+Shift+E 觸發目前可見區塊的匯出鈕（刷卡記錄／卡片／訪客／稽核等）。 */
function onCsvExportShortcut(ev) {
  if (!ev.ctrlKey || !ev.shiftKey || (ev.key !== 'E' && ev.key !== 'e')) return;
  const btn = visibleCsvExportButton();
  if (!btn) return;
  ev.preventDefault();
  btn.click();
}

/** 刷卡記錄筆數上限記憶（§372）：讀取上次輸入（1–500 的整數，其餘保留預設 100）。 */
function restoreAccessEventsLimit() {
  const input = $('access-events-limit');
  if (!input) return;
  try {
    const stored = Number(window.localStorage.getItem(ACCESS_EVENTS_LIMIT_KEY));
    if (Number.isFinite(stored) && stored >= 1 && stored <= 500) input.value = String(Math.floor(stored));
  } catch {
    // 無痕模式或配額已滿時忽略，維持預設值。
  }
}

/** 刷卡記錄筆數上限記憶（§372）：變更時寫入 localStorage（只記 1–500）。 */
function saveAccessEventsLimit() {
  const input = $('access-events-limit');
  if (!input) return;
  const value = Number(input.value);
  if (!Number.isFinite(value) || value < 1 || value > 500) return;
  try {
    window.localStorage.setItem(ACCESS_EVENTS_LIMIT_KEY, String(Math.floor(value)));
  } catch {
    // 同上。
  }
}

/** 刷卡記錄匯出前檢查（§357）：表格列數、暫停期間未讀數與檔名後綴（有未讀時附 pausedN）。 */
function accessEventsExportPrecheck() {
  const scopeEl = $('access-events-export-scope');
  const scope = scopeEl && scopeEl.value === 'unread' ? 'unread' : 'rows';
  const rows = (scope === 'unread' ? accessEventsUnread : accessEvents).length;
  const unread = accessEventsLivePaused ? accessEventsLiveCount : 0;
  return { scope, rows, unread, suffix: unread > 0 ? `paused${unread}` : '' };
}

function exportAccessEventsCsv() {
  const msg = $('access-events-msg');
  const hint = $('access-events-export-hint');
  const precheck = accessEventsExportPrecheck();
  if (precheck.rows === 0) {
    if (hint) hint.textContent = '';
    msg.textContent = precheck.scope === 'unread' ? t('access.eventsExportUnreadEmpty') : t('access.eventsEmpty');
    return;
  }
  if (hint) {
    hint.textContent = precheck.scope === 'unread'
      ? t('access.eventsExportHintUnread', { rows: precheck.rows })
      : (precheck.unread > 0
        ? t('access.eventsExportPausedHint', { rows: precheck.rows, count: precheck.unread })
        : t('access.eventsExportHint', { rows: precheck.rows }));
  }
  const exportRows = precheck.scope === 'unread' ? accessEventsUnread : accessEvents;
  const blob = new Blob([`\uFEFF${accessEventsCsvFor(exportRows)}`], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = exportFileName('access-events', accessEventsFormParams(), exportTimestamp());
  if (precheck.scope === 'unread') {
    link.download = link.download.replace('access-events', 'access-events-unread');
  } else if (precheck.suffix) {
    link.download = link.download.replace('access-events', `access-events-${precheck.suffix}`);
  }
  link.click();
  URL.revokeObjectURL(url);
  if (accessEventsLiveCount > 0) {
    clearAccessEventsLiveCount();
  }
  const exported = t('access.eventsExported', { count: accessEvents.length });
  msg.textContent = precheck.scope === 'unread'
    ? t('access.eventsExportedUnread', { count: precheck.rows })
    : exported;
  copyDeepLink().then((copied) => {
    if (copied) {
      msg.textContent = `${exported} · ${t('export.linkCopied')}`;
    }
  });
}

/** 事件搜尋結果 CSV（§308）：欄位與事件表一致（ID／時間／來源／內容／狀態）。 */
function eventsSearchCsv() {
  const header = ['ID', t('col.time'), t('col.source'), t('col.text'), t('col.status')];
  const lines = [header.map(csvField).join(',')];
  for (const { hit, row } of eventSearchRows) {
    lines.push([
      row.id ? `#${row.id}` : '',
      row.time,
      FORENSIC_SOURCE_NAMES[row.source]?.() ?? '',
      eventSearchText(hit, row.text),
      row.status ?? '',
    ].map(csvField).join(','));
  }
  const conditions = exportCommentEnabled()
    ? csvConditionsLine(eventsFormParams(), formatAuditTime(new Date().toISOString()))
    : '';
  if (conditions) {
    lines.unshift(conditions);
  }
  return lines.join('\r\n');
}

/** 匯出事件搜尋結果（§308／§309）：檔名帶目前深連結條件摘要與時間戳，並複製深連結。 */
function exportEventsSearchCsv() {
  const msg = $('events-msg');
  if (eventSearchRows.length === 0) {
    msg.textContent = t('state.noResults');
    return;
  }
  const blob = new Blob([`\uFEFF${eventsSearchCsv()}`], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = exportFileName('events', eventsFormParams(), exportTimestamp());
  link.click();
  URL.revokeObjectURL(url);
  const exported = t('events.exported', { count: eventSearchRows.length });
  msg.textContent = exported;
  copyDeepLink().then((copied) => {
    if (copied) {
      msg.textContent = `${exported} · ${t('export.linkCopied')}`;
    }
  });
}

let accessAuditRows = [];

function formatAuditTime(iso) {
  if (!iso) {
    return '';
  }
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) {
    return String(iso);
  }
  const pad = (n) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`;
}

function accessAuditTarget(row) {
  if (!row.targetType && row.targetId == null) {
    return '—';
  }
  const type = row.targetType ?? '';
  return row.targetId == null ? type : `${type}#${row.targetId}`;
}

function renderAccessAudit() {
  $('access-audit').querySelector('tbody').innerHTML = accessAuditRows
    .map((row) => {
      const target = accessAuditTarget(row);
      return `<tr><td>${esc(formatAuditTime(row.occurredAtUtc))}</td><td>${esc(row.action)}</td><td>${esc(target)}</td><td>${esc(row.detail ?? '—')}</td></tr>`;
    })
    .join('');
}

async function refreshAccessAudit() {
  const msg = $('access-audit-msg');
  const resp = await apiRaw('/api/audit?category=access&limit=100').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  const body = await resp.json();
  accessAuditRows = body.items ?? [];
  renderAccessAudit();
  msg.textContent = t('access.auditLoaded', { count: accessAuditRows.length });
}


/** 定時切換讀卡模式（§241）：Pongee SwitchCard 的 CRUD，只存與顯示、不下發。 */
const SWITCH_CARD_DAY_IDS = [
  'switch-card-day0', 'switch-card-day1', 'switch-card-day2', 'switch-card-day3',
  'switch-card-day4', 'switch-card-day5', 'switch-card-day6',
];

const SWITCH_CARD_EDIT_DAY_IDS = [
  'switch-card-edit-day0', 'switch-card-edit-day1', 'switch-card-edit-day2', 'switch-card-edit-day3',
  'switch-card-edit-day4', 'switch-card-edit-day5', 'switch-card-edit-day6',
];

const SWITCH_CARD_MODE_KEYS = {
  card_only: 'readerParams.opt.opCard.card_only',
  card_password: 'readerParams.opt.opCard.card_password',
  card_or_pin: 'readerParams.opt.opCard.card_or_pin',
  pin_only: 'readerParams.opt.opCard.pin_only',
};

let accessSwitchCards = [];
let accessSwitchCardId = null;

function switchCardModeText(mode) {
  const key = SWITCH_CARD_MODE_KEYS[mode];
  return key ? t(key) : String(mode ?? '');
}

function switchCardMaskFrom(dayIds, holidayId) {
  let mask = 0;
  dayIds.forEach((id, index) => {
    if ($(id).checked) mask |= 1 << index;
  });
  if ($(holidayId).checked) mask |= 1 << 7;
  return mask;
}

function switchCardSetMask(dayIds, holidayId, mask) {
  const value = Number(mask ?? 0);
  dayIds.forEach((id, index) => {
    $(id).checked = (value & (1 << index)) !== 0;
  });
  $(holidayId).checked = (value & (1 << 7)) !== 0;
}

async function refreshAccessSwitchCards() {
  const msg = $('switch-card-msg');
  const resp = await apiRaw('/api/access/switch-cards').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('switchCard.failed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  accessSwitchCards = rows;
  $('access-switch-cards').querySelector('tbody').innerHTML = rows
    .map((c) => `<tr><td>${esc(c.id)}</td><td>${esc(c.switchTime)}</td><td>${esc(switchCardModeText(c.cardMode))}</td><td>${esc(c.weekdayText)}</td><td>${esc(c.enabled ? '✓' : '—')}</td><td><button type="button" data-access-switch-card-edit="${esc(c.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-access-switch-card-del="${esc(c.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = t('switchCard.loaded', { count: rows.length });
}

function selectAccessSwitchCard(id) {
  const card = accessSwitchCards.find((c) => Number(c.id) === Number(id));
  if (!card) return;
  accessSwitchCardId = Number(card.id);
  $('switch-card-edit-time').value = card.switchTime ?? '';
  $('switch-card-edit-mode').value = card.cardMode ?? 'card_only';
  switchCardSetMask(SWITCH_CARD_EDIT_DAY_IDS, 'switch-card-edit-holiday', card.weekdayMask);
  $('switch-card-edit-enabled').checked = !!card.enabled;
  $('switch-card-current').textContent = `#${card.id}`;
}

async function addAccessSwitchCard(event) {
  event.preventDefault();
  const msg = $('switch-card-msg');
  const switchTime = $('switch-card-time').value.trim();
  if (!switchTime) {
    msg.textContent = t('switchCard.needTime');
    return;
  }
  const weekdayMask = switchCardMaskFrom(SWITCH_CARD_DAY_IDS, 'switch-card-holiday');
  if (weekdayMask === 0) {
    msg.textContent = t('switchCard.needDays');
    return;
  }
  const body = {
    switchTime,
    cardMode: $('switch-card-mode').value || 'card_only',
    weekdayMask,
    enabled: $('switch-card-enabled').checked,
  };
  const resp = await apiRaw('/api/access/switch-cards', { method: 'POST', body: JSON.stringify(body) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('switchCard.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessSwitchCards();
  $('switch-card-time').value = '';
  msg.textContent = t('switchCard.added');
}

async function saveAccessSwitchCard(event) {
  event.preventDefault();
  const msg = $('switch-card-edit-msg');
  if (accessSwitchCardId === null) {
    msg.textContent = t('switchCard.needTime');
    return;
  }
  const switchTime = $('switch-card-edit-time').value.trim();
  if (!switchTime) {
    msg.textContent = t('switchCard.needTime');
    return;
  }
  const weekdayMask = switchCardMaskFrom(SWITCH_CARD_EDIT_DAY_IDS, 'switch-card-edit-holiday');
  if (weekdayMask === 0) {
    msg.textContent = t('switchCard.needDays');
    return;
  }
  const body = {
    switchTime,
    cardMode: $('switch-card-edit-mode').value || 'card_only',
    weekdayMask,
    enabled: $('switch-card-edit-enabled').checked,
  };
  const resp = await apiRaw(`/api/access/switch-cards/${encodeURIComponent(accessSwitchCardId)}`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('switchCard.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessSwitchCards();
  msg.textContent = t('switchCard.updated');
}

async function deleteAccessSwitchCard(id) {
  const msg = $('switch-card-msg');
  const resp = await apiRaw(`/api/access/switch-cards/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('switchCard.failed', { reason: await failureText(resp) });
    return;
  }
  if (Number(accessSwitchCardId) === Number(id)) accessSwitchCardId = null;
  await refreshAccessSwitchCards();
  msg.textContent = t('switchCard.deleted');
}


/** 人員基本資料與部門（§242）：Pongee Employee／Department，只存與顯示、不下發。 */
const EMPLOYEE_TEXT_FIELDS = [
  ['employee-card-no', 'cardNo'],
  ['employee-password', 'password'],
  ['employee-emp-id', 'empId'],
  ['employee-name', 'name'],
  ['employee-issue-date', 'issueDate'],
  ['employee-enable-date', 'enableDate'],
  ['employee-disable-date', 'disableDate'],
  ['employee-photo', 'photoPath'],
  ['employee-esd', 'esdMode'],
];

const EMPLOYEE_EDIT_TEXT_FIELDS = [
  ['employee-edit-card-no', 'cardNo'],
  ['employee-edit-password', 'password'],
  ['employee-edit-emp-id', 'empId'],
  ['employee-edit-name', 'name'],
  ['employee-edit-issue-date', 'issueDate'],
  ['employee-edit-enable-date', 'enableDate'],
  ['employee-edit-disable-date', 'disableDate'],
  ['employee-edit-photo', 'photoPath'],
  ['employee-edit-esd', 'esdMode'],
];

let accessDepartments = [];
let accessEmployees = [];
let accessEmployeeId = null;
const EMPLOYEE_DEFAULT_PASSWORD = '1111';
/** §474 人員日期預設：發卡／啟用預設當日、失效預設 2199-12-31。 */
const EMPLOYEE_DEFAULT_DISABLE_DATE = '2199-12-31';

function employeeTodayIso() {
  const now = new Date();
  return `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`;
}

/** 尚未填值時補上人員日期預設（prefix 是 'employee-' 或 'employee-edit-'）。 */
function applyEmployeeDateDefaults(prefix) {
  const issue = $(`${prefix}issue-date`);
  const enable = $(`${prefix}enable-date`);
  const disable = $(`${prefix}disable-date`);
  const today = employeeTodayIso();
  if (issue && !issue.value) issue.value = today;
  if (enable && !enable.value) enable.value = today;
  if (disable && !disable.value) disable.value = EMPLOYEE_DEFAULT_DISABLE_DATE;
}

function fillEmployeeSelects() {
  for (const id of ['employee-department', 'employee-edit-department', 'access-inquiry-department']) {
    const select = $(id);
    if (!select) continue;
    const current = select.value;
    select.innerHTML = '';
    const none = document.createElement('option');
    none.value = '';
    none.textContent = t('employees.none');
    select.appendChild(none);
    for (const d of accessDepartments) {
      const option = document.createElement('option');
      option.value = String(d.id);
      option.textContent = d.name;
      select.appendChild(option);
    }
    select.value = current;
  }
  for (const id of ['employee-timegroup', 'employee-edit-timegroup']) {
    const select = $(id);
    if (!select) continue;
    const current = select.value;
    select.innerHTML = '';
    const none = document.createElement('option');
    none.value = '';
    none.textContent = t('employees.none');
    select.appendChild(none);
    for (const g of accessGroups) {
      const option = document.createElement('option');
      option.value = String(g.id);
      option.textContent = g.name;
      select.appendChild(option);
    }
    select.value = current;
  }
}

async function refreshAccessDepartments() {
  const msg = $('access-department-msg');
  const resp = await apiRaw('/api/access/departments').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('employees.failed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  accessDepartments = rows;
  $('access-departments').querySelector('tbody').innerHTML = rows
    .map((d) => `<tr><td>${esc(d.id)}</td><td>${esc(d.name)}</td><td><button type="button" data-access-department-del="${esc(d.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = t('employees.deptLoaded', { count: rows.length });
  fillEmployeeSelects();
}

async function addAccessDepartment(event) {
  event.preventDefault();
  const msg = $('access-department-msg');
  const name = $('access-department-name').value.trim();
  if (!name) {
    msg.textContent = t('employees.needDept');
    return;
  }
  const resp = await apiRaw('/api/access/departments', { method: 'POST', body: JSON.stringify({ name }) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('employees.failed', { reason: await failureText(resp) });
    return;
  }
  $('access-department-name').value = '';
  await refreshAccessDepartments();
  msg.textContent = t('employees.deptAdded');
}

async function deleteAccessDepartment(id) {
  const msg = $('access-department-msg');
  const resp = await apiRaw(`/api/access/departments/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('employees.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessDepartments();
  await refreshAccessEmployees();
  msg.textContent = t('employees.deptDeleted');
}

function employeeBodyFrom(prefix, textFields) {
  const body = {};
  for (const [id, field] of textFields) body[field] = $(id).value.trim();
  const departmentId = $(`${prefix}department`).value;
  const timeGroupId = $(`${prefix}timegroup`).value;
  return {
    body,
    departmentId: departmentId ? Number(departmentId) : null,
    timeGroupId: timeGroupId ? Number(timeGroupId) : null,
  };
}

async function refreshAccessEmployees() {
  const msg = $('employee-msg');
  const resp = await apiRaw('/api/access/employees').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('employees.failed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  accessEmployees = rows;
  applyEmployeeDateDefaults('employee-');
  $('access-employees').querySelector('tbody').innerHTML = rows
    .map((e) => `<tr><td>${esc(e.id)}</td><td>${esc(e.cardNo)}</td><td>${esc(e.empId)}</td><td>${esc(e.name)}</td><td>${esc(e.departmentName ?? '—')}</td><td>${esc(e.issueDate ?? '—')}</td><td>${esc(e.enableDate ?? '—')}</td><td>${esc(e.disableDate ?? '—')}</td><td>${esc(e.timeGroupName ?? '—')}</td><td>${esc(e.photoPath ?? '—')}</td><td>${esc(e.esdMode ?? '—')}</td><td><button type="button" data-access-employee-edit="${esc(e.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-access-employee-del="${esc(e.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = t('employees.loaded', { count: rows.length });
}

function selectAccessEmployee(id) {
  const emp = accessEmployees.find((e) => Number(e.id) === Number(id));
  if (!emp) return;
  accessEmployeeId = Number(emp.id);
  for (const [fieldId, field] of EMPLOYEE_EDIT_TEXT_FIELDS) {
    $(fieldId).value = field === 'password'
      ? (emp.password || EMPLOYEE_DEFAULT_PASSWORD)
      : (emp[field] ?? '');
  }
  $('employee-edit-department').value = emp.departmentId ? String(emp.departmentId) : '';
  $('employee-edit-timegroup').value = emp.timeGroupId ? String(emp.timeGroupId) : '';
  applyEmployeeDateDefaults('employee-edit-');
  $('employee-current').textContent = `#${emp.id}`;
}

async function addAccessEmployee(event) {
  event.preventDefault();
  const msg = $('employee-msg');
  const { body, departmentId, timeGroupId } = employeeBodyFrom('employee-', EMPLOYEE_TEXT_FIELDS);
  if (!body.cardNo || !body.name) {
    msg.textContent = t('employees.needCardName');
    return;
  }
  body.departmentId = departmentId;
  body.timeGroupId = timeGroupId;
  const resp = await apiRaw('/api/access/employees', { method: 'POST', body: JSON.stringify(body) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('employees.failed', { reason: await failureText(resp) });
    return;
  }
  for (const [id] of EMPLOYEE_TEXT_FIELDS) $(id).value = '';
  $('employee-password').value = EMPLOYEE_DEFAULT_PASSWORD;
  applyEmployeeDateDefaults('employee-');
  await refreshAccessEmployees();
  msg.textContent = t('employees.added');
}

async function saveAccessEmployee(event) {
  event.preventDefault();
  const msg = $('employee-edit-msg');
  if (accessEmployeeId === null) {
    msg.textContent = t('employees.needCardName');
    return;
  }
  const { body, departmentId, timeGroupId } = employeeBodyFrom('employee-edit-', EMPLOYEE_EDIT_TEXT_FIELDS);
  if (!body.cardNo || !body.name) {
    msg.textContent = t('employees.needCardName');
    return;
  }
  body.departmentId = departmentId;
  body.timeGroupId = timeGroupId;
  body.clearDepartment = departmentId === null;
  body.clearTimeGroup = timeGroupId === null;
  const resp = await apiRaw(`/api/access/employees/${encodeURIComponent(accessEmployeeId)}`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('employees.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessEmployees();
  msg.textContent = t('employees.updated');
}

async function deleteAccessEmployee(id) {
  const msg = $('employee-msg');
  const resp = await apiRaw(`/api/access/employees/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('employees.failed', { reason: await failureText(resp) });
    return;
  }
  if (Number(accessEmployeeId) === Number(id)) accessEmployeeId = null;
  await refreshAccessEmployees();
  msg.textContent = t('employees.deleted');
}


/** 告警時區（§243）：Pongee AlarmTZ／FrmAlarmTimer 的 CRUD，只存與顯示、不下發。 */
const ALARM_TZ_FIELDS = [
  ['alarm-tz-no', 'tzNo'],
  ['alarm-tz-data1', 'tzData1'],
  ['alarm-tz-data2', 'tzData2'],
  ['alarm-tz-duration', 'duration'],
];

const ALARM_TZ_EDIT_FIELDS = [
  ['alarm-tz-edit-no', 'tzNo'],
  ['alarm-tz-edit-data1', 'tzData1'],
  ['alarm-tz-edit-data2', 'tzData2'],
  ['alarm-tz-edit-duration', 'duration'],
];

let accessAlarmTimezones = [];
let accessAlarmTimezoneId = null;

function alarmTzBodyFrom(fieldIds) {
  const tzNoText = $(fieldIds[0]).value.trim();
  const durationText = $(fieldIds[3]).value.trim();
  return {
    tzNo: tzNoText === '' ? NaN : Number(tzNoText),
    tzData1: $(fieldIds[1]).value.trim(),
    tzData2: $(fieldIds[2]).value.trim(),
    duration: durationText === '' ? 0 : Number(durationText),
  };
}

async function refreshAccessAlarmTimezones() {
  const msg = $('alarm-tz-msg');
  const resp = await apiRaw('/api/access/alarm-timezones').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('alarmTz.failed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  accessAlarmTimezones = rows;
  $('access-alarm-tzs').querySelector('tbody').innerHTML = rows
    .map((z) => `<tr><td>${esc(z.id)}</td><td>${esc(String(z.tzNo).padStart(2, '0'))}</td><td>${esc(z.tzData1 || '—')}</td><td>${esc(z.tzData2 || '—')}</td><td>${esc(z.duration)}</td><td><button type="button" data-access-alarm-tz-edit="${esc(z.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-access-alarm-tz-del="${esc(z.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = t('alarmTz.loaded', { count: rows.length });
}

function selectAccessAlarmTimezone(id) {
  const zone = accessAlarmTimezones.find((z) => Number(z.id) === Number(id));
  if (!zone) return;
  accessAlarmTimezoneId = Number(zone.id);
  $('alarm-tz-edit-no').value = String(zone.tzNo ?? 0);
  $('alarm-tz-edit-data1').value = zone.tzData1 ?? '';
  $('alarm-tz-edit-data2').value = zone.tzData2 ?? '';
  $('alarm-tz-edit-duration').value = String(zone.duration ?? 0);
  $('alarm-tz-current').textContent = `#${zone.id}`;
}

async function addAccessAlarmTimezone(event) {
  event.preventDefault();
  const msg = $('alarm-tz-msg');
  const body = alarmTzBodyFrom(ALARM_TZ_FIELDS.map(([id]) => id));
  if (!Number.isInteger(body.tzNo) || body.tzNo < 0 || body.tzNo > 15) {
    msg.textContent = t('alarmTz.needTzNo');
    return;
  }
  const resp = await apiRaw('/api/access/alarm-timezones', { method: 'POST', body: JSON.stringify(body) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('alarmTz.failed', { reason: await failureText(resp) });
    return;
  }
  for (const [id] of ALARM_TZ_FIELDS) $(id).value = '';
  await refreshAccessAlarmTimezones();
  msg.textContent = t('alarmTz.added');
}

async function saveAccessAlarmTimezone(event) {
  event.preventDefault();
  const msg = $('alarm-tz-edit-msg');
  if (accessAlarmTimezoneId === null) {
    msg.textContent = t('alarmTz.needTzNo');
    return;
  }
  const body = alarmTzBodyFrom(ALARM_TZ_EDIT_FIELDS.map(([id]) => id));
  if (!Number.isInteger(body.tzNo) || body.tzNo < 0 || body.tzNo > 15) {
    msg.textContent = t('alarmTz.needTzNo');
    return;
  }
  const resp = await apiRaw(`/api/access/alarm-timezones/${encodeURIComponent(accessAlarmTimezoneId)}`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('alarmTz.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessAlarmTimezones();
  msg.textContent = t('alarmTz.updated');
}

async function deleteAccessAlarmTimezone(id) {
  const msg = $('alarm-tz-msg');
  const resp = await apiRaw(`/api/access/alarm-timezones/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('alarmTz.failed', { reason: await failureText(resp) });
    return;
  }
  if (Number(accessAlarmTimezoneId) === Number(id)) accessAlarmTimezoneId = null;
  await refreshAccessAlarmTimezones();
  msg.textContent = t('alarmTz.deleted');
}


/** 個人門禁對應（§244）：Pongee Person 的 CRUD 與全部清除（DelPAM 的資料層動作，只清本機 DB、不下發）。 */
const PERSON_DOOR_FIELDS = [
  ['person-door-card-no', 'cardNo'],
  ['person-door-door-no', 'doorNo'],
  ['person-door-mode', 'mode'],
];

const PERSON_DOOR_EDIT_FIELDS = [
  ['person-door-edit-card-no', 'cardNo'],
  ['person-door-edit-door-no', 'doorNo'],
  ['person-door-edit-mode', 'mode'],
];

let accessPersonDoors = [];
let accessPersonDoorId = null;

function personDoorBodyFrom(fieldIds) {
  const cardNo = $(fieldIds[0]).value.trim();
  const doorNo = $(fieldIds[1]).value.trim();
  const modeText = $(fieldIds[2]).value.trim();
  return {
    cardNo,
    doorNo,
    mode: modeText === '' ? '00' : String(Number(modeText)).padStart(2, '0'),
  };
}

async function refreshAccessPersonDoors() {
  const msg = $('person-door-msg');
  const resp = await apiRaw('/api/access/person-doors').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('personDoor.failed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  accessPersonDoors = rows;
  $('access-person-doors').querySelector('tbody').innerHTML = rows
    .map((p) => `<tr><td>${esc(p.id)}</td><td>${esc(p.cardNo)}</td><td>${esc(p.doorNo || '—')}</td><td>${esc(p.mode)}</td><td><button type="button" data-access-person-door-edit="${esc(p.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-access-person-door-del="${esc(p.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = t('personDoor.loaded', { count: rows.length });
}

function selectAccessPersonDoor(id) {
  const link = accessPersonDoors.find((p) => Number(p.id) === Number(id));
  if (!link) return;
  accessPersonDoorId = Number(link.id);
  $('person-door-edit-card-no').value = link.cardNo ?? '';
  $('person-door-edit-door-no').value = link.doorNo ?? '';
  $('person-door-edit-mode').value = String(Number(link.mode ?? 0));
  $('person-door-current').textContent = `#${link.id}`;
}

async function addAccessPersonDoor(event) {
  event.preventDefault();
  const msg = $('person-door-msg');
  const body = personDoorBodyFrom(PERSON_DOOR_FIELDS.map(([id]) => id));
  if (!body.cardNo) {
    msg.textContent = t('personDoor.needCardNo');
    return;
  }
  const resp = await apiRaw('/api/access/person-doors', { method: 'POST', body: JSON.stringify(body) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('personDoor.failed', { reason: await failureText(resp) });
    return;
  }
  for (const [id] of PERSON_DOOR_FIELDS) $(id).value = '';
  await refreshAccessPersonDoors();
  msg.textContent = t('personDoor.added');
}

async function saveAccessPersonDoor(event) {
  event.preventDefault();
  const msg = $('person-door-edit-msg');
  if (accessPersonDoorId === null) {
    msg.textContent = t('personDoor.needCardNo');
    return;
  }
  const body = personDoorBodyFrom(PERSON_DOOR_EDIT_FIELDS.map(([id]) => id));
  if (!body.cardNo) {
    msg.textContent = t('personDoor.needCardNo');
    return;
  }
  const resp = await apiRaw(`/api/access/person-doors/${encodeURIComponent(accessPersonDoorId)}`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('personDoor.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessPersonDoors();
  msg.textContent = t('personDoor.updated');
}

async function deleteAccessPersonDoor(id) {
  const msg = $('person-door-msg');
  const resp = await apiRaw(`/api/access/person-doors/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('personDoor.failed', { reason: await failureText(resp) });
    return;
  }
  if (Number(accessPersonDoorId) === Number(id)) accessPersonDoorId = null;
  await refreshAccessPersonDoors();
  msg.textContent = t('personDoor.deleted');
}

async function clearAccessPersonDoors() {
  const msg = $('person-door-msg');
  const resp = await apiRaw('/api/access/person-doors', { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('personDoor.failed', { reason: await failureText(resp) });
    return;
  }
  const result = await resp.json().catch(() => null);
  accessPersonDoorId = null;
  await refreshAccessPersonDoors();
  msg.textContent = t('personDoor.cleared', { count: Number(result?.deleted ?? 0) });
}


/** 區段卡號（§245）：Pongee block mode 的 CRUD，只存與顯示、不下發。 */
let accessBlockCards = [];
let accessBlockCardId = null;

async function refreshAccessBlockCards() {
  const msg = $('block-card-msg');
  const resp = await apiRaw('/api/access/block-cards').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('blockCard.failed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  accessBlockCards = rows;
  $('access-block-cards').querySelector('tbody').innerHTML = rows
    .map((b) => `<tr><td>${esc(b.id)}</td><td>${esc(b.startCard)}</td><td>${esc(b.endCard)}</td><td>${esc(b.cardCount == null ? '—' : b.cardCount)}</td><td>${esc(b.enabled ? '✓' : '—')}</td><td><button type="button" data-access-block-card-edit="${esc(b.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-access-block-card-del="${esc(b.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = t('blockCard.loaded', { count: rows.length });
}

function selectAccessBlockCard(id) {
  const block = accessBlockCards.find((b) => Number(b.id) === Number(id));
  if (!block) return;
  accessBlockCardId = Number(block.id);
  $('block-card-edit-start').value = block.startCard ?? '';
  $('block-card-edit-end').value = block.endCard ?? '';
  $('block-card-edit-enabled').checked = !!block.enabled;
  $('block-card-current').textContent = `#${block.id}`;
}

async function addAccessBlockCard(event) {
  event.preventDefault();
  const msg = $('block-card-msg');
  const startCard = $('block-card-start').value.trim();
  const endCard = $('block-card-end').value.trim();
  if (!startCard || !endCard) {
    msg.textContent = t('blockCard.needCards');
    return;
  }
  const body = { startCard, endCard, enabled: $('block-card-enabled').checked };
  const resp = await apiRaw('/api/access/block-cards', { method: 'POST', body: JSON.stringify(body) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('blockCard.failed', { reason: await failureText(resp) });
    return;
  }
  $('block-card-start').value = '';
  $('block-card-end').value = '';
  await refreshAccessBlockCards();
  msg.textContent = t('blockCard.added');
}

async function saveAccessBlockCard(event) {
  event.preventDefault();
  const msg = $('block-card-edit-msg');
  if (accessBlockCardId === null) {
    msg.textContent = t('blockCard.needCards');
    return;
  }
  const startCard = $('block-card-edit-start').value.trim();
  const endCard = $('block-card-edit-end').value.trim();
  if (!startCard || !endCard) {
    msg.textContent = t('blockCard.needCards');
    return;
  }
  const body = { startCard, endCard, enabled: $('block-card-edit-enabled').checked };
  const resp = await apiRaw(`/api/access/block-cards/${encodeURIComponent(accessBlockCardId)}`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('blockCard.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessBlockCards();
  msg.textContent = t('blockCard.updated');
}

async function deleteAccessBlockCard(id) {
  const msg = $('block-card-msg');
  const resp = await apiRaw(`/api/access/block-cards/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('blockCard.failed', { reason: await failureText(resp) });
    return;
  }
  if (Number(accessBlockCardId) === Number(id)) accessBlockCardId = null;
  await refreshAccessBlockCards();
  msg.textContent = t('blockCard.deleted');
}


/** 查詢卡機可通行卡（§246）：Pongee frmInquireReader 的唯讀查詢，依控制器＋時間區群組反查 Person×Employee。 */
function fillReaderInquirySelects() {
  const device = $('reader-inquiry-device');
  if (device) {
    const current = device.value;
    device.innerHTML = '';
    const all = document.createElement('option');
    all.value = '';
    all.textContent = t('readerInquiry.all');
    device.appendChild(all);
    for (const d of accessDevices) {
      const option = document.createElement('option');
      option.value = String(d.id);
      option.textContent = d.name;
      device.appendChild(option);
    }
    device.value = current;
  }
  const group = $('reader-inquiry-timegroup');
  if (group) {
    const current = group.value;
    group.innerHTML = '';
    const all = document.createElement('option');
    all.value = '';
    all.textContent = t('readerInquiry.all');
    group.appendChild(all);
    for (const g of accessGroups) {
      const option = document.createElement('option');
      option.value = String(g.id);
      option.textContent = g.name;
      group.appendChild(option);
    }
    group.value = current;
  }
}

async function queryReaderInquiry(event) {
  event.preventDefault();
  const msg = $('reader-inquiry-msg');
  const params = new URLSearchParams();
  const deviceId = $('reader-inquiry-device').value;
  const timeGroupId = $('reader-inquiry-timegroup').value;
  const cardNo = $('reader-inquiry-card').value.trim();
  if (deviceId) params.set('deviceId', deviceId);
  if (timeGroupId) params.set('timeGroupId', timeGroupId);
  if (cardNo) params.set('cardNo', cardNo);
  params.set('limit', '200');
  const resp = await apiRaw(`/api/access/reader-inquiry?${params.toString()}`).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('readerInquiry.failed', { reason: await failureText(resp) });
    return;
  }
  const result = await resp.json().catch(() => null);
  const rows = Array.isArray(result?.rows) ? result.rows : [];
  $('reader-inquiry-rows').querySelector('tbody').innerHTML = rows
    .map((r) => `<tr><td>${esc(r.cardNo)}</td><td>${esc(r.employeeName ?? '—')}</td><td>${esc(r.empId || '—')}</td><td>${esc(r.departmentName ?? '—')}</td><td>${esc(r.mode)}</td><td>${esc(`${r.doorName} (#${r.doorAddress})`)}</td><td>${esc(r.deviceName)}</td></tr>`)
    .join('');
  msg.textContent = result?.truncated
    ? t('readerInquiry.truncated', { count: rows.length })
    : t('readerInquiry.loaded', { count: rows.length });
}


/** 資料庫維護（§247）：對應 Pongee frmDatabase 的本機 DB 動作，不涉硬體、不下發卡機命令。 */
function dbMaintBeforeUtc() {
  const value = $('dbmaint-before').value;
  return value ? new Date(value).toISOString() : null;
}

async function loadDbMaintenanceSummary() {
  const msg = $('dbmaint-summary-msg');
  const resp = await apiRaw('/api/maintenance/database').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('dbMaint.failed', { reason: await failureText(resp) });
    return;
  }
  const s = await resp.json().catch(() => null);
  if (!s) return;
  $('dbmaint-summary-text').textContent = t('dbMaint.summaryText', {
    events: Number(s.doorEvents ?? 0),
    audits: Number(s.auditEntries ?? 0),
    bytes: Number(s.databaseBytes ?? 0),
  });
  msg.textContent = t('dbMaint.summaryLoaded');
}

async function runDbMaintenanceClear(path, msgId) {
  const resp = await apiRaw(`/api/maintenance/database/${path}`, {
    method: 'POST',
    body: JSON.stringify({ beforeUtc: dbMaintBeforeUtc() }),
  }).catch(() => null);
  if (!resp) {
    $(msgId).textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    $(msgId).textContent = t('dbMaint.failed', { reason: await failureText(resp) });
    return;
  }
  const result = await resp.json().catch(() => null);
  $(msgId).textContent = t('dbMaint.clearDone', { count: Number(result?.deleted ?? 0) });
}

async function runDbMaintenanceVacuum() {
  const msg = $('dbmaint-action-msg');
  const resp = await apiRaw('/api/maintenance/database/vacuum', { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('dbMaint.failed', { reason: await failureText(resp) });
    return;
  }
  const result = await resp.json().catch(() => null);
  msg.textContent = t('dbMaint.vacuumDone', {
    before: Number(result?.beforeBytes ?? 0),
    after: Number(result?.afterBytes ?? 0),
  });
}

async function exportDbMaintenanceEvents() {
  const msg = $('dbmaint-action-msg');
  const resp = await apiRaw('/api/maintenance/database/export/door-events').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('dbMaint.failed', { reason: await failureText(resp) });
    return;
  }
  const text = await resp.text();
  const blob = new Blob([`\uFEFF${withCsvComment(text)}`], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = stampedCsvName('door-events');
  link.click();
  URL.revokeObjectURL(url);
  const lines = text.split(/\r?\n/).filter((line) => line.length > 0).length;
  msg.textContent = t('dbMaint.exported', { count: Math.max(0, lines - 1) });
}

function dbMaintReportText(report) {
  return t('dbMaint.importDone', {
    total: Number(report?.total ?? 0),
    valid: Number(report?.valid ?? 0),
    invalid: Number(report?.invalid ?? 0),
    duplicates: Number(report?.duplicates ?? 0),
    imported: Number(report?.imported ?? 0),
    mode: report?.dryRun ? t('dbMaint.modeDryRun') : t('dbMaint.modeWrite'),
  });
}

async function submitDbMaintenanceImport(event) {
  event.preventDefault();
  const msg = $('dbmaint-import-msg');
  const csv = $('dbmaint-import-csv').value;
  const dryRun = $('dbmaint-import-dryrun').checked;
  const resp = await apiRaw('/api/maintenance/database/import/door-events', {
    method: 'POST',
    body: JSON.stringify({ csv, dryRun }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('dbMaint.failed', { reason: await failureText(resp) });
    return;
  }
  const report = await resp.json().catch(() => null);
  if (!report) return;
  const errors = Array.isArray(report.errors) && report.errors.length > 0 ? ` ${report.errors.join(' / ')}` : '';
  msg.textContent = dbMaintReportText(report) + errors;
}

async function submitDbMaintenanceLegacy(event) {
  event.preventDefault();
  const msg = $('dbmaint-legacy-msg');
  const path = $('dbmaint-legacy-path').value.trim();
  if (!path || !isAbsolutePath(path)) {
    msg.textContent = t('dbMaint.invalidPath');
    return;
  }
  const dryRun = $('dbmaint-legacy-dryrun').checked;
  const resp = await apiRaw('/api/maintenance/database/import/legacy', {
    method: 'POST',
    body: JSON.stringify({ path, dryRun }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('dbMaint.failed', { reason: await failureText(resp) });
    return;
  }
  const report = await resp.json().catch(() => null);
  if (report) msg.textContent = dbMaintReportText(report);
}


/** 電梯／樓層控制（§248）：Pongee Elevator／RelayDefine 與 Door.EID 綁定，只存與顯示、不下發。 */
let accessElevators = [];
let accessElevatorId = null;
let accessFloorRelays = [];

function fillDoorElevatorSelects() {
  const doorSelect = $('door-elevator-door');
  if (doorSelect) {
    const current = doorSelect.value;
    doorSelect.innerHTML = '';
    for (const d of accessDoors) {
      const option = document.createElement('option');
      option.value = String(d.id);
      option.textContent = `${d.name} (#${d.address})`;
      doorSelect.appendChild(option);
    }
    doorSelect.value = current;
  }
  const elevatorSelect = $('door-elevator-elevator');
  if (elevatorSelect) {
    const current = elevatorSelect.value;
    elevatorSelect.innerHTML = '';
    const none = document.createElement('option');
    none.value = '';
    none.textContent = t('elevator.none');
    elevatorSelect.appendChild(none);
    for (const e of accessElevators) {
      const option = document.createElement('option');
      option.value = e.elevatorNo;
      option.textContent = `${e.elevatorNo} · ${e.name}`;
      elevatorSelect.appendChild(option);
    }
    elevatorSelect.value = current;
  }
}

async function refreshAccessElevators() {
  const msg = $('elevator-msg');
  const resp = await apiRaw('/api/access/elevators').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('elevator.failed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  accessElevators = rows;
  $('access-elevators').querySelector('tbody').innerHTML = rows
    .map((e) => `<tr><td>${esc(e.id)}</td><td>${esc(e.elevatorNo)}</td><td>${esc(e.name)}</td><td>${esc(e.access || '—')}</td><td>${esc(e.uploadCode || '—')}</td><td><button type="button" data-access-elevator-edit="${esc(e.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-access-elevator-del="${esc(e.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = t('elevator.loaded', { count: rows.length });
  fillDoorElevatorSelects();
}

function selectAccessElevator(id) {
  const elevator = accessElevators.find((e) => Number(e.id) === Number(id));
  if (!elevator) return;
  accessElevatorId = Number(elevator.id);
  $('elevator-edit-no').value = elevator.elevatorNo ?? '';
  $('elevator-edit-name').value = elevator.name ?? '';
  $('elevator-edit-access').value = elevator.access ?? '';
  $('elevator-edit-upload-code').value = elevator.uploadCode ?? '';
  $('elevator-current').textContent = `#${elevator.id}`;
}

async function addAccessElevator(event) {
  event.preventDefault();
  const msg = $('elevator-msg');
  const elevatorNo = $('elevator-no').value.trim();
  const name = $('elevator-name').value.trim();
  if (!elevatorNo || !name) {
    msg.textContent = t('elevator.needNoName');
    return;
  }
  const body = {
    elevatorNo,
    name,
    access: $('elevator-access').value.trim(),
    uploadCode: $('elevator-upload-code').value.trim(),
  };
  const resp = await apiRaw('/api/access/elevators', { method: 'POST', body: JSON.stringify(body) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('elevator.failed', { reason: await failureText(resp) });
    return;
  }
  $('elevator-no').value = '';
  $('elevator-name').value = '';
  $('elevator-access').value = '';
  $('elevator-upload-code').value = '';
  await refreshAccessElevators();
  msg.textContent = t('elevator.added');
}

async function saveAccessElevator(event) {
  event.preventDefault();
  const msg = $('elevator-edit-msg');
  if (accessElevatorId === null) {
    msg.textContent = t('elevator.needNoName');
    return;
  }
  const elevatorNo = $('elevator-edit-no').value.trim();
  const name = $('elevator-edit-name').value.trim();
  if (!elevatorNo || !name) {
    msg.textContent = t('elevator.needNoName');
    return;
  }
  const body = {
    elevatorNo,
    name,
    access: $('elevator-edit-access').value.trim(),
    uploadCode: $('elevator-edit-upload-code').value.trim(),
  };
  const resp = await apiRaw(`/api/access/elevators/${encodeURIComponent(accessElevatorId)}`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('elevator.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessElevators();
  await refreshAccessDoorElevators();
  msg.textContent = t('elevator.updated');
}

async function deleteAccessElevator(id) {
  const msg = $('elevator-msg');
  const resp = await apiRaw(`/api/access/elevators/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('elevator.failed', { reason: await failureText(resp) });
    return;
  }
  if (Number(accessElevatorId) === Number(id)) accessElevatorId = null;
  await refreshAccessElevators();
  await refreshAccessDoorElevators();
  msg.textContent = t('elevator.deleted');
}

let accessCardFloorRelays = [];
let accessCardFloors = [];
let accessElevatorRelays = [];

function renderAccessCardFloorGroupSelect() {
  const select = $('card-floor-group');
  if (!select) {
    return;
  }
  const previous = select.value;
  select.textContent = '';
  const all = document.createElement('option');
  all.value = '';
  all.textContent = t('cardFloor.groupAll');
  select.appendChild(all);
  for (const elevator of accessElevators) {
    const option = document.createElement('option');
    option.value = elevator.elevatorNo;
    option.textContent = elevator.name ? `${elevator.elevatorNo} ${elevator.name}` : elevator.elevatorNo;
    select.appendChild(option);
  }
  if (previous && Array.from(select.options).some((o) => o.value === previous)) {
    select.value = previous;
  }
}

function renderElevatorRelayGroupSelect() {
  const select = $('elevator-relay-group');
  if (!select) {
    return;
  }
  const previous = select.value;
  select.textContent = '';
  for (const elevator of accessElevators) {
    const option = document.createElement('option');
    option.value = elevator.elevatorNo;
    option.textContent = elevator.name ? `${elevator.elevatorNo} ${elevator.name}` : elevator.elevatorNo;
    select.appendChild(option);
  }
  if (previous && Array.from(select.options).some((o) => o.value === previous)) {
    select.value = previous;
  }
}

function renderElevatorRelayTable() {
  const body = $('access-elevator-relays')?.querySelector('tbody');
  if (!body) {
    return;
  }
  body.textContent = '';
  const groups = new Map();
  for (const link of accessElevatorRelays) {
    if (!groups.has(link.elevatorNo)) {
      groups.set(link.elevatorNo, []);
    }
    groups.get(link.elevatorNo).push(link.relayId);
  }
  if (groups.size === 0) {
    const row = document.createElement('tr');
    const cell = document.createElement('td');
    cell.colSpan = 3;
    cell.textContent = t('elevatorRelay.none');
    row.appendChild(cell);
    body.appendChild(row);
    return;
  }
  for (const [elevatorNo, relays] of groups) {
    const row = document.createElement('tr');
    const groupCell = document.createElement('td');
    groupCell.textContent = elevatorNo;
    row.appendChild(groupCell);
    const relayCell = document.createElement('td');
    relayCell.textContent = relays.slice().sort((a, b) => a - b).join(', ');
    row.appendChild(relayCell);
    const actionCell = document.createElement('td');
    const clear = document.createElement('button');
    clear.type = 'button';
    clear.className = 'btn-quiet';
    clear.dataset.elevatorRelayClear = elevatorNo;
    clear.textContent = t('elevatorRelay.clear');
    actionCell.appendChild(clear);
    row.appendChild(actionCell);
    body.appendChild(row);
  }
}

async function saveElevatorRelays(event) {
  event.preventDefault();
  const msg = $('elevator-relay-msg');
  const group = $('elevator-relay-group').value;
  if (!group) {
    msg.textContent = t('elevatorRelay.needGroup');
    return;
  }
  const relayIds = $('elevator-relay-ids').value
    .split(',')
    .map((part) => part.trim())
    .filter((part) => part.length > 0)
    .map((part) => Number(part));
  const resp = await apiRaw(`/api/access/elevator-relays/${encodeURIComponent(group)}`, {
    method: 'PUT',
    body: JSON.stringify({ relayIds }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('elevatorRelay.failed', { reason: await failureText(resp) });
    return;
  }
  const body = await resp.json().catch(() => null);
  msg.textContent = t('elevatorRelay.saved', { group, count: body?.count ?? relayIds.length });
  await loadAccessCardFloors();
}

async function clearElevatorRelays(group) {
  const msg = $('elevator-relay-msg');
  const resp = await apiRaw(`/api/access/elevator-relays/${encodeURIComponent(group)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('elevatorRelay.failed', { reason: await failureText(resp) });
    return;
  }
  msg.textContent = t('elevatorRelay.cleared', { group });
  await loadAccessCardFloors();
}


function renderAccessEvalFloorOptions() {
  const select = $('access-eval-floor');
  if (!select) {
    return;
  }
  const previous = select.value;
  select.textContent = '';
  const none = document.createElement('option');
  none.value = '';
  none.textContent = t('access.evalFloorNone');
  select.appendChild(none);
  for (const relay of accessCardFloorRelays) {
    const option = document.createElement('option');
    option.value = String(relay.relayId);
    option.textContent = relay.name ? `${relay.relayId} ${relay.name}` : String(relay.relayId);
    select.appendChild(option);
  }
  if (previous && Array.from(select.options).some((o) => o.value === previous)) {
    select.value = previous;
  }
}

function renderAccessCardFloorCards() {
  const select = $('card-floor-card');
  const previous = select.value;
  select.textContent = '';
  const placeholder = document.createElement('option');
  placeholder.value = '';
  placeholder.textContent = t('cardFloor.pick');
  select.appendChild(placeholder);
  for (const card of accessCardFloorCards) {
    const option = document.createElement('option');
    option.value = card.cardNo;
    option.textContent = card.name ? `${card.cardNo} (${card.name})` : card.cardNo;
    select.appendChild(option);
  }
  if (previous && accessCardFloorCards.some((c) => c.cardNo === previous)) {
    select.value = previous;
  }
}

function renderAccessCardFloorChecks() {
  const host = $('card-floor-checks');
  host.textContent = '';
  if (accessCardFloorRelays.length === 0) {
    host.textContent = t('cardFloor.noRelays');
    return;
  }
  const card = $('card-floor-card').value;
  const group = $('card-floor-group')?.value ?? '';
  const groupRelays = group
    ? new Set(accessElevatorRelays.filter((l) => l.elevatorNo === group).map((l) => l.relayId))
    : null;
  const enabled = new Set((accessCardFloors || []).filter((f) => f.enabled && f.cardNo === card).map((f) => f.relayId));
  for (const relay of accessCardFloorRelays) {
    if (groupRelays && !groupRelays.has(relay.relayId)) {
      continue;
    }
    const label = document.createElement('label');
    label.className = 'field';
    const box = document.createElement('input');
    box.type = 'checkbox';
    box.dataset.cardFloorRelay = String(relay.relayId);
    box.checked = enabled.has(relay.relayId);
    label.appendChild(box);
    label.appendChild(document.createTextNode(` ${relay.relayId}${relay.name ? ' ' + relay.name : ''}`));
    host.appendChild(label);
  }
}

function renderAccessCardFloorTable(floors) {
  const body = $('access-card-floors').querySelector('tbody');
  body.textContent = '';
  const groups = new Map();
  for (const floor of floors || []) {
    if (!floor.enabled) {
      continue;
    }
    if (!groups.has(floor.cardNo)) {
      groups.set(floor.cardNo, []);
    }
    groups.get(floor.cardNo).push(floor.relayId);
  }
  if (groups.size === 0) {
    const row = document.createElement('tr');
    const cell = document.createElement('td');
    cell.colSpan = 3;
    cell.textContent = t('cardFloor.none');
    row.appendChild(cell);
    body.appendChild(row);
    return;
  }
  for (const [cardNo, relays] of groups) {
    const row = document.createElement('tr');
    const cardCell = document.createElement('td');
    cardCell.textContent = cardNo;
    row.appendChild(cardCell);
    const relayCell = document.createElement('td');
    relayCell.textContent = relays.sort((a, b) => a - b).join(', ');
    row.appendChild(relayCell);
    const actionCell = document.createElement('td');
    const clear = document.createElement('button');
    clear.type = 'button';
    clear.className = 'btn-quiet';
    clear.dataset.cardFloorClear = cardNo;
    clear.textContent = t('cardFloor.clear');
    actionCell.appendChild(clear);
    row.appendChild(actionCell);
    body.appendChild(row);
  }
}

async function loadAccessVisitorSchedule() {
  const msg = $('visitor-auto-msg');
  const resp = await apiRaw('/api/access/visitors/schedule').catch(() => null);
  if (!resp || !resp.ok) {
    return;
  }
  const s = await resp.json().catch(() => null);
  if (!s) {
    return;
  }
  $('visitor-auto-enabled').checked = !!s.enabled;
  $('visitor-warn-hours').value = String(s.warnHours);
  $('visitor-retain-days').value = String(s.retainDays ?? 30);
  msg.textContent = s.enabled ? t('visitor.autoOn') : t('visitor.autoOff');
}

async function saveAccessVisitorSchedule(event) {
  event.preventDefault();
  const msg = $('visitor-auto-msg');
  const resp = await apiRaw('/api/access/visitors/schedule', {
    method: 'PUT',
    body: JSON.stringify({
      enabled: $('visitor-auto-enabled').checked,
      warnHours: Number($('visitor-warn-hours').value),
      retainDays: Number($('visitor-retain-days').value),
    }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('visitor.autoFailed', { reason: await failureText(resp) });
    return;
  }
  await loadAccessVisitorSchedule();
  msg.textContent = t('visitor.autoSaved');
}

async function runAccessVisitorSchedule() {
  const msg = $('visitor-auto-msg');
  const resp = await apiRaw('/api/access/visitors/schedule/run', { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('visitor.autoFailed', { reason: await failureText(resp) });
    return;
  }
  const body = await resp.json().catch(() => null);
  await loadAccessVisitors();
  msg.textContent = t('visitor.autoRan', {
    expiring: body?.expiring ?? 0,
    expired: body?.expired ?? 0,
    events: body?.eventsWritten ?? 0,
    purged: body?.purged ?? 0,
    overdue: body?.overdueReservationsCancelled ?? 0,
  });
  if ((body?.overdueReservationsCancelled ?? 0) > 0) {
    await loadAccessReservations();
  }
}

function reservationStatusLabel(status) {
  const key = `reservation.status.${status}`;
  const label = t(key);
  return label === key ? status : label;
}

async function loadAccessReservations() {
  const body = $('visitor-reservations')?.querySelector('tbody');
  if (!body) {
    return;
  }
  const resp = await apiRaw('/api/access/visitor-reservations').catch(() => null);
  body.textContent = '';
  const rows = resp && resp.ok ? await resp.json().catch(() => []) : [];
  if (!Array.isArray(rows) || rows.length === 0) {
    const row = document.createElement('tr');
    const cell = document.createElement('td');
    cell.colSpan = 7;
    cell.textContent = t('reservation.none');
    row.appendChild(cell);
    body.appendChild(row);
    return;
  }
  for (const r of rows) {
    const row = document.createElement('tr');
    for (const value of [r.visitorName, r.company || '—', r.hostName || '—', r.scheduledFromUtc, r.scheduledToUtc, reservationStatusLabel(r.status)]) {
      const cell = document.createElement('td');
      cell.textContent = String(value ?? '');
      row.appendChild(cell);
    }
    const actionCell = document.createElement('td');
    const addAction = (label, attr, id, disabled) => {
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'btn-quiet';
      button.textContent = label;
      button.dataset[attr] = String(id);
      button.disabled = disabled;
      actionCell.appendChild(button);
      actionCell.appendChild(document.createTextNode(' '));
    };
    addAction(t('reservation.convert'), 'reservationConvert', r.id, r.status !== 'reserved');
    addAction(t('reservation.cancel'), 'reservationCancel', r.id, r.status !== 'reserved');
    row.appendChild(actionCell);
    body.appendChild(row);
  }
}

async function addAccessReservation(event) {
  event.preventDefault();
  const msg = $('reservation-msg');
  const name = $('reservation-name').value.trim();
  if (!name) {
    msg.textContent = t('visitor.needName');
    return;
  }
  const fromRaw = $('reservation-from').value;
  const toRaw = $('reservation-to').value;
  const from = fromRaw ? new Date(fromRaw) : new Date();
  const to = toRaw ? new Date(toRaw) : new Date(from.getTime() + 8 * 3600 * 1000);
  const resp = await apiRaw('/api/access/visitor-reservations', {
    method: 'POST',
    body: JSON.stringify({
      visitorName: name,
      company: $('reservation-company').value.trim(),
      hostName: $('reservation-host').value.trim(),
      note: $('reservation-note').value.trim(),
      scheduledFromUtc: from.toISOString(),
      scheduledToUtc: to.toISOString(),
    }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  const body = await resp.json().catch(() => null);
  if (!resp.ok || !body) {
    msg.textContent = t('reservation.failed', { reason: body?.error ?? String(resp.status) });
    return;
  }
  msg.textContent = t('reservation.added', { name });
  await loadAccessReservations();
}

async function convertAccessReservation(id) {
  const msg = $('reservation-msg');
  const doorIds = Array.from($('visitor-doors')?.selectedOptions ?? []).map((o) => Number(o.value));
  const resp = await apiRaw(`/api/access/visitor-reservations/${encodeURIComponent(id)}/convert`, {
    method: 'POST',
    body: JSON.stringify({ createCard: true, doorIds }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  const body = await resp.json().catch(() => null);
  if (!resp.ok || !body) {
    msg.textContent = t('reservation.failed', { reason: body?.error ?? String(resp.status) });
    return;
  }
  msg.textContent = t('reservation.converted', { cardNo: body.cardNo || '—' });
  await loadAccessReservations();
  await loadAccessVisitors();
}

async function cancelAccessReservation(id) {
  const msg = $('reservation-msg');
  const resp = await apiRaw(`/api/access/visitor-reservations/${encodeURIComponent(id)}/cancel`, { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('reservation.failed', { reason: await failureText(resp) });
    return;
  }
  msg.textContent = t('reservation.cancelled');
  await loadAccessReservations();
}

async function loadAccessVisitorDoors() {
  const select = $('visitor-doors');
  if (!select) {
    return;
  }
  const resp = await apiRaw('/api/access/doors').catch(() => null);
  const doors = resp && resp.ok ? await resp.json().catch(() => []) : [];
  select.textContent = '';
  if (!Array.isArray(doors)) {
    return;
  }
  for (const door of doors) {
    const option = document.createElement('option');
    option.value = String(door.id);
    option.textContent = `${door.name} (#${door.id})`;
    select.appendChild(option);
  }
}

function visitorStatusLabel(status) {
  const key = `visitor.status.${status}`;
  const label = t(key);
  return label === key ? status : label;
}

async function loadAccessVisitors() {
  const body = $('access-visitors')?.querySelector('tbody');
  if (!body) {
    return;
  }
  const resp = await apiRaw('/api/access/visitors').catch(() => null);
  body.textContent = '';
  const rows = resp && resp.ok ? await resp.json().catch(() => []) : [];
  await loadAccessVisitorDoors();
  if (!Array.isArray(rows) || rows.length === 0) {
    const row = document.createElement('tr');
    const cell = document.createElement('td');
    cell.colSpan = 7;
    cell.textContent = t('visitor.none');
    row.appendChild(cell);
    body.appendChild(row);
    return;
  }
  for (const v of rows) {
    const row = document.createElement('tr');
    for (const value of [v.visitorName, v.company || '—', v.hostName || '—', v.cardNo || '—', v.validToUtc, visitorStatusLabel(v.status)]) {
      const cell = document.createElement('td');
      cell.textContent = String(value ?? '');
      row.appendChild(cell);
    }
    const actionCell = document.createElement('td');
    const addAction = (label, attr, value, disabled) => {
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'btn-quiet';
      button.textContent = label;
      button.dataset[attr] = value;
      button.disabled = disabled;
      actionCell.appendChild(button);
      actionCell.appendChild(document.createTextNode(' '));
    };
    addAction(t('visitor.checkIn'), 'visitorCheckin', v.id, v.status !== 'issued');
    addAction(t('visitor.checkOut'), 'visitorCheckout', v.id, v.status !== 'checked-in');
    addAction(t('visitor.revoke'), 'visitorRevoke', v.id, v.status === 'revoked');
    addAction(t('visitor.delete'), 'visitorDelete', v.id, false);
    row.appendChild(actionCell);
    body.appendChild(row);
  }
}

async function issueAccessVisitor(event) {
  event.preventDefault();
  const msg = $('visitor-msg');
  const name = $('visitor-name').value.trim();
  if (!name) {
    msg.textContent = t('visitor.needName');
    return;
  }
  const hours = Number($('visitor-hours').value);
  const from = new Date();
  const to = new Date(from.getTime() + Math.max(1, hours) * 3600 * 1000);
  const resp = await apiRaw('/api/access/visitors', {
    method: 'POST',
    body: JSON.stringify({
      visitorName: name,
      company: $('visitor-company').value.trim(),
      hostName: $('visitor-host').value.trim(),
      idNumber: $('visitor-id').value.trim(),
      escort: $('visitor-escort').value.trim(),
      cardNo: $('visitor-card').value.trim() || null,
      validFromUtc: from.toISOString(),
      validToUtc: to.toISOString(),
      createCard: $('visitor-create-card').checked,
      doorIds: Array.from($('visitor-doors').selectedOptions).map((o) => Number(o.value)),
    }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  const body = await resp.json().catch(() => null);
  if (!resp.ok || !body) {
    msg.textContent = t('visitor.failed', { reason: body?.error ?? String(resp.status) });
    return;
  }
  msg.textContent = t('visitor.issued', { name, cardNo: body.cardNo || '—' });
  await loadAccessVisitors();
}

async function visitorAction(id, action) {
  const msg = $('visitor-msg');
  const resp = await apiRaw(`/api/access/visitors/${encodeURIComponent(id)}/${action}`, { method: 'POST' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('visitor.failed', { reason: await failureText(resp) });
    return;
  }
  msg.textContent = t('visitor.loaded', { count: 1 });
  await loadAccessVisitors();
}

async function deleteAccessVisitor(id) {
  const msg = $('visitor-msg');
  const resp = await apiRaw(`/api/access/visitors/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('visitor.failed', { reason: await failureText(resp) });
    return;
  }
  await loadAccessVisitors();
}

async function exportAccessVisitorsCsv() {
  const msg = $('visitor-msg');
  const resp = await apiRaw('/api/access/visitors/csv').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('visitor.failed', { reason: await failureText(resp) });
    return;
  }
  const text = await resp.text();
  const blob = new Blob([withCsvComment(text)], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = stampedCsvName('access-visitors');
  link.click();
  URL.revokeObjectURL(url);
  msg.textContent = t('visitor.exported', { size: text.length });
}

async function loadAccessDuressCodes() {
  const body = $('access-duress-codes')?.querySelector('tbody');
  if (!body) {
    return;
  }
  const resp = await apiRaw('/api/access/duress-codes').catch(() => null);
  body.textContent = '';
  const rows = resp && resp.ok ? await resp.json().catch(() => []) : [];
  if (!Array.isArray(rows) || rows.length === 0) {
    const row = document.createElement('tr');
    const cell = document.createElement('td');
    cell.colSpan = 3;
    cell.textContent = t('duress.none');
    row.appendChild(cell);
    body.appendChild(row);
    return;
  }
  for (const entry of rows) {
    const row = document.createElement('tr');
    for (const value of [entry.cardNo, entry.enabled ? entry.duressCode : `${entry.duressCode} (${t('duress.disabled')})`]) {
      const cell = document.createElement('td');
      cell.textContent = String(value ?? '');
      row.appendChild(cell);
    }
    const actionCell = document.createElement('td');
    const clear = document.createElement('button');
    clear.type = 'button';
    clear.className = 'btn-quiet';
    clear.dataset.duressClear = entry.cardNo;
    clear.textContent = t('duress.delete');
    actionCell.appendChild(clear);
    row.appendChild(actionCell);
    body.appendChild(row);
  }
}

async function saveAccessDuressCode(event) {
  event.preventDefault();
  const msg = $('access-duress-msg');
  const card = $('access-duress-card').value.trim();
  const code = $('access-duress-code').value.trim();
  const resp = await apiRaw(`/api/access/duress-codes/${encodeURIComponent(card)}`, {
    method: 'PUT',
    body: JSON.stringify({ code, enabled: true }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('duress.failed', { reason: await failureText(resp) });
    return;
  }
  msg.textContent = t('duress.saved', { card });
  await loadAccessDuressCodes();
}

async function deleteAccessDuressCode(card) {
  const msg = $('access-duress-msg');
  const resp = await apiRaw(`/api/access/duress-codes/${encodeURIComponent(card)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('duress.failed', { reason: await failureText(resp) });
    return;
  }
  msg.textContent = t('duress.cleared', { card });
  await loadAccessDuressCodes();
}

async function loadAccessCardFloors() {
  const [cardsResp, relaysResp, floorsResp, elevatorsResp, elevatorRelaysResp] = await Promise.all([
    apiRaw('/api/access/cards').catch(() => null),
    apiRaw('/api/access/floor-relays').catch(() => null),
    apiRaw('/api/access/card-floors').catch(() => null),
    apiRaw('/api/access/elevators').catch(() => null),
    apiRaw('/api/access/elevator-relays').catch(() => null),
  ]);
  const cards = cardsResp && cardsResp.ok ? await cardsResp.json().catch(() => []) : [];
  const relays = relaysResp && relaysResp.ok ? await relaysResp.json().catch(() => []) : [];
  const floors = floorsResp && floorsResp.ok ? await floorsResp.json().catch(() => []) : [];
  const elevators = elevatorsResp && elevatorsResp.ok ? await elevatorsResp.json().catch(() => []) : [];
  const elevatorRelays = elevatorRelaysResp && elevatorRelaysResp.ok ? await elevatorRelaysResp.json().catch(() => []) : [];
  accessCardFloorCards = Array.isArray(cards) ? cards : [];
  accessCardFloorRelays = Array.isArray(relays) ? relays.slice().sort((a, b) => a.relayId - b.relayId) : [];
  accessCardFloors = Array.isArray(floors) ? floors : [];
  accessElevators = Array.isArray(elevators) ? elevators : [];
  accessElevatorRelays = Array.isArray(elevatorRelays) ? elevatorRelays : [];
  renderAccessCardFloorGroupSelect();
  renderElevatorRelayGroupSelect();
  renderElevatorRelayTable();
  renderAccessCardFloorCards();
  renderAccessEvalFloorOptions();
  renderAccessCardFloorChecks();
  renderAccessCardFloorTable(accessCardFloors);
}

async function reloadAccessCardFloorChecks() {
  const card = $('card-floor-card').value;
  if (!card) {
    accessCardFloors = [];
    renderAccessCardFloorChecks();
    return;
  }
  const resp = await apiRaw(`/api/access/card-floors?card=${encodeURIComponent(card)}`).catch(() => null);
  const floors = resp && resp.ok ? await resp.json().catch(() => []) : [];
  accessCardFloors = Array.isArray(floors) ? floors : [];
  renderAccessCardFloorChecks();
}

async function saveAccessCardFloors(event) {
  event.preventDefault();
  const msg = $('card-floor-msg');
  const card = $('card-floor-card').value;
  if (!card) {
    msg.textContent = t('cardFloor.needCard');
    return;
  }
  const relayIds = Array.from(document.querySelectorAll('#card-floor-checks [data-card-floor-relay]'))
    .filter((box) => box.checked)
    .map((box) => Number(box.dataset.cardFloorRelay));
  const resp = await apiRaw(`/api/access/card-floors/${encodeURIComponent(card)}`, {
    method: 'PUT',
    body: JSON.stringify({ relayIds }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('cardFloor.failed', { reason: await failureText(resp) });
    return;
  }
  const body = await resp.json().catch(() => null);
  msg.textContent = t('cardFloor.saved', { card, count: body?.count ?? relayIds.length });
  await loadAccessCardFloors();
}

async function clearAccessCardFloors(card) {
  const msg = $('card-floor-msg');
  const resp = await apiRaw(`/api/access/card-floors/${encodeURIComponent(card)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('cardFloor.failed', { reason: await failureText(resp) });
    return;
  }
  msg.textContent = t('cardFloor.cleared', { card });
  await loadAccessCardFloors();
}

async function refreshAccessFloorRelays() {
  const msg = $('floor-relay-msg');
  const resp = await apiRaw('/api/access/floor-relays').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('elevator.failed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  accessFloorRelays = rows;
  $('access-floor-relays').querySelector('tbody').innerHTML = rows
    .map((r) => `<tr><td>${esc(r.relayId)}</td><td>${esc(r.name || '—')}</td><td><button type="button" data-access-relay-edit="${esc(r.relayId)}">${tx('access.zoneSelect')}</button></td></tr>`)
    .join('');
  msg.textContent = t('elevator.relaysLoaded', { count: rows.length });
}

function selectAccessFloorRelay(relayId) {
  const relay = accessFloorRelays.find((r) => Number(r.relayId) === Number(relayId));
  if (!relay) return;
  $('floor-relay-id').value = String(relay.relayId);
  $('floor-relay-name').value = relay.name ?? '';
}

async function saveAccessFloorRelay(event) {
  event.preventDefault();
  const msg = $('floor-relay-msg');
  const relayId = Number($('floor-relay-id').value);
  if (!Number.isInteger(relayId) || relayId < 1 || relayId > 96) {
    msg.textContent = t('elevator.needRelayId');
    return;
  }
  const name = $('floor-relay-name').value.trim();
  const resp = await apiRaw(`/api/access/floor-relays/${relayId}`, {
    method: 'PATCH',
    body: JSON.stringify({ name }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('elevator.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessFloorRelays();
  msg.textContent = t('elevator.relaySaved');
}

async function refreshAccessDoorElevators() {
  const msg = $('door-elevator-msg');
  const resp = await apiRaw('/api/access/door-elevators').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('elevator.failed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  $('access-door-elevators').querySelector('tbody').innerHTML = rows
    .map((d) => `<tr><td>${esc(d.doorId)}</td><td>${esc(d.doorName)}</td><td>${esc(d.doorAddress)}</td><td>${esc(d.elevatorNo || '—')}</td></tr>`)
    .join('');
  fillDoorElevatorSelects();
  msg.textContent = t('elevator.doorsLoaded', { count: rows.length });
}

async function bindAccessDoorElevator(event) {
  event.preventDefault();
  const msg = $('door-elevator-msg');
  const doorId = Number($('door-elevator-door').value);
  if (!Number.isInteger(doorId) || doorId <= 0) {
    msg.textContent = t('elevator.needDoor');
    return;
  }
  const elevatorNo = $('door-elevator-elevator').value;
  const resp = await apiRaw(`/api/access/door-elevators/${doorId}`, {
    method: 'PATCH',
    body: JSON.stringify({ elevatorNo }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('elevator.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessDoorElevators();
  msg.textContent = t('elevator.bound');
}


/** 自動班別（§249）：Pongee frmAutoClass 的 CRUD，只存與顯示、不下發。 */
const AUTO_CLASS_DAY_IDS = [
  'auto-class-day0', 'auto-class-day1', 'auto-class-day2', 'auto-class-day3',
  'auto-class-day4', 'auto-class-day5', 'auto-class-day6',
];

const AUTO_CLASS_EDIT_DAY_IDS = [
  'auto-class-edit-day0', 'auto-class-edit-day1', 'auto-class-edit-day2', 'auto-class-edit-day3',
  'auto-class-edit-day4', 'auto-class-edit-day5', 'auto-class-edit-day6',
];

let accessAutoClasses = [];
let accessAutoClassId = null;

function autoClassMaskFrom(dayIds) {
  let mask = 0;
  dayIds.forEach((id, index) => {
    if ($(id).checked) mask |= 1 << index;
  });
  return mask;
}

function autoClassSetMask(dayIds, mask) {
  const value = Number(mask ?? 0);
  dayIds.forEach((id, index) => {
    $(id).checked = (value & (1 << index)) !== 0;
  });
}

async function refreshAccessAutoClasses() {
  const msg = $('auto-class-msg');
  const resp = await apiRaw('/api/access/auto-classes').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('autoClass.failed', { reason: await failureText(resp) });
    return;
  }
  const rows = await resp.json().catch(() => null);
  if (!Array.isArray(rows)) return;
  accessAutoClasses = rows;
  $('access-auto-classes').querySelector('tbody').innerHTML = rows
    .map((c) => `<tr><td>${esc(c.id)}</td><td>${esc(c.classCode)}</td><td>${esc(c.startTime)}</td><td>${esc(c.endTime)}</td><td>${esc(c.weekdayText)}</td><td>${esc(c.enabled ? '✓' : '—')}</td><td><code>${esc(c.line)}</code></td><td><button type="button" data-access-auto-class-edit="${esc(c.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-access-auto-class-del="${esc(c.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = t('autoClass.loaded', { count: rows.length });
}

function selectAccessAutoClass(id) {
  const item = accessAutoClasses.find((c) => Number(c.id) === Number(id));
  if (!item) return;
  accessAutoClassId = Number(item.id);
  $('auto-class-edit-code').value = item.classCode ?? '';
  $('auto-class-edit-start').value = item.startTime ?? '';
  $('auto-class-edit-end').value = item.endTime ?? '';
  autoClassSetMask(AUTO_CLASS_EDIT_DAY_IDS, item.weekdayMask);
  $('auto-class-edit-enabled').checked = !!item.enabled;
  $('auto-class-current').textContent = `#${item.id}`;
}

async function addAccessAutoClass(event) {
  event.preventDefault();
  const msg = $('auto-class-msg');
  const classCode = $('auto-class-code').value.trim();
  const startTime = $('auto-class-start').value.trim();
  const endTime = $('auto-class-end').value.trim();
  if (!classCode || !startTime || !endTime) {
    msg.textContent = t('autoClass.needFields');
    return;
  }
  const weekdayMask = autoClassMaskFrom(AUTO_CLASS_DAY_IDS);
  if (weekdayMask === 0) {
    msg.textContent = t('autoClass.needDays');
    return;
  }
  const body = { classCode, startTime, endTime, weekdayMask, enabled: $('auto-class-enabled').checked };
  const resp = await apiRaw('/api/access/auto-classes', { method: 'POST', body: JSON.stringify(body) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('autoClass.failed', { reason: await failureText(resp) });
    return;
  }
  $('auto-class-code').value = '';
  await refreshAccessAutoClasses();
  msg.textContent = t('autoClass.added');
}

async function saveAccessAutoClass(event) {
  event.preventDefault();
  const msg = $('auto-class-edit-msg');
  if (accessAutoClassId === null) {
    msg.textContent = t('autoClass.needFields');
    return;
  }
  const classCode = $('auto-class-edit-code').value.trim();
  const startTime = $('auto-class-edit-start').value.trim();
  const endTime = $('auto-class-edit-end').value.trim();
  if (!classCode || !startTime || !endTime) {
    msg.textContent = t('autoClass.needFields');
    return;
  }
  const weekdayMask = autoClassMaskFrom(AUTO_CLASS_EDIT_DAY_IDS);
  if (weekdayMask === 0) {
    msg.textContent = t('autoClass.needDays');
    return;
  }
  const body = { classCode, startTime, endTime, weekdayMask, enabled: $('auto-class-edit-enabled').checked };
  const resp = await apiRaw(`/api/access/auto-classes/${encodeURIComponent(accessAutoClassId)}`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('autoClass.failed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessAutoClasses();
  msg.textContent = t('autoClass.updated');
}

async function deleteAccessAutoClass(id) {
  const msg = $('auto-class-msg');
  const resp = await apiRaw(`/api/access/auto-classes/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('autoClass.failed', { reason: await failureText(resp) });
    return;
  }
  if (Number(accessAutoClassId) === Number(id)) accessAutoClassId = null;
  await refreshAccessAutoClasses();
  msg.textContent = t('autoClass.deleted');
}

async function refreshAccessHolidays() {
  const msg = $('access-holiday-msg');
  const resp = await apiRaw('/api/access/holidays').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  const holidays = await resp.json();
  $('access-holidays').querySelector('tbody').innerHTML = holidays
    .map((h) => `<tr><td>${esc(h.id)}</td><td>${esc(h.day)}</td><td><button type="button" data-access-holiday-del="${esc(h.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  msg.textContent = t('access.holidaysLoaded', { count: holidays.length });
}

async function addAccessHoliday(event) {
  event.preventDefault();
  const msg = $('access-holiday-msg');
  const day = $('access-holiday-day').value.trim();
  if (!day) {
    msg.textContent = t('access.needHolidayDay');
    return;
  }
  const resp = await apiRaw('/api/access/holidays', { method: 'POST', body: JSON.stringify({ day }) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessHolidays();
  $('access-holiday-msg').textContent = t('access.holidayAdded');
}

async function deleteAccessHoliday(btn) {
  const id = btn.dataset.accessHolidayDel;
  const resp = await apiRaw(`/api/access/holidays/${encodeURIComponent(id)}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    $('access-holiday-msg').textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    $('access-holiday-msg').textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  await refreshAccessHolidays();
  $('access-holiday-msg').textContent = t('access.holidayDeleted');
}

async function saveAccessPermission(allow) {
  const msg = $('access-perm-msg');
  const cardId = Number($('access-perm-card').value);
  const doorId = Number($('access-perm-door').value);
  if (!Number.isInteger(cardId) || cardId <= 0 || !Number.isInteger(doorId) || doorId <= 0) {
    msg.textContent = t('access.needCardDoor');
    return;
  }
  const resp = await apiRaw(`/api/access/cards/${cardId}/doors/${doorId}`, { method: allow ? 'POST' : 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  msg.textContent = allow ? t('access.permSaved') : t('access.permRevoked');
}

async function decodeAccessPreview(event) {
  event.preventDefault();
  const msg = $('access-decode-msg');
  // 先清掉上一次的結果：這次失敗或空白時留著舊表格會讓人以為那是新結果。
  $('access-decode-result').querySelector('tbody').innerHTML = '';
  const lines = $('access-decode-input').value
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line.length > 0);
  if (lines.length === 0) {
    msg.textContent = t('access.decodeEmpty');
    return;
  }
  const resp = await apiRaw('/api/access/decode-preview', {
    method: 'POST',
    body: JSON.stringify({ raws: lines }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.decodeFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  const result = await resp.json();
  const items = result.items ?? [];
  $('access-decode-result').querySelector('tbody').innerHTML = items
    .map((item) => `<tr><td>${esc(item.raw)}</td><td>${esc(item.prefix)}</td><td>${esc(item.payload)}</td><td>${esc(item.marker ?? '—')}</td><td>${esc(item.typeCode ?? '—')}</td><td>${esc(item.capacityCode ?? '—')}</td><td>${esc(item.reason)}</td><td>${esc(item.rawHex)}</td></tr>`)
    .join('');
  msg.textContent = t('access.decodeLoaded', { count: items.length });
}

let accessZones = [];
let accessZoneId = null;
let accessSegments = [];

function parseAccessMinutes(value) {
  const m = /^(\d{1,2}):(\d{2})$/.exec(String(value ?? '').trim());
  if (!m) {
    return null;
  }
  const h = Number(m[1]);
  const min = Number(m[2]);
  if (h < 0 || h > 24 || min < 0 || min > 59) {
    return null;
  }
  const total = h * 60 + min;
  return total <= 1440 ? total : null;
}

function formatAccessMinutes(total) {
  const h = Math.floor(total / 60);
  const m = total % 60;
  return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}`;
}

/** 門禁時段的星期遮罩預設鈕（§237）：bit0=週一…bit6=週日（ISO；與錄影排程相反）；0＝自訂。 */
function applyAccessPreset(mask) {
  for (const box of $('access-segment-days').querySelectorAll('input[data-day]')) {
    box.checked = mask !== 0 && (mask & (1 << Number(box.dataset.day))) !== 0;
  }
}

function renderAccessZones() {
  $('access-zones').querySelector('tbody').innerHTML = accessZones
    .map((z) => `<tr><td>${esc(z.id)}</td><td>${esc(z.name)}</td><td>${esc((z.segments ?? []).length)}</td><td><button type="button" data-access-zone-edit="${esc(z.id)}">${tx('access.zoneSelect')}</button> <button type="button" data-access-zone-del="${esc(z.id)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
  renderAccessSegments();
}

function renderAccessSegments() {
  $('access-segments').querySelector('tbody').innerHTML = accessSegments
    .map((seg, index) => `<tr><td title="${esc(t('days.maskTip', { mask: seg.daysMask }))}">${esc(seg.daysText)}</td><td>${esc(formatAccessMinutes(seg.startMinute))}</td><td>${esc(formatAccessMinutes(seg.endMinute))}</td><td><button type="button" data-access-segment-del="${esc(index)}">${tx('access.delete')}</button></td></tr>`)
    .join('');
}

/** 刪除時段（§170）：仍被時段群組引用時 API 回 409，訊息照後端顯示（請先從群組移除）。 */
async function deleteAccessZone(id) {
  const msg = $('access-zone-msg');
  const resp = await apiRaw(`/api/access/timezones/${id}`, { method: 'DELETE' }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.zoneDeleteFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  if (accessZoneId === id) {
    accessZoneId = null;
    accessSegments = [];
  }
  await refreshAccessZones();
  msg.textContent = t('access.zoneDeleted');
}

async function refreshAccessZones() {
  const msg = $('access-zone-msg');
  const resp = await apiRaw('/api/access/timezones').catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  accessZones = await resp.json();
  if (accessZoneId !== null) {
    const current = accessZones.find((z) => z.id === accessZoneId);
    accessSegments = current ? [...(current.segments ?? [])] : [];
  }
  renderAccessZones();
  renderAccessGroups();
  msg.textContent = t('access.zonesLoaded', { count: accessZones.length });
}

async function addAccessZone(event) {
  event.preventDefault();
  const msg = $('access-zone-msg');
  const name = $('access-zone-name').value.trim();
  if (!name) {
    msg.textContent = t('access.needZoneName');
    return;
  }
  const resp = await apiRaw('/api/access/timezones', { method: 'POST', body: JSON.stringify({ name }) }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    msg.textContent = t('access.loadFailed', { reason: await failureText(resp) });
    return;
  }
  $('access-zone-name').value = '';
  await refreshAccessZones();
  $('access-zone-msg').textContent = t('access.zoneAdded');
}

function selectAccessZone(id) {
  const zone = accessZones.find((z) => z.id === id);
  if (!zone) {
    return;
  }
  accessZoneId = id;
  accessSegments = [...(zone.segments ?? [])];
  renderAccessSegments();
  $('access-segment-msg').textContent = zone.name;
}

async function saveAccessSegments() {
  const msg = $('access-segment-msg');
  if (accessZoneId === null) {
    msg.textContent = t('access.zoneNeedSelect');
    return;
  }
  const resp = await apiRaw(`/api/access/timezones/${accessZoneId}/segments`, {
    method: 'PUT',
    body: JSON.stringify({ segments: accessSegments }),
  }).catch(() => null);
  if (!resp) {
    msg.textContent = t('state.disconnected');
    return;
  }
  if (!resp.ok) {
    const info = await resp.json().catch(() => null);
    msg.textContent = t('access.segmentsFailed', { reason: errorLine(info, resp.status, String(resp.status)) });
    return;
  }
  await refreshAccessZones();
  msg.textContent = t('access.segmentsSaved', { count: accessSegments.length });
}

async function addAccessSegment(event) {
  event.preventDefault();
  const msg = $('access-segment-msg');
  if (accessZoneId === null) {
    msg.textContent = t('access.zoneNeedSelect');
    return;
  }
  let mask = 0;
  for (const box of $('access-segment-days').querySelectorAll('input[data-day]')) {
    if (box.checked) {
      mask |= 1 << Number(box.dataset.day);
    }
  }
  const start = parseAccessMinutes($('access-segment-start').value);
  const end = parseAccessMinutes($('access-segment-end').value);
  if (mask === 0) {
    msg.textContent = t('access.segmentNeedDays');
    return;
  }
  if (start === null || end === null) {
    msg.textContent = t('access.segmentNeedTime');
    return;
  }
  if (accessSegments.length >= 8) {
    msg.textContent = t('access.segmentFull');
    return;
  }
  accessSegments.push({ daysMask: mask, startMinute: start, endMinute: end });
  await saveAccessSegments();
}

async function clearAccessSegments() {
  if (accessZoneId === null) {
    $('access-segment-msg').textContent = t('access.zoneNeedSelect');
    return;
  }
  accessSegments = [];
  await saveAccessSegments();
}

async function refreshLicense() {
  const el = $('lic');
  try {
    const res = await apiRaw('/api/license');
    if (!res.ok) {
      // §150：拿不到授權狀態時顯示可讀原因（401 →「未登入」、403 →「需要管理員權限」），不再靜靜清空。
      if (el) {
        el.textContent = await failureText(res);
        el.classList.add('off');
      }
      return;
    }
    const status = await res.json();
    if (!el) return;
    if (status.decision === 'Valid') {
      // 續期提醒（§19.4 到期前 14 天）由伺服端算好文案，前端不重寫一份。
      el.textContent = status.expiryMessage
        ? t('lic.channelsExpiry', { count: status.maxCameras, expiry: status.expiryMessage })
        : t('lic.channels', { count: status.maxCameras });
      el.classList.toggle('off', Boolean(status.expiryMessage));
      return;
    }
    const missing = (status.featureStatus || [])
      .filter((f) => !f.allowed)
      .map((f) => f.name);
    // 功能名稱來自伺服器，前端不自行翻譯；缺的清單與句型則走目錄，
    // 否則切到英文介面時會出現「Not authorized: 影片 (缺 錄影、剪輯)」這種混雜畫面。
    const reason = missing.length
      ? `${status.message || status.decision} ${txMissing(missing)}`
      : status.message || status.decision;
    el.textContent = t('state.unauthorized', { reason });
    el.classList.add('off');
  } catch (err) {
    if (el) el.textContent = '';
  }
}

/** 授權缺項的句子；與 refreshLicense 分開，讓那支函式維持完全不碰 HTML。 */
function txMissing(features) {
  return t('state.missingFeatures', { features: features.join(t('list.separator')) });
}

async function refreshAll() {
  // 匯出工作清單一起輪詢：工作排程在伺服器端（ffmpeg），徽章不刷新的話
  // 操作員要手動重整才知道跑完沒有。
  await Promise.allSettled([refreshHealth(), refreshPlaySources(), refreshLocalChannels(), refreshExports()]);
}

boot();
