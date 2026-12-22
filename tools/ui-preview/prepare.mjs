import fs from 'node:fs';
import path from 'node:path';

const [repo, fixture, managed] = process.argv.slice(2);
const target = path.join(fixture, 'Viewer');
fs.mkdirSync(target);
// What the viewer's pages use of the render code.
const render = ['IRenderViewers.cs', 'RenderViewerPlacement.cs'];
for (const dir of ['Viewer', 'App', 'Ipc', 'Render']) {
  const source = path.join(repo, 'mod', dir);
  for (const name of fs.readdirSync(source)) {
    if (!name.endsWith('.cs') || ['GameWebView.cs', 'NativeViewerPlatform.cs'].includes(name)) continue;
    if (dir === 'App' && !name.endsWith('Focus.cs')) continue;
    if (dir === 'Ipc' && name !== 'IElementNoteIpcEndpoint.cs') continue;
    if (dir === 'Render' && !render.includes(name)) continue;
    const code = fs.readFileSync(path.join(source, name), 'utf8')
      .replace('WindowsElementNoteApp.ProcessName', '"element-note"');
    fs.writeFileSync(path.join(target, name), code.replace(/^namespace ([\w.]+);$/m, 'namespace $1\n{') + '\n}\n');
  }
}
fs.copyFileSync(path.join(repo, 'tools/ui-preview/PreviewMain.cs'), path.join(target, 'PreviewMain.cs'));
fs.copyFileSync(path.join(repo, 'tools/ui-preview/ViewerChecks.cs'), path.join(fixture, 'Editor/ViewerChecks.cs'));
for (const file of [path.join(managed, 'Newtonsoft.Json.dll'), path.join(repo, 'vendor/adofai-ipc-runtime/AdofaiIpc.Contracts.dll')])
  fs.copyFileSync(file, path.join(fixture, 'Plugins', path.basename(file)));
