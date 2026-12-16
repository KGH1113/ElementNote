import type { MessageState } from '@src/renderer/application/ports/messagePort';
import type { KeyLimiterConnectionState } from '@src/renderer/ipc/keyLimiterIpcCoordinator';
import {
  useKeyLimiterStatusStore,
  type KeyLimiterDeliveryState,
} from '@stores/useKeyLimiterStatusStore';

export type StatusIcon = 'none' | 'progress' | 'check' | 'warning' | 'error';

export interface StatusPresentation {
  labelKey: string;
  tone: 'neutral' | 'progress' | 'success' | 'warning' | 'error';
  icon: StatusIcon;
}

export interface GameLinkStatus {
  /** ElementNoteMod's `element-note` channel: the game link itself. */
  game: MessageState;
  /** Element's old key limiter channel; ready only beside an Element that still offers it. */
  limiter: KeyLimiterConnectionState;
  delivery: KeyLimiterDeliveryState;
  hasUnsupportedKeys: boolean;
}

/**
 * The link to the game comes from the `element-note` channel. The key limiter's
 * own states (sending, applied, partial) show only while its channel is
 * ready; without it the link is just connected, claiming nothing of the limiter.
 */
export function getKeyLimiterStatusPresentation({
  game,
  limiter,
  delivery,
  hasUnsupportedKeys,
}: GameLinkStatus): StatusPresentation {
  if (game === 'version-mismatch' || limiter === 'version-mismatch') {
    return {
      labelKey: 'keyLimiter.versionMismatch',
      tone: 'error',
      icon: 'error',
    };
  }
  const limiterReady = limiter === 'ready';
  if (game !== 'ready' && !limiterReady) {
    if (game === 'retrying') {
      return {
        labelKey: 'keyLimiter.reconnecting',
        tone: 'warning',
        icon: 'warning',
      };
    }
    if (game === 'unavailable') {
      return {
        labelKey: 'keyLimiter.unavailable',
        tone: 'warning',
        icon: 'warning',
      };
    }
    if (game === 'disconnected') {
      return {
        labelKey: 'keyLimiter.disconnected',
        tone: 'error',
        icon: 'error',
      };
    }
    return {
      labelKey: 'keyLimiter.connecting',
      tone: 'neutral',
      icon: 'progress',
    };
  }
  if (!limiterReady) {
    return { labelKey: 'keyLimiter.connected', tone: 'success', icon: 'none' };
  }
  if (delivery === 'error') {
    return {
      labelKey: 'keyLimiter.deliveryFailed',
      tone: 'error',
      icon: 'error',
    };
  }
  if (delivery === 'sending') {
    return {
      labelKey: 'keyLimiter.sending',
      tone: 'progress',
      icon: 'progress',
    };
  }
  if (delivery === 'applied') {
    return { labelKey: 'keyLimiter.applied', tone: 'success', icon: 'check' };
  }
  if (delivery === 'released') {
    return { labelKey: 'keyLimiter.released', tone: 'success', icon: 'check' };
  }
  if (hasUnsupportedKeys) {
    return { labelKey: 'keyLimiter.partial', tone: 'warning', icon: 'warning' };
  }
  return { labelKey: 'keyLimiter.connected', tone: 'success', icon: 'none' };
}

/** The game connection as the top bar and the settings both show it. */
export function useKeyLimiterStatusPresentation(): StatusPresentation {
  const game = useKeyLimiterStatusStore((state) => state.gameState);
  const limiter = useKeyLimiterStatusStore((state) => state.connectionState);
  const delivery = useKeyLimiterStatusStore((state) => state.deliveryState);
  const hasUnsupportedKeys = useKeyLimiterStatusStore(
    (state) => (state.lastAcknowledgement?.unsupportedKeys.length ?? 0) > 0,
  );
  return getKeyLimiterStatusPresentation({
    game,
    limiter,
    delivery,
    hasUnsupportedKeys,
  });
}
