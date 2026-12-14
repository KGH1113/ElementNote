/**
 * The game-side IPC namespaces ElementNote talks to, each with the protocol
 * major it speaks; a different major on the game side means one of the two
 * needs an update.
 */
export const IPC_NAMESPACES = {
  /**
   * ElementNoteMod (`mod/`): opens ElementNote with the game, and places the
   * in-game viewers. An app the game opened closes once this is gone.
   */
  elementNote: { name: 'element-note', protocolMajor: 1 },
  /**
   * Element: its key limiter, key counts for TUFReplay, profile key viewers
   * and OrbitRender replay renders, for as long as Element still offers them.
   */
  element: { name: 'element', protocolMajor: 1 },
} as const;

export type IpcNamespaceName =
  (typeof IPC_NAMESPACES)[keyof typeof IPC_NAMESPACES]['name'];

/** The protocol major for a known namespace; unknown ones are not checked. */
export function protocolMajorOf(namespace: string): number | undefined {
  return Object.values(IPC_NAMESPACES).find((entry) => entry.name === namespace)
    ?.protocolMajor;
}
