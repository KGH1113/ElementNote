import type {
  MessagePort,
  SchedulerPort,
  Unsubscribe,
} from '../application/ports/messagePort';
import type { KeyViewerKind } from '@src/types/key/keys';

export interface NativeViewerSurfacePort {
  describe(sessionId: string): Promise<unknown>;
  /** Fires when the page server, its token/port or a replay render changes. */
  onChanged?(listener: () => void): Unsubscribe;
  /** Whether the player wants the viewers inside ADOFAI at all. */
  inGameEnabled?(): boolean;
  onInGameChanged?(listener: () => void): Unsubscribe;
  /** Brings the app forward on the tab this viewer shows, to edit it there. */
  edit?(viewerKind: KeyViewerKind): Promise<void>;
}

const failures = {
  'invalid-session': 'Invalid in-game viewer session.',
  // The name predates the split from OBS; the game reads it as "preparing".
  'obs-not-ready': 'The key viewer pages are starting. Try again shortly.',
  'replay-render-active':
    'A replay render is using ElementNote. Try again after it finishes.',
  'native-unavailable':
    'The native in-game viewers could not be prepared. Try again.',
  'in-game-disabled': "Inside ADOFAI is off in ElementNote's settings.",
} as const;

type FailureCode = keyof typeof failures;
// A success carries `result`; a failure carries `code`. (Discriminated
// narrowing on `ok` needs strictNullChecks, which this project disables.)
interface Outcome {
  ok: boolean;
  result?: unknown;
  code?: FailureCode;
}

interface Subscription {
  sessionId: string;
  generation: number;
  last?: string;
}

// Changes arrive in bursts (a server start emits status, snapshot and port).
const changeDebounceMs = 100;
// The server sets running before its port; describe again once it can answer.
const notReadyRetryMs = 500;

/**
 * Describes pages without capturing pixels or maintaining a file session.
 * After a game session describes once, descriptor changes are pushed as
 * uncorrelated events so the game does not need to poll.
 */
export class NativeViewerIpcCoordinator {
  private readonly subscriptions: Unsubscribe[] = [];
  private readonly inFlight = new Map<
    string,
    { promise: Promise<Outcome>; version: number }
  >();
  /** Counts what changed under the pages; a call that began earlier is stale. */
  private changeVersion = 0;
  private session?: Subscription;
  private pendingChange?: Unsubscribe;
  private generation = 0;
  private disposed = false;

  constructor(
    private readonly messages: MessagePort,
    private readonly surface: NativeViewerSurfacePort,
    private readonly scheduler?: SchedulerPort,
  ) {
    this.subscriptions.push(
      messages.onCommand('mirror.native.describe', (payload, message) => {
        void this.describe(payload as Record<string, unknown>, message.id);
      }),
      messages.onState((state) => {
        this.generation++;
        this.session = undefined;
        this.cancelChange();
        if (state === 'ready') this.announce();
      }),
    );
    if (surface.edit)
      this.subscriptions.push(
        messages.onCommand('mirror.native.edit', (payload) =>
          this.edit(payload),
        ),
      );
    if (surface.onChanged && scheduler)
      this.subscriptions.push(
        surface.onChanged(() => {
          this.changeVersion++;
          this.scheduleChange(changeDebounceMs);
        }),
      );
    if (surface.onInGameChanged)
      this.subscriptions.push(
        surface.onInGameChanged(() => {
          this.changeVersion++;
          if (this.messages.state === 'ready') this.announce();
        }),
      );
  }

  /** The game hides its viewer cards and pages while `inGame` is false. */
  private announce(): void {
    this.messages.emit('mirror.available', {
      nativeProtocolVersion: 1,
      nativePush: this.canPush,
      inGame: this.surface.inGameEnabled?.() ?? true,
      nativeEdit: Boolean(this.surface.edit),
    });
  }

  /** The game's Edit in ElementNote on a hand or foot viewer. Needs no reply. */
  private edit(payload: unknown): void {
    const kind = (payload as { viewerKind?: unknown } | undefined)?.viewerKind;
    if (this.disposed || (kind !== 'hand' && kind !== 'foot')) return;
    this.surface.edit(kind).catch((error: unknown) => {
      console.error('Failed to open the key viewer for the game', error);
    });
  }

  private get canPush(): boolean {
    return Boolean(this.surface.onChanged && this.scheduler);
  }

  async dispose(): Promise<void> {
    if (this.disposed) return;
    this.disposed = true;
    this.generation++;
    this.session = undefined;
    this.cancelChange();
    this.subscriptions.forEach((unsubscribe) => unsubscribe());
  }

  private async describe(
    payload: Record<string, unknown>,
    id: string,
  ): Promise<void> {
    const sessionId = payload?.sessionId;
    if (typeof sessionId !== 'string' || !/^[a-f0-9]{32}$/i.test(sessionId)) {
      this.reply(id, 'mirror.failed', {
        code: 'invalid-session',
        message: failures['invalid-session'],
        retryable: false,
      });
      return;
    }
    const generation = this.generation;
    // The latest valid session subscribes to pushes, even when this describe
    // fails, so showing inside the game later still reaches the game.
    if (this.session?.sessionId !== sessionId)
      this.session = { sessionId, generation };
    const outcome = await this.describeOnce(sessionId);
    if (this.disposed || this.generation !== generation) return;
    if (this.session?.sessionId === sessionId)
      this.session.last = fingerprint(outcome);
    if (outcome.ok) this.reply(id, 'mirror.native.ready', outcome.result);
    else
      this.reply(
        id,
        'mirror.failed',
        failure(outcome.code ?? 'native-unavailable'),
      );
  }

  /**
   * Concurrent requests for one session share a single native call, unless the
   * pages changed after it began: then a fresh call follows it, so the change
   * is not answered with the older descriptor.
   */
  private describeOnce(sessionId: string): Promise<Outcome> {
    const current = this.inFlight.get(sessionId);
    if (current && current.version === this.changeVersion)
      return current.promise;
    const version = this.changeVersion;
    const run = () =>
      this.surface
        .describe(sessionId)
        .then((result): Outcome => ({ ok: true, result }))
        .catch((error: unknown): Outcome => ({
          ok: false,
          code: codeOf(error),
        }));
    // `current.promise` never rejects, so the new call starts once it settles.
    const promise: Promise<Outcome> = (
      current ? current.promise.then(run) : run()
    ).finally(() => {
      if (this.inFlight.get(sessionId)?.promise === promise)
        this.inFlight.delete(sessionId);
    });
    this.inFlight.set(sessionId, { promise, version });
    return promise;
  }

  private scheduleChange(milliseconds: number): void {
    if (this.disposed || !this.scheduler || !this.session) return;
    this.cancelChange();
    this.pendingChange = this.scheduler.delay(() => {
      this.pendingChange = undefined;
      void this.push();
    }, milliseconds);
  }

  private cancelChange(): void {
    this.pendingChange?.();
    this.pendingChange = undefined;
  }

  private async push(): Promise<void> {
    const session = this.session;
    if (!session || session.generation !== this.generation) return;
    const outcome = await this.describeOnce(session.sessionId);
    if (this.disposed || this.session !== session) return;
    const next = fingerprint(outcome);
    if (next !== session.last) {
      session.last = next;
      // Native URLs carry the server token: only this IPC channel receives them.
      if (outcome.ok) this.emit('mirror.native.changed', outcome.result);
      else
        this.emit('mirror.native.unavailable', {
          sessionId: session.sessionId,
          ...failure(outcome.code ?? 'native-unavailable'),
        });
    }
    if (!outcome.ok && outcome.code === 'obs-not-ready')
      this.scheduleChange(notReadyRetryMs);
  }

  private emit(name: string, payload: unknown): void {
    if (!this.disposed && this.messages.state === 'ready')
      this.messages.emit(name, payload);
  }

  private reply(id: string, name: string, payload: unknown): void {
    if (!this.disposed && this.messages.state === 'ready')
      this.messages.reply(id, name, payload);
  }
}

function codeOf(error: unknown): FailureCode {
  const candidate =
    typeof error === 'object' && error !== null && 'code' in error
      ? error.code
      : undefined;
  // Native errors may carry the page URL and token. Never forward raw errors.
  return typeof candidate === 'string' &&
    Object.prototype.hasOwnProperty.call(failures, candidate)
    ? (candidate as FailureCode)
    : 'native-unavailable';
}

function failure(code: FailureCode) {
  return {
    code,
    message: failures[code],
    retryable: code !== 'invalid-session',
  };
}

function fingerprint(outcome: Outcome): string {
  return outcome.ok
    ? `ready:${JSON.stringify(outcome.result)}`
    : `failed:${outcome.code}`;
}
