#!/usr/bin/env node
// The files that tell UMM and the launcher which version of ElementNoteMod to
// run (docs/auto-update.md), made from mod/Info.json:
//   node scripts/mod-info.mjs version              prints the version
//   node scripts/mod-info.mjs launcher <out>       the root Info.json: UMM starts that version's launcher
//   node scripts/mod-info.mjs state <out>          Runtime/state.json of a fresh install
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const LAUNCHER = 'ElementNoteMod.Launcher.dll';
// ElementNoteMod runs Element's launcher (updates/), so its entry keeps that name.
const LAUNCHER_ENTRY = 'Element.Launcher.Entry.Load';

function write(file, value) {
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, `${JSON.stringify(value, null, 2)}\n`);
}

const info = JSON.parse(fs.readFileSync(path.join(root, 'mod', 'Info.json'), 'utf8').replace(/^\uFEFF/, ''));
const [command, output] = process.argv.slice(2);
if (command === 'version') {
  console.log(info.Version);
} else if (command === 'launcher' && output) {
  write(output, {
    ...info,
    AssemblyName: `Runtime/launchers/${info.Version}/${LAUNCHER}`,
    EntryMethod: LAUNCHER_ENTRY,
  });
} else if (command === 'state' && output) {
  write(output, { SchemaVersion: 1, Current: info.Version, Previous: null, Trial: null, Failed: [] });
} else {
  console.error('Usage: node scripts/mod-info.mjs version | launcher <out Info.json> | state <out state.json>');
  process.exit(2);
}
