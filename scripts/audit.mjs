#!/usr/bin/env node
// ElementNote is based on DM Note. What goes public must not carry DM Note's
// release URL, signing identity or app id, the updater ElementNote removed, or
// its promotional media; and every relative Markdown link must resolve. CI runs
// this on every pull request.
//   node scripts/audit.mjs
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const app = path.join(root, 'app');
const IGNORED_DIRECTORIES = new Set(['.git', 'Library', 'node_modules', 'target', 'dist', 'build', 'Release']);
const TEXT_EXTENSIONS = new Set([
  '.cjs', '.css', '.html', '.json', '.md', '.mdx', '.mjs', '.rs', '.toml', '.ts', '.tsx', '.yml', '.yaml',
]);
const REMOVED_PATHS = ['GameBarOverlay', 'docs', 'src/renderer/assets/mp4', 'scripts/build-single-exe-win.js'];
const FORBIDDEN = [
  [/github\.com\/lee-sihun\/DmNote\/releases/i, 'upstream release URL'],
  [/CN=esihunc/i, 'upstream certificate identity'],
  [/com\.dmnote\.desktop/i, 'upstream application identifier'],
  [/app_auto_update|autoUpdateEnabled|UpdateModal|useUpdateStore/i, 'removed updater API'],
  [/docs\/assets|assets\/mp4/i, 'removed promotional media reference'],
];
// The generated license list quotes upstream packages verbatim.
const UNCHECKED = 'THIRD_PARTY_LICENSES.txt';

function walk(directory) {
  const files = [];
  for (const entry of fs.readdirSync(directory, { withFileTypes: true })) {
    if (IGNORED_DIRECTORIES.has(entry.name)) continue;
    const entryPath = path.join(directory, entry.name);
    if (entry.isDirectory()) files.push(...walk(entryPath));
    else files.push(entryPath);
  }
  return files;
}

const failures = [];
for (const removed of REMOVED_PATHS) {
  if (fs.existsSync(path.join(app, removed))) failures.push(`removed path still exists: app/${removed}`);
}

for (const file of walk(app)) {
  if (!TEXT_EXTENSIONS.has(path.extname(file).toLowerCase()) || file.endsWith(UNCHECKED)) continue;
  const content = fs.readFileSync(file, 'utf8');
  for (const [pattern, label] of FORBIDDEN) {
    if (pattern.test(content)) failures.push(`${label}: ${path.relative(root, file)}`);
  }
}

for (const file of walk(root).filter((candidate) => /\.(?:md|mdx)$/i.test(candidate))) {
  const content = fs.readFileSync(file, 'utf8');
  for (const match of content.matchAll(/\[[^\]]*\]\(([^)]+)\)/g)) {
    let target = match[1].trim().replace(/^<|>$/g, '').split(/[?#]/, 1)[0];
    if (!target || target.startsWith('/') || /^(?:[a-z]+:|#)/i.test(target)) continue;
    target = decodeURIComponent(target);
    if (!fs.existsSync(path.resolve(path.dirname(file), target))) {
      failures.push(`broken Markdown link in ${path.relative(root, file)}: ${match[1]}`);
    }
  }
}

if (failures.length > 0) {
  console.error(failures.join('\n'));
  process.exit(1);
}
console.log('No upstream identity, removed files or broken Markdown links.');
