import AppKit
import WebKit

// An isolated, nonpersistent WKWebView fixture. It never starts ElementNote's
// input daemon, reads its user store, activates its app, or joins single-instance IPC.
final class Fixture: NSObject, WKScriptMessageHandler {
    let directory: URL
    let frames: [[String: Any]]
    var reports: [[String: Any]] = []
    var index = 0
    var webview: WKWebView!
    var window: NSWindow!
    let raw = CommandLine.arguments.count > 3 && CommandLine.arguments[3] == "rgba"

    init(_ directory: URL) throws {
        self.directory = directory
        frames = try JSONSerialization.jsonObject(with: Data(contentsOf: directory.appendingPathComponent("frames.json"))) as! [[String: Any]]
        super.init()
        let controller = WKUserContentController()
        controller.add(self, name: "renderAck")
        let config = String(data: try Data(contentsOf: directory.appendingPathComponent("config.json")), encoding: .utf8)!
        // Match Tauri 2's nonwritable, nonconfigurable globals. A mutable mock
        // previously hid a production-only failure when installing the shim.
        let bootstrap = """
        window.__dmnRenderConfig=\(config);
        Object.defineProperty(window,'isTauri',{value:true});
        Object.defineProperty(window,'__TAURI_INTERNALS__',{value:{}});
        Object.defineProperty(window.__TAURI_INTERNALS__,'invoke',{value:async(command,args)=>{
          // Offline, like a backend whose font fetches all failed: remote sources fail at once.
          if(command==='dmnote_render_freeze_fonts')return{css:args.css.map(text=>text.replace(/@import[^;]*https?:[^;]*;/gi,'').replace(/url\\(\\s*(["']?)https?:[^"')]+["']?\\s*\\)/gi,'url("data:,")')),failed:[]};
          if(command!=='dmnote_render_ack')throw new Error('Unexpected native command: '+command);
          if (args.result?.frameIndex != null) {
            const key = document.querySelector('[data-state]');
            const label = key?.querySelector('.text-safe-inline');
            const styles = key ? getComputedStyle(key) : null;
            args.result.styles = {
              customCss: document.getElementById('dmn-custom-css')?.textContent ?? null,
              backgroundColor: styles?.backgroundColor,
              borderRadius: styles?.borderRadius,
              fontFamily: label ? getComputedStyle(label).fontFamily : null,
              fonts: [...document.fonts].map(font => ({ family: font.family, status: font.status })),
              viewerSurface: document.getElementById('root').hasAttribute('data-dmn-viewer-surface'),
            };
          }
          window.webkit.messageHandlers.renderAck.postMessage(args);
        }});
        Object.defineProperty(window,'__TAURI_EVENT_PLUGIN_INTERNALS__',{value:{unregisterListener:()=>{throw new Error('Unexpected native listener');}}});
        window.addEventListener('error',event=>window.webkit.messageHandlers.renderAck.postMessage({result:{},error:String(event.message)}));
        window.addEventListener('unhandledrejection',event=>window.webkit.messageHandlers.renderAck.postMessage({result:{},error:String(event.reason)}));
        """
        controller.addUserScript(WKUserScript(source: bootstrap, injectionTime: .atDocumentStart, forMainFrameOnly: true))
        let settings = WKWebViewConfiguration()
        settings.userContentController = controller
        settings.websiteDataStore = .nonPersistent()
        webview = WKWebView(frame: NSRect(x: 0, y: 0, width: 320, height: 320), configuration: settings)
        webview.setValue(false, forKey: "drawsBackground")
        window = NSWindow(contentRect: webview.frame, styleMask: .borderless, backing: .buffered, defer: false)
        window.isOpaque = false
        window.backgroundColor = .clear
        window.contentView = webview
        // The native capture must work while hidden; rendering must not steal focus.
        window.orderOut(nil)
        webview.load(URLRequest(url: URL(string: CommandLine.arguments[2])!))
    }

    func fail(_ message: String) {
        fputs("Native render fixture failed: \(message)\n", stderr)
        exit(1)
    }

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        guard let ack = message.body as? [String: Any], let result = ack["result"] as? [String: Any] else { fail("invalid ACK"); return }
        if let error = ack["error"] as? String { fail(error); return }
        if result["ready"] as? Bool == true { sendFrame(); return }
        guard result["frameIndex"] as? Int == index else { fail("wrong frame"); return }
        reports.append(result)
        let configuration = WKSnapshotConfiguration()
        configuration.afterScreenUpdates = true
        configuration.snapshotWidth = NSNumber(value: 320 / window.backingScaleFactor)
        let started = CFAbsoluteTimeGetCurrent()
        webview.takeSnapshot(with: configuration) { image, error in
            let captured = CFAbsoluteTimeGetCurrent()
            guard error == nil, let image else {
                self.fail(String(describing: error)); return
            }
            let bytes: Data
            if self.raw {
                guard let cgImage = image.cgImage(forProposedRect: nil, context: nil, hints: nil),
                      let context = CGContext(data: nil, width: 320, height: 320, bitsPerComponent: 8, bytesPerRow: 320 * 4, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue),
                      let memory = context.data else { self.fail("raw bitmap"); return }
                self.reports[self.index]["sourceWidth"] = cgImage.width
                self.reports[self.index]["sourceHeight"] = cgImage.height
                context.draw(cgImage, in: CGRect(x: 0, y: 0, width: 320, height: 320))
                let pixels = memory.assumingMemoryBound(to: UInt8.self)
                for offset in stride(from: 0, to: 320 * 320 * 4, by: 4) {
                    let alpha = Int(pixels[offset + 3])
                    if alpha > 0 && alpha < 255 {
                        for channel in 0..<3 { pixels[offset + channel] = UInt8(min(255, (Int(pixels[offset + channel]) * 255 + alpha / 2) / alpha)) }
                    }
                }
                bytes = Data(bytes: memory, count: 320 * 320 * 4)
            } else {
                guard let tiff = image.tiffRepresentation, let bitmap = NSBitmapImageRep(data: tiff), let png = bitmap.representation(using: .png, properties: [:]) else { self.fail("PNG encoding"); return }
                self.reports[self.index]["sourceWidth"] = bitmap.pixelsWide
                self.reports[self.index]["sourceHeight"] = bitmap.pixelsHigh
                bytes = png
            }
            self.reports[self.index]["snapshotMs"] = (captured - started) * 1000
            self.reports[self.index]["conversionMs"] = (CFAbsoluteTimeGetCurrent() - captured) * 1000
            do { try bytes.write(to: self.directory.appendingPathComponent("frame-\(self.index).\(self.raw ? "rgba" : "png")")) }
            catch { self.fail(String(describing: error)); return }
            self.index += 1
            self.sendFrame()
        }
    }

    func sendFrame() {
        if index == frames.count {
            do { try JSONSerialization.data(withJSONObject: reports, options: [.sortedKeys]).write(to: directory.appendingPathComponent("reports.json")) }
            catch { fail(String(describing: error)) }
            NSApplication.shared.terminate(nil)
            return
        }
        do {
            let frame = String(data: try JSONSerialization.data(withJSONObject: frames[index]), encoding: .utf8)!
            webview.evaluateJavaScript("void window.__dmnRenderFrame(\(frame));") { _, error in if let error { self.fail(String(describing: error)) } }
        } catch { fail(String(describing: error)) }
    }
}

let app = NSApplication.shared
app.setActivationPolicy(.prohibited)
let fixture = try Fixture(URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true))
DispatchQueue.main.asyncAfter(deadline: .now() + 45) { fixture.fail("timeout") }
app.run()
