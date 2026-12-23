// The scenarios of update-check, each in a Mods folder and with a release
// server of its own, all at once. run.sh builds what they need and starts this.
import { execFile, execFileSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import { promisify } from 'node:util';

const [output, mono, managed, ...only] = process.argv.slice(2);
const run = promisify(execFile);
const MOD = 'ElementNoteMod';
const ASSET = `${MOD}-macos.zip`;
const MANIFEST = `${MOD}.update.json`;
const IPC_BUNDLE = ['AdofaiIpc.Contracts.dll', 'AdofaiIpc.Loader.dll', 'ipc/AdofaiIpc.Runtime.dll', 'ipc/manifest.json'];

const readJson = (file) => JSON.parse(fs.readFileSync(file, 'utf8'));
function write(file, value) {
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, typeof value === 'string' ? value : JSON.stringify(value));
}

/** A player's Mods folder, the releases it can reach, and starting the game with it. */
class Game {
  constructor(name) {
    this.name = name;
    this.folder = path.join(output, 'games', name);
    this.mods = path.join(this.folder, 'Mods');
    this.mod = path.join(this.mods, MOD);
    this.releases = path.join(this.folder, 'releases');
    this.asked = [];
    this.packageDelay = 0;
    fs.mkdirSync(this.mods, { recursive: true });
  }

  // GitHub's addresses: releases/latest/download/<manifest> and releases/download/v<version>/<package>.
  async open() {
    this.server = http.createServer((request, response) => {
      this.asked.push(request.url);
      const file = path.join(this.folder, request.url);
      const answer = () => {
        if (!fs.existsSync(file)) return response.writeHead(404).end();
        response.writeHead(200, { 'Content-Length': fs.statSync(file).size });
        fs.createReadStream(file).pipe(response);
      };
      if (request.url.endsWith('.zip')) setTimeout(answer, this.packageDelay);
      else answer();
    });
    await new Promise((resolve) => this.server.listen(0, '127.0.0.1', resolve));
    this.source = `http://127.0.0.1:${this.server.address().port}/releases/`;
  }

  close() {
    this.server.closeAllConnections();
    return new Promise((resolve) => this.server.close(resolve));
  }

  /** Publishes a version, laid out as scripts/package.sh does. `start` makes it fail to start. */
  release(version, { start = '', elementKit = 4 } = {}) {
    const work = path.join(this.folder, `release-${version}`);
    const mod = path.join(work, MOD);
    const folder = path.join(mod, 'Runtime', 'versions', version);
    fs.cpSync(path.join(output, 'version'), folder, { recursive: true });
    const info = { ...readJson(path.join(folder, 'Info.json')), Version: version };
    write(path.join(folder, 'Info.json'), info);
    if (start) write(path.join(folder, 'start.txt'), start);
    const launcher = `Runtime/launchers/${version}/${MOD}.Launcher.dll`;
    fs.cpSync(path.join(folder, `${MOD}.Launcher.dll`), path.join(mod, launcher));
    for (const file of IPC_BUNDLE) fs.cpSync(path.join(folder, file), path.join(mod, file));
    write(path.join(mod, 'Info.json'), { ...info, AssemblyName: launcher, EntryMethod: 'Element.Launcher.Entry.Load' });
    write(path.join(mod, 'Runtime', 'state.json'), {
      SchemaVersion: 1, Current: version, Previous: null, Trial: null, Failed: [],
    });
    const zip = this.packageOf(version);
    fs.mkdirSync(path.dirname(zip), { recursive: true });
    execFileSync('zip', ['-qry', zip, MOD], { cwd: work });
    write(path.join(this.releases, 'latest', 'download', MANIFEST), {
      schemaVersion: 1,
      version,
      elementKit,
      packages: {
        macos: {
          asset: ASSET,
          bytes: fs.statSync(zip).size,
          sha256: crypto.createHash('sha256').update(fs.readFileSync(zip)).digest('hex'),
          runtimePath: `${MOD}/Runtime/versions/${version}`,
        },
      },
    });
  }

  packageOf(version) {
    return path.join(this.releases, 'download', `v${version}`, ASSET);
  }

  /** What a player does with a downloaded package: unzips it over whatever is in the Mods folder. */
  unzip(version) {
    execFileSync('unzip', ['-qo', this.packageOf(version), '-d', this.mods]);
    this.prefer({});
  }

  prefer(preferences) {
    write(path.join(this.mod, 'UpdateSettings.json'), { AutomaticUpdates: true, Source: this.source, ...preferences });
  }

  /** One start of the game, to the moment the mods are loaded; `wait` keeps it open longer. */
  async start(options = {}) {
    this.asked.length = 0;
    const given = Object.entries(options).map(([name, value]) => `${name}=${value}`);
    const { stdout, stderr } = await run(
      mono,
      ['--config', path.join(output, 'mono.config'), path.join(output, 'Launch', 'Launch.dll'),
        path.join(output, 'umm'), managed, this.mods, ...given],
      { env: { ...process.env, MONO_PATH: managed } },
    );
    this.log = stdout + stderr;
    const said = (what) => JSON.parse(stdout.split('\n').findLast((line) => line.startsWith(`${what} `))?.slice(what.length + 1) ?? 'null');
    return { ...said('STARTED'), closed: said('CLOSED')?.report };
  }

  get info() { return readJson(path.join(this.mod, 'Info.json')); }
  get state() { return readJson(path.join(this.mod, 'Runtime', 'state.json')); }
  get versions() { return fs.readdirSync(path.join(this.mod, 'Runtime', 'versions')).sort().join(); }
  get downloaded() { return this.asked.some((url) => url.endsWith('.zip')); }

  check(ok, what, seen) {
    if (ok) return;
    throw new Error(`${what}\n  seen: ${JSON.stringify(seen)}\n  ${(this.log ?? '').split('\n').slice(0, 8).join('\n  ')}`);
  }

  /** The start ran `version` and reported `outcome` (an error by its kind). */
  ran(start, version, outcome, what) {
    const said = start.report?.Error ?? start.report?.Outcome;
    this.check(start.loaded && start.version === version && start.folder === version && said === outcome, what, start);
  }
}

const scenarios = {
  async 'a newer release starts at once, and its launcher from then on'(game) {
    game.release('1.1.0');
    game.unzip('1.1.0');
    const player = { 'Settings.xml': '<mine/>', 'Profiles/a.json': 'key viewers', 'Profiles/Backups/b.json': 'older' };
    for (const [file, text] of Object.entries(player)) write(path.join(game.mod, file), text);
    let start = await game.start();
    game.ran(start, '1.1.0', 'up-to-date', 'the latest version just starts');
    game.check(start.assembly === MOD, "UMM's entry names the mod, where Element looks for its key viewers", start);
    game.check(!game.downloaded, 'and downloads nothing', game.asked);
    game.release('1.2.0');
    start = await game.start();
    game.ran(start, '1.2.0', 'updated', 'a newer release starts in the same start');
    const { Current, Previous, Trial } = game.state;
    game.check(Current === '1.2.0' && Previous === '1.1.0' && Trial === null, 'and is recorded', game.state);
    game.check(
      game.info.AssemblyName === `Runtime/launchers/1.2.0/${MOD}.Launcher.dll` && game.info.LoadAfter.join() === 'Element',
      'UMM starts its launcher next', game.info,
    );
    game.ran(await game.start(), '1.2.0', 'up-to-date', 'which starts it');
    game.check(game.versions === '1.1.0,1.2.0', 'the version before stays for a rollback', game.versions);
    for (const [file, text] of Object.entries(player)) {
      game.check(fs.readFileSync(path.join(game.mod, file), 'utf8') === text, `${file} is the player's`);
    }
  },

  async 'a version unzipped over 1.0.0 clears its files away and leaves the player theirs'(game) {
    // 1.0.0 kept everything at the root and UMM a copy of its assembly beside it.
    for (const file of [`${MOD}.dll`, `${MOD}.dll.14411.cache`, 'native/old.dylib', 'ElementNote/macos/ElementNote.app.zip', 'Info.json']) {
      write(path.join(game.mod, file), '1.0.0');
    }
    write(path.join(game.mod, 'Settings.xml'), '<mine/>');
    write(path.join(game.mod, 'Profiles/a.json'), 'key viewers');
    game.release('1.1.0');
    game.unzip('1.1.0');
    game.ran(await game.start(), '1.1.0', 'up-to-date', 'the new version starts');
    const left = fs.readdirSync(game.mod).sort().join();
    game.check(
      left === 'AdofaiIpc.Contracts.dll,AdofaiIpc.Loader.dll,Info.json,Profiles,Runtime,Settings.xml,UpdateSettings.json,ipc',
      'nothing of 1.0.0 stays', left,
    );
  },

  'a version that throws is rolled back': (game) => rollsBack(game, 'throws'),
  'a version that refuses to start is rolled back': (game) => rollsBack(game, 'refuses'),

  async 'a start that took the game down is not tried again'(game) {
    game.release('1.1.0');
    game.unzip('1.1.0');
    game.release('1.2.0');
    await game.start();
    write(path.join(game.mod, 'Runtime', 'state.json'), { ...game.state, Current: '1.1.0', Previous: null, Trial: '1.2.0' });
    game.ran(await game.start(), '1.1.0', 'skipped', 'the version before runs');
    game.check(game.state.Failed.join() === '1.2.0' && game.versions === '1.1.0', 'without the one that failed', game.state);
  },

  async 'a release for a newer Element waits for it'(game) {
    game.release('1.1.0', { elementKit: 3 });
    game.unzip('1.1.0');
    game.release('1.2.0', { elementKit: 4 });
    const start = await game.start({ kit: 3 });
    game.ran(start, '1.1.0', 'needs-element', 'beside an older Element the running version stays');
    game.check(start.report.Target === '1.2.0' && !game.downloaded, 'and says what waits, without downloading it', start.report);
    game.ran(await game.start({ kit: 4 }), '1.2.0', 'updated', 'the updated Element gets it');
    game.release('1.3.0', { elementKit: 9 });
    game.ran(await game.start(), '1.3.0', 'updated', 'without an Element nothing waits');
  },

  async 'offline it starts as it is'(game) {
    game.release('1.1.0');
    game.unzip('1.1.0');
    await game.close();
    const start = await game.start();
    game.ran(start, '1.1.0', 'network', 'no answer starts the running version');
    game.check(start.milliseconds < 6000, 'within the time a manifest gets', start.milliseconds);
    game.prefer({ Source: undefined });
    const next = await game.start({ element: JSON.stringify({ Outcome: 'error', Version: '2.0.2', Error: 'network' }) });
    game.ran(next, '1.1.0', 'network', 'and so does no answer to Element a moment before');
    game.check(!game.log.includes('Check failed'), "without asking GitHub again", next);
  },

  async 'updates switched off and local builds stay'(game) {
    game.release('1.1.0');
    game.unzip('1.1.0');
    game.release('1.2.0');
    game.prefer({ AutomaticUpdates: false });
    game.ran(await game.start(), '1.1.0', 'off', 'a player who turned updates off keeps the version');
    game.prefer({});
    write(path.join(game.mod, 'Runtime', 'versions', '1.1.0', '.development'), '');
    game.ran(await game.start(), '1.1.0', 'development', 'and so does a version installed by install.sh');
    game.check(game.asked.length === 0, 'neither asks for releases', game.asked);
  },

  async 'a package that is not the one published is refused'(game) {
    game.release('1.1.0');
    game.unzip('1.1.0');
    game.release('1.2.0');
    const bytes = fs.readFileSync(game.packageOf('1.2.0'));
    bytes[5000] ^= 255;
    fs.writeFileSync(game.packageOf('1.2.0'), bytes);
    game.ran(await game.start(), '1.1.0', 'damaged', 'the running version stays');
    const left = fs.readdirSync(path.join(game.mod, 'Runtime')).sort().join();
    game.check(left === 'launchers,state.json,versions' && game.versions === '1.1.0', 'and nothing of it is kept', left);
  },

  async 'a slow download goes on in the background'(game) {
    game.release('1.1.0');
    game.unzip('1.1.0');
    game.release('1.2.0');
    game.packageDelay = 22_000;
    const start = await game.start({ wait: 6 });
    game.ran(start, '1.1.0', 'downloading', 'the running version starts');
    game.check(start.milliseconds < 22_000, 'after 20 seconds', start.milliseconds);
    game.check(start.closed.Outcome === 'ready', 'while the new one arrives', start.closed);
    const next = await game.start();
    game.ran(next, '1.2.0', 'updated', 'and starts next time');
    game.check(!game.downloaded, 'from what arrived', game.asked);
  },
};

async function rollsBack(game, start) {
  game.release('1.1.0');
  game.unzip('1.1.0');
  game.release('1.2.0', { start });
  const failed = await game.start();
  game.check(!failed.loaded && failed.version === '1.1.0' && failed.name.includes('restart the game'), 'it asks for a restart', failed);
  game.check(
    game.info.Version === '1.1.0' && game.state.Failed.join() === '1.2.0' && game.versions === '1.1.0',
    'and goes back', game.state,
  );
  game.ran(await game.start(), '1.1.0', 'skipped', 'the next start leaves it out');
  game.check(!game.downloaded, 'and does not download it again', game.asked);
  game.release('1.3.0');
  game.ran(await game.start(), '1.3.0', 'updated', 'the release after it is taken');
}

const chosen = Object.entries(scenarios).filter(([name]) => only.length === 0 || only.some((part) => name.includes(part)));
if (chosen.length === 0) {
  console.error(`No scenario has ${only.join(' or ')} in its name:\n  ${Object.keys(scenarios).join('\n  ')}`);
  process.exit(2);
}
const results = await Promise.all(
  chosen.map(async ([name, scenario], index) => {
    const game = new Game(String(index + 1));
    await game.open();
    try {
      await scenario(game);
      console.log(`PASS ${name}`);
      return true;
    } catch (error) {
      console.error(`FAIL ${name}: ${error.message}\n  in ${path.relative(process.cwd(), game.folder)}`);
      return false;
    } finally {
      if (game.server.listening) await game.close();
    }
  }),
);
const failed = results.filter((ok) => !ok).length;
console.log(failed === 0 ? `UPDATE_CHECK_OK ${results.length} scenarios` : `${failed} of ${results.length} scenarios failed`);
process.exit(failed === 0 ? 0 : 1);
