/**
 * M244 WebRTC 即時監看：用原生 RTCPeerConnection 走 WHEP。
 *
 * 刻意不引入任何 WHEP 播放器函式庫（WhepClient 之類）。WHEP 就是「POST offer →
 * 拿 answer → 設到 PeerConnection」，兩次 fetch 加三行設定；引入函式庫換來的只是
 * 幾 KB 程式碼，卻多一份要追漏洞、會被 scanner 擋下、且與 repo「零外部相依」的原則
 * 相衝突的相依。參見 docs/milestones/M244-webrtc-live.md §4。
 *
 * 伺服器不做 trickle ICE（沒有 PATCH 端點），所以這裡要**等 ICE 收集完成**
 * 再送出 offer；少了這個等待，answer 裡會沒有候選而永遠連不上。
 */

/** 送出 offer 前最多等 ICE 收集多久；與伺服器的 PublisherStartTimeout 無關，這裡只管自己的候選。 */
const ICE_GATHER_TIMEOUT_MS = 3000;

/**
 * 協商成功後最多等多久才出現第一張影格。
 *
 * 現場回報「WEB 看不到畫面」時，畫面其實常常是**黑的但介面寫著已就緒**：
 * <c>ontrack</c> 在 <c>setRemoteDescription</c> 當下就會觸發，此時 ICE／DTLS 可能還沒通、
 * 一張 RTP 都還沒進來。只憑「POST 回 201」就宣布成功，等於把「連上但沒有影像」
 * （防火牆擋 UDP、候選位址不可達、攝影機沒送流）與「正常播放」顯示成同一句話，
 * 操作員只能猜，日誌也幫不上忙。所以要看真正的影格：<c>videoWidth &gt; 0</c>。
 */
const FIRST_FRAME_TIMEOUT_MS = 10000;

/**
 * WHEP 端點路徑；`stream: 'sub'` 時帶上次碼流參數。
 *
 * 多分割的每一格只有幾百像素寬，而主流是 1080p：伺服器端要先解碼再重新編碼一次，
 * 首包因此被攝影機建立主流工作階段的時間綁住。實測同一組 10 路併發首包為
 * 2.6–24.3 秒（最慢那台 24 秒，操作員看到的是「有一格一直沒有畫面」），
 * 次碼流則全部落在 2.2–3.0 秒，順帶省下本機的重新編碼成本。單格（放大看）才用主流。
 *
 * 只有 `sub` 會改變路徑：不帶參數＝主流，讓舊版伺服器（沒有這個參數）行為不變。
 *
 * @param {number} channelId 通道編號。
 * @param {'main'|'sub'|undefined} stream 碼流。
 */
export function whepPath(channelId, stream) {
  return stream === 'sub' ? `/api/stream/${channelId}/whep?stream=sub` : `/api/stream/${channelId}/whep`;
}

/**
 * offer 裡到底有沒有 ICE candidate。
 *
 * 現場（2026-11-18）抓到的真實形狀：內嵌 Electron 瀏覽器在 setLocalDescription 之後
 * `iceGatheringState` 直接變成 `complete`，但 `icecandidate` 只送來結尾的 `null`，
 * SDP 裡一個 `a=candidate:` 都沒有。伺服器仍然回 201（協商只是交換 SDP），
 * RTP 也照樣進 ingest、寫下 `first-rtp`，但沒有本地候選就沒有任何 ICE pair 可以連通：
 * 約 12 秒後 peer 變成 `failed`，畫面全黑，而 UI 還寫「請檢查防火牆或網路」。
 * 回放走 HTTP 正常正是反證——網路沒壞，是這個瀏覽器收不到 candidate。
 * 把話說在前面，操作員才不會去查一個不存在的防火牆問題。
 */
export function hasIceCandidate(sdp) {
  return typeof sdp === 'string'
    && sdp.split(/\r?\n/).some((line) => line.startsWith('a=candidate:'));
}

/**
 * 建立一個即時監看控制器。
 *
 * 傳輸層（apiRaw／api）與翻譯（t）都由呼叫端注入，而不是在模組裡直接抓全域變數。
 * 這是為了能在 vitest 裡用假 PeerConnection／假 fetch 測試協商流程——
 * app.js 裡的 apiRaw 綁著真實的 API key 與 fetch，若 live.js 直接引用它，
 * 這條路徑就只能靠人工點擊驗證，而 M244 最脆弱的正是協商這一步。
 *
 * @param {{apiRaw: Function, t: Function}} deps
 */
export function createLiveViewer({ apiRaw, t }) {
  let session = null;

  /** 送出 offer 並取回 answer。 */
  async function negotiate(channelId, peer, stream) {
    const offer = await peer.createOffer();
    await peer.setLocalDescription(offer);

    // 不做 trickle 就必須自己等候選收齊，否則 answer 裡不會有候選而永遠連不上。
    if (peer.iceGatheringState !== 'complete') {
      await waitForIceGathering(peer);
    }

    // 沒有本地候選就不要送出空offer：伺服器仍然會回 201 並開始把 RTP 送進一個
    // 永遠連不通的peer，佔住觀看名額與 ffmpeg，最後只留下「收不到影像」的誤導訊息。
    // 在這裡攔下來，畫面會直接說是瀏覽器收不到 ICE 候選，而不是叫人去查防火牆。
    const offerSdp = peer.localDescription?.sdp;
    if (!hasIceCandidate(offerSdp)) {
      throw new Error(t('state.liveNoIceCandidate'));
    }

    const response = await apiRaw(whepPath(channelId, stream), {
      method: 'POST',
      headers: { 'Content-Type': 'application/sdp' },
      body: offerSdp,
    });

    if (!response.ok) {
      // 429 是「有人看太多，請稍後」、403 是授權不足，兩者對使用者的意義完全不同，
      // 所以把伺服器給的訊息保留下來；沒有訊息時顯示可讀的「請求失敗（狀態碼）」（§150），
      // 不再把「live -> 502」這種內部字串丟給操作員。
      const info = await response.json().catch(() => null);
      const message = response.status === 403 && (!info?.error || info.error === 'forbidden')
        ? t('state.forbidden')
        : (info?.error ?? t('state.httpFailed', { status: response.status }));
      const error = new Error(message);
      error.status = response.status;
      throw error;
    }

    await peer.setRemoteDescription({ type: 'answer', sdp: await response.text() });

    // WHEP 規定會話的識別在 Location；沒有它就無法在關閉時釋放伺服器端資源。
    return { location: response.headers.get('Location') ?? '' };
  }

  /** 關閉目前的即時連線（若有的話）。 */
  async function stop() {
    const current = session;
    if (!current) return false;

    // 先清掉引用再收尾：DELETE 失敗時也不能讓「停止」看起來沒反應。
    session = null;
    current.video.srcObject = null;

    try {
      current.peer.close();
    } catch (err) {
      // 已關閉的 PeerConnection 再關一次不該讓 UI 卡住。
    }

    // 一定要通知伺服器：沒有 DELETE，被遺忘的會話會佔住該通道的觀看名額。
    //
    // keepalive 是為了「關分頁／換頁」那條路徑：pagehide 之後文件會被丟掉，普通 fetch
    // 會被取消，DELETE 到不了伺服器，而那一條會話並不會像直覺那樣逾時——媒體還在流，
    // 每個封包都會把它的活動時間往前推，實測瀏覽器被砍掉後 publisher 仍活了好幾分鐘
    // （狀態端點回報 viewers=1 而已經沒有瀏覽器）。keepalive 讓請求在文件消失後仍送得出去。
    try {
      if (current.location) await apiRaw(current.location, { method: 'DELETE', keepalive: true });
    } catch (err) {
      // 伺服器最終仍會由連線狀態回收；這裡不該讓使用者看到錯誤。
    }

    return true;
  }

  /**
   * 開啟某通道的即時畫面。
   * @param {number} channelId 通道編號。
   * @param {HTMLVideoElement} video 顯示畫面的元素。
   * @param {(text: string) => void} notify 把狀態訊息寫進 live region。
   * @param {{stream?: 'main'|'sub'}} [options] 碼流；省略＝主流。
   */
  async function open(channelId, video, notify, options = {}) {
    if (!Number.isFinite(channelId) || channelId <= 0) {
      notify(t('state.channelPositive'));
      return false;
    }

    // 這個瀏覽器可能完全沒有 WebRTC（舊 Safari、功能被停用）。要在開啟前講清楚，
    // 而不是讓按下按鈕之後完全沒有反應。
    if (typeof RTCPeerConnection !== 'function') {
      notify(t('state.webrtcUnsupported'));
      return false;
    }

    await stop();

    const peer = new RTCPeerConnection({ iceServers: [] });
    // 伺服器是送端（answer 為 a=sendonly），所以這條 video transceiver 對瀏覽器必須是
    // recvonly。只要求 video、不要求音訊，避免多開一條 m-line。
    // 這裡曾經寫成 sendonly：兩端都自稱送端，Chrome 會直接以
    // 「Failed to set remote answer sdp: Incompatible receive direction」拒絕 answer，
    // 連線根本建立不起來（C# loopback 用的是 recvonly，所以只有真實瀏覽器會踩到）。
    peer.addTransceiver('video', { direction: 'recvonly' });
    // 音訊（Opus）：伺服器只在 offer 帶 audio m-line 時才會協商音軌（見 WhepPeer）；
    // 舊版伺服器沒有音訊軌時這條會被拒絕成 m=audio 0，視訊照常——所以可以無條件加。
    // 聲音預設是靜音的（多格監看同時出聲會互相蓋掉），由工具列的「聲音」鈕開關。
    peer.addTransceiver('audio', { direction: 'recvonly' });
    video.srcObject = new MediaStream();

    peer.ontrack = (ev) => {
      if (ev.streams[0]) video.srcObject = ev.streams[0];
    };

    peer.onconnectionstatechange = () => {
      if (peer.connectionState === 'failed') {
        notify(t('state.liveFailed'));
        void stop();
      }
    };

    notify(t('state.liveConnecting'));

    try {
      const { location } = await negotiate(channelId, peer, options.stream);
      session = { peer, location, video };
      // 「協商成功」≠「看得到畫面」。先說實話，等第一張影格到了再改成播放中。
      notify(t('state.liveNegotiated'));
      const current = session;
      const isCurrent = () => session === current && session.video === video;
      void waitForFirstFrame(video).then((arrived) => {
        // 這條連線可能已經被 stop() 或下一次 open() 取代；別把舊連線的狀態寫回新畫面。
        if (!isCurrent()) return;
        if (arrived) {
          notify(t('state.liveReady'));
          return;
        }

        notify(t('state.liveNoFrame'));

        // 逾時之後**繼續等**那張遲到的影格：現場的網路攝影機在同時被好幾條 WebRTC 拉流時，
        // 第一張影格實測可以晚到 12 秒以上。少了這一段，畫面明明已經在播，格子的標籤卻永遠
        // 寫著「收不到影像」——那是比沒有訊息更糟的一種錯（操作員會去查一個不存在的故障）。
        void waitForFirstFrame(video, 0).then(() => {
          if (isCurrent()) notify(t('state.liveReady'));
        });
      });
      return true;
    } catch (err) {
      try {
        peer.close();
      } catch (closeErr) {
        // 已關閉。
      }

      video.srcObject = null;

      // 429 值得明確提示「已達觀看上限」而不是乾脆不說——使用者會自己去再開一個分頁。
      notify(err.status === 429 ? t('state.liveBusy') : (err.message ?? t('state.failed')));
      return false;
    }
}

  return {
    open,
    stop,
    get isOpen() {
      return session !== null;
    },
    get sessionId() {
      return session?.location ?? null;
    },
  };
}

/** 影格可能到達的事件；三個都聽才不會因瀏覽器差異而永遠等不到。 */
const FRAME_EVENTS = ['loadeddata', 'resize', 'playing'];

/** 等畫面真的解出一張影格，最多等 {@link FIRST_FRAME_TIMEOUT_MS}。
 *
 * 回 <c>true</c> 代表 <c>videoWidth &gt; 0</c>（真的有一張影像），<c>false</c> 代表等到逾時
 * 都沒有——那種情況畫面上是一片黑，必須讓使用者看見原因，而不是繼續寫「已就緒」。
 *
 * @param {HTMLVideoElement} video
 * @param {number} timeoutMs
 */
export function waitForFirstFrame(video, timeoutMs = FIRST_FRAME_TIMEOUT_MS) {
  const hasFrame = () => Number(video?.videoWidth) > 0;

  return new Promise((resolve) => {
    if (hasFrame()) {
      resolve(true);
      return;
    }

    let settled = false;
    let timer = 0;
    const finish = (arrived) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      for (const name of FRAME_EVENTS) video.removeEventListener?.(name, onFrame);
      resolve(arrived);
    };

    function onFrame() {
      if (hasFrame()) finish(true);
    }

    // 三個事件都要聽：loadeddata 在一般情況最先到，resize 是尺寸確定時，
    // 而已經在播的串流只會再送 playing。
    for (const name of FRAME_EVENTS) video.addEventListener?.(name, onFrame);

    // timeoutMs = 0／負值＝不設逾時，只等影格。呼叫端用它在「已經宣告收不到影像」之後
    // 繼續等那張遲到的影格（見 open()）。
    if (timeoutMs > 0) {
      timer = setTimeout(() => finish(hasFrame()), timeoutMs);
    }
  });
}

/**
 * 問伺服器這台主機的 ICE 佈署狀態。
 *
 * TURN 與 PUBLIC_HOST 都是環境變數，操作員在畫面上看不到，卻是「遠端連不上」
 * 最常見的原因：沒有 TURN 時，對稱 NAT 一定連不回來，而症狀只是播放器卡住，
 * 沒有任何錯誤。UI 不再主動提示這件事，這個查詢保留給診斷／手動檢查用。
 *
 * 回 `null` 表示問不到（舊版伺服器、網路失敗）。呼叫端不可把 `null` 當成
 * 「沒有 TURN」——沒有證據時不該下結論。
 *
 * @param {number} channelId 通道編號；狀態端點掛在通道上。
 * @returns {Promise<{turnConfigured: boolean, publicHostConfigured: boolean}|null>}
 */
export async function fetchDeployment(channelId, apiRaw) {
  if (!Number.isFinite(channelId) || channelId <= 0) return null;

  try {
    const response = await apiRaw(`/api/stream/${channelId}/whep`);
    if (!response.ok) return null;

    const info = await response.json().catch(() => null);

    // 兩個欄位缺一個就當作問不到：舊版伺服器沒有這兩個值，
    // 用 undefined 當 false 會讓 UI 對著有 TURN 的主機說「沒有 TURN」。
    if (typeof info?.turnConfigured !== 'boolean'
      || typeof info?.publicHostConfigured !== 'boolean') {
      return null;
    }

    return {
      turnConfigured: info.turnConfigured,
      publicHostConfigured: info.publicHostConfigured,
    };
  } catch (err) {
    return null;
  }
}

/** 等 ICE 收集完成，最多等 {@link ICE_GATHER_TIMEOUT_MS}；已完成時立即返回。 */
export function waitForIceGathering(peer, timeoutMs = ICE_GATHER_TIMEOUT_MS) {
  return new Promise((resolve) => {
    if (peer.iceGatheringState === 'complete') {
      resolve();
      return;
    }

    let settled = false;
    const finish = () => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      peer.removeEventListener?.('icegatheringstatechange', onChange);
      resolve();
    };

    function onChange() {
      if (peer.iceGatheringState === 'complete') finish();
    }

    // 逾時也往下走：某些網路環境永遠收不齊候選，與其卡住整個畫面，
    // 不如讓伺服器用自己的 STUN 設定產生候選。
    const timer = setTimeout(finish, timeoutMs);
    peer.addEventListener?.('icegatheringstatechange', onChange);
  });
}
