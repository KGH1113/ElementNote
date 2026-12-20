import type {
  MessagePort,
  MessageState,
  SchedulerPort,
  Unsubscribe,
} from '../application/ports/messagePort';
import type { KeyLimiterSyncRequest } from './keyLimiterSnapshot';
export type KeyLimiterConnectionState = MessageState;
export interface KeyLimiterSyncResponse {
  elementEnabled?: boolean;
  ok: boolean;
  applied: boolean;
  reason: string;
  message?: string;
  enabled: boolean;
  sessionId: string;
  revision: number;
  supportedKeys: string[];
  unsupportedKeys: string[];
}
export interface KeyLimiterCoordinatorOptions {
  messages: MessagePort;
  scheduler: SchedulerPort;
  debounceMs?: number;
  acknowledgementMs?: number;
  retryMs?: number;
  onStateChange?: (state: KeyLimiterConnectionState, error?: unknown) => void;
  onElementChange?: (enabled: boolean) => void;
  onSyncStart?: (request: KeyLimiterSyncRequest) => void;
  onSyncResult?: (
    request: KeyLimiterSyncRequest,
    response: KeyLimiterSyncResponse,
  ) => void;
  onSyncError?: (request: KeyLimiterSyncRequest, error: unknown) => void;
}
/** Publishes the latest desired profile; transport readiness and results arrive as events. */
export class KeyLimiterIpcCoordinator {
  private latest: KeyLimiterSyncRequest | null = null;
  private pending: KeyLimiterSyncRequest | null = null;
  private inFlight: { id: string; request: KeyLimiterSyncRequest } | null =
    null;
  private cancelDebounce?: Unsubscribe;
  private cancelAcknowledgement?: Unsubscribe;
  private cancelRetry?: Unsubscribe;
  private readonly subscriptions: Unsubscribe[];
  private disposed = false;
  private elementEnabled = false;
  private state: MessageState;
  constructor(private readonly options: KeyLimiterCoordinatorOptions) {
    this.state = options.messages.state;
    this.subscriptions = [
      options.messages.on('key-limiter.state.changed', (payload) => {
        const enabled = (payload as { elementEnabled?: unknown } | null)
          ?.elementEnabled;
        if (this.state === 'ready' && typeof enabled === 'boolean')
          this.setElementEnabled(enabled);
      }),
      options.messages.on('key-limiter.profile.applied', (payload, message) => {
        const current = this.inFlight;
        if (!current || message.correlationId !== current.id) return;
        this.clearInFlight();
        const result = payload as KeyLimiterSyncResponse;
        const valid =
          result &&
          typeof result.ok === 'boolean' &&
          typeof result.applied === 'boolean' &&
          typeof result.enabled === 'boolean' &&
          typeof result.reason === 'string' &&
          Number.isSafeInteger(result.revision) &&
          Array.isArray(result.supportedKeys) &&
          result.supportedKeys.every((key) => typeof key === 'string') &&
          Array.isArray(result.unsupportedKeys) &&
          result.unsupportedKeys.every((key) => typeof key === 'string');
        if (
          valid &&
          result.elementEnabled === true &&
          result.sessionId === current.request.sessionId &&
          result.revision === current.request.revision
        ) {
          this.setElementEnabled(true);
          return;
        }
        if (valid) options.onSyncResult?.(current.request, result);
        else
          options.onSyncError?.(
            current.request,
            new Error(
              'The game returned an unreadable key profile. Update the mod and reconnect.',
            ),
          );
        this.flush();
      }),
      ...['command.rejected', 'command.failed'].map((name) =>
        options.messages.on(name, (payload, message) => {
          const current = this.inFlight;
          if (!current || message.correlationId !== current.id) return;
          this.clearInFlight();
          options.onSyncError?.(current.request, payload);
          this.flush();
        }),
      ),
      options.messages.onState((state, error) => {
        this.state = state;
        this.clearRetry();
        options.onStateChange?.(state, error);
        if (state !== 'ready') {
          this.setElementEnabled(false);
          this.clearInFlight();
          this.pending = this.latest;
        } else {
          this.pending = this.latest;
          this.flush();
        }
      }),
    ];
  }
  get connectionState(): KeyLimiterConnectionState {
    return this.state;
  }
  /** Drop obsolete acknowledgements and keep editing locally. When Element
   * lets go, publish the newest tab even if it has the same revision. */
  private setElementEnabled(enabled: boolean): void {
    if (this.elementEnabled === enabled) return;
    this.elementEnabled = enabled;
    this.cancelDebounce?.();
    this.cancelDebounce = undefined;
    this.clearRetry();
    this.clearInFlight();
    this.pending = this.latest;
    this.options.onElementChange?.(enabled);
    if (!enabled) this.flush();
  }
  enqueue(request: KeyLimiterSyncRequest): void {
    if (this.disposed) return;
    this.latest = this.pending = request;
    if (this.elementEnabled) return;
    this.clearRetry();
    this.cancelDebounce?.();
    this.cancelDebounce = this.options.scheduler.delay(() => {
      this.cancelDebounce = undefined;
      this.flush();
    }, this.options.debounceMs ?? 75);
  }
  async flushNow(): Promise<void> {
    this.cancelDebounce?.();
    this.cancelDebounce = undefined;
    this.flush();
  }
  dispose(): void {
    if (this.disposed) return;
    this.disposed = true;
    this.cancelDebounce?.();
    this.clearRetry();
    this.clearInFlight();
    this.subscriptions.forEach((unsubscribe) => unsubscribe());
    this.latest = this.pending = null;
    this.state = 'disposed';
    this.options.onStateChange?.('disposed');
  }
  private clearRetry(): void {
    this.cancelRetry?.();
    this.cancelRetry = undefined;
  }
  private clearInFlight(): void {
    this.cancelAcknowledgement?.();
    this.cancelAcknowledgement = undefined;
    this.inFlight = null;
  }
  /** A quiet resend keeps the shown error until the game answers. */
  private flush(quiet = false): void {
    if (
      this.disposed ||
      this.elementEnabled ||
      this.state !== 'ready' ||
      this.inFlight ||
      !this.pending
    )
      return;
    const request = this.pending;
    this.pending = null;
    try {
      if (!quiet) this.options.onSyncStart?.(request);
      const id = this.options.messages.send('key-limiter.profile.set', request);
      this.inFlight = { id, request };
      this.cancelAcknowledgement = this.options.scheduler.delay(() => {
        if (this.inFlight?.id !== id) return;
        this.clearInFlight();
        this.options.onSyncError?.(
          request,
          new Error(
            'The game did not confirm the key profile. Reconnect ADOFAI to try again.',
          ),
        );
        if (this.pending) {
          this.flush();
          return;
        }
        // A game still loading its mods answers late (an app opened with the
        // game connects that early). Resend until it answers; the mod treats
        // the same revision again as a duplicate.
        this.pending = request;
        this.cancelRetry = this.options.scheduler.delay(() => {
          this.cancelRetry = undefined;
          this.flush(true);
        }, this.options.retryMs ?? 5000);
      }, this.options.acknowledgementMs ?? 5000);
    } catch (error) {
      this.pending = this.latest;
      this.options.onSyncError?.(request, error);
    }
  }
}
