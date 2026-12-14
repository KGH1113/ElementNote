import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, describe, expect, it } from 'vitest';
import { Key } from '@components/shared/Key';
import { resetAllKeySignals, setKeyActive } from '@stores/signals/keySignals';

(
  globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }
).IS_REACT_ACT_ENVIRONMENT = true;

const position = { dx: 0, dy: 0, width: 60, height: 60 } as never;

let root: Root | null = null;
let host: HTMLDivElement | null = null;

afterEach(() => {
  act(() => root?.unmount());
  host?.remove();
  root = null;
  host = null;
  resetAllKeySignals();
});

// Runs through the React Compiler, as the app is built.
describe('a key box given another key', () => {
  it('shows presses of the new key without being mounted again', () => {
    host = document.createElement('div');
    document.body.appendChild(host);
    root = createRoot(host);
    const show = (key: string) =>
      act(() =>
        root!.render(
          <Key keyName={key} globalKey={key} position={position} mode="4key" />,
        ),
      );
    const state = () => host!.firstElementChild?.getAttribute('data-state');

    show('F');
    act(() => setKeyActive('F', true));
    expect(state()).toBe('active');
    act(() => setKeyActive('F', false));

    show('QA');
    act(() => setKeyActive('QA', true));
    expect(state()).toBe('active');
    act(() => setKeyActive('QA', false));
    expect(state()).toBe('inactive');
  });
});
