import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { disposeIpcShim, initIpcShim } from './ipcShim';

class MockSocket {
  static readonly OPEN = 1;
  static latest: MockSocket;
  static all: MockSocket[] = [];
  closed = false;
  readonly readyState = MockSocket.OPEN;
  onopen: (() => void) | null = null;
  onmessage: ((event: { data: string }) => void) | null = null;
  onclose: (() => void) | null = null;
  onerror: (() => void) | null = null;
  sent: Array<{ type: string; payload: Record<string, unknown> }> = [];

  constructor() {
    MockSocket.latest = this;
    MockSocket.all.push(this);
  }

  send(message: string) {
    this.sent.push(JSON.parse(message));
  }

  close() {
    this.closed = true;
    this.onclose?.();
  }

  receive(type: string, payload: unknown) {
    this.onmessage?.({
      data: JSON.stringify({ v: 2, seq: 1, ts: 0, type, payload }),
    });
  }
}

function invoke(command: string) {
  return (
    window as unknown as {
      __TAURI_INTERNALS__: { invoke(command: string): Promise<unknown> };
    }
  ).__TAURI_INTERNALS__.invoke(command);
}

beforeEach(() => {
  MockSocket.all = [];
  vi.useFakeTimers();
  vi.stubGlobal('WebSocket', MockSocket);
});

afterEach(() => {
  disposeIpcShim();
  vi.clearAllTimers();
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe('DmNote v2 OBS protocol', () => {
  it('uses protocol 2 and exact server command allowlisting', async () => {
    const initialized = initIpcShim('ws://127.0.0.1:34891', 'token', 'foot');
    const socket = MockSocket.latest;
    socket.onopen?.();
    expect(socket.sent[0]).toMatchObject({
      type: 'hello',
      payload: { protocol: 2, token: 'token' },
    });
    socket.receive('hello_ack', { allowedList: ['app_bootstrap'] });
    socket.receive('snapshot', {});
    await initialized;

    await expect(invoke('app_bootstrap_extra')).rejects.toThrow(
      'Command is not available in OBS',
    );
    expect(socket.sent).toHaveLength(1);

    const response = invoke('app_bootstrap');
    const request = socket.sent[1];
    socket.receive('invoke_response', {
      requestId: request.payload.requestId,
      result: { selectedViewerTabs: { hand: 'hand', foot: 'foot' } },
    });
    await expect(response).resolves.toMatchObject({
      selectedViewerTabs: { foot: 'foot' },
    });
  });

  it('says in its hello whether the game or an OBS source shows the page', () => {
    void initIpcShim('ws://127.0.0.1:34891', 'token').catch(() => undefined);
    MockSocket.latest.onopen?.();
    expect(MockSocket.latest.sent[0].payload).toMatchObject({
      client: 'obs-browser',
    });
    disposeIpcShim();

    void initIpcShim('ws://127.0.0.1:34891', 'token', 'hand', 'game').catch(
      () => undefined,
    );
    MockSocket.latest.onopen?.();
    expect(MockSocket.latest.sent[0].payload).toMatchObject({ client: 'game' });
  });

  it('rejects RPC when a hello acknowledgement omits the allowlist', async () => {
    const initialized = initIpcShim('ws://127.0.0.1:34891', 'token');
    MockSocket.latest.receive('hello_ack', {});
    MockSocket.latest.receive('snapshot', {});
    await initialized;
    await expect(invoke('app_bootstrap')).rejects.toThrow(
      'Command is not available in OBS',
    );
  });

  it('fails initialization clearly for a protocol mismatch', async () => {
    const initialized = initIpcShim('ws://127.0.0.1:34891', 'token');
    MockSocket.latest.receive('error', { code: 'PROTOCOL_MISMATCH' });
    await expect(initialized).rejects.toThrow('refresh the browser source');
    expect(vi.getTimerCount()).toBe(0);
  });
});

describe('the game page waiting for its first snapshot', () => {
  const url = 'ws://127.0.0.1:34891';
  const game = () => initIpcShim(url, 'token', 'hand', 'game');
  const settled = (promise: Promise<void>) => {
    const state = { done: false, error: undefined as unknown };
    promise.then(
      () => (state.done = true),
      (error) => (state.error = error),
    );
    return state;
  };
  const flush = () => vi.advanceTimersByTimeAsync(0);

  it('drops a socket without a snapshot after 15 s and keeps waiting in the same promise', async () => {
    const initialized = game();
    const state = settled(initialized);
    const first = MockSocket.latest;
    first.onopen?.();
    await vi.advanceTimersByTimeAsync(14_999);
    expect(first.closed).toBe(false);
    await vi.advanceTimersByTimeAsync(1);
    expect(first.closed).toBe(true);
    expect(MockSocket.all).toHaveLength(1);
    // The old total 15 s limit is gone: nothing rejects, the next socket follows 3 s later.
    await vi.advanceTimersByTimeAsync(2_999);
    expect(MockSocket.all).toHaveLength(1);
    await vi.advanceTimersByTimeAsync(1);
    expect(MockSocket.all).toHaveLength(2);
    expect(state.done).toBe(false);
    expect(state.error).toBeUndefined();

    // Late callbacks of the dropped socket reach nothing.
    first.receive('hello_ack', { allowedList: ['app_bootstrap'] });
    first.receive('snapshot', {});
    await flush();
    expect(state.done).toBe(false);

    // The second socket also stalls; a third one gets its snapshot long after 15 s.
    await vi.advanceTimersByTimeAsync(15_000 + 3_000);
    expect(MockSocket.all).toHaveLength(3);
    const third = MockSocket.latest;
    third.onopen?.();
    third.receive('hello_ack', { allowedList: ['app_bootstrap'] });
    await vi.advanceTimersByTimeAsync(10_000);
    third.receive('snapshot', {});
    await initialized;
    expect(state.done).toBe(true);
    expect(third.closed).toBe(false);
    // Usable, and nothing is left ticking against the working socket.
    expect(vi.getTimerCount()).toBe(0);
    await vi.advanceTimersByTimeAsync(60_000);
    expect(third.closed).toBe(false);
  });

  it('does not let a late snapshot of an older socket end the wait of the new one', async () => {
    const initialized = game();
    const state = settled(initialized);
    const first = MockSocket.latest;
    await vi.advanceTimersByTimeAsync(15_000 + 3_000);
    const second = MockSocket.latest;
    expect(second).not.toBe(first);
    first.receive('snapshot', {});
    first.onclose?.();
    await flush();
    expect(state.done).toBe(false);
    expect(second.closed).toBe(false);
    second.receive('snapshot', {});
    await initialized;
  });

  it('holds a reconnect after a good snapshot to the same 15 s rule', async () => {
    const initialized = game();
    const first = MockSocket.latest;
    first.receive('hello_ack', { allowedList: [] });
    first.receive('snapshot', {});
    await initialized;
    // A working socket is never dropped for lack of news.
    await vi.advanceTimersByTimeAsync(60_000);
    expect(first.closed).toBe(false);

    first.close();
    await vi.advanceTimersByTimeAsync(3_000);
    expect(MockSocket.all).toHaveLength(2);
    const second = MockSocket.latest;
    await vi.advanceTimersByTimeAsync(15_000);
    expect(second.closed).toBe(true);
    await vi.advanceTimersByTimeAsync(3_000);
    expect(MockSocket.all).toHaveLength(3);
    const third = MockSocket.latest;
    third.receive('snapshot', {});
    await vi.advanceTimersByTimeAsync(60_000);
    expect(third.closed).toBe(false);
    expect(MockSocket.all).toHaveLength(3);
  });

  it.each(['AUTH_FAILED', 'PROTOCOL_MISMATCH'])(
    'never retries %s',
    async (code) => {
      const initialized = game();
      const rejected = expect(initialized).rejects.toThrow();
      MockSocket.latest.receive('error', { code });
      await rejected;
      expect(vi.getTimerCount()).toBe(0);
      MockSocket.latest.close();
      await vi.advanceTimersByTimeAsync(60_000);
      expect(MockSocket.all).toHaveLength(1);
    },
  );

  it('leaves no timer behind once disposed', async () => {
    void game().catch(() => undefined);
    await vi.advanceTimersByTimeAsync(15_000);
    expect(vi.getTimerCount()).toBeGreaterThan(0);
    disposeIpcShim();
    expect(vi.getTimerCount()).toBe(0);
    await vi.advanceTimersByTimeAsync(60_000);
    expect(MockSocket.all).toHaveLength(1);
  });

  it('keeps the OBS browser source on its single 15 s limit and error', async () => {
    const initialized = initIpcShim(url, 'token');
    const rejected = expect(initialized).rejects.toThrow('Connection timeout');
    await vi.advanceTimersByTimeAsync(15_000);
    await rejected;
    // It did not drop the socket for lack of a snapshot: only the reconnect rule applies.
    expect(MockSocket.all[0].closed).toBe(false);
  });
});
