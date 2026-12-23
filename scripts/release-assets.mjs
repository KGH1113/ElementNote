#!/usr/bin/env node
// Writes build/ElementNoteMod.update.json, the manifest read from
// https://github.com/KGH1113/ElementNote/releases/latest/download/ before
// v<version>/<asset> is downloaded, by ElementNoteMod's own updater
// (docs/auto-update.md) and by Element, which installs it for players without
// it (GitHubElementNoteModSource.cs there):
//   { "schemaVersion": 1, "version": "1.1.0", "elementKit": 1,
//     "packages": { "macos":   { "asset": "ElementNoteMod-macos.zip", "bytes": 1, "sha256": "…",
//                                "runtimePath": "ElementNoteMod/Runtime/versions/1.1.0", "unpackedBytes": 1 },
//                   "windows": { "asset": "ElementNoteMod-windows.zip", … } } }
// elementKit is the ElementKit version ElementNoteMod was built with, read
// from the Element checkout the package was built against (ELEMENT_REPO,
// default ../impl-resourcepack): beside an Element with an older ElementKit it
// is neither installed nor updated to. runtimePath is the version folder the
// updater takes, and tells Element that this release updates itself.
// unpackedBytes lets Element check the room it needs before it downloads.
// Each package is first checked the way both check it before they use it: one
// ElementNoteMod/ folder UMM can load, a complete version folder at the shared
// version, within their size limits.
//   node scripts/release-assets.mjs [macos=<zip>] [windows=<zip>]
// Without arguments it reads build/ElementNoteMod-<os>.zip (scripts/package.sh).
import { execFileSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const MOD = 'ElementNoteMod';
const MANIFEST = path.join(root, 'build', `${MOD}.update.json`);
// The limits of Element (GitHubElementNoteModSource, ModsFolderElementNoteMod) and of the updater (UpdateManager).
const MAXIMUM_PACKAGE_BYTES = 256 * 1024 * 1024;
const MAXIMUM_UNPACKED_BYTES = 512 * 1024 * 1024;
const LAUNCHER = `${MOD}.Launcher.dll`;
const IPC_BUNDLE = [
  'AdofaiIpc.Contracts.dll',
  'AdofaiIpc.Loader.dll',
  'ipc/AdofaiIpc.Runtime.dll',
  'ipc/manifest.json',
];
// At the root: what UMM and the launcher read, and the bundle ADOFAI-IPC finds
// there. Element 2.0 refuses a package without that bundle at its root.
const rootFiles = (version) => [
  'Info.json',
  'Runtime/state.json',
  `Runtime/launchers/${version}/${LAUNCHER}`,
  ...IPC_BUNDLE,
];
// In the version folder: what the updater checks and what the version runs from.
const VERSION_FILES = ['Info.json', `${MOD}.dll`, LAUNCHER, `${MOD}.Updater.dll`, ...IPC_BUNDLE];
const PLATFORM_FILES = {
  macos: ['native/libElementGameWebView.dylib', 'ElementNote/macos/ElementNote.app.zip'],
  windows: ['native/ElementGameWebView.dll', 'ElementNote/windows/element-note.exe'],
};
const SHA256 = /^[0-9a-f]{64}$/;

function fail(message) {
  console.error(`Error: ${message}`);
  process.exit(1);
}

// A path inside the current folder as it is typed there; any other in full.
function relative(file) {
  const inside = path.relative(process.cwd(), file);
  return inside && !inside.startsWith('..') && !path.isAbsolute(inside) ? inside : file;
}

function unzip(args) {
  return execFileSync('unzip', args, { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
}

function sharedVersion() {
  try {
    return execFileSync(process.execPath, [path.join(root, 'scripts', 'version.mjs'), 'check'], {
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'inherit'],
    }).trim();
  } catch {
    process.exit(1);
  }
}

// The ElementKit version the mod was built with: Kit.ApiVersion in the Element checkout scripts/package.sh builds against.
function elementKitVersion() {
  const element = process.env.ELEMENT_REPO || path.join(root, '..', 'impl-resourcepack');
  const kit = path.join(element, 'ElementKit', 'Kit.cs');
  let source;
  try {
    source = fs.readFileSync(kit, 'utf8');
  } catch {
    fail(`Could not read ${relative(kit)}; set ELEMENT_REPO to the Element checkout ElementNoteMod was built against.`);
  }
  const match = /\bApiVersion\s*=\s*(\d+)\s*;/.exec(source);
  if (!match) fail(`${relative(kit)} has no ApiVersion; Element needs it to know which ElementNoteMod fits.`);
  return Number(match[1]);
}

function sha256(file) {
  const hash = crypto.createHash('sha256');
  const descriptor = fs.openSync(file, 'r');
  const buffer = Buffer.alloc(1024 * 1024);
  try {
    let read;
    while ((read = fs.readSync(descriptor, buffer, 0, buffer.length, null)) > 0) {
      hash.update(buffer.subarray(0, read));
    }
  } finally {
    fs.closeSync(descriptor);
  }
  return hash.digest('hex');
}

function packageEntry(platform, zip, version) {
  const asset = `${MOD}-${platform}.zip`;
  if (!fs.existsSync(zip)) {
    fail(
      `The ${platform} package is missing: ${relative(zip)}. Package both OSes (docs/bundled-app.md) or pass ${platform}=<zip>.`,
    );
  }
  if (path.basename(zip) !== asset) fail(`Element downloads the ${platform} package as ${asset}; rename ${relative(zip)}.`);
  const bytes = fs.statSync(zip).size;
  if (bytes <= 0 || bytes > MAXIMUM_PACKAGE_BYTES) {
    fail(`${asset} is ${bytes} bytes; Element accepts 1 byte to ${MAXIMUM_PACKAGE_BYTES} bytes.`);
  }

  let listing;
  try {
    listing = unzip(['-Z1', zip]).split('\n').filter(Boolean);
  } catch {
    fail(`${asset} is not a zip archive unzip can read.`);
  }
  const outside = listing.find(
    (entry) => !entry.startsWith(`${MOD}/`) || entry.split('/').includes('..') || entry.includes('\\'),
  );
  if (outside) fail(`${asset} must hold one ${MOD}/ folder and nothing beside it; it has ${outside}.`);
  const entries = new Set(listing);
  const versionFolder = `Runtime/versions/${version}`;
  const required = [
    ...rootFiles(version),
    ...[...VERSION_FILES, ...PLATFORM_FILES[platform]].map((file) => `${versionFolder}/${file}`),
  ];
  for (const file of required) {
    if (!entries.has(`${MOD}/${file}`)) fail(`${asset} is missing ${MOD}/${file}. Package ${version} again.`);
  }
  // A version installed locally never updates itself; a release must.
  if (entries.has(`${MOD}/${versionFolder}/.development`)) fail(`${asset} was packed from a local install.`);

  const readJson = (file) => {
    let value;
    try {
      value = JSON.parse(unzip(['-p', zip, `${MOD}/${file}`]).replace(/^﻿/, ''));
    } catch {
      value = null;
    }
    if (typeof value !== 'object' || value === null) fail(`${asset} has an ${MOD}/${file} that is not valid JSON.`);
    return value;
  };
  // UMM starts the launcher; the launcher starts this version.
  const starts = {
    'Info.json': `Runtime/launchers/${version}/${LAUNCHER}`,
    [`${versionFolder}/Info.json`]: `${MOD}.dll`,
  };
  for (const [file, assembly] of Object.entries(starts)) {
    const info = readJson(file);
    if (info.Id !== MOD) fail(`${asset} is not ${MOD}: ${file} says Id ${info.Id}.`);
    if (info.Version !== version) {
      fail(`${asset} is ${MOD} ${info.Version}, but this release is ${version}. Package it again.`);
    }
    if (info.AssemblyName !== assembly) fail(`${asset}: ${file} starts ${info.AssemblyName}, not ${assembly}.`);
  }
  const { Current: current } = readJson('Runtime/state.json');
  if (current !== version) fail(`${asset}: Runtime/state.json starts ${current}, not ${version}.`);

  const unpacked = Number(/(\d+) bytes uncompressed/.exec(unzip(['-Zt', zip]))?.[1]);
  if (!Number.isFinite(unpacked) || unpacked > MAXIMUM_UNPACKED_BYTES) {
    fail(`${asset} unpacks to ${unpacked} bytes; Element unpacks at most ${MAXIMUM_UNPACKED_BYTES} bytes.`);
  }

  const digest = sha256(zip);
  if (!SHA256.test(digest)) fail(`Could not hash ${asset}.`);
  return { asset, bytes, sha256: digest, runtimePath: `${MOD}/${versionFolder}`, unpackedBytes: unpacked };
}

const zips = {
  macos: path.join(root, 'build', `${MOD}-macos.zip`),
  windows: path.join(root, 'build', `${MOD}-windows.zip`),
};
for (const argument of process.argv.slice(2)) {
  if (argument === '-h' || argument === '--help') {
    console.log('Usage: ./scripts/run.sh release-assets [macos=<zip>] [windows=<zip>]');
    process.exit(0);
  }
  const separator = argument.indexOf('=');
  const platform = argument.slice(0, separator);
  if (separator < 0 || !(platform in zips)) {
    fail(`Unknown argument: ${argument}. Use macos=<zip> or windows=<zip>.`);
  }
  zips[platform] = path.resolve(argument.slice(separator + 1));
}

const version = sharedVersion();
const elementKit = elementKitVersion();
// Element offers ElementNoteMod to players of both OSes, so a release carries both.
const packages = {};
for (const platform of Object.keys(zips)) {
  packages[platform] = packageEntry(platform, zips[platform], version);
}
const manifest = `${JSON.stringify({ schemaVersion: 1, version, elementKit, packages }, null, 2)}\n`;
fs.mkdirSync(path.dirname(MANIFEST), { recursive: true });
const temporary = `${MANIFEST}.${process.pid}.tmp`;
fs.writeFileSync(temporary, manifest);
fs.renameSync(temporary, MANIFEST);
console.log(`Wrote ${relative(MANIFEST)}`);
process.stdout.write(manifest);
