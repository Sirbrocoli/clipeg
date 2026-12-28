import AppKit
import Combine

/// Files you already have, compressed in one go: from Finder's Compress
/// with CliPeg, or dropped on the menu bar icon. Folders count with
/// everything inside them. They do not hang on the line; the menu bar icon
/// shows the progress and a line sums it up at the end.
@MainActor
final class Batch: ObservableObject {
    static let shared = Batch()

    @Published private(set) var total = 0
    @Published private(set) var done = 0
    @Published private(set) var oldBytes = 0
    @Published private(set) var newBytes = 0
    /// Already compressed by CliPeg, or nothing to gain.
    @Published private(set) var unchanged = 0
    @Published private(set) var failed = 0
    /// How far the file being compressed now is, 0…1: recordings only,
    /// the rest go by in a moment.
    @Published private(set) var current = 0.0
    /// The last run, for Restore originals.
    private(set) var lastResults: [OptimiseResult] = []
    private var results: [OptimiseResult] = []
    /// Each run has a number; stopping moves it on, and files queued under
    /// an older number are skipped. Read on the compressing queue.
    private static let lock = NSLock()
    nonisolated(unsafe) private static var generation = 0
    /// The file being compressed now, so Stop ends its engine too.
    nonisolated(unsafe) private static var running: OptimiseJob?
    private var stopped = false
    /// Called when the progress changes, to redraw the menu bar icon, and
    /// with a summary at the end.
    var onProgress: (() -> Void)?
    var onFinish: ((NoticeKind, String, String) -> Void)?
    /// The menu's progress line while the menu is open, kept up to date.
    weak var menuLine: NSMenuItem?

    var isRunning: Bool { done < total }

    /// More than this many files are counted out loud first.
    static let askAbove = 100

    /// Adds files and folders; a run already going takes them on.
    func add(_ urls: [URL]) {
        let level = OptimiseLevel.current
        DispatchQueue.global(qos: .userInitiated).async {
            let files = Optimiser.expand(urls)
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    guard self.confirm(files.count) else { return }
                    self.enqueue(files, level: level)
                }
            }
        }
    }

    private func confirm(_ count: Int) -> Bool {
        guard count > Self.askAbove else { return true }
        let alert = NSAlert()
        alert.messageText = String(format: L("Compress %d files?"), count)
        alert.informativeText = L("Each file is replaced by a smaller one where it is. The originals are kept for 7 days.")
        alert.addButton(withTitle: L("Compress"))
        alert.addButton(withTitle: L("Cancel"))
        if let icon = NSImage(named: "CliPeg") ?? NSApp.applicationIconImage { alert.icon = icon }
        NSApp.activate(ignoringOtherApps: true)
        return alert.runModal() == .alertFirstButtonReturn
    }

    private static func currentGeneration() -> Int {
        lock.lock(); defer { lock.unlock() }
        return generation
    }

    /// The files waiting are skipped, and the one being compressed stops
    /// where it is and stays as it was.
    func stop() {
        guard isRunning else { return }
        stopped = true
        Self.lock.lock()
        Self.generation += 1
        let job = Self.running
        Self.lock.unlock()
        job?.cancel()
    }

    /// The job for the next file, or nil when its run was stopped.
    private static func begin(_ run: Int, _ job: OptimiseJob) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard generation == run else { return false }
        running = job
        return true
    }

    private static func end(_ job: OptimiseJob) {
        lock.lock(); defer { lock.unlock() }
        if running === job { running = nil }
    }

    /// "Compressing 2 of 5 · 37%".
    var progressTitle: String {
        String(format: L("Compressing %d of %d"), min(done + 1, total), total) + percentText
    }

    /// 0.37 shown as " · 37%", nothing before the first step.
    var percentText: String {
        current > 0 ? " · \(Int((current * 100).rounded(.down)))%" : ""
    }

    /// Puts back every original of the last run that is still kept.
    /// The ones that could not be put back stay on the menu to try again,
    /// and the summary says how many.
    func restoreLast() {
        let results = lastResults.filter(\.canRestore)
        let gone = lastResults.count - results.count
        lastResults = []
        Optimiser.batchQueue.async {
            var failed: [OptimiseResult] = []
            for r in results {
                do { _ = try Optimiser.restore(r) } catch {
                    log.error("Could not restore an original: \(error.localizedDescription, privacy: .public)")
                    failed.append(r)
                }
            }
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    let missed = failed.count + gone
                    guard missed > 0 else { return }
                    if !failed.isEmpty { self.lastResults = failed }
                    self.onFinish?(.failed, String(format: L("%d could not be restored"), missed),
                                   failed.isEmpty ? String(format: L("Originals are kept for only %d days, and these are already gone."), Optimiser.keepDays)
                                       : L("Check that the files are not open in another app, then try again from the menu."))
                }
            }
        }
    }

    private func enqueue(_ files: [URL], level: OptimiseLevel) {
        guard !files.isEmpty else {
            onFinish?(.info, L("Nothing CliPeg can compress there"), "")
            return
        }
        if !isRunning { reset() }
        // Files added after Stop are a run of their own to the summary.
        stopped = false
        total += files.count
        onProgress?()
        let run = Self.currentGeneration()
        let first = total - files.count
        for (i, url) in files.enumerated() {
            let ordinal = first + i
            Optimiser.batchQueue.async {
                let job = OptimiseJob { fraction in
                    DispatchQueue.main.async {
                        MainActor.assumeIsolated {
                            // Late news from a file already counted is dropped.
                            guard self.done == ordinal, self.isRunning else { return }
                            self.current = fraction
                            self.onProgress?()
                        }
                    }
                }
                var result: OptimiseResult?
                if Self.begin(run, job) {
                    result = job.run { Optimiser.optimise(url, level: level) }
                    Self.end(job)
                    // Stopped half way: the file is as it was, not a failure.
                    // One already replaced when Stop came is done, and
                    // counts so it can be restored.
                    if job.isCancelled && result?.changed != true { result = nil }
                }
                DispatchQueue.main.async {
                    MainActor.assumeIsolated { self.count(result) }
                }
            }
        }
    }

    private func count(_ result: OptimiseResult?) {
        done += 1
        current = 0
        if let r = result {
            if r.changed {
                oldBytes += r.oldBytes
                newBytes += r.newBytes
                results.append(r)
            } else if [.alreadyDone, .notWorthIt].contains(r.skipped) {
                unchanged += 1
            } else {
                failed += 1
            }
        }
        onProgress?()
        if !isRunning { finish() }
    }

    private func finish() {
        // A run that compressed nothing keeps the last one restorable.
        if !results.isEmpty { lastResults = results }
        let (main, rest) = summaryLines(stopped: stopped)
        let kind: NoticeKind = failed > 0 ? .failed : results.isEmpty ? .info : .done
        stopped = false
        onFinish?(kind, main, rest)
        Optimiser.batchQueue.async { Optimiser.pruneBackups() }
    }

    /// The main line, led by how much smaller, and the rest below it.
    func summary(stopped: Bool = false) -> String {
        let (main, rest) = summaryLines(stopped: stopped)
        return rest.isEmpty ? main : main + "\n" + rest
    }

    func summaryLines(stopped: Bool = false) -> (String, String) {
        let changed = results.count
        let main: String
        if changed == 0 {
            main = L("Nothing got smaller")
        } else {
            let saving = oldBytes > 0 ? Int((100 * (1 - Double(newBytes) / Double(oldBytes))).rounded()) : 0
            main = "−\(saving)% · " + String(format: L("%d files, %@ → %@"), changed,
                                              OptimiseBadge.bytes(oldBytes), OptimiseBadge.bytes(newBytes))
        }
        var rest: [String] = []
        if unchanged > 0 { rest.append(String(format: L("%d already small, left as they were"), unchanged)) }
        if failed > 0 { rest.append(String(format: L("%d could not be compressed"), failed)) }
        if stopped { rest.append(L("Stopped")) }
        // A line each.
        return (main, rest.joined(separator: "\n"))
    }

    private func reset() {
        total = 0; done = 0; oldBytes = 0; newBytes = 0; unchanged = 0; failed = 0; current = 0
        results = []
    }

    /// A pie that fills as the run goes, for the menu bar.
    var statusImage: NSImage? {
        guard isRunning, total > 0 else { return nil }
        let fraction = min(1, (CGFloat(done) + CGFloat(current)) / CGFloat(total))
        let image = NSImage(size: NSSize(width: 18, height: 18), flipped: false) { rect in
            let circle = rect.insetBy(dx: 2.5, dy: 2.5)
            NSColor.black.setStroke()
            let ring = NSBezierPath(ovalIn: circle)
            ring.lineWidth = 1.5
            ring.stroke()
            let center = NSPoint(x: circle.midX, y: circle.midY)
            let pie = NSBezierPath()
            pie.move(to: center)
            pie.appendArc(withCenter: center, radius: circle.width / 2 - 2, startAngle: 90,
                          endAngle: 90 - 360 * fraction, clockwise: true)
            pie.close()
            NSColor.black.setFill()
            pie.fill()
            return true
        }
        image.isTemplate = true
        image.accessibilityDescription = String(format: L("Compressing %d of %d"), done + 1, total) + percentText
        return image
    }
}

/// The batch lines of the Compress section in the menu bar menu.
@MainActor
func batchMenuItems() -> [NSMenuItem] {
    let batch = Batch.shared
    if batch.isRunning {
        let progress = NSMenuItem(title: batch.progressTitle, action: nil, keyEquivalent: "")
        progress.isEnabled = false
        batch.menuLine = progress
        return [progress, ClosureMenuItem(L("Stop compressing")) { batch.stop() }]
    }
    var items: [NSMenuItem] = []
    let choose = ClosureMenuItem(L("Compress Files…")) {
        let panel = NSOpenPanel()
        panel.canChooseFiles = true
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = true
        panel.prompt = L("Compress")
        panel.message = L("Pictures, recordings, GIFs and PDFs; folders with everything inside them")
        NSApp.activate(ignoringOtherApps: true)
        if panel.runModal() == .OK { batch.add(panel.urls) }
    }
    choose.toolTip = L("You can also drop files and folders on the menu bar icon")
    items.append(choose)
    if !batch.lastResults.isEmpty {
        let restore = ClosureMenuItem(String(format: L("Restore the %d just compressed"), batch.lastResults.count)) {
            batch.restoreLast()
        }
        restore.toolTip = batch.summary()
        items.append(restore)
    }
    return items
}

/// Drops on the menu bar icon: its window takes files and folders.
final class StatusDropTarget: NSObject, NSWindowDelegate {
    var onDrop: (([URL]) -> Void)?

    func attach(to button: NSStatusBarButton?) {
        guard let window = button?.window else { return }
        window.registerForDraggedTypes([.fileURL])
        window.delegate = self
    }

    private func urls(_ info: NSDraggingInfo) -> [URL] {
        info.draggingPasteboard.readObjects(forClasses: [NSURL.self],
                                            options: [.urlReadingFileURLsOnly: true]) as? [URL] ?? []
    }

    @objc func draggingEntered(_ sender: NSDraggingInfo) -> NSDragOperation {
        urls(sender).isEmpty ? [] : .copy
    }

    @objc func draggingUpdated(_ sender: NSDraggingInfo) -> NSDragOperation {
        urls(sender).isEmpty ? [] : .copy
    }

    @objc func performDragOperation(_ sender: NSDraggingInfo) -> Bool {
        let dropped = urls(sender)
        guard !dropped.isEmpty else { return false }
        onDrop?(dropped)
        return true
    }
}
