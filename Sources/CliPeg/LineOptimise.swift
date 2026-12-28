import AppKit
import Combine

/// What CliPeg did to each photo on the line, for its badge and for Restore
/// original. Kept on disk by the compressed file's path, so it is still
/// there after CliPeg restarts, for as long as the original is kept.
@MainActor
final class OptimiseLog: ObservableObject {
    static let shared = OptimiseLog()
    @Published private(set) var results: [UUID: OptimiseResult] = [:]
    /// Photos being compressed right now.
    @Published private(set) var working: Set<UUID> = []
    /// How far a recording being compressed is, 0…1.
    @Published private(set) var progress: [UUID: Double] = [:]
    /// Why the last try from a photo's menu changed nothing, shown briefly.
    @Published private(set) var notes: [UUID: OptimiseResult.Skip] = [:]
    private var byPath: [String: OptimiseResult] = [:]
    /// The work for each photo being compressed, so it can be stopped.
    private var jobs: [UUID: OptimiseJob] = [:]

    private static let file = FileManager.default
        .urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("CliPeg/optimised.json")

    init() {
        if let data = try? Data(contentsOf: Self.file),
           let saved = try? JSONDecoder().decode([String: OptimiseResult].self, from: data) {
            // Only what can still be restored.
            byPath = saved.filter { $0.value.canRestore && FileManager.default.fileExists(atPath: $0.key) }
        }
    }

    /// The result for a photo, from this session or an earlier one.
    func result(_ id: UUID, _ url: URL?) -> OptimiseResult? {
        results[id] ?? url.flatMap { byPath[$0.path] }
    }

    func start(_ id: UUID) { working.insert(id); notes[id] = nil; progress[id] = nil }

    /// A job whose steps move this photo's circle on, kept until it ends.
    func job(for id: UUID) -> OptimiseJob {
        let job = OptimiseJob { fraction in
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    guard self.working.contains(id) else { return }
                    self.progress[id] = fraction
                }
            }
        }
        jobs[id] = job
        return job
    }

    /// Stop compressing, or taken off the line: the engine ends and the
    /// file stays as it was.
    func stop(_ id: UUID) { jobs[id]?.cancel() }

    /// Records what a photo became: a result, or nil when it is back to
    /// its original.
    func finish(_ id: UUID, _ result: OptimiseResult?, was previous: URL? = nil) {
        working.remove(id)
        jobs[id] = nil
        progress[id] = nil
        notes[id] = nil
        if let previous { byPath[previous.path] = nil }
        if let old = results[id] { byPath[old.out.path] = nil }
        results[id] = result
        if let result { byPath[result.out.path] = result }
        save()
    }

    /// `stays`: a new screenshot that could not be compressed keeps its
    /// mark until it is compressed again from its menu.
    func fail(_ id: UUID, _ why: OptimiseResult.Skip?, stays: Bool = false) {
        working.remove(id)
        jobs[id] = nil
        progress[id] = nil
        guard let why else { return }
        notes[id] = why
        guard !stays else { return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.5) { [weak self] in
            if self?.notes[id] == why { self?.notes[id] = nil }
        }
    }

    private func save() {
        let keep = byPath.filter { $0.value.canRestore }
        guard let data = try? JSONEncoder().encode(keep) else { return }
        do {
            try FileManager.default.createDirectory(at: Self.file.deletingLastPathComponent(), withIntermediateDirectories: true)
            try data.write(to: Self.file, options: .atomic)
        } catch {
            // Restore original would be gone after CliPeg restarts.
            Trouble.tell("save-optimised", L("CliPeg could not save its records"),
                         L("The disk may be full. What you see now is unchanged."),
                         detail: "optimised.json: \(error.localizedDescription)")
        }
    }
}

/// Settings for compressing what hangs.
enum OptimiseSettings {
    static let pausedUntilKey = "optimisePausedUntil"

    /// Paused for an hour, or until turned back on (distantFuture).
    static var pausedUntil: Date? {
        get { UserDefaults.standard.object(forKey: pausedUntilKey) as? Date }
        set { UserDefaults.standard.set(newValue, forKey: pausedUntilKey) }
    }

    static var isPaused: Bool { (pausedUntil ?? .distantPast) > Date() }
    static var isActive: Bool { !isPaused }
}

extension Line {
    /// The kinds a plain image copy carries. Anything more, like a web page's
    /// address or an app's own shape, would be lost on putting it back.
    private static let plainImageTypes: Set<String> = [
        "public.png", "public.tiff", "Apple PNG pasteboard type", "NeXT TIFF v4.0 pasteboard type",
    ]

    /// A photo that just hung is compressed in the background; when it is
    /// done its card shows the smaller file. Screenshots and copied images
    /// only: files in watched folders belong to their apps.
    func optimise(_ id: UUID, screenshot: Bool, copied: Bool) {
        guard OptimiseSettings.isActive,
              let item = items.first(where: { $0.id == id && !$0.falling }), !item.isSecret else { return }
        let url = item.url
        let fromClipboard = url.standardizedFileURL.path.hasPrefix(Inbox.privateFolder.standardizedFileURL.path)
        guard screenshot || fromClipboard else { return }
        // What is on the clipboard now: put back smaller only if nothing
        // else was copied in the meantime, and only a plain image.
        let pb = NSPasteboard.general
        let clipboard = pb.changeCount
        let plain = (pb.pasteboardItems ?? []).count == 1
            && Set((pb.types ?? []).map(\.rawValue)).isSubset(of: Self.plainImageTypes)
        let level = OptimiseLevel.current
        OptimiseLog.shared.start(id)
        let job = OptimiseLog.shared.job(for: id)
        Optimiser.liveQueue.async {
            Optimiser.pruneBackups()
            let result = job.run { Optimiser.optimise(url, level: level) }
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    self.optimised(id, result, stopped: job.isCancelled, clipboard: clipboard,
                                   putBack: fromClipboard && plain, copied: copied)
                }
            }
        }
    }

    private func optimised(_ id: UUID, _ result: OptimiseResult, stopped: Bool, clipboard: Int, putBack: Bool, copied: Bool) {
        guard result.changed else {
            // Stopped: as it was, with nothing to say.
            if stopped { OptimiseLog.shared.fail(id, nil); return }
            // Already small or not a kind CliPeg compresses: nothing to say.
            // An engine that failed or a file that went: the card says so.
            let failed = result.skipped == .engineFailed || result.skipped == .missing || result.skipped == .editing
            if failed {
                log.error("Could not compress a new photo: \(result.skipped?.rawValue ?? "", privacy: .public)")
                Trouble.say(L("Could not compress this file"), Self.why(result.skipped))
            }
            OptimiseLog.shared.fail(id, failed ? result.skipped : nil, stays: true)
            return
        }
        OptimiseLog.shared.finish(id, result)
        show(id, result.out)
        guard NSPasteboard.general.changeCount == clipboard else { return }
        if copied {
            copy(id)
        } else if putBack, result.kind == .png, let png = try? Data(contentsOf: result.out) {
            // The same kind of copy as before, an image, only smaller. Marked
            // as CliPeg's own so it does not hang again.
            let entry = NSPasteboardItem()
            entry.setData(png, forType: .png)
            entry.setData(Data(), forType: selfCopyType)
            let pb = NSPasteboard.general
            pb.clearContents()
            pb.writeObjects([entry])
        }
    }

    /// The card shows the file now at `url`.
    private func show(_ id: UUID, _ url: URL) {
        guard let item = items.first(where: { $0.id == id && !$0.falling }) else { return }
        if item.url.standardizedFileURL != url.standardizedFileURL { replaceFile(id, with: url) } else { reloadThumbnail(for: url) }
    }

    /// From a photo's menu: stronger, half the width and height, or WebP.
    /// Made from the kept original in one step, so the loss never adds up
    /// and the card never loses its file on the way.
    func reoptimise(_ id: UUID, level: OptimiseLevel, transform: OptimiseTransform = .none) {
        guard let item = items.first(where: { $0.id == id && !$0.falling }), !item.isSecret,
              !OptimiseLog.shared.working.contains(id) else { return }
        let previous = OptimiseLog.shared.result(id, item.url)
        let url = item.url
        OptimiseLog.shared.start(id)
        let job = OptimiseLog.shared.job(for: id)
        Optimiser.liveQueue.async {
            let result = job.run {
                previous.map { Optimiser.remake($0, level: level, transform: transform) }
                    ?? Optimiser.optimise(url, level: level, transform: transform, force: true)
            }
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    guard result.changed else {
                        let why = job.isCancelled ? nil : result.skipped
                        OptimiseLog.shared.fail(id, why)
                        if let why, why != .alreadyDone, why != .notWorthIt {
                            Trouble.say(L("Could not compress this file"), Self.why(why))
                        }
                        return
                    }
                    OptimiseLog.shared.finish(id, result, was: url)
                    self.show(id, result.out)
                }
            }
        }
    }

    /// Why a file could not be compressed, in a sentence.
    static func why(_ skip: OptimiseResult.Skip?) -> String {
        switch skip {
        case .missing: L("The file was moved or deleted.")
        case .editing: L("The file changed while it was being compressed.")
        case .unsupported: L("CliPeg cannot compress this kind of file.")
        default: L("Try again from the photo's menu on the line.")
        }
    }

    /// Restore original: the file before CliPeg compressed it comes back,
    /// on the line and on disk.
    func restoreOriginal(_ id: UUID) {
        guard let item = items.first(where: { $0.id == id && !$0.falling }),
              let result = OptimiseLog.shared.result(id, item.url), result.canRestore else { return }
        let restored: URL
        do {
            restored = try Optimiser.restore(result)
        } catch {
            log.error("Could not restore an original: \(error.localizedDescription, privacy: .public)")
            OptimiseLog.shared.fail(id, .notRestored)
            Trouble.say(L("Could not restore the original"), error is Optimiser.RestoreError
                ? String(format: L("Originals are kept for only %d days, and this one is already gone."), Optimiser.keepDays)
                : L("Check that the file is not open in another app, then try again."))
            return
        }
        OptimiseLog.shared.finish(id, nil, was: result.out)
        show(id, restored)
    }
}
