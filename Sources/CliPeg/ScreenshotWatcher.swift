import Foundation

/// Watches the folder macOS saves screenshots to and reports new ones.
/// CliPeg never takes screenshots itself: you keep your usual shortcut
/// (or CleanShot, or anything else) and the line just picks them up.
final class ScreenshotWatcher {
    let folder: URL
    /// On the Desktop we only accept real screenshots, tagged by macOS with an
    /// extended attribute. In a dedicated folder, any image counts.
    private let onlyTaggedScreenshots: Bool
    /// Screen recordings carry no tag, so they are only picked up in
    /// the selected capture folder, including a custom destination.
    private let acceptsRecordings: Bool
    /// The names in the folder at the last listing.
    private var known: Set<String>?
    /// Told, with the folder, when it cannot be opened or read (true), and
    /// when it can again (false). Screenshots do not hang meanwhile.
    var onTrouble: ((URL, Bool) -> Void)?
    private(set) var unreadable = false {
        didSet { if unreadable != oldValue { onTrouble?(folder, unreadable) } }
    }
    private var source: DispatchSourceFileSystemObject?
    private var pending: DispatchWorkItem?
    /// A `start()` that is still waiting on the folder, off the main thread.
    private var starting = false
    /// A folder listing that is still on its way, off the main thread.
    private var listing = false
    /// A capture landed while that listing was in flight.
    private var missed = false
    /// When the last listing ended and how long it took. A folder that
    /// changes all the time, like one iCloud or a browser keeps writing to,
    /// is listed at most a tenth of the time.
    private var listedAt = Date.distantPast
    private var listingCost: TimeInterval = 0
    /// `stop()` arrived while one of the two was still pending.
    private var stopped = false
    private let onNew: (URL) -> Void
    private let onChange: () -> Void
    /// New images still being written, with their size when last checked.
    /// A watched folder like Downloads gets files that appear under their
    /// final name and fill in over seconds; hung at once, they stayed cut off.
    private var unfinished: [URL: Int] = [:]
    private var checkingUnfinished = false
    /// When each of those was first seen. One that is still not whole after
    /// ten minutes, a stalled download or a broken file, is let go.
    private var firstSeen: [URL: Date] = [:]

    private static let imageExtensions: Set<String> = ["png", "jpg", "jpeg", "heic", "tif", "tiff", "gif", "webp"]

    static let desktop = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Desktop")

    /// Watches the folder macOS saves screenshots to, or a given folder.
    /// `anyImage` takes every new image even on the Desktop, for a folder
    /// the user chose to watch.
    init(folder: URL? = nil, anyImage: Bool = false, onNew: @escaping (URL) -> Void, onChange: @escaping () -> Void) {
        self.onNew = onNew
        self.onChange = onChange
        self.folder = folder ?? Self.screenshotFolder()
        onlyTaggedScreenshots = !anyImage
            && self.folder.standardizedFileURL.path == Self.desktop.standardizedFileURL.path
        acceptsRecordings = self.folder.standardizedFileURL.path == Inbox.folder.standardizedFileURL.path
    }

    static func screenshotFolder() -> URL {
        let fm = FileManager.default
        // Read fresh through cfprefsd: inbox mode changes this value at runtime.
        CFPreferencesAppSynchronize("com.apple.screencapture" as CFString)
        // macOS 27 keeps it in "location-screenshot"; earlier versions in "location".
        let domain = "com.apple.screencapture" as CFString
        let raw = (CFPreferencesCopyAppValue("location-screenshot" as CFString, domain) as? String)
            ?? (CFPreferencesCopyAppValue("location" as CFString, domain) as? String)
        if let raw, !raw.isEmpty {
            let url = URL(fileURLWithPath: (raw as NSString).expandingTildeInPath, isDirectory: true)
            var isDir: ObjCBool = false
            if fm.fileExists(atPath: url.path, isDirectory: &isDir), isDir.boolValue { return url }
        }
        return fm.homeDirectoryForCurrentUser.appendingPathComponent("Desktop", isDirectory: true)
    }

    /// Anything created after the app launched counts as new, even if it
    /// landed before the watcher was ready (macOS may be asking for Desktop
    /// access at that moment).
    private let launchDate = Date()

    /// The folder is opened off the main thread, because `open()` blocks while
    /// macOS asks whether CliPeg may look inside it. On the Desktop that is
    /// the consent prompt, and it waits for an answer. Asking from
    /// `applicationDidFinishLaunching` meant the app had not finished launching
    /// while that was pending: no status item appeared, and the signal sources
    /// that put the screenshot settings back never ran.
    func start() {
        stopped = false
        guard source == nil, !starting else { return }
        starting = true
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            guard let self else { return }
            let fd = open(self.folder.path, O_EVTONLY)
            DispatchQueue.main.async { self.watch(fd) }
        }
    }

    /// Starts watching, then reads the folder. The watcher is live before the
    /// listing begins, so a capture that lands in between is not lost.
    private func watch(_ fd: Int32) {
        starting = false
        guard !stopped else {
            if fd >= 0 { close(fd) }
            return
        }
        guard fd >= 0 else {
            NSLog("CliPeg: cannot watch \(folder.path)")
            unreadable = true
            retryLater(after: 30)
            return
        }
        let src = DispatchSource.makeFileSystemObjectSource(
            fileDescriptor: fd, eventMask: [.write, .rename, .delete, .revoke], queue: .main)
        src.setEventHandler { [weak self, weak src] in
            guard let self, let src else { return }
            // The folder itself went: deleted, moved, or its disk ejected. The
            // open handle would follow it, or nothing, so it is let go and the
            // path opened again until a folder is back there.
            if !src.data.isDisjoint(with: [.delete, .rename, .revoke]) { self.lose() } else { self.scheduleScan() }
        }
        src.setCancelHandler { close(fd) }
        src.resume()
        source = src
        refresh()
    }

    /// Tried again in a while: the folder may come back, its disk be plugged
    /// in again, or access be allowed.
    private func retryLater(after seconds: Double) {
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds) { [weak self] in
            guard let self, !self.stopped, self.source == nil else { return }
            self.start()
        }
    }

    /// Set after a loss until the folder reads again: a folder another app
    /// deletes and makes again at once is back within the quick retry, and
    /// nothing is said about it.
    private var retriedQuickly = false

    /// The folder can no longer be read through what is open. What was known
    /// stays known, so what is still there does not hang again on return;
    /// what arrived meanwhile does, as the reopened listing finds it.
    private func lose() {
        guard source != nil, !stopped else { return }
        pending?.cancel()
        pending = nil
        source?.cancel()
        source = nil
        missed = false
        if retriedQuickly {
            unreadable = true
            retryLater(after: 30)
        } else {
            retriedQuickly = true
            retryLater(after: 2)
        }
    }

    /// Safe to call while `start()` or a listing is still pending: the file
    /// descriptor is closed as soon as it arrives, and a listing that lands
    /// afterwards is dropped.
    func stop() {
        stopped = true
        missed = false
        unfinished = [:]
        firstSeen = [:]
        pending?.cancel()
        pending = nil
        source?.cancel()
        source = nil
    }

    private func scheduleScan() {
        pending?.cancel()
        let work = DispatchWorkItem { [weak self] in self?.refreshWhenDue() }
        pending = work
        // macOS writes a hidden temp file and renames it; give it a moment.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.2, execute: work)
    }

    /// After a slow listing, the next one waits nine times as long. Checked
    /// when it is due rather than when the change came in, which may have been
    /// while the previous listing was still running.
    private func refreshWhenDue() {
        // Never more than two seconds, however slow the folder.
        let wait = min(listedAt.addingTimeInterval(listingCost * 9).timeIntervalSinceNow, 2)
        guard wait > 0 else { return refresh() }
        let work = DispatchWorkItem { [weak self] in self?.refreshWhenDue() }
        pending = work
        DispatchQueue.main.asyncAfter(deadline: .now() + wait, execute: work)
    }

    /// Reads the folder off the main thread, because it can be the Desktop
    /// or a folder with thousands of files. Every change, even a hidden temp
    /// file coming and going, lists it again, so a listing is only the names;
    /// what each file is, and when it was made, is asked of the new ones alone.
    private func refresh() {
        guard !listing else {
            missed = true
            return
        }
        listing = true
        let previous = known
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            guard let self else { return }
            let began = Date()
            guard let names = self.listNames() else {
                // Not read is not empty: what was known stays known, so
                // nothing already there hangs as new once it can be read.
                DispatchQueue.main.async {
                    self.listing = false
                    self.lose()
                }
                return
            }
            // The first listing adopts everything that was already there when
            // the app launched. Later ones compare against the previous one.
            let base = previous ?? Set(names.filter { self.creationDate(self.url($0)) < self.launchDate })
            let fresh = names.subtracting(base).map(self.url).filter(self.isCandidate)
                .map { ($0, self.creationDate($0)) }.sorted { $0.1 < $1.1 }.map(\.0)
            // Only the listing itself counts, not the wait for the main thread.
            // The first one reads every file's date once and is left out.
            let cost = previous == nil ? 0 : Date().timeIntervalSince(began) * 2
            DispatchQueue.main.async {
                self.adopt(names, fresh, first: previous == nil)
                self.listedAt = Date()
                // Twice the listing: letting go of the previous one costs
                // about as much as making the new one.
                self.listingCost = cost
                // A change that came in meanwhile waits its turn like any other.
                if self.missed, !self.stopped {
                    self.missed = false
                    self.scheduleScan()
                }
            }
        }
    }

    /// Takes a finished listing and reports what is new.
    private func adopt(_ names: Set<String>, _ fresh: [URL], first: Bool) {
        listing = false
        // Lost while it was being read: the reopened watch lists it again.
        guard !stopped, source != nil else { return }
        unreadable = false
        retriedQuickly = false
        if !fresh.isEmpty { report(fresh) }
        known = names
        if !first { onChange() }
    }

    /// Hangs what is complete and waits for the rest. Screenshots macOS takes
    /// arrive whole, so they hang with no delay; an image still being written
    /// is looked at again every half second until it is whole.
    private func report(_ urls: [URL], sizes: [URL: Int] = [:]) {
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            guard let self else { return }
            let checked = urls.map { url -> (URL, Int?, Bool) in
                let size = Self.fileSize(url)
                return (url, size, size.map { Self.isWhole(url, size: $0, before: sizes[url]) } ?? false)
            }
            DispatchQueue.main.async {
                guard !self.stopped else { return }
                for (url, size, marked) in checked {
                    let since = self.firstSeen[url] ?? Date()
                    if marked {
                        self.unfinished[url] = nil
                        self.firstSeen[url] = nil
                        self.onNew(url)
                    } else if let size, Date().timeIntervalSince(since) < 600 {
                        self.unfinished[url] = size
                        self.firstSeen[url] = since
                    } else {
                        // Gone before it was finished, a download that was
                        // cancelled, or never finished at all.
                        if size != nil { log.notice("\(url.lastPathComponent, privacy: .public) never finished; not hung") }
                        self.unfinished[url] = nil
                        self.firstSeen[url] = nil
                    }
                }
                self.checkUnfinishedLater()
            }
        }
    }

    private func checkUnfinishedLater() {
        guard !unfinished.isEmpty, !checkingUnfinished else { return }
        checkingUnfinished = true
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { [weak self] in
            guard let self else { return }
            self.checkingUnfinished = false
            guard !self.stopped, !self.unfinished.isEmpty else { return }
            let waiting = self.unfinished
            self.report(Array(waiting.keys), sizes: waiting)
        }
    }

    /// Asked of the file system each time: a URL keeps the resource values it
    /// read once, and a file still being written would seem to stop growing.
    private static func fileSize(_ url: URL) -> Int? {
        (try? FileManager.default.attributesOfItem(atPath: url.path))?[.size] as? Int
    }

    /// Whether an image has been written to the end. Most formats say where
    /// they end, so a cut-off file is told apart at once; ImageIO alone does
    /// not, and draws the missing part as empty. For the rest, a size that
    /// held still for half a second has to do. Recordings arrive whole: macOS
    /// moves them into the folder once they are saved.
    static func isWhole(_ url: URL, size: Int, before: Int?) -> Bool {
        if isRecording(url) { return true }
        guard size > 0, let handle = try? FileHandle(forReadingFrom: url) else { return false }
        defer { try? handle.close() }
        let head = (try? handle.read(upToCount: 16)) ?? Data()
        let tailLength = min(size, 32)
        try? handle.seek(toOffset: UInt64(size - tailLength))
        let tail = [UInt8]((try? handle.read(upToCount: tailLength)) ?? Data())
        switch url.pathExtension.lowercased() {
        case "png":
            // The IEND chunk and its checksum close every PNG.
            // Some apps write more after it; then the chunks are followed to it.
            return tail.count >= 12 && Array(tail.suffix(12)) == [0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82]
                || endsInside(url)
        case "jpg", "jpeg":
            // The end of image marker, allowing a few bytes of padding after it,
            // or found inside when an app wrote more after it.
            return zip(tail, tail.dropFirst()).contains { $0 == 0xFF && $1 == 0xD9 }
                || endsInside(url)
        case "gif":
            return tail.last == 0x3B
        case "webp":
            // RIFF says how long the file is.
            let h = [UInt8](head)
            guard h.count >= 8, h[0..<4] == [0x52, 0x49, 0x46, 0x46] else { return false }
            let declared = Int(h[4]) | Int(h[5]) << 8 | Int(h[6]) << 16 | Int(h[7]) << 24
            return size >= declared + 8
        case "heic", "heif":
            return isoBoxesEnd(handle, size: size)
        default:
            return before == size
        }
    }

    /// Whether a PNG or JPEG already holds its real end, with more written
    /// after it. A file cut off part way does not: PNG chunks are followed to
    /// IEND, and a JPEG's segments, an EXIF thumbnail and its end mark among
    /// them, are stepped over to the image data, which only the real end mark
    /// closes. An empty file or one still being written waits.
    static func endsInside(_ url: URL) -> Bool {
        // Read into memory, not mapped: a file cut short while it is being read
        // would crash a mapped read.
        guard let data = try? Data(contentsOf: url, options: .uncached), data.count > 8 else { return false }
        return data.withUnsafeBytes { raw -> Bool in
            let b = raw.bindMemory(to: UInt8.self)
            let n = b.count
            if b[0] == 0x89, b[1] == 0x50, b[2] == 0x4E, b[3] == 0x47 {
                var i = 8
                while i + 12 <= n {
                    let length = Int(b[i]) << 24 | Int(b[i + 1]) << 16 | Int(b[i + 2]) << 8 | Int(b[i + 3])
                    if b[i + 4] == 0x49, b[i + 5] == 0x45, b[i + 6] == 0x4E, b[i + 7] == 0x44 { return true }
                    i += 12 + length
                }
                return false
            }
            guard b[0] == 0xFF, b[1] == 0xD8 else { return false }
            var i = 2
            while i + 4 <= n, b[i] == 0xFF {
                let marker = b[i + 1]
                if marker == 0xFF { i += 1; continue }   // fill byte
                i += 2 + (Int(b[i + 2]) << 8 | Int(b[i + 3]))
                if marker == 0xDA {
                    while i + 1 < n {
                        if b[i] == 0xFF, b[i + 1] == 0xD9 { return true }
                        i += 1
                    }
                    return false
                }
            }
            return false
        }
    }

    /// HEIC is a chain of boxes, each starting with its length: whole when the
    /// last one ends where the file does.
    private static func isoBoxesEnd(_ handle: FileHandle, size: Int) -> Bool {
        var offset = 0
        while offset < size {
            try? handle.seek(toOffset: UInt64(offset))
            let header = [UInt8]((try? handle.read(upToCount: 16)) ?? Data())
            guard header.count >= 8 else { return false }
            var length = header[0..<4].reduce(0) { $0 << 8 | Int($1) }
            if length == 1 {
                guard header.count >= 16 else { return false }
                length = header[8..<16].reduce(0) { $0 << 8 | Int($1) }
            } else if length == 0 {
                return true
            }
            guard length >= 8 else { return false }
            offset += length
        }
        return offset == size
    }

    /// Names only, which the file system hands over without opening a file.
    /// Nil when the folder cannot be read, which is not the same as empty.
    private func listNames() -> Set<String>? {
        guard let names = try? FileManager.default.contentsOfDirectory(atPath: folder.path) else { return nil }
        return Set(names.lazy.filter { !$0.hasPrefix(".") })
    }

    private func url(_ name: String) -> URL { folder.appendingPathComponent(name) }

    private func creationDate(_ url: URL) -> Date {
        (try? url.resourceValues(forKeys: [.creationDateKey]).creationDate) ?? .distantPast
    }

    private func isCandidate(_ url: URL) -> Bool {
        if isRecording(url) { return acceptsRecordings }
        guard Self.imageExtensions.contains(url.pathExtension.lowercased()) else { return false }
        return onlyTaggedScreenshots ? isScreenCapture(url) : true
    }

    private func isScreenCapture(_ url: URL) -> Bool {
        url.withUnsafeFileSystemRepresentation { path in
            guard let path else { return false }
            return getxattr(path, "com.apple.metadata:kMDItemIsScreenCapture", nil, 0, 0, 0) >= 0
        }
    }
}
