import type { MessageState } from '@src/renderer/application/ports/messagePort';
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
  elementEnabled: boolean;
  delivery: KeyLimiterDeliveryState;
  hasUnsupportedKeys: boolean;
}

/** A game connection and key limiter now share ElementNoteMod's channel. */
export function getKeyLimiterStatusPresentation({
  game,
  elementEnabled,
  delivery,
  hasUnsupportedKeys,
}: GameLinkStatus): StatusPresentation {
  if (game === 'version-mismatch') {
    return {
      labelKey: 'keyLimiter.versionMismatch',
      tone: 'error',
      icon: 'error',
    };
  }
  if (game !== 'ready') {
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
  if (elementEnabled) {
    return {
      labelKey: 'keyLimiter.elementEnabled',
      tone: 'warning',
      icon: 'warning',
    };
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
  const game = useKeyLimiterStatusStore((state) => state.connectionState);
  const elementEnabled = useKeyLimiterStatusStore(
    (state) => state.elementEnabled,
  );
  const delivery = useKeyLimiterStatusStore((state) => state.deliveryState);
  const hasUnsupportedKeys = useKeyLimiterStatusStore(
    (state) => (state.lastAcknowledgement?.unsupportedKeys.length ?? 0) > 0,
  );
  return getKeyLimiterStatusPresentation({
    game,
    elementEnabled,
    delivery,
    hasUnsupportedKeys,
  });
}
