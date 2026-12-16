import { invoke } from '@tauri-apps/api/core';
import {
  KeyLimiterIpcCoordinator,
  type KeyLimiterCoordinatorOptions,
} from '../ipc/keyLimiterIpcCoordinator';
import { ElementRenderIpcCoordinator } from '../render/elementRenderIpcCoordinator';
import type { RenderSurfacePort } from '../application/ports/renderSurfacePort';
import { NativeViewerIpcCoordinator } from '../nativeViewers/nativeViewerIpcCoordinator';
import {
  KeyCounterIpcCoordinator,
  type KeyCounts,
} from '../ipc/keyCounterIpcCoordinator';
import { ProfileKeyViewersIpcCoordinator } from '../ipc/profileKeyViewersIpcCoordinator';
import { requestViewerEdit } from '../nativeViewers/viewerEditRequests';
import type { SchedulerPort } from '../application/ports/messagePort';
import { SdkMessagePort } from '../infrastructure/ipc/sdkMessagePort';
import { connectIpc, type IpcConnection } from 'adofai-ipc/transport';
import { NativeWebSocketTransport } from '../infrastructure/ipc/nativeWebSocketTransport';
import { ConnectionSupervisor } from '../application/connectionSupervisor';
import { quitWhenGameLeaves } from '../application/gameOwnedLifetime';
import { appApi, windowApi } from '@api/modules/appApi';
import type { MessageState } from '../application/ports/messagePort';
import { usePluginDisplayElementStore } from '@stores/plugin/usePluginDisplayElementStore';
import { subscribe } from '@api/modules/shared';
import { useSettingsStore } from '@stores/useSettingsStore';
import { IPC_NAMESPACES, type IpcNamespaceName } from '../ipc/namespaces';
export const wallClockScheduler: SchedulerPort = {
  delay(callback, milliseconds) {
    const id = setTimeout(callback, milliseconds);
    return () => clearTimeout(id);
  },
  repeat(callback, milliseconds) {
    const id = setInterval(callback, milliseconds);
    return () => clearInterval(id);
  },
};
let supervisor: ConnectionSupervisor<IpcConnection> | undefined;
const messagePorts = new Map<IpcNamespaceName, SdkMessagePort>();
const ELEMENT = IPC_NAMESPACES.element.name;
const ELEMENT_NOTE = IPC_NAMESPACES.elementNote.name;
function applicationMessages(namespace: IpcNamespaceName): SdkMessagePort {
  supervisor ??= new ConnectionSupervisor(
    {
      connect: () =>
        connectIpc({
          transportFactory: (url, protocol) =>
            new NativeWebSocketTransport(url, protocol),
        }),
      isIncompatible: (error) =>
        (error as { code?: string })?.code === 'INCOMPATIBLE',
    },
    wallClockScheduler,
  );
  let port = messagePorts.get(namespace);
  if (!port) {
    port = new SdkMessagePort(supervisor.start(), namespace);
    messagePorts.set(namespace, port);
    supervisor.onState((state: MessageState, error) =>
      port.setConnectionState(state, error),
    );
  }
  return port;
}
async function closeApplicationMessages(): Promise<void> {
  const current = supervisor;
  supervisor = undefined;
  current?.stop();
  await current
    ?.start()
    .then((connection) => connection.close())
    .catch(() => {});
  messagePorts.clear();
}
export function createKeyLimiterCoordinator(
  options: Omit<KeyLimiterCoordinatorOptions, 'messages' | 'scheduler'> = {},
): KeyLimiterIpcCoordinator {
  return new KeyLimiterIpcCoordinator({
    ...options,
    messages: applicationMessages(ELEMENT),
    scheduler: wallClockScheduler,
  });
}
/** The game link itself: ElementNoteMod's channel, not Element's old key limiter. */
export function watchGameConnection(
  listener: (state: MessageState) => void,
): () => void {
  return applicationMessages(ELEMENT_NOTE).onState((state) => listener(state));
}
export function startRenderMessages(): () => Promise<void> {
  // One native render service; it refuses a second session while one runs.
  const surface: RenderSurfacePort = {
    begin: (request) =>
      invoke('dmnote_render_begin', {
        request: {
          ...request,
          pluginElements: JSON.parse(
            JSON.stringify(usePluginDisplayElementStore.getState().elements),
          ),
          localStorage: Object.fromEntries(
            Object.keys(localStorage).map((key) => [
              key,
              localStorage.getItem(key),
            ]),
          ),
        },
      }),
    frame: (request) => invoke('dmnote_render_frame', { request }),
    finish: (request) => invoke('dmnote_render_finish', { request }),
    end: (sessionId) => invoke('dmnote_render_end', { sessionId }),
    touch: () => invoke('dmnote_render_touch'),
  };
  // Element's replay renders (OrbitRender) over the game's `element` channel.
  const elementRenders = new ElementRenderIpcCoordinator(
    applicationMessages(ELEMENT),
    surface,
    wallClockScheduler,
  );
  // ElementNoteMod places the in-game viewers.
  const viewers = new NativeViewerIpcCoordinator(
    applicationMessages(ELEMENT_NOTE),
    {
      describe: (sessionId) => invoke('dmnote_native_describe', { sessionId }),
      onChanged: (listener) => subscribe('native-viewers:changed', listener),
      inGameEnabled: () => useSettingsStore.getState().inGameViewersEnabled,
      onInGameChanged: (listener) =>
        useSettingsStore.subscribe((state, previous) => {
          if (state.inGameViewersEnabled !== previous.inGameViewersEnabled)
            listener();
        }),
      // The tab switches first so the window comes forward already on it.
      edit: async (viewerKind) => {
        requestViewerEdit(viewerKind);
        await windowApi.showMain();
      },
    },
    wallClockScheduler,
  );
  // TUFReplay saves these counts with each run and replays count apart from them.
  const keyCounters = new KeyCounterIpcCoordinator(
    applicationMessages(ELEMENT),
    {
      read: () => invoke<KeyCounts>('keys_get_counters'),
      beginReplay: (counters) => invoke('keys_replay_begin', { counters }),
      endReplay: () => invoke('keys_replay_end'),
    },
  );
  // Each Element profile keeps its own key viewers; the game says when to swap them.
  const profileKeyViewers = new ProfileKeyViewersIpcCoordinator(
    applicationMessages(ELEMENT),
    {
      owner: () => invoke<string | null>('profile_key_viewers_owner'),
      save: (path) => invoke('profile_key_viewers_save', { path }),
      swap: (save, load, owner, expected) =>
        invoke('profile_key_viewers_swap', { save, load, owner, expected }),
    },
  );
  const stop = async () => {
    profileKeyViewers.dispose();
    await keyCounters.dispose();
    await viewers.dispose();
    await elementRenders.dispose();
    await closeApplicationMessages();
  };
  window.addEventListener(
    'pagehide',
    () => {
      void stop();
    },
    { once: true },
  );
  return stop;
}
/** An app the game opened (ElementNoteMod's auto open/close) closes with the game. */
export async function startGameOwnedLifetime(): Promise<void> {
  const launch = await appApi.launchContext().catch(() => null);
  if (!launch?.launchedByGame) return;
  quitWhenGameLeaves(
    applicationMessages(ELEMENT_NOTE),
    wallClockScheduler,
    () => void appApi.quit(),
  );
}
