/** A home folder written the way people say it: `~`. */
const HOME_FOLDERS = [
  /^\/Users\/[^/]+(?=\/|$)/,
  /^\/home\/[^/]+(?=\/|$)/,
  /^[A-Za-z]:\\Users\\[^\\]+(?=\\|$)/i,
];

/** A loaded file as the Add-ons page names it: the file, then its folder. */
export function describeFilePath(path: string): {
  name: string;
  folder: string;
} {
  const cut = Math.max(path.lastIndexOf('/'), path.lastIndexOf('\\'));
  const name = path.slice(cut + 1) || path;
  const folder = cut > 0 ? path.slice(0, cut) : cut === 0 ? path[0] : '';
  const home = HOME_FOLDERS.find((pattern) => pattern.test(folder));
  return { name, folder: home ? folder.replace(home, '~') : folder };
}

/** What to tell the player when a CSS file they picked cannot be used. */
export function cssLoadErrorKey(code: string | undefined): string {
  if (code === 'NOT_FOUND') return 'settingsWorkspace.cssNotFound';
  if (code === 'TOO_LARGE') return 'settingsWorkspace.cssTooLarge';
  return 'settingsWorkspace.cssUnreadable';
}
