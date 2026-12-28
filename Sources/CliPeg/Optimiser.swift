import AppKit
import ImageIO
import os
import UniformTypeIdentifiers

/// How hard CliPeg compresses. Normal is meant to look the same as the
/// original; strong trades a little quality you can find when you zoom in.
enum OptimiseLevel: String, CaseIterable, Codable {
    /// Lossless only: the same pixels, smaller files.
    case light
    /// Hard to tell apart from the original (SSIMULACRA2 about 85 and up).
    case normal
    /// About as far as Clop's default goes (SSIMULACRA2 about 80).
    case strong

    static let key = "optimiseLevel"
    static var current: OptimiseLevel {
        get { UserDefaults.standard.string(forKey: key).flatMap(OptimiseLevel.init) ?? .normal }
        set { UserDefaults.standard.set(newValue.rawValue, forKey: key) }
    }
}

/// Something more than compressing, asked for from a photo's menu.
enum OptimiseTransform: String, Codable {
    case none
    /// Half the width and height: a quarter of the pixels.
    case halve
    /// A WebP file, smaller than PNG or JPEG for the same look.
    case webp
}

/// What one file became.
struct OptimiseResult: Codable {
    enum Kind: String, Codable { case png, jpeg, heic, video, gif, pdf }
    enum Skip: String, Codable {
        case unsupported, alreadyDone, notWorthIt, engineFailed, missing, notRestored
        /// Saved by another app while the engines ran, twice in a row.
        case editing
    }

    /// Where the original was, and where it goes back on Restore original.
    let src: URL
    /// The file to use from now on: src itself, or a new file when the
    /// format changed (HEIC to JPEG, MOV to MP4, anything to WebP).
    let out: URL
    let kind: Kind?
    let oldBytes: Int
    let newBytes: Int
    /// Where the original was put aside, for Restore original.
    let backup: URL?
    let ms: Int
    /// Why the file was left as it was, if it was.
    let skipped: Skip?
    var level: OptimiseLevel = .normal
    var transform: OptimiseTransform = .none
    /// SSIMULACRA2 of the result against the original, when measured:
    /// 90 and up looks the same, around 80 shows when zoomed in.
    var score: Double?
    /// The lossy result scored too low and a lossless one was kept instead.
    var guarded = false
    /// The file as CliPeg left it. A different size or date means it was
    /// edited since, in Markup or another app, and the edit must not be lost.
    var madeSize: Int?
    var madeDate: Date?

    var changed: Bool { skipped == nil }
    /// 0.81 for a file that lost 81 % of its size.
    var saving: Double { oldBytes > 0 ? 1 - Double(newBytes) / Double(oldBytes) : 0 }
    /// The original is still kept.
    var canRestore: Bool { backup.map { FileManager.default.fileExists(atPath: $0.path) } ?? false }
}

/// Turns a file into a smaller one with the engines in the app's
/// Resources/bin. Synchronous: call it off the main thread, one file at a
/// time per queue.
enum Optimiser {
    /// Screenshots and copies as they hang: never behind a long batch.
    static let liveQueue = DispatchQueue(label: "io.github.sirbrocoli.clipeg.optimise.live", qos: .userInitiated)
    /// Files you already have, one at a time.
    static let batchQueue = DispatchQueue(label: "io.github.sirbrocoli.clipeg.optimise.batch", qos: .utility)

    /// Overridable so the engines can be found outside the app, in tests.
    nonisolated(unsafe) static var binFolder: URL = Bundle.main.resourceURL!.appendingPathComponent("bin")
    nonisolated(unsafe) static var backupRoot: URL = FileManager.default
        .urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("CliPeg/Originals", isDirectory: true)
    /// Originals are kept this long, then removed.
    static let keepDays = 7
    /// A file CliPeg made carries this, so it is never compressed twice.
    static let markName = "io.github.sirbrocoli.clipeg.optimised"
    /// The mark from when the app was called Brevi: still read, so nothing
    /// it compressed is compressed again.
    static let oldMarkName = "io.github.sirbrocoli.brevi.optimised"
    /// Smaller than this gain and the original stays: not worth a lossy pass.
    static let minimumSaving = 0.03
    /// Above this many pixels the quality score is taken on half-size copies:
    /// a 48 MP photo would otherwise take 8 seconds and 4.6 GB.
    static let fullScoreLimit = 24_000_000
    /// The quality guard (plan 21): a lossy picture scoring below this
    /// against its original is replaced by a lossless one.
    static func floor(_ level: OptimiseLevel) -> Double? {
        switch level {
        case .light: nil
        case .normal: 80
        case .strong: 70
        }
    }

    static func kind(of url: URL) -> OptimiseResult.Kind? {
        switch url.pathExtension.lowercased() {
        case "png": .png
        case "jpg", "jpeg": .jpeg
        case "heic", "heif": .heic
        case "mov", "mp4", "m4v": .video
        case "gif": .gif
        case "pdf": .pdf
        default: nil
        }
    }

    // MARK: Files CliPeg writes

    /// Paths CliPeg is about to write, so folder watchers do not take them
    /// for new captures. Kept a minute.
    private static let lock = NSLock()
    nonisolated(unsafe) private static var produced: [String: Date] = [:]

    static func expect(_ url: URL) {
        lock.lock(); defer { lock.unlock() }
        let now = Date()
        produced = produced.filter { now.timeIntervalSince($0.value) < 60 }
        produced[url.standardizedFileURL.path] = now
    }

    static func wasProduced(_ url: URL) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard let at = produced[url.standardizedFileURL.path] else { return false }
        return Date().timeIntervalSince(at) < 60
    }

    // MARK: Compressing

    /// - convert: HEIC becomes JPEG and MOV becomes MP4 (plan 9).
    /// - force: compress a file CliPeg already made, as from a photo's menu.
    ///
    /// A file saved by another app while the engines ran is compressed once
    /// more, from what it holds now; changed again, it is left alone.
    static func optimise(_ given: URL, level: OptimiseLevel = .current, convert: Bool = true,
                         transform: OptimiseTransform = .none, force: Bool = false) -> OptimiseResult {
        // A shortcut stands for its file.
        let url = given.resolvingSymlinksInPath()
        let wasMarked = isMarked(url)
        let first = attempt(url, level: level, convert: convert, transform: transform, force: force, wasMarked: wasMarked)
        guard first.skipped == .editing else { return first }
        return attempt(url, level: level, convert: convert, transform: transform, force: force, wasMarked: wasMarked)
    }

    /// Held while a file is being replaced.
    private static let replacing = NSLock()

    /// What tells that a file is still the one read: its size, date and number.
    private struct Identity: Equatable { let size: Int?, date: Date?, number: Int? }
    private static func identity(_ url: URL) -> Identity {
        let a = try? FileManager.default.attributesOfItem(atPath: url.path)
        return Identity(size: a?[.size] as? Int, date: a?[.modificationDate] as? Date, number: a?[.systemFileNumber] as? Int)
    }

    private static func attempt(_ url: URL, level: OptimiseLevel, convert: Bool,
                                transform: OptimiseTransform, force: Bool, wasMarked: Bool) -> OptimiseResult {
        let start = Date()
        let fm = FileManager.default
        let before = identity(url)
        let old = fileSize(url)
        func skip(_ why: OptimiseResult.Skip) -> OptimiseResult {
            OptimiseResult(src: url, out: url, kind: kind(of: url), oldBytes: old ?? 0, newBytes: old ?? 0,
                           backup: nil, ms: ms(since: start), skipped: why, level: level, transform: transform)
        }
        guard let old, old > 0 else { return skip(.missing) }
        guard let kind = kind(of: url) else { return skip(.unsupported) }
        guard force || !isMarked(url) else { return skip(.alreadyDone) }
        if let why = refusal(url, kind: kind, transform: transform) { return skip(why) }
        // HEIC is left as it is unless it becomes a JPEG.
        if kind == .heic && !convert && transform == .none { return skip(.notWorthIt) }
        guard !stopped() else { return skip(.engineFailed) }
        guard let work = workFolder(near: url) else { olog.error("No work folder"); return skip(.engineFailed) }
        defer { try? fm.removeItem(at: work) }

        // Not the file the engines read any more: compressed meanwhile from
        // elsewhere in CliPeg, or saved by another app.
        func overtaken() -> OptimiseResult.Skip? {
            guard fm.fileExists(atPath: url.path) else { return .missing }
            if !wasMarked && isMarked(url) { return .alreadyDone }
            return identity(url) == before ? nil : .editing
        }
        guard let encoded = encode(url, kind: kind, level: level, transform: transform, convert: convert, work: work)
        else { return skip(stopped() ? .engineFailed : overtaken() ?? .engineFailed) }
        // Stopped while the engines ran: the file stays as it was. Once it
        // is being replaced it is finished, and kept for Restore.
        guard !stopped() else { return skip(.engineFailed) }
        // From the last look to the new file and its mark, one at a time: two
        // that finish together would both find the file as it was.
        replacing.lock(); defer { replacing.unlock() }
        if let why = overtaken() { return skip(why) }
        let new = fileSize(encoded.file) ?? 0
        let converts = encoded.ext.lowercased() != url.pathExtension.lowercased()
        if !converts && transform == .none && Double(new) > Double(old) * (1 - minimumSaving) { return skip(.notWorthIt) }

        let dest = converts ? uniqueURL(url.deletingPathExtension().appendingPathExtension(encoded.ext)) : url
        let attributes = (try? fm.attributesOfItem(atPath: url.path)) ?? [:]
        var backup: URL?
        do {
            backup = try putAside(url)
            // Looked at last thing before it is replaced.
            if let why = overtaken() {
                if let backup { try? fm.removeItem(at: backup.deletingLastPathComponent()) }
                return skip(why)
            }
            expect(dest)
            if converts {
                try fm.moveItem(at: encoded.file, to: dest)
                copyAttributes(from: url, to: dest, attributes)
                try fm.removeItem(at: url)
            } else {
                _ = try fm.replaceItemAt(url, withItemAt: encoded.file)
                copyAttributes(from: nil, to: dest, attributes)
            }
        } catch {
            // Whatever was half made goes; the original stays where it was.
            if converts, fm.fileExists(atPath: url.path) { try? fm.removeItem(at: dest) }
            // The one put aside goes only when the original is surely whole.
            if let backup, identity(url) == before { try? fm.removeItem(at: backup.deletingLastPathComponent()) }
            olog.error("Could not put the smaller file in place: \(error.localizedDescription, privacy: .public)")
            return skip(.engineFailed)
        }
        mark(dest)
        let made = stamp(dest)
        return OptimiseResult(src: url, out: dest, kind: kind, oldBytes: old, newBytes: made.size ?? new,
                              backup: backup, ms: ms(since: start), skipped: nil,
                              level: level, transform: transform, score: encoded.score, guarded: encoded.guarded,
                              madeSize: made.size, madeDate: made.date)
    }

    /// Compressed again from a photo's menu. It starts from the kept
    /// original, so the loss never adds up, and replaces the current file in
    /// one step. A file edited since CliPeg made it is the one compressed, so
    /// the edit stays. Nothing changes when the new file would be bigger.
    static func remake(_ previous: OptimiseResult, level: OptimiseLevel, transform: OptimiseTransform) -> OptimiseResult {
        let first = remakeOnce(previous, level: level, transform: transform)
        // Edited meanwhile: once more, now from the edit.
        return first.skipped == .editing ? remakeOnce(previous, level: level, transform: transform) : first
    }

    private static func remakeOnce(_ previous: OptimiseResult, level: OptimiseLevel, transform: OptimiseTransform) -> OptimiseResult {
        let start = Date()
        let fm = FileManager.default
        let current = previous.out
        let before = identity(current)
        func skip(_ why: OptimiseResult.Skip) -> OptimiseResult {
            var same = previous
            same = OptimiseResult(src: previous.src, out: current, kind: previous.kind, oldBytes: previous.oldBytes,
                                  newBytes: previous.newBytes, backup: previous.backup, ms: ms(since: start),
                                  skipped: why, level: level, transform: transform)
            return same
        }
        guard fm.fileExists(atPath: current.path) else { return skip(.missing) }
        guard previous.canRestore, !isEdited(previous), let backup = previous.backup, let kind = previous.kind else {
            return optimise(current, level: level, transform: transform, force: true)
        }
        if let why = refusal(backup, kind: kind, transform: transform) { return skip(why) }
        guard let work = workFolder(near: current) else { return skip(.engineFailed) }
        defer { try? fm.removeItem(at: work) }
        // The original under its own name, so the engines see its format.
        let original = work.appendingPathComponent(previous.src.lastPathComponent)
        guard (try? fm.copyItem(at: backup, to: original)) != nil,
              let encoded = encode(original, kind: kind, level: level, transform: transform, convert: true, work: work),
              let new = fileSize(encoded.file), !stopped()
        else { return skip(.engineFailed) }
        let sameShape = transform == previous.transform
        if sameShape, new >= (fileSize(current) ?? .max) { return skip(.notWorthIt) }

        let wanted = previous.src.deletingPathExtension().appendingPathExtension(encoded.ext)
        let dest = wanted.path == current.path ? current : uniqueURL(wanted)
        let attributes = (try? fm.attributesOfItem(atPath: current.path)) ?? [:]
        replacing.lock(); defer { replacing.unlock() }
        guard identity(current) == before else { return skip(.editing) }
        do {
            expect(dest)
            if dest == current {
                _ = try fm.replaceItemAt(current, withItemAt: encoded.file)
                copyAttributes(from: nil, to: dest, attributes)
            } else {
                try fm.moveItem(at: encoded.file, to: dest)
                copyAttributes(from: current, to: dest, attributes)
                try fm.removeItem(at: current)
            }
        } catch {
            if dest != current, fm.fileExists(atPath: current.path) { try? fm.removeItem(at: dest) }
            return skip(.engineFailed)
        }
        mark(dest)
        let made = stamp(dest)
        return OptimiseResult(src: previous.src, out: dest, kind: kind, oldBytes: previous.oldBytes,
                              newBytes: made.size ?? new, backup: backup, ms: ms(since: start), skipped: nil,
                              level: level, transform: transform, score: encoded.score, guarded: encoded.guarded,
                              madeSize: made.size, madeDate: made.date)
    }

    /// The job this thread works for was stopped.
    private static func stopped() -> Bool { OptimiseJob.current?.isCancelled == true }

    enum RestoreError: Error { case originalGone }

    /// The original goes back where it was and the compressed file goes.
    /// Checked first that the original is still kept; a compressed file
    /// edited since goes to the Trash instead of away; a different file now
    /// at the original's place keeps it, and the original comes back beside
    /// it. Returns where the original is now.
    @discardableResult
    static func restore(_ result: OptimiseResult) throws -> URL {
        let fm = FileManager.default
        guard let backup = result.backup, fm.fileExists(atPath: backup.path) else { throw RestoreError.originalGone }
        // Copied next to its place first, so nothing is removed before the
        // original is safely back on the same disk.
        guard let work = workFolder(near: result.src) else { throw RestoreError.originalGone }
        defer { try? fm.removeItem(at: work) }
        let staged = work.appendingPathComponent(result.src.lastPathComponent)
        try fm.copyItem(at: backup, to: staged)
        let ours = fm.fileExists(atPath: result.out.path) && !isEdited(result)
        var target = result.src
        if fm.fileExists(atPath: result.src.path) && result.src != result.out {
            // Something else took the name meanwhile.
            target = uniqueURL(result.src)
        }
        expect(target)
        if target == result.out && ours {
            _ = try fm.replaceItemAt(target, withItemAt: staged)
            removexattr(target.path, markName, 0)
            removexattr(target.path, oldMarkName, 0)
        } else {
            if target == result.out, fm.fileExists(atPath: target.path) {
                try fm.trashItem(at: target, resultingItemURL: nil)
            }
            try fm.moveItem(at: staged, to: target)
            if result.out != target, fm.fileExists(atPath: result.out.path) {
                if ours { try? fm.removeItem(at: result.out) } else { try? fm.trashItem(at: result.out, resultingItemURL: nil) }
            }
        }
        try? fm.removeItem(at: backup.deletingLastPathComponent())
        return target
    }

    /// Originals older than a week are removed. Each has a folder of its own
    /// inside its day's, and its week starts when it was put aside.
    static func pruneBackups(now: Date = Date()) {
        let fm = FileManager.default
        func inside(_ folder: URL) -> [URL] {
            (try? fm.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.creationDateKey], options: .skipsHiddenFiles)) ?? []
        }
        let limit = now.addingTimeInterval(-Double(keepDays) * 86_400)
        func isOld(_ url: URL) -> Bool {
            ((try? url.resourceValues(forKeys: [.creationDateKey]))?.creationDate ?? now) < limit
        }
        for day in inside(backupRoot) {
            for kept in inside(day) where isOld(kept) { try? fm.removeItem(at: kept) }
            // A new day's folder may still be waiting for its first original.
            if isOld(day), inside(day).isEmpty { try? fm.removeItem(at: day) }
        }
    }

    /// Edited since CliPeg made it.
    static func isEdited(_ r: OptimiseResult) -> Bool {
        guard let size = r.madeSize, let date = r.madeDate else { return false }
        let now = stamp(r.out)
        return now.size != size || now.date.map { abs($0.timeIntervalSince(date)) > 0.5 } ?? true
    }

    // MARK: What is left alone

    /// Files CliPeg must not touch, whatever the level.
    private static func refusal(_ url: URL, kind: OptimiseResult.Kind, transform: OptimiseTransform) -> OptimiseResult.Skip? {
        // An animated GIF would keep only its first frame as WebP; a PDF
        // has no pixels to halve.
        if transform == .webp && [.video, .gif, .pdf].contains(kind) { return .unsupported }
        if transform == .halve && kind == .pdf { return .unsupported }
        // Locked in Finder.
        if (try? url.resourceValues(forKeys: [.isUserImmutableKey]))?.isUserImmutable == true { return .unsupported }
        switch kind {
        // An animated PNG: the engines keep only its first frame.
        case .png where PNGChunks.isAnimated(url): return .unsupported
        // An HDR photo: its gain map would be lost.
        case .jpeg where hasGainMap(url): return .unsupported
        // A signed PDF: rewriting it breaks the signature.
        case .pdf where isSigned(url): return .unsupported
        default: return nil
        }
    }

    private static func hasGainMap(_ url: URL) -> Bool {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil) else { return false }
        var types = [kCGImageAuxiliaryDataTypeHDRGainMap]
        if #available(macOS 15, *) { types.append(kCGImageAuxiliaryDataTypeISOGainMap) }
        return types.contains { CGImageSourceCopyAuxiliaryDataInfoAtIndex(source, 0, $0) != nil }
    }

    private static func isSigned(_ url: URL) -> Bool {
        guard let data = try? Data(contentsOf: url, options: .alwaysMapped) else { return false }
        return data.range(of: Data("/ByteRange".utf8)) != nil
    }

    // MARK: Encoding

    private struct Encoded {
        let file: URL
        let ext: String
        var score: Double?
        var guarded = false
    }

    /// The smaller file in the work folder, with the extension it needs.
    private static func encode(_ url: URL, kind: OptimiseResult.Kind, level: OptimiseLevel,
                               transform: OptimiseTransform, convert: Bool, work: URL) -> Encoded? {
        // Pictures start from what you see: HEIC decoded, halved if asked.
        var input = url
        if kind == .heic || (transform != .none && [.png, .jpeg].contains(kind)) {
            guard let decoded = decode(url, scale: transform == .halve ? 0.5 : 1, work: work) else { return nil }
            input = decoded
        }
        var ext = url.pathExtension
        var lossy: URL?
        var lossless: () -> URL? = { nil }
        switch (kind, transform) {
        case (.gif, _):
            return gif(url, level: level, halve: transform == .halve, work: work).map { Encoded(file: $0, ext: ext) }
        case (.pdf, _):
            return pdf(url, work: work).map { Encoded(file: $0, ext: ext) }
        case (.video, _):
            if convert && ext.lowercased() == "mov" { ext = "mp4" }
            return video(url, level: level, halve: transform == .halve, work: work).map { Encoded(file: $0, ext: ext) }
        case (_, .webp):
            ext = "webp"
            lossless = { webp(input, level: .light, photo: false, work: work) }
            if level != .light { lossy = webp(input, level: level, photo: kind != .png, work: work) }
        case (.png, _):
            lossless = { png(input, lossy: nil, work: work) }
            if level != .light { lossy = png(input, lossy: level == .normal ? "0-100" : "70-95", work: work) }
        case (.jpeg, _), (.heic, _):
            if kind == .heic && !convert && transform == .none { return nil }
            if kind == .heic { ext = "jpg" }
            // Lossless only works on what is already a JPEG at its own size.
            let jpegIn = transform == .none && kind == .jpeg
            lossless = { jpegIn ? jpeg(input, work: work) : jpegli(input, distance: 0.3, work: work) }
            if level != .light || !jpegIn {
                lossy = jpegli(input, distance: level == .strong ? (kind == .heic ? 1.0 : nil) : 0.7, work: work)
            }
        }
        guard let lossy else { return lossless().map { Encoded(file: $0, ext: ext) } }
        // A screenshot or photo kept as it was: the smaller of lossless and
        // lossy, since a lossy pass is not always smaller.
        var safe: URL?
        if transform == .none && (kind == .png || kind == .jpeg) {
            safe = lossless()
            if let safe, (fileSize(safe) ?? .max) <= (fileSize(lossy) ?? .max) { return Encoded(file: safe, ext: ext) }
        }
        // Only if it looks right (plan 21).
        guard transform != .halve, let floor = floor(level) else { return Encoded(file: lossy, ext: ext) }
        let score = ssimulacra2(reference: input, distorted: lossy, work: work)
        if let score, score >= floor { return Encoded(file: lossy, ext: ext, score: score) }
        // Too far from the original, or not measurable: lossless.
        return (safe ?? lossless()).map { Encoded(file: $0, ext: ext, guarded: true) }
    }

    // MARK: Engines

    /// pngquant at the given quality range, then oxipng; without a range,
    /// oxipng alone. pngquant converts colours to sRGB, so a Display P3
    /// screenshot is quantized without its profile and gets it back after.
    private static func png(_ url: URL, lossy quality: String?, work: URL) -> URL? {
        let fm = FileManager.default
        let out = work.appendingPathComponent("png-" + UUID().uuidString + ".png")
        if let quality {
            let profile = PNGChunks.colorProfile(url)
            var source = url
            if profile != nil {
                source = work.appendingPathComponent("raw-" + UUID().uuidString + ".png")
                guard PNGChunks.write(url, to: source, dropping: PNGChunks.colorChunks) else { return nil }
            }
            guard run("pngquant", ["--quality", quality, "--speed", "1", "--force", "--output", out.path, "--", source.path]) == 0
            else { return nil }
            if let profile {
                guard PNGChunks.write(out, to: out, dropping: PNGChunks.colorChunks, adding: profile) else { return nil }
            }
        } else {
            guard (try? fm.copyItem(at: url, to: out)) != nil else { return nil }
        }
        guard run("oxipng", ["-q", "-o", "4", "--strip", "safe", out.path]) == 0 else { return nil }
        return out
    }

    /// Lossless JPEG: Huffman tables and progressive scans only.
    private static func jpeg(_ url: URL, work: URL) -> URL? {
        let out = work.appendingPathComponent("lossless-" + UUID().uuidString + ".jpg")
        let dest = work.appendingPathComponent("jpegoptim-" + UUID().uuidString, isDirectory: true)
        try? FileManager.default.createDirectory(at: dest, withIntermediateDirectories: true)
        guard run("jpegoptim", ["-q", "--all-progressive", "--strip-none", "--overwrite", "--dest", dest.path, url.path]) == 0
        else { return nil }
        let written = dest.appendingPathComponent(url.lastPathComponent)
        // Nothing to gain: jpegoptim writes nothing, and the original stays.
        let from = FileManager.default.fileExists(atPath: written.path) ? written : url
        guard (try? FileManager.default.copyItem(at: from, to: out)) != nil else { return nil }
        // Place and device must not be left in: no result rather than one with them.
        guard copyMetadata(from: url, to: out, uprighted: false) else { return nil }
        return out
    }

    /// jpegli at a Butteraugli distance (0.7 hard to tell apart), or at
    /// quality 85 when distance is nil (strong). The original's date and
    /// colour come along; place and device do not.
    private static func jpegli(_ url: URL, distance: Double?, work: URL) -> URL? {
        let out = work.appendingPathComponent("jpegli-" + UUID().uuidString + ".jpg")
        let setting = distance.map { ["-d", String($0)] } ?? ["-q", "85"]
        guard run("cjpegli", [url.path, out.path] + setting) == 0 else { return nil }
        lock.lock(); let decodedFrom = originals[url]; lock.unlock()
        let cleaned = if let original = decodedFrom { copyMetadata(from: original, to: out, uprighted: true) }
            else { copyMetadata(from: url, to: out, uprighted: false) }
        return cleaned ? out : nil
    }

    private static func webp(_ url: URL, level: OptimiseLevel, photo: Bool, work: URL) -> URL? {
        let out = work.appendingPathComponent("out-" + UUID().uuidString + ".webp")
        let setting: [String] = switch level {
        case .light: ["-lossless", "-z", "9"]
        case .normal: photo ? ["-q", "90", "-m", "6", "-sharp_yuv"] : ["-near_lossless", "60", "-z", "9"]
        case .strong: ["-q", "80", "-m", "6", "-sharp_yuv"]
        }
        return run("cwebp", ["-quiet", "-metadata", "icc"] + setting + [url.path, "-o", out.path]) == 0 ? out : nil
    }

    /// Decoded PNGs and the files they came from, for the metadata.
    nonisolated(unsafe) private static var originals: [URL: URL] = [:]

    /// The picture as it is shown, turned the way the camera held it, as a
    /// PNG; scaled down when asked.
    private static func decode(_ url: URL, scale: Double, work: URL) -> URL? {
        let png = work.appendingPathComponent("decoded-" + UUID().uuidString + ".png")
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
              let image = CGImageSourceCreateImageAtIndex(source, 0, nil),
              let dest = CGImageDestinationCreateWithURL(png as CFURL, UTType.png.identifier as CFString, 1, nil)
        else { return nil }
        let orientation = (CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any])?[kCGImagePropertyOrientation]
        var picture = uprighted(image, orientation as? UInt32 ?? 1) ?? image
        if scale != 1, let smaller = scaled(picture, scale) { picture = smaller }
        CGImageDestinationAddImage(dest, picture, nil)
        guard CGImageDestinationFinalize(dest) else { return nil }
        lock.lock(); originals[png] = originals[url] ?? url; lock.unlock()
        return png
    }

    private static func scaled(_ image: CGImage, _ scale: Double) -> CGImage? {
        let w = max(1, Int(Double(image.width) * scale)), h = max(1, Int(Double(image.height) * scale))
        let own = image.colorSpace.flatMap { $0.model == .rgb ? $0 : nil }
        guard let space = own ?? CGColorSpace(name: CGColorSpace.sRGB),
              let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { return nil }
        ctx.interpolationQuality = .high
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        return ctx.makeImage()
    }

    /// Where a recording was made does not come along.
    private static let noPlace = ["-metadata", "location=", "-metadata", "location-eng=",
                                  "-metadata", "com.apple.quicktime.location.ISO6709="]

    /// - quiet: the second pass after a full one, which says nothing about
    ///   progress so the circle does not start over.
    private static func video(_ url: URL, level: OptimiseLevel, halve: Bool, work: URL, quiet: Bool = false) -> URL? {
        let out = work.appendingPathComponent("out.mp4")
        let length = quiet || OptimiseJob.current?.onProgress == nil ? nil : duration(url)
        if level == .light && !halve {
            // Lossless: the same streams moved into MP4, which opens anywhere.
            let code = ffmpeg(["-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-i", url.path,
                               "-map", "0:v:0", "-map", "0:a?", "-map_metadata", "0"] + noPlace
                              + ["-c", "copy", "-movflags", "+faststart", out.path], length: length)
            return code == 0 ? out : nil
        }
        let crf = level == .strong ? "26" : "23"
        let lossy = work.appendingPathComponent("lossy.mp4")
        // H.264 in 4:2:0 needs even sides.
        let scale = halve ? "scale=trunc(iw/4)*2:trunc(ih/4)*2" : "scale=trunc(iw/2)*2:trunc(ih/2)*2"
        let code = ffmpeg([
            "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-i", url.path,
            "-map", "0:v:0", "-map", "0:a?", "-map_metadata", "0"] + noPlace + [
            "-c:v", "libx264", "-preset", "medium", "-crf", crf, "-pix_fmt", "yuv420p", "-vf", scale,
            "-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart", "-tag:v", "avc1",
            lossy.path,
        ], length: length)
        guard code == 0 else { return nil }
        // Already lean, like a recording another app compressed: the streams
        // as they are, moved into MP4, rather than a bigger file.
        if !halve, let new = fileSize(lossy), let old = fileSize(url), new >= old,
           let remuxed = video(url, level: .light, halve: false, work: work, quiet: true), (fileSize(remuxed) ?? .max) < new {
            return remuxed
        }
        try? FileManager.default.moveItem(at: lossy, to: out)
        return out
    }

    /// No progress for this long and a recording is given up on. A long one
    /// takes as long as it needs (it used to stop at 30 minutes).
    static let videoStall: TimeInterval = 120

    /// ffmpeg telling how far it got: how many seconds of the recording are
    /// done, as a share of its length when that is known.
    private static func ffmpeg(_ args: [String], length: Double?) -> Int32 {
        let job = OptimiseJob.current
        var furthest = -1.0
        let reading = ["-progress", "pipe:1", "-nostats"]
        // -progress goes before the output file, which is last.
        let full = Array(args.dropLast()) + reading + [args.last!]
        let code = run("ffmpeg", full, stall: videoStall) { line in
            guard line.hasPrefix("out_time_us="), let us = Double(line.dropFirst("out_time_us=".count)) else {
                return line == "progress=end"
            }
            guard us > furthest else { return false }
            furthest = us
            // Short of the end until it ends well: a stopped ffmpeg also
            // writes its last word.
            if let length { job?.report(min(0.99, us / 1_000_000 / length)) }
            return true
        }
        if code == 0, length != nil { job?.report(1) }
        return code
    }

    /// gifsicle: lossless unless strong, which allows a little noise in
    /// the colours for a smaller file.
    private static func gif(_ url: URL, level: OptimiseLevel, halve: Bool, work: URL) -> URL? {
        let out = work.appendingPathComponent("out.gif")
        var args = ["-O3", "--no-warnings"]
        if level == .strong { args.append("--lossy=20") }
        if halve { args += ["--scale", "0.5"] }
        return run("gifsicle", args + [url.path, "-o", out.path]) == 0 ? out : nil
    }

    /// qpdf, lossless: streams compressed again and packed into object
    /// streams. Text, pictures and links stay as they are.
    private static func pdf(_ url: URL, work: URL) -> URL? {
        let out = work.appendingPathComponent("out.pdf")
        let code = run("qpdf", ["--object-streams=generate", "--compress-streams=y", "--recompress-flate",
                                "--compression-level=9", "--warning-exit-0", url.path, out.path], timeout: 600)
        return code == 0 ? out : nil
    }

    /// SSIMULACRA2 of a compressed picture against its original. Large
    /// pictures are compared at half size.
    static func ssimulacra2(reference: URL, distorted: URL, work: URL) -> Double? {
        var reference = reference, distorted = distorted
        let pixels = imageSize(reference).map { $0.width * $0.height } ?? 0
        let half = pixels > fullScoreLimit
        // It reads PNG and JPEG; anything else is decoded by macOS first.
        if half || !["png", "jpg", "jpeg"].contains(distorted.pathExtension.lowercased()) {
            guard let png = decode(distorted, scale: half ? 0.5 : 1, work: work) else { return nil }
            distorted = png
        }
        if half {
            guard let png = decode(reference, scale: 0.5, work: work) else { return nil }
            reference = png
        }
        let pipe = Pipe()
        let process = Process()
        process.executableURL = binFolder.appendingPathComponent("ssimulacra2")
        process.arguments = [reference.path, distorted.path]
        process.standardOutput = pipe
        process.standardError = FileHandle.nullDevice
        let done = DispatchSemaphore(value: 0)
        process.terminationHandler = { _ in done.signal() }
        // Stop ends it too, like the engines.
        let job = OptimiseJob.current
        guard job?.attach(process) ?? true else { return nil }
        defer { job?.detach() }
        do { try process.run() } catch { return nil }
        var data = Data()
        let read = DispatchSemaphore(value: 0)
        DispatchQueue.global().async {
            data = pipe.fileHandleForReading.readDataToEndOfFile()
            read.signal()
        }
        var waited: TimeInterval = 0
        while done.wait(timeout: .now() + tick) == .timedOut {
            waited += tick
            if job?.isCancelled == true || waited > 120 {
                process.terminate()
                done.wait()
                read.wait()
                return nil
            }
        }
        read.wait()
        guard job?.isCancelled != true, process.terminationStatus == 0 else { return nil }
        return Double(String(decoding: data, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines))
    }

    private static func imageSize(_ url: URL) -> (width: Int, height: Int)? {
        guard let s = CGImageSourceCreateWithURL(url as CFURL, nil),
              let p = CGImageSourceCopyPropertiesAtIndex(s, 0, nil) as? [CFString: Any],
              let w = p[kCGImagePropertyPixelWidth] as? Int, let h = p[kCGImagePropertyPixelHeight] as? Int
        else { return nil }
        return (w, h)
    }

    // MARK: Helpers

    /// Runs an engine from bin, waiting at most `timeout` seconds. With
    /// `stall`, the limit is instead that long without `onLine` saying the
    /// work moved on: a long recording takes as long as it needs. Stopped
    /// at once when the job it runs for is cancelled (-3).
    @discardableResult
    static func run(_ tool: String, _ args: [String], timeout: TimeInterval = 120,
                    stall: TimeInterval? = nil, onLine: ((String) -> Bool)? = nil) -> Int32 {
        let job = OptimiseJob.current
        if job?.isCancelled == true { return -3 }
        let process = Process()
        process.executableURL = binFolder.appendingPathComponent(tool)
        process.arguments = args
        process.standardError = FileHandle.nullDevice
        let moved = LastMove()
        var pipe: Pipe?
        if let onLine {
            let out = Pipe()
            pipe = out
            process.standardOutput = out
            var rest = Data()
            out.fileHandleForReading.readabilityHandler = { handle in
                let data = handle.availableData
                guard !data.isEmpty else { handle.readabilityHandler = nil; return }
                rest.append(data)
                while let nl = rest.firstIndex(of: 0x0A) {
                    let line = String(decoding: rest[rest.startIndex..<nl], as: UTF8.self)
                    rest.removeSubrange(rest.startIndex...nl)
                    if onLine(line) { moved.touch() }
                }
            }
        } else {
            process.standardOutput = FileHandle.nullDevice
        }
        let done = DispatchSemaphore(value: 0)
        process.terminationHandler = { _ in done.signal() }
        guard job?.attach(process) ?? true else { return -3 }
        defer {
            job?.detach()
            pipe?.fileHandleForReading.readabilityHandler = nil
        }
        do { try process.run() } catch {
            olog.error("\(tool, privacy: .public) could not start: \(error.localizedDescription, privacy: .public)")
            return -1
        }
        // Counted in waits, not by the clock: time the Mac spent asleep
        // does not count.
        var waited: TimeInterval = 0, still: TimeInterval = 0
        while done.wait(timeout: .now() + tick) == .timedOut {
            if job?.isCancelled == true {
                process.terminate()
                done.wait()
                return -3
            }
            waited += tick
            still = moved.take() ? 0 : still + tick
            let late = stall.map { still > $0 } ?? (waited > timeout)
            if late {
                process.terminate()
                done.wait()
                olog.error("\(tool, privacy: .public) \(stall == nil ? "took longer than \(Int(timeout)) s" : "made no progress for \(Int(stall!)) s", privacy: .public) and was stopped")
                return -2
            }
        }
        if job?.isCancelled == true { return -3 }
        let status = process.terminationStatus
        if status != 0 { olog.error("\(tool, privacy: .public) ended with \(status)") }
        return status
    }

    /// What an engine wrote to its error output, for reading facts like a
    /// recording's length.
    static func errorText(_ tool: String, _ args: [String], timeout: TimeInterval = 30) -> String? {
        let process = Process()
        process.executableURL = binFolder.appendingPathComponent(tool)
        process.arguments = args
        process.standardOutput = FileHandle.nullDevice
        let err = Pipe()
        process.standardError = err
        do { try process.run() } catch { return nil }
        var data = Data()
        let read = DispatchSemaphore(value: 0)
        DispatchQueue.global().async {
            data = err.fileHandleForReading.readDataToEndOfFile()
            read.signal()
        }
        if read.wait(timeout: .now() + timeout) == .timedOut { process.terminate(); read.wait() }
        process.waitUntilExit()
        return String(decoding: data, as: UTF8.self)
    }

    /// A recording's length in seconds, from ffmpeg's own reading of it.
    static func duration(_ url: URL) -> Double? {
        guard let text = errorText("ffmpeg", ["-nostdin", "-hide_banner", "-i", url.path]),
              let range = text.range(of: #"Duration: (\d+):(\d+):(\d+(?:\.\d+)?)"#, options: .regularExpression)
        else { return nil }
        let parts = text[range].dropFirst("Duration: ".count).split(separator: ":").compactMap { Double($0) }
        guard parts.count == 3 else { return nil }
        let seconds = parts[0] * 3600 + parts[1] * 60 + parts[2]
        return seconds > 0 ? seconds : nil
    }

    /// One wait while an engine runs.
    private static let tick: TimeInterval = 0.25

    /// Whether the work moved on since last asked, told from the engine's
    /// output thread.
    private final class LastMove: @unchecked Sendable {
        private let lock = NSLock()
        private var moved = false
        func touch() { lock.lock(); moved = true; lock.unlock() }
        func take() -> Bool { lock.lock(); defer { moved = false; lock.unlock() }; return moved }
    }

    /// Why a compression failed, for Console: the engine and how it ended.
    static let olog = Logger(subsystem: "io.github.sirbrocoli.clipeg", category: "optimise")

    /// A work folder on the same disk as the file, so replacing it is one
    /// step even on an external drive.
    private static func workFolder(near url: URL) -> URL? {
        let fm = FileManager.default
        if let folder = try? fm.url(for: .itemReplacementDirectory, in: .userDomainMask,
                                    appropriateFor: url.deletingLastPathComponent(), create: true) {
            return folder
        }
        let folder = fm.temporaryDirectory.appendingPathComponent("clipeg-\(UUID().uuidString)", isDirectory: true)
        return (try? fm.createDirectory(at: folder, withIntermediateDirectories: true)) != nil ? folder : nil
    }

    /// The original's owner-only permissions, dates, Finder tags and
    /// screenshot mark come along: a screenshot keeps its place among the
    /// others and an unchanged date.
    private static func copyAttributes(from source: URL?, to dest: URL, _ attributes: [FileAttributeKey: Any]) {
        var keep: [FileAttributeKey: Any] = [:]
        for key in [FileAttributeKey.posixPermissions, .creationDate, .modificationDate] { keep[key] = attributes[key] }
        try? FileManager.default.setAttributes(keep, ofItemAtPath: dest.path)
        guard let source else { return }
        for name in ["com.apple.metadata:_kMDItemUserTags", "com.apple.metadata:kMDItemIsScreenCapture",
                     "com.apple.metadata:kMDItemScreenCaptureType", "com.apple.FinderInfo"] {
            let size = getxattr(source.path, name, nil, 0, 0, 0)
            guard size > 0 else { continue }
            var bytes = [UInt8](repeating: 0, count: size)
            guard getxattr(source.path, name, &bytes, size, 0, 0) == size else { continue }
            setxattr(dest.path, name, bytes, size, 0, 0)
        }
    }

    private static func stamp(_ url: URL) -> (size: Int?, date: Date?) {
        let a = try? FileManager.default.attributesOfItem(atPath: url.path)
        return (a?[.size] as? Int, a?[.modificationDate] as? Date)
    }

    /// False when the place and device could not be taken out: the result
    /// must not be used then.
    @discardableResult
    private static func copyMetadata(from src: URL, to out: URL, uprighted: Bool) -> Bool {
        guard let original = CGImageSourceCreateWithURL(src as CFURL, nil) else { return failed("read the original") }
        // Nothing written about the picture: nothing to keep or take out.
        guard let meta = CGImageSourceCopyMetadataAtIndex(original, 0, nil) else { return true }
        guard let mutable = CGImageMetadataCreateMutableCopy(meta),
              let made = CGImageSourceCreateWithURL(out as CFURL, nil),
              let type = CGImageSourceGetType(made)
        else { return failed("read the result") }
        func failed(_ what: String) -> Bool {
            olog.error("Metadata: could not \(what, privacy: .public); the original is kept")
            return false
        }
        var drop: [String] = []
        CGImageMetadataEnumerateTagsUsingBlock(mutable, nil, [kCGImageMetadataEnumerateRecursively: false] as CFDictionary) { path, tag in
            let name = CGImageMetadataTagCopyName(tag) as String? ?? ""
            let prefix = CGImageMetadataTagCopyPrefix(tag) as String? ?? ""
            let device = prefix == "tiff" && ["Make", "Model", "Software", "HostComputer"].contains(name)
            let lens = prefix == "exifEX" && name.hasPrefix("Lens") || prefix == "exifEX" && name == "BodySerialNumber"
            // A converted picture is stored upright now.
            let turned = uprighted && prefix == "tiff" && name == "Orientation"
                // Sizes the picture had before: the file says its own.
                || prefix == "exif" && (name == "PixelXDimension" || name == "PixelYDimension")
            if prefix == "exif" && name.hasPrefix("GPS") || device || lens || turned || prefix == "aux" { drop.append(path as String) }
            return true
        }
        for path in drop { CGImageMetadataRemoveTagWithPath(mutable, nil, path as CFString) }
        let fixed = out.deletingLastPathComponent().appendingPathComponent("meta-" + out.lastPathComponent)
        guard let dest = CGImageDestinationCreateWithURL(fixed as CFURL, type, 1, nil) else { return failed("write") }
        let options: [CFString: Any] = [kCGImageDestinationMetadata: mutable, kCGImageDestinationMergeMetadata: false]
        guard CGImageDestinationCopyImageSource(dest, made, options as CFDictionary, nil) else { return failed("write") }
        guard (try? FileManager.default.replaceItemAt(out, withItemAt: fixed)) != nil else { return failed("replace") }
        return true
    }

    private static func uprighted(_ image: CGImage, _ orientation: UInt32) -> CGImage? {
        guard orientation != 1 else { return image }
        let w = image.width, h = image.height
        let swaps = orientation >= 5
        let (cw, ch) = swaps ? (h, w) : (w, h)
        let own = image.colorSpace.flatMap { $0.model == .rgb ? $0 : nil }
        guard let space = own ?? CGColorSpace(name: CGColorSpace.sRGB),
              let ctx = CGContext(data: nil, width: cw, height: ch, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { return nil }
        var t = CGAffineTransform.identity
        let W = CGFloat(cw), H = CGFloat(ch)
        switch orientation {
        case 2: t = CGAffineTransform(a: -1, b: 0, c: 0, d: 1, tx: W, ty: 0)
        case 3: t = CGAffineTransform(a: -1, b: 0, c: 0, d: -1, tx: W, ty: H)
        case 4: t = CGAffineTransform(a: 1, b: 0, c: 0, d: -1, tx: 0, ty: H)
        case 5: t = CGAffineTransform(a: 0, b: -1, c: -1, d: 0, tx: W, ty: H)
        case 6: t = CGAffineTransform(a: 0, b: -1, c: 1, d: 0, tx: 0, ty: H)
        case 7: t = CGAffineTransform(a: 0, b: 1, c: 1, d: 0, tx: 0, ty: 0)
        case 8: t = CGAffineTransform(a: 0, b: 1, c: -1, d: 0, tx: W, ty: 0)
        default: break
        }
        ctx.concatenate(t)
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        return ctx.makeImage()
    }

    private static func putAside(_ url: URL) throws -> URL {
        let fm = FileManager.default
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.dateFormat = "yyyy-MM-dd"
        let folder = backupRoot
            .appendingPathComponent(f.string(from: Date()), isDirectory: true)
            .appendingPathComponent(UUID().uuidString, isDirectory: true)
        try fm.createDirectory(at: folder, withIntermediateDirectories: true,
                               attributes: [.posixPermissions: 0o700])
        let backup = folder.appendingPathComponent(url.lastPathComponent)
        try fm.copyItem(at: url, to: backup)
        // Not compressed again later, and removable after a week.
        removexattr(backup.path, markName, 0)
        removexattr(backup.path, oldMarkName, 0)
        return backup
    }

    static func isMarked(_ url: URL) -> Bool {
        getxattr(url.path, markName, nil, 0, 0, 0) >= 0 || getxattr(url.path, oldMarkName, nil, 0, 0, 0) >= 0
    }

    static func mark(_ url: URL) {
        let one: [UInt8] = [0x31]
        setxattr(url.path, markName, one, one.count, 0, 0)
    }

    static func fileSize(_ url: URL) -> Int? {
        (try? FileManager.default.attributesOfItem(atPath: url.path))?[.size] as? Int
    }

    private static func uniqueURL(_ url: URL) -> URL {
        var candidate = url
        var n = 2
        let base = url.deletingPathExtension().lastPathComponent
        while FileManager.default.fileExists(atPath: candidate.path) {
            candidate = url.deletingLastPathComponent().appendingPathComponent("\(base) \(n)").appendingPathExtension(url.pathExtension)
            n += 1
        }
        return candidate
    }

    private static func ms(since start: Date) -> Int { Int(Date().timeIntervalSince(start) * 1000) }
}

/// Reading and rewriting PNG chunks: enough to find an animation and to
/// move a colour profile across pngquant.
enum PNGChunks {
    static let colorChunks: Set<String> = ["iCCP", "sRGB", "gAMA", "cHRM"]

    private static func chunks(_ data: Data) -> [(type: String, range: Range<Int>)]? {
        let signature: [UInt8] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]
        guard data.count > 8, Array(data.prefix(8)) == signature else { return nil }
        var list: [(String, Range<Int>)] = []
        var i = data.startIndex + 8
        while i + 12 <= data.endIndex {
            let length = data[i..<i + 4].reduce(0) { $0 << 8 | Int($1) }
            let type = String(decoding: data[i + 4..<i + 8], as: UTF8.self)
            let end = i + 12 + length
            guard end <= data.endIndex else { return nil }
            list.append((type, i..<end))
            if type == "IEND" { break }
            i = end
        }
        return list
    }

    /// An animated PNG announces itself before its first frame.
    static func isAnimated(_ url: URL) -> Bool {
        guard let data = try? Data(contentsOf: url, options: .alwaysMapped), let list = chunks(data) else { return false }
        return list.contains { $0.type == "acTL" }
    }

    /// The iCCP chunk whole, if the picture has a profile other than sRGB.
    static func colorProfile(_ url: URL) -> Data? {
        guard let data = try? Data(contentsOf: url), let list = chunks(data),
              let icc = list.first(where: { $0.type == "iCCP" }) else { return nil }
        let name = data[icc.range.lowerBound + 8..<min(icc.range.upperBound, icc.range.lowerBound + 8 + 79)]
        // An sRGB profile changes nothing pngquant does not already assume.
        if String(decoding: name.prefix { $0 != 0 }, as: UTF8.self).lowercased().contains("srgb") { return nil }
        return data[icc.range]
    }

    /// The same PNG without some chunks, with a chunk added after IHDR.
    static func write(_ url: URL, to out: URL, dropping: Set<String>, adding: Data? = nil) -> Bool {
        guard let data = try? Data(contentsOf: url), let list = chunks(data) else { return false }
        var result = Data(data.prefix(8))
        for chunk in list where !dropping.contains(chunk.type) {
            result.append(data[chunk.range])
            if chunk.type == "IHDR", let adding { result.append(adding) }
        }
        return (try? result.write(to: out, options: .atomic)) != nil
    }
}

extension Optimiser {
    /// Files and everything in folders, only kinds CliPeg can compress.
    /// Hidden files and packages are left out, even one given on its own:
    /// an app, a Photos library or a document bundle is one thing, and
    /// changing its insides breaks it. Shortcuts count as what they point
    /// to, and nothing counts twice.
    static func expand(_ urls: [URL]) -> [URL] {
        let fm = FileManager.default
        var seen = Set<String>()
        var files: [URL] = []
        func take(_ url: URL) {
            guard Optimiser.kind(of: url) != nil, seen.insert(url.standardizedFileURL.path).inserted else { return }
            files.append(url)
        }
        for given in urls {
            let url = given.resolvingSymlinksInPath()
            let values = try? url.resourceValues(forKeys: [.isDirectoryKey, .isPackageKey, .isHiddenKey])
            guard fm.fileExists(atPath: url.path), values?.isPackage != true else { continue }
            if values?.isDirectory != true {
                take(url)
                continue
            }
            let walk = fm.enumerator(at: url, includingPropertiesForKeys: [.isRegularFileKey, .isSymbolicLinkKey],
                                     options: [.skipsHiddenFiles, .skipsPackageDescendants])
            while let file = walk?.nextObject() as? URL {
                let v = try? file.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey])
                if v?.isRegularFile == true, v?.isSymbolicLink != true { take(file) }
            }
        }
        return files
    }
}

/// One file being compressed, so it can be stopped half way and say how
/// far it got. Set for the thread doing the work with `run(_:)`; the
/// engines read it from there.
final class OptimiseJob: @unchecked Sendable {
    private let lock = NSLock()
    private var cancelled = false
    private var process: Process?
    private var lastReport = Date.distantPast
    /// 0…1, at most twice a second, from the engine's thread.
    let onProgress: ((Double) -> Void)?

    init(onProgress: ((Double) -> Void)? = nil) { self.onProgress = onProgress }

    private static let key = "io.github.sirbrocoli.clipeg.job"
    static var current: OptimiseJob? { Thread.current.threadDictionary[key] as? OptimiseJob }

    /// The work, with this job as the thread's current one.
    func run<T>(_ body: () -> T) -> T {
        Thread.current.threadDictionary[Self.key] = self
        defer { Thread.current.threadDictionary[Self.key] = nil }
        return body()
    }

    var isCancelled: Bool { lock.lock(); defer { lock.unlock() }; return cancelled }

    /// The engine running now ends, and no other starts.
    func cancel() {
        lock.lock()
        cancelled = true
        let running = process
        lock.unlock()
        if running?.isRunning == true { running?.terminate() }
    }

    /// false when cancelled already.
    func attach(_ p: Process) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard !cancelled else { return false }
        process = p
        return true
    }

    func detach() { lock.lock(); process = nil; lock.unlock() }

    func report(_ fraction: Double) {
        lock.lock()
        let now = Date()
        let due = fraction >= 1 || now.timeIntervalSince(lastReport) >= 0.5
        if due { lastReport = now }
        lock.unlock()
        if due { onProgress?(fraction) }
    }
}
