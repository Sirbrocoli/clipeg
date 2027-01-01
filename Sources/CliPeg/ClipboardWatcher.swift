import AppKit
import CryptoKit
import Carbon

/// Hangs images copied to the clipboard, like a screenshot taken with Control
/// held or an image copied in Preview. Each one is saved as a PNG in
/// CliPeg's hidden folder, so on the line it behaves like any screenshot.
/// Never in a folder you chose for screenshots: what you copy can be private.
///
/// Off until the user turns it on. The pasteboard has no change notification,
/// so its change count is checked twice a second; what was copied is only read
/// once its types say it is a picture and nothing else.
@MainActor
final class ClipboardWatcher {
    private let onImage: (URL) -> Void
    /// Files copied in Finder: they hang where they are, pointing at them.
    var onFiles: (([URL]) -> Void)?
    /// A password a password manager copied, for Passwords.
    var onSecret: ((String) -> Void)?
    /// Passwords already seen since launch, as hashes, never as text. An
    /// app that types for you, such as a dictation app, puts back what the
    /// clipboard held before, marked temporary: a password seen already is
    /// not hung again then.
    private var seenSecrets: Set<Int> = []
    private var timer: Timer?
    private var lastCount = NSPasteboard.general.changeCount
    /// The last image saved. Some apps put the same image on the clipboard
    /// again; it hangs once, unless it has been taken down since.
    private var last: (png: Data, url: URL)?

    private static let enabledKey = "clipboardEnabled"

    private static let textKey = "clipboardTextEnabled"
    private static let linksKey = "clipboardLinksEnabled"

    /// Hang copied images.
    static var imagesEnabled: Bool {
        get { UserDefaults.standard.bool(forKey: enabledKey) }
        set { UserDefaults.standard.set(newValue, forKey: enabledKey) }
    }

    /// Hang copied text. Off until chosen: nothing you copy is kept on disk
    /// unless you asked for it.
    static var textEnabled: Bool {
        get { UserDefaults.standard.bool(forKey: textKey) }
        set { UserDefaults.standard.set(newValue, forKey: textKey) }
    }

    /// Hang copied links: a copy that is one web address and nothing else.
    /// Off until chosen, apart from text.
    static var linksEnabled: Bool {
        get { UserDefaults.standard.bool(forKey: linksKey) }
        set { UserDefaults.standard.set(newValue, forKey: linksKey) }
    }

    /// Hang copied files: what Finder copies, as files. On until turned off.
    /// The file stays where it is; the line points at it.
    static var filesEnabled: Bool {
        get { UserDefaults.standard.object(forKey: "clipboardFilesEnabled") as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: "clipboardFilesEnabled") }
    }

    /// The most files one copy hangs.
    static let maxFiles = 20

    /// Passwords: how long a password copied from a password manager hangs
    /// hidden on the line, in seconds, or 0 for not at all, the default. It
    /// is kept in memory only, never on disk.
    static let passwordChoices = [30, 90, 300]
    static var passwordSeconds: Int {
        get { UserDefaults.standard.integer(forKey: "passwordSeconds") }
        set { UserDefaults.standard.set(newValue, forKey: "passwordSeconds") }
    }

    /// What was copied on an iPhone, an iPad or another Mac and arrived by
    /// Universal Clipboard. Off until chosen, as what is copied here.
    /// Passwords marked private or temporary are passed over, as here.
    static var remoteImagesEnabled: Bool {
        get { UserDefaults.standard.bool(forKey: "remoteImagesEnabled") }
        set { UserDefaults.standard.set(newValue, forKey: "remoteImagesEnabled") }
    }
    static var remoteTextEnabled: Bool {
        get { UserDefaults.standard.bool(forKey: "remoteTextEnabled") }
        set { UserDefaults.standard.set(newValue, forKey: "remoteTextEnabled") }
    }
    static var remoteLinksEnabled: Bool {
        get { UserDefaults.standard.bool(forKey: "remoteLinksEnabled") }
        set { UserDefaults.standard.set(newValue, forKey: "remoteLinksEnabled") }
    }

    /// Before 1.0.3 these were on without being asked. Whoever has answered
    /// the question already keeps what they had; anyone new is asked first.
    static func keepRemoteAsItWas(answered: Bool) {
        let defaults = UserDefaults.standard
        guard !defaults.bool(forKey: "remoteSettled") else { return }
        defaults.set(true, forKey: "remoteSettled")
        guard answered else { return }
        for key in ["remoteImagesEnabled", "remoteTextEnabled", "remoteLinksEnabled"] where defaults.object(forKey: key) == nil {
            defaults.set(true, forKey: key)
        }
    }

    /// The clipboard is watched while any kind is on.
    static var isEnabled: Bool {
        imagesEnabled || textEnabled || linksEnabled || filesEnabled || passwordSeconds > 0
            || remoteImagesEnabled || remoteTextEnabled || remoteLinksEnabled
    }

    private static let remoteType = NSPasteboard.PasteboardType("com.apple.is-remote-clipboard")
    /// Kinds of image a phone sends. A photo comes as JPEG or HEIC and stays
    /// so; it is compressed like a photo, not turned into a PNG.
    private static let remoteImageTypes: [NSPasteboard.PasteboardType] = [
        .png, .init("public.jpeg"), .init("public.heic"), .tiff,
    ]
    /// A copy from another device arrives only when it is read, which can
    /// take a while. Waited for this long at most, off the main thread.
    private static let remoteWait: TimeInterval = 10

    /// Copies that carry a picture but are not one. Text from a spreadsheet
    /// or a document also comes as an image of itself. A file copied in
    /// Finder brings its icon, and a photo copied from the line brings its
    /// file. Password managers and similar apps mark private or temporary
    /// copies, following nspasteboard.org.
    private static let ignoredTypes: Set<NSPasteboard.PasteboardType> = [
        // What CliPeg itself copies is never hung again.
        .string, .fileURL, selfCopyType,
        .init("org.nspasteboard.ConcealedType"),
        .init("org.nspasteboard.TransientType"),
        .init("org.nspasteboard.AutoGeneratedType"),
        // Universal Clipboard: copied on an iPhone or another Mac, as for text.
        .init("com.apple.is-remote-clipboard"),
    ]

    /// Anything bigger is not a screenshot.
    nonisolated private static let maxBytes = 64 * 1024 * 1024
    nonisolated private static let maxPixels = 80_000_000

    init(onImage: @escaping (URL) -> Void) {
        self.onImage = onImage
    }

    func start() {
        guard timer == nil else { return }
        // Whatever is on the clipboard already is old news.
        lastCount = NSPasteboard.general.changeCount
        let timer = Timer(timeInterval: 0.5, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.check() }
        }
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }

    func stop() {
        timer?.invalidate()
        timer = nil
    }

    private func check() {
        let pb = NSPasteboard.general
        let count = pb.changeCount
        guard count != lastCount else { return }
        lastCount = count
        if let items = pb.pasteboardItems, items.contains(where: { $0.types.contains(Self.remoteType) }) {
            checkRemote(pb, count: count)
            return
        }
        if Self.passwordSeconds > 0, let (secret, temporary) = Self.copiedSecret(pb) {
            let seen = !seenSecrets.insert(secret.hashValue).inserted
            if !(temporary && seen) { onSecret?(secret) }
            return
        }
        if Self.textEnabled || Self.linksEnabled, let (text, rtf) = Self.copiedText(pb) {
            let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
            if Note.webAddress(trimmed) != nil {
                if Self.linksEnabled { save(text: trimmed, rtf: nil, link: true) }
            } else if Self.textEnabled {
                save(text: text, rtf: rtf, link: false)
            }
            return
        }
        if Self.filesEnabled, let urls = Self.copiedFiles(pb) {
            onFiles?(Array(urls.prefix(Self.maxFiles)))
            if urls.count > Self.maxFiles {
                log.notice("Copied \(urls.count) files: only the first \(Self.maxFiles) hang")
                Trouble.say(String(format: L("Only the first %d files were hung"), Self.maxFiles))
            }
            return
        }
        guard Self.imagesEnabled, let items = pb.pasteboardItems, !items.isEmpty,
              items.allSatisfy({ Self.ignoredTypes.isDisjoint(with: $0.types) }),
              let type = pb.availableType(from: [.png, .tiff]),
              let data = pb.data(forType: type),
              pb.changeCount == count else { return }
        // Decoding a large image takes a moment, so it happens off the main thread.
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            // A picture from a web page hangs as itself, not as a PNG made anew:
            // a GIF or WebP keeps moving and a JPEG photo stays its size.
            // Safari's still picture of a GIF holds every frame, so it can be
            // past the limit while the GIF is not.
            let general = NSPasteboard.general
            if let found = CopiedImage.original(general, still: data) {
                DispatchQueue.main.async { self?.hang(found.data, ext: found.ext, count: count) }
                return
            }
            guard data.count <= Self.maxBytes else {
                DispatchQueue.main.async { Self.tooLarge("image of \(data.count) bytes") }
                return
            }
            if let url = CopiedImage.address(general) {
                if let picture = CopiedImage.inline(url), CopiedImage.fits(picture, still: data), let ext = CopiedImage.kind(of: picture) {
                    DispatchQueue.main.async { self?.hang(picture, ext: ext, count: count) }
                    return
                }
                if CopiedImage.fetchEnabled, CopiedImage.fetchable(url) {
                    let page = general.string(forType: CopiedImage.sourceType).flatMap(URL.init(string:))
                    CopiedImage.fetch(url, page: page) { picture in
                        if let picture, CopiedImage.fits(picture, still: data), let ext = CopiedImage.kind(of: picture) {
                            self?.hang(picture, ext: ext, count: count)
                        } else {
                            DispatchQueue.global(qos: .userInitiated).async {
                                let png = ClipboardWatcher.png(from: data, type: type)
                                DispatchQueue.main.async { if let png { self?.hang(png, ext: "png", count: count) } }
                            }
                        }
                    }
                    return
                }
            }
            let png = ClipboardWatcher.png(from: data, type: type)
            DispatchQueue.main.async { if let png { self?.hang(png, ext: "png", count: count) } }
        }
    }

    /// Copied over again in the meantime: that copy is the one that counts.
    /// Turned off in the meantime: nothing hangs.
    private func hang(_ data: Data, ext: String, count: Int) {
        guard NSPasteboard.general.changeCount == count, timer != nil else { return }
        save(data, ext: ext)
    }

    /// A copy from an iPhone, an iPad or another Mac. Private and temporary
    /// copies are passed over, as on this Mac, and so is anything typed into
    /// a password field here. An image is an image even when text comes
    /// with it. What it holds is read in the background; a copy that has not
    /// arrived in time, or was copied over meanwhile, is passed over.
    private func checkRemote(_ pb: NSPasteboard, count: Int) {
        let blocked: Set<NSPasteboard.PasteboardType> = [
            selfCopyType, .fileURL,
            .init("org.nspasteboard.ConcealedType"),
            .init("org.nspasteboard.TransientType"),
            .init("org.nspasteboard.AutoGeneratedType"),
        ]
        guard let items = pb.pasteboardItems, !items.isEmpty,
              items.allSatisfy({ blocked.isDisjoint(with: $0.types) }) else { return }
        let imageType = pb.availableType(from: Self.remoteImageTypes)
        if imageType != nil {
            guard Self.remoteImagesEnabled else { return }
        } else {
            guard Self.remoteTextEnabled || Self.remoteLinksEnabled, !IsSecureEventInputEnabled(),
                  pb.availableType(from: [.string]) != nil else { return }
        }
        let started = Date()
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let general = NSPasteboard.general
            var image: (Data, String)?
            var text: String?
            var mark: String?
            if let type = imageType {
                if let data = general.data(forType: type) {
                    if data.count <= Self.maxBytes {
                        image = ClipboardWatcher.remoteImage(from: data, type: type)
                        if image != nil { mark = Self.fingerprint(data) }
                    } else {
                        DispatchQueue.main.async { Self.tooLarge("image from another device, \(data.count) bytes") }
                    }
                }
            } else if let string = general.string(forType: .string),
                      !string.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                      string.count <= Self.maxChars {
                text = string
                mark = Self.fingerprint(Data(string.utf8))
            } else if let string = general.string(forType: .string), string.count > Self.maxChars {
                DispatchQueue.main.async { Self.tooLarge("text from another device, \(string.count) characters") }
            }
            DispatchQueue.main.async {
                if Date().timeIntervalSince(started) > Self.remoteWait {
                    log.notice("A copy from another device took too long to arrive and was passed over")
                }
                guard Date().timeIntervalSince(started) <= Self.remoteWait,
                      NSPasteboard.general.changeCount == count,
                      let self, self.timer != nil, let mark else { return }
                // A phone tells the Mac its clipboard again each time it wakes. What it sent last
                // came already: hanging or taken down, it does not come back.
                guard Self.isNewFromAnotherDevice(mark) else { return }
                if let (data, ext) = image {
                    self.save(data, ext: ext)
                } else if let text {
                    let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
                    if Note.webAddress(trimmed) != nil {
                        if Self.remoteLinksEnabled { self.save(text: trimmed, rtf: nil, link: true) }
                    } else if Self.remoteTextEnabled {
                        self.save(text: text, rtf: nil, link: false)
                    }
                }
            }
        }
    }

    /// The last thing that came from another device, as a SHA-256 of its
    /// bytes or words, never the thing itself. Kept across launches, as the
    /// phone sends it again whenever it wakes.
    private static let lastRemoteKey = "lastRemoteFingerprint"

    nonisolated static func fingerprint(_ data: Data) -> String {
        SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
    }

    /// True, and remembered, unless it is what came last.
    static func isNewFromAnotherDevice(_ mark: String, defaults: UserDefaults = .standard) -> Bool {
        guard defaults.string(forKey: lastRemoteKey) != mark else { return false }
        defaults.set(mark, forKey: lastRemoteKey)
        return true
    }

    /// A photo as JPEG or HEIC keeps its bytes and kind; PNG and TIFF go as
    /// for a copy on this Mac. Either way it must decode and have a sane size.
    nonisolated private static func remoteImage(from data: Data, type: NSPasteboard.PasteboardType) -> (Data, String)? {
        switch type.rawValue {
        case "public.jpeg", "public.heic":
            guard let source = CGImageSourceCreateWithData(data as CFData, nil),
                  let props = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
                  let w = props[kCGImagePropertyPixelWidth] as? Int, let h = props[kCGImagePropertyPixelHeight] as? Int,
                  w > 0, h > 0, w <= maxPixels / h else { return nil }
            return (data, type.rawValue == "public.jpeg" ? "jpg" : "heic")
        default:
            return png(from: data, type: type).map { ($0, "png") }
        }
    }

    /// Text copied on its own: not a file, not from the line, not private,
    /// not from another device, not typed into a password field. A copy that
    /// also carries a picture, such as cells from a spreadsheet, is never
    /// text: it is up to the images switch.
    nonisolated private static let maxChars = 100_000
    private static func copiedText(_ pb: NSPasteboard) -> (String, Data?)? {
        guard let items = pb.pasteboardItems, !items.isEmpty,
              !IsSecureEventInputEnabled(),
              pb.availableType(from: [.png, .tiff]) == nil else { return nil }
        let blocked: Set<NSPasteboard.PasteboardType> = [
            .fileURL, selfCopyType,
            .init("org.nspasteboard.ConcealedType"),
            .init("org.nspasteboard.TransientType"),
            .init("org.nspasteboard.AutoGeneratedType"),
            // Universal Clipboard: copied on an iPhone or another Mac.
            .init("com.apple.is-remote-clipboard"),
        ]
        guard items.allSatisfy({ blocked.isDisjoint(with: $0.types) }),
              let text = pb.string(forType: .string),
              !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return nil }
        guard text.count <= maxChars else { tooLarge("text of \(text.count) characters"); return nil }
        return (text, richData(pb))
    }

    /// Past what one card holds: it does not hang, and says so once a run.
    private static func tooLarge(_ what: String) {
        Trouble.tell("too-large", L("Something copied was too large to hang"),
                     L("Up to 100,000 characters of text or 64 MB of image."), detail: what)
    }

    /// A password copied from a password manager: text marked private
    /// following nspasteboard.org, not CliPeg's own, not from another
    /// device, and short, as a password is. Not marked as made by an app on
    /// its own either: dictation apps, such as Granola or Wispr Flow, type by
    /// putting each sentence on the clipboard marked private and generated,
    /// and a password manager copies only when you ask.
    private static func copiedSecret(_ pb: NSPasteboard) -> (String, temporary: Bool)? {
        guard let items = pb.pasteboardItems, items.count == 1, let entry = items.first,
              entry.types.contains(.init("org.nspasteboard.ConcealedType")),
              !entry.types.contains(.init("org.nspasteboard.AutoGeneratedType")),
              !entry.types.contains(selfCopyType),
              !entry.types.contains(.init("com.apple.is-remote-clipboard")),
              let text = entry.string(forType: .string),
              !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              text.count <= 1_000 else { return nil }
        return (text, entry.types.contains(.init("org.nspasteboard.TransientType")))
    }

    /// The styled version of what was copied, as RTF, when there is one.
    /// Web pages bring HTML, which is converted.
    /// Files copied on their own, in Finder or another app: every item is a
    /// file, none is CliPeg's own, private or from another device.
    private static func copiedFiles(_ pb: NSPasteboard) -> [URL]? {
        guard let items = pb.pasteboardItems, !items.isEmpty else { return nil }
        let blocked: Set<NSPasteboard.PasteboardType> = [
            selfCopyType,
            .init("org.nspasteboard.ConcealedType"),
            .init("org.nspasteboard.TransientType"),
            .init("org.nspasteboard.AutoGeneratedType"),
            .init("com.apple.is-remote-clipboard"),
        ]
        guard items.allSatisfy({ $0.types.contains(.fileURL) && blocked.isDisjoint(with: $0.types) }),
              let urls = pb.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL]
        else { return nil }
        let files = urls.filter { FileManager.default.fileExists(atPath: $0.path) }
        return files.isEmpty ? nil : files
    }

    private static func richData(_ pb: NSPasteboard) -> Data? {
        if let rtf = pb.data(forType: .rtf), rtf.count <= 5_000_000 { return lightPageRTF(rtf) }
        guard let html = pb.data(forType: .html), html.count <= 2_000_000,
              let attr = try? NSAttributedString(
                data: html,
                options: [.documentType: NSAttributedString.DocumentType.html,
                          .characterEncoding: String.Encoding.utf8.rawValue],
                documentAttributes: nil) else { return nil }
        let clean = lightPageStyled(attr)
        return try? clean.data(from: NSRange(location: 0, length: clean.length),
                               documentAttributes: [.documentType: NSAttributedString.DocumentType.rtf])
    }

    private var lastText: String?
    private var lastTextURL: URL?

    /// Notes and links go to their own folder, apart from the screenshots.
    private func save(text: String, rtf: Data?, link: Bool) {
        // The same words again, while their card still hangs; taken down, they hang again.
        if let lastTextURL, FileManager.default.fileExists(atPath: lastTextURL.path), lastText == text { return }
        let ext = rtf == nil ? "txt" : "rtf"
        let name = link ? "Link" : "Text"
        let fm = FileManager.default
        let folder = NoteFolder.url
        var url = folder.appendingPathComponent("\(name) \(Self.stamp()).\(ext)")
        var n = 2
        while fm.fileExists(atPath: url.path) {
            url = folder.appendingPathComponent("\(name) \(Self.stamp()) \(n).\(ext)")
            n += 1
        }
        do {
            try fm.createDirectory(at: folder, withIntermediateDirectories: true)
            try (rtf ?? Data(text.utf8)).write(to: url, options: .atomic)
            try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
            last = (Data(), url)
            lastText = text
            lastTextURL = url
            onImage(url)
        } catch {
            try? fm.removeItem(at: url)
            Self.couldNotSave(error)
        }
    }

    /// PNG bytes are kept as they are; TIFF becomes PNG. Either way the image
    /// must decode and have a sane size.
    nonisolated private static func png(from data: Data, type: NSPasteboard.PasteboardType) -> Data? {
        guard let rep = NSBitmapImageRep(data: data),
              rep.pixelsWide > 0, rep.pixelsHigh > 0,
              rep.pixelsWide <= maxPixels / rep.pixelsHigh else { return nil }
        return type == .png ? data : rep.representation(using: .png, properties: [:])
    }

    private func save(_ png: Data, ext: String = "png") {
        if let last, last.png == png, FileManager.default.fileExists(atPath: last.url.path) { return }
        let fm = FileManager.default
        var url = Inbox.privateFolder.appendingPathComponent("Clipboard \(Self.stamp()).\(ext)")
        var n = 2
        while fm.fileExists(atPath: url.path) {
            url = Inbox.privateFolder.appendingPathComponent("Clipboard \(Self.stamp()) \(n).\(ext)")
            n += 1
        }
        do {
            try fm.createDirectory(at: Inbox.privateFolder, withIntermediateDirectories: true)
            try png.write(to: url, options: .atomic)
            // What people copy can be private: only they can read it.
            try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
            last = (png, url)
            onImage(url)
        } catch {
            try? fm.removeItem(at: url)
            Self.couldNotSave(error)
        }
    }

    /// What you copied did not hang: said once a run.
    private static func couldNotSave(_ error: Error) {
        Trouble.tell("save-copied", L("What you copied could not be hung"),
                     L("The disk may be full. What you see now is unchanged."),
                     detail: "Could not save a copy: \(error.localizedDescription)")
    }

    private static func stamp() -> String {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.dateFormat = "yyyy-MM-dd 'at' HH.mm.ss"
        return f.string(from: Date())
    }
}
