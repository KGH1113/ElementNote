/**
 * Tauri IPC Shim — OBS 환경에서 invoke/listen을 WebSocket으로 교체
 *
 * obs/index.tsx에서 앱 마운트 전에 initIpcShim()을 호출하면,
 * window.__TAURI_INTERNALS__ 및 __TAURI_EVENT_PLUGIN_INTERNALS__를 설치하여
 * overlay/App.tsx가 코드 변경 없이 동작.
 *
 * 설계 원칙 (§12.4):
 * - 커맨드별 분기 없음. 3단계만: plugin:event → allow → WS RPC
 * - allow 리스트는 hello_ack에서 수신 (백엔드가 유일한 source of truth)
 */

import { OBS_PROTOCOL_VERSION } from '@src/types/obs';
import type { ObsEnvelope, HelloAckPayload } from '@src/types/obs';
import type { KeyViewerKind } from '@src/types/key/keys';
import { obsWindowLabel, type ViewerPageClient } from './obsViewer';

// ── 내부 상태 ──

let ws: WebSocket | null = null;
let disposed = false;
let reconnectTimer: ReturnType<typeof setTimeout> | null = null;
// 게임 화면 페이지: 소켓마다 첫 snapshot을 기다리는 시계
let snapshotTimer: ReturnType<typeof setTimeout> | null = null;

/** 첫 snapshot이 이만큼 늦으면 게임 화면 페이지는 그 소켓을 버리고 다시 연결한다. */
const GAME_SNAPSHOT_TIMEOUT_MS = 15000;
const RECONNECT_DELAY_MS = 3000;

function clearSnapshotTimer() {
  if (snapshotTimer) {
    clearTimeout(snapshotTimer);
    snapshotTimer = null;
  }
}

// 연결 정보 (convertFileSrc에서 사용)
let connHost = '127.0.0.1';
let connPort = '34891';
let connToken = '';
let windowLabel = 'obs-overlay';

// 허용 목록은 연결마다 서버가 전달하며 정확히 일치하는 커맨드만 호출한다.
let allowedCommands = new Set<string>();

// 콜백 레지스트리 (transformCallback/runCallback)
const callbacks = new Map<number, (data: unknown) => void>();

// 이벤트 리스너 레지스트리 (plugin:event|listen)
// eventId → { event, handlerId }
const eventListeners = new Map<number, { event: string; handlerId: number }>();
// event → Set<eventId>
const eventListenersByName = new Map<string, Set<number>>();

let nextEventId = 1;
let seqCounter = 0;

// WS RPC 대기 중인 요청
const pendingRpc = new Map<
  string,
  { resolve: (value: unknown) => void; reject: (reason: unknown) => void }
>();

// snapshot 수신 여부 (initIpcShim에서 연결 준비 확인용)
let _snapshotReceived = false;

// ── 콜백 관리 (transformCallback / runCallback) ──

function registerCallback(
  callback?: (data: unknown) => void,
  once = false,
): number {
  const id = crypto.getRandomValues(new Uint32Array(1))[0];
  callbacks.set(id, (data: unknown) => {
    if (once) {
      callbacks.delete(id);
    }
    callback?.(data);
  });
  return id;
}

function unregisterCallback(id: number) {
  callbacks.delete(id);
}

function runCallback(id: number, data: unknown) {
  const callback = callbacks.get(id);
  if (callback) {
    callback(data);
  }
}

// ── 이벤트 시스템 (plugin:event|listen/unlisten) ──

function handleEventListen(args: Record<string, unknown>): number {
  const event = args.event as string;
  const handlerId = args.handler as number;
  const eventId = nextEventId++;

  eventListeners.set(eventId, { event, handlerId });

  if (!eventListenersByName.has(event)) {
    eventListenersByName.set(event, new Set());
  }
  eventListenersByName.get(event)!.add(eventId);

  return eventId;
}

function handleEventUnlisten(args: Record<string, unknown>) {
  const event = args.event as string;
  const eventId = args.eventId as number;

  const entry = eventListeners.get(eventId);
  if (entry) {
    unregisterCallback(entry.handlerId);
    eventListeners.delete(eventId);
  }

  const nameSet = eventListenersByName.get(event);
  if (nameSet) {
    nameSet.delete(eventId);
    if (nameSet.size === 0) {
      eventListenersByName.delete(event);
    }
  }
}

function handleEventEmit(args: Record<string, unknown>) {
  const event = args.event as string;
  const payload = args.payload;
  dispatchEvent(event, payload);
}

/** 내부: 등록된 모든 리스너에게 이벤트 디스패치 */
function dispatchEvent(event: string, payload: unknown) {
  const listenerIds = eventListenersByName.get(event);
  if (!listenerIds) return;

  for (const eventId of listenerIds) {
    const entry = eventListeners.get(eventId);
    if (entry) {
      runCallback(entry.handlerId, {
        event,
        id: eventId,
        payload,
      });
    }
  }
}

// ── WS 메시지 수신 → Tauri 이벤트 디스패치 ──

function onWsMessage(envelope: ObsEnvelope) {
  switch (envelope.type) {
    // 범용 이벤트 포워딩 (§12.12)
    case 'tauri_event': {
      const { event, data } = envelope.payload as {
        event: string;
        data: unknown;
      };
      dispatchEvent(event, data);
      break;
    }

    // WS RPC 응답
    case 'invoke_response': {
      const resp = envelope.payload as {
        requestId: string;
        result?: unknown;
        error?: string;
      };
      const pending = pendingRpc.get(resp.requestId);
      if (pending) {
        pendingRpc.delete(resp.requestId);
        if (resp.error) {
          pending.reject(new Error(resp.error));
        } else {
          pending.resolve(resp.result);
        }
      }
      break;
    }

    case 'snapshot': {
      // 재연결/lag 복구 시 snapshot 수신 — 내용은 버리고 재동기화 신호만 발행
      // 'obs:resync'는 shim 로컬 합성 이벤트 (백엔드 emit 아님 —
      // register_event_forwarding 등록 금지, 네이티브에서는 발화하지 않음)
      _snapshotReceived = true;
      dispatchEvent('obs:resync', null);
      break;
    }
  }
}

// ── WS 전송 ──

function sendWsMessage(type: string, payload: unknown = null) {
  if (!ws || ws.readyState !== WebSocket.OPEN) return;
  const envelope: ObsEnvelope = {
    v: OBS_PROTOCOL_VERSION,
    type,
    seq: seqCounter++,
    ts: Date.now(),
    payload,
  };
  ws.send(JSON.stringify(envelope));
}

// ── invoke 핸들러 ──

async function shimInvoke(
  cmd: string,
  args: Record<string, unknown> = {},
  _options?: unknown,
): Promise<unknown> {
  // 1. 이벤트 플러그인 커맨드 (프론트엔드 로컬)
  if (cmd === 'plugin:event|listen') {
    return handleEventListen(args);
  }
  if (cmd === 'plugin:event|unlisten') {
    handleEventUnlisten(args);
    return;
  }
  if (cmd === 'plugin:event|emit' || cmd === 'plugin:event|emit_to') {
    handleEventEmit(args);
    return;
  }

  // 2. 허용 목록 검사. 차단한 요청을 성공처럼 반환하지 않는다.
  if (!allowedCommands.has(cmd)) {
    throw new Error(`[IPC Shim] Command is not available in OBS: ${cmd}`);
  }

  // 3. WS RPC (백엔드가 처리)
  if (!ws || ws.readyState !== WebSocket.OPEN) {
    return Promise.reject(new Error(`[IPC Shim] WS not connected: ${cmd}`));
  }

  const requestId = `rpc_${Date.now()}_${Math.random().toString(36).slice(2)}`;
  return new Promise((resolve, reject) => {
    pendingRpc.set(requestId, { resolve, reject });
    sendWsMessage('invoke_request', { requestId, command: cmd, args });

    // 타임아웃 10초
    setTimeout(() => {
      if (pendingRpc.has(requestId)) {
        pendingRpc.delete(requestId);
        reject(new Error(`[IPC Shim] RPC timeout: ${cmd}`));
      }
    }, 10000);
  });
}

// ── convertFileSrc shim ──

function shimConvertFileSrc(filePath: string, _protocol = 'asset'): string {
  // OBS HTTP 서버의 /media/ 엔드포인트로 변환
  // 백엔드가 base64url(no-pad)을 기대하므로 표준 base64 → base64url 변환
  const bytes = new TextEncoder().encode(filePath);
  const binary = Array.from(bytes, (b) => String.fromCharCode(b)).join('');
  const encoded = btoa(binary)
    .replace(/\+/g, '-')
    .replace(/\//g, '_')
    .replace(/=+$/, '');
  const tokenParam = connToken ? `?token=${connToken}` : '';
  return `http://${connHost}:${connPort}/media/${encoded}${tokenParam}`;
}

// ── 공개 API ──

/**
 * IPC shim 초기화. WS 연결 → hello_ack(allowedList 수신) → snapshot 수신 → 글로벌 설치.
 * 반드시 dmnoteApi import 전에 호출.
 */
export function initIpcShim(
  wsUrl: string,
  token: string,
  viewerKind?: KeyViewerKind,
  client: ViewerPageClient = 'obs-browser',
): Promise<void> {
  disposed = false;
  windowLabel = obsWindowLabel(viewerKind);

  // 연결 정보 파싱 (convertFileSrc에서 사용)
  try {
    const url = new URL(wsUrl);
    connHost = url.hostname || '127.0.0.1';
    connPort = url.port || '34891';
  } catch {
    connHost = '127.0.0.1';
    connPort = '34891';
  }
  connToken = token;

  return new Promise((resolve, reject) => {
    let resolved = false;

    const scheduleReconnect = () => {
      if (disposed) return;
      if (reconnectTimer) clearTimeout(reconnectTimer);
      reconnectTimer = setTimeout(connect, RECONNECT_DELAY_MS);
    };

    const connect = () => {
      reconnectTimer = null;
      if (disposed) return;

      allowedCommands.clear();
      clearSnapshotTimer();
      const socket = new WebSocket(wsUrl);
      ws = socket;
      // 교체되었거나 버려진 소켓의 늦은 콜백은 무시한다
      const current = () => ws === socket;
      let snapshotSeen = false;

      if (client === 'game') {
        // 게임 화면 페이지: 이 소켓이 첫 snapshot 없이 15초 지나면 버리고 3초 뒤 다시 연결.
        // 처음 약속(promise)은 쓸 수 있을 때까지 그대로 기다린다.
        snapshotTimer = setTimeout(() => {
          snapshotTimer = null;
          if (!current() || snapshotSeen) return;
          ws = null;
          socket.onopen =
            socket.onmessage =
            socket.onclose =
            socket.onerror =
              null;
          try {
            socket.close();
          } catch {
            // 이미 닫힌 소켓
          }
          scheduleReconnect();
        }, GAME_SNAPSHOT_TIMEOUT_MS);
      }

      socket.onopen = () => {
        if (!current()) return;
        sendWsMessage('hello', {
          client,
          protocol: OBS_PROTOCOL_VERSION,
          appVersion: '',
          resumeFromSeq: 0,
          token: token || undefined,
        });
      };

      socket.onmessage = (event) => {
        if (!current()) return;
        let envelope: ObsEnvelope;
        try {
          envelope = JSON.parse(event.data as string) as ObsEnvelope;
        } catch {
          return;
        }

        if (envelope.type === 'hello_ack') {
          const payload = envelope.payload as HelloAckPayload;
          allowedCommands = new Set(payload.allowedList ?? []);
          return;
        }

        if (envelope.type === 'ping') {
          sendWsMessage('pong');
          return;
        }

        if (envelope.type === 'error') {
          const payload = envelope.payload as Record<string, unknown>;
          if (
            payload?.code === 'AUTH_FAILED' ||
            payload?.code === 'PROTOCOL_MISMATCH'
          ) {
            // 다시 시도해도 같은 답이 오므로 재연결하지 않는다
            disposed = true;
            clearSnapshotTimer();
            if (!resolved) {
              resolved = true;
              reject(
                new Error(
                  payload.code === 'AUTH_FAILED'
                    ? 'OBS auth failed'
                    : 'OBS protocol mismatch - refresh the browser source',
                ),
              );
            }
          }
          return;
        }

        if (envelope.type === 'snapshot') {
          snapshotSeen = true;
          clearSnapshotTimer();
        }

        // snapshot 수신 시 글로벌 설치 후 resolve
        if (envelope.type === 'snapshot' && !resolved) {
          _snapshotReceived = true;
          installGlobals();
          resolved = true;
          resolve();
          return;
        }

        // 이후 메시지는 이벤트로 디스패치
        onWsMessage(envelope);
      };

      socket.onclose = () => {
        if (!current()) return;
        ws = null;
        clearSnapshotTimer();
        scheduleReconnect();
      };

      socket.onerror = () => {
        // onclose에서 처리
      };
    };

    // 초기 연결 타임아웃 15초
    // 게임 화면 페이지는 늦은 snapshot을 소켓별 시계가 다루므로 전체 제한이 없다
    const initTimeout =
      client === 'game'
        ? null
        : setTimeout(() => {
            if (!resolved) {
              resolved = true;
              reject(new Error('[IPC Shim] Connection timeout'));
            }
          }, 15000);

    const originalResolve = resolve;
    resolve = (value) => {
      if (initTimeout) clearTimeout(initTimeout);
      originalResolve(value);
    };
    const originalReject = reject;
    reject = (reason) => {
      if (initTimeout) clearTimeout(initTimeout);
      originalReject(reason);
    };

    connect();
  });
}

/** 글로벌 객체에 shim 설치 */
function installGlobals() {
  // __TAURI_INTERNALS__
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  (window as any).__TAURI_INTERNALS__ = {
    invoke: shimInvoke,
    transformCallback: registerCallback,
    unregisterCallback,
    runCallback,
    callbacks,
    convertFileSrc: shimConvertFileSrc,
    metadata: {
      currentWindow: { label: windowLabel },
      currentWebview: { windowLabel, label: windowLabel },
    },
  };

  // __TAURI_EVENT_PLUGIN_INTERNALS__
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  (window as any).__TAURI_EVENT_PLUGIN_INTERNALS__ = {
    unregisterListener: (event: string, eventId: number) => {
      handleEventUnlisten({ event, eventId });
    },
  };

  // isTauri 플래그 (isTauri() 함수가 참조)
  (globalThis as Record<string, unknown>).isTauri = true;
}

/** shim 해제 */
export function disposeIpcShim() {
  disposed = true;

  if (reconnectTimer) {
    clearTimeout(reconnectTimer);
    reconnectTimer = null;
  }
  clearSnapshotTimer();

  if (ws) {
    const closing = ws;
    ws = null;
    closing.close();
  }

  // 대기 중인 RPC 전부 reject
  for (const [id, pending] of pendingRpc) {
    pending.reject(new Error('[IPC Shim] Disposed'));
    pendingRpc.delete(id);
  }

  callbacks.clear();
  eventListeners.clear();
  eventListenersByName.clear();
  allowedCommands.clear();
  _snapshotReceived = false;
}
