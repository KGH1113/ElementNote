import { describe, expect, it } from 'vitest';
import {
  getKeyLimiterStatusPresentation,
  type GameLinkStatus,
} from './keyLimiterStatusPresentation';

const status = (change: Partial<GameLinkStatus>) =>
  getKeyLimiterStatusPresentation({
    game: 'ready',
    limiter: 'unavailable',
    delivery: 'idle',
    hasUnsupportedKeys: false,
    ...change,
  });

describe('getKeyLimiterStatusPresentation', () => {
  it('reads the game link from ElementNoteMod, not from the old key limiter', () => {
    // Today's Element has no key limiter channel: the link alone is connected.
    expect(status({})).toEqual({
      labelKey: 'keyLimiter.connected',
      tone: 'success',
      icon: 'none',
    });
    // Nothing of the limiter is claimed without its channel, even for leftovers.
    expect(
      status({ delivery: 'applied', hasUnsupportedKeys: true }).labelKey,
    ).toBe('keyLimiter.connected');
    expect(status({ delivery: 'error' }).labelKey).toBe('keyLimiter.connected');
  });

  it('says what is wrong before the game link is up', () => {
    expect(status({ game: 'connecting' })).toMatchObject({
      labelKey: 'keyLimiter.connecting',
      tone: 'neutral',
      icon: 'progress',
    });
    expect(status({ game: 'retrying' })).toMatchObject({
      labelKey: 'keyLimiter.reconnecting',
      tone: 'warning',
    });
    expect(status({ game: 'unavailable' })).toMatchObject({
      labelKey: 'keyLimiter.unavailable',
      tone: 'warning',
    });
    expect(status({ game: 'disconnected' })).toMatchObject({
      labelKey: 'keyLimiter.disconnected',
      tone: 'error',
    });
    expect(status({ game: 'disposed' }).labelKey).toBe('keyLimiter.connecting');
  });

  it('keeps the limiter feedback while its channel is ready', () => {
    expect(status({ limiter: 'ready', delivery: 'sending' })).toMatchObject({
      labelKey: 'keyLimiter.sending',
      tone: 'progress',
    });
    expect(status({ limiter: 'ready', delivery: 'applied' })).toMatchObject({
      labelKey: 'keyLimiter.applied',
      tone: 'success',
    });
    expect(status({ limiter: 'ready', delivery: 'released' }).labelKey).toBe(
      'keyLimiter.released',
    );
    expect(
      status({ limiter: 'ready', hasUnsupportedKeys: true }),
    ).toMatchObject({ labelKey: 'keyLimiter.partial', tone: 'warning' });
    expect(status({ limiter: 'ready', delivery: 'error' }).labelKey).toBe(
      'keyLimiter.deliveryFailed',
    );
  });

  it('counts a ready limiter as a live game link on its own', () => {
    // An Element that still has the limiter but no ElementNoteMod beside it.
    expect(
      status({ game: 'unavailable', limiter: 'ready', delivery: 'applied' })
        .labelKey,
    ).toBe('keyLimiter.applied');
  });

  it('gives a version mismatch precedence over everything', () => {
    expect(
      status({
        game: 'ready',
        limiter: 'version-mismatch',
        delivery: 'sending',
      }).labelKey,
    ).toBe('keyLimiter.versionMismatch');
    expect(status({ game: 'version-mismatch' }).labelKey).toBe(
      'keyLimiter.versionMismatch',
    );
  });
});
