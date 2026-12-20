import { describe, expect, it } from 'vitest';
import {
  getKeyLimiterStatusPresentation,
  type GameLinkStatus,
} from './keyLimiterStatusPresentation';

const status = (change: Partial<GameLinkStatus>) =>
  getKeyLimiterStatusPresentation({
    game: 'ready',
    elementEnabled: false,
    delivery: 'idle',
    hasUnsupportedKeys: false,
    ...change,
  });

describe('getKeyLimiterStatusPresentation', () => {
  it('shows the game link and warns when Element owns the limiter', () => {
    expect(status({})).toEqual({
      labelKey: 'keyLimiter.connected',
      tone: 'success',
      icon: 'none',
    });
    expect(
      status({
        elementEnabled: true,
        delivery: 'applied',
        hasUnsupportedKeys: true,
      }),
    ).toEqual({
      labelKey: 'keyLimiter.elementEnabled',
      tone: 'warning',
      icon: 'warning',
    });
    expect(status({ elementEnabled: true, delivery: 'error' }).labelKey).toBe(
      'keyLimiter.elementEnabled',
    );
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
    expect(status({ delivery: 'sending' })).toMatchObject({
      labelKey: 'keyLimiter.sending',
      tone: 'progress',
    });
    expect(status({ delivery: 'applied' })).toMatchObject({
      labelKey: 'keyLimiter.applied',
      tone: 'success',
    });
    expect(status({ delivery: 'released' }).labelKey).toBe(
      'keyLimiter.released',
    );
    expect(status({ hasUnsupportedKeys: true })).toMatchObject({
      labelKey: 'keyLimiter.partial',
      tone: 'warning',
    });
    expect(status({ delivery: 'error' }).labelKey).toBe(
      'keyLimiter.deliveryFailed',
    );
  });

  it('ignores stale key feedback after the channel goes away', () => {
    expect(
      status({ game: 'unavailable', elementEnabled: true, delivery: 'applied' })
        .labelKey,
    ).toBe('keyLimiter.unavailable');
  });

  it('gives a version mismatch precedence over everything', () => {
    expect(
      status({
        game: 'version-mismatch',
        elementEnabled: true,
        delivery: 'sending',
      }).labelKey,
    ).toBe('keyLimiter.versionMismatch');
    expect(status({ game: 'version-mismatch' }).labelKey).toBe(
      'keyLimiter.versionMismatch',
    );
  });
});
