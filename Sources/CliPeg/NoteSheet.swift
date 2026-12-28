import AppKit
import NaturalLanguage
import SwiftUI
import UniformTypeIdentifiers

/// Where copied text and links are kept: next to the screenshots folder, not
/// in it, so a note is known by where it lives and never mixed with captures.
enum NoteFolder {
    /// Fixed, so it stays put even if screenshots ever go somewhere else.
    static let url = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("CliPeg/Notes", isDirectory: true)

    static func contains(_ url: URL) -> Bool {
        url.deletingLastPathComponent().standardizedFileURL.path == Self.url.standardizedFileURL.path
    }

    /// Whether a file from elsewhere, such as Finder, can hang as a note.
    static func isTextFile(_ url: URL) -> Bool {
        guard let type = UTType(filenameExtension: url.pathExtension) else { return false }
        return type.conforms(to: .plainText) || type.conforms(to: .rtf)
    }

    /// A text file hung from Finder is copied in, so it becomes a note and
    /// the original stays untouched. Plain text of any kind (Markdown,
    /// source code) is kept as .txt. Huge files are left alone.
    static func adopt(_ source: URL) -> URL? {
        if contains(source) { return source }
        let size = (try? FileManager.default.attributesOfItem(atPath: source.path))?[.size] as? Int ?? 0
        guard isTextFile(source), size <= 1_000_000 else { return nil }
        // Styled text stays RTF and Markdown stays Markdown; any other plain
        // text becomes .txt.
        let kind = source.pathExtension.lowercased()
        let ext = kind == "rtf" ? "rtf" : ["md", "markdown"].contains(kind) ? "md" : "txt"
        let base = source.deletingPathExtension().lastPathComponent
        let fm = FileManager.default
        var target = url.appendingPathComponent("\(base).\(ext)")
        var n = 2
        while fm.fileExists(atPath: target.path) {
            target = url.appendingPathComponent("\(base) \(n).\(ext)")
            n += 1
        }
        do {
            try fm.createDirectory(at: url, withIntermediateDirectories: true)
            try fm.copyItem(at: source, to: target)
            try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: target.path)
            return target
        } catch {
            return nil
        }
    }
}

/// What a copied text shows on the line: its first line as a title, the
/// rest as the body, or the whole of it as code, and when it was copied.
struct Note {
    var title: String
    var body: String
    var code: Bool
    var date: Date
    /// When its file last changed, to notice an edit made in another app.
    var modified: Date? = nil
    /// A copy that is just a web address hangs as a link: its site and path.
    var link: URL? = nil
    /// Written in Markdown: shown formatted, copied back as written.
    var markdown = false

    /// Read once per thumbnail and kept, so drawing the line never touches
    /// the disk.
    @MainActor private static var cache: [URL: Note] = [:]

    @MainActor static func cached(_ url: URL) -> Note? {
        if let note = cache[url] { return note }
        return reload(url)
    }

    /// What is cached, without reading the file.
    @MainActor static func peek(_ url: URL) -> Note? { cache[url] }

    /// Read from the file system each time: URL resource values are cached.
    static func modificationDate(_ url: URL) -> Date? {
        (try? FileManager.default.attributesOfItem(atPath: url.path))?[.modificationDate] as? Date
    }

    @MainActor @discardableResult static func reload(_ url: URL) -> Note? {
        guard var note = read(url) else { return nil }
        note.modified = modificationDate(url)
        cache[url] = note
        return note
    }

    private static func read(_ url: URL) -> Note? {
        var text: String
        var monospaced = false
        if url.pathExtension.lowercased() == "rtf" {
            guard let data = try? Data(contentsOf: url),
                  let rich = NSAttributedString(rtf: data, documentAttributes: nil) else { return nil }
            text = rich.string
            if rich.length > 0, let font = rich.attribute(.font, at: 0, effectiveRange: nil) as? NSFont {
                monospaced = font.isFixedPitch
            }
        } else {
            // Decoded whole, then cut: cutting the bytes first could split a
            // character in two and fail the whole note.
            guard let data = try? Data(contentsOf: url) else { return nil }
            text = readText(data) ?? String(decoding: data, as: UTF8.self)
        }
        text = String(text.prefix(4000))
        let date = (try? url.resourceValues(forKeys: [.creationDateKey]).creationDate) ?? Date()
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if let link = webAddress(trimmed), let host = link.host {
            let site = host.hasPrefix("www.") ? String(host.dropFirst(4)) : host
            return Note(title: site, body: trimmed, code: false, date: date, link: link)
        }
        // Markdown before code: a list can look like code at a glance.
        let kind = url.pathExtension.lowercased()
        if kind == "md" || (kind != "rtf" && !monospaced && Markdown.looks(trimmed)) {
            let lines = trimmed.components(separatedBy: .newlines)
            let first = lines.first ?? ""
            let rest = lines.dropFirst().joined(separator: "\n").trimmingCharacters(in: .whitespacesAndNewlines)
            // "# Shopping" is the title; a note that starts with a list, a
            // quote or code has none, and neither does a long first line.
            if let heading = Markdown.heading(first) {
                return Note(title: heading, body: rest, code: false, date: date, markdown: true)
            }
            if Markdown.startsBlock(first) || first.count > titleLimit {
                return Note(title: "", body: trimmed, code: false, date: date, markdown: true)
            }
            return Note(title: first, body: rest, code: false, date: date, markdown: true)
        }
        if monospaced || looksLikeCode(trimmed) {
            return Note(title: "", body: trimmed, code: true, date: date)
        }
        let lines = trimmed.components(separatedBy: .newlines)
        let title = lines.first?.trimmingCharacters(in: .whitespaces) ?? ""
        // A title is short. A long first line is the start of a paragraph,
        // as most copied text is: then it all reads as body.
        if title.count > titleLimit {
            return Note(title: "", body: trimmed, code: false, date: date)
        }
        let body = lines.dropFirst().joined(separator: "\n").trimmingCharacters(in: .whitespacesAndNewlines)
        return Note(title: title, body: body, code: false, date: date)
    }

    /// About two lines of a card in bold.
    private static let titleLimit = 60

    /// The whole copy is one web address, and nothing else.
    static func webAddress(_ text: String) -> URL? {
        guard !text.contains(where: \.isWhitespace),
              let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.link.rawValue),
              let match = detector.firstMatch(in: text, range: NSRange(location: 0, length: (text as NSString).length)),
              match.range.length == (text as NSString).length,
              let url = match.url, ["http", "https"].contains(url.scheme?.lowercased() ?? "") else { return nil }
        return url
    }

    /// What follows the site, for the line under it: "/reel/DfhgD7X". The
    /// query is left out: it is mostly tracking. Copying and opening keep it.
    var linkPath: String {
        guard let path = link?.path, path != "/" else { return "" }
        return path
    }

    /// Several lines that are indented, end like code or are full of the
    /// symbols prose rarely uses.
    private static func looksLikeCode(_ text: String) -> Bool {
        let lines = text.components(separatedBy: .newlines).filter { !$0.trimmingCharacters(in: .whitespaces).isEmpty }
        guard lines.count >= 2 else { return false }
        let codeLike = lines.filter { line in
            line.hasPrefix("  ") || line.hasPrefix("\t")
                || ["{", "}", ";", "\\", ")", "=>", "->"].contains { line.hasSuffix($0) }
        }
        let symbols = text.filter { "{}[]();=<>$#|\\".contains($0) }.count
        return codeLike.count * 2 >= lines.count || symbols * 12 >= text.count
    }

    /// "Today, 16:02", in the language the menus speak.
    var dateText: String {
        let f = DateFormatter()
        f.locale = Locale(identifier: Bundle.main.preferredLocalizations.first ?? "en")
        f.dateStyle = .short
        f.timeStyle = .short
        f.doesRelativeDateFormatting = true
        return f.string(from: date)
    }
}

/// A sheet from Notes: the yellow band, the perforation it was torn along,
/// the title in bold and the date in grey. It sits inside the same glass
/// frame as a photo, and follows the system's light or dark appearance.
struct NoteSheet: View {
    let note: Note
    let width: CGFloat
    /// The height the line gives it; none to take what the text needs.
    var height: CGFloat? = nil

    @Environment(\.colorScheme) private var scheme

    /// Everything is drawn for a card 136 points wide and scaled from there.
    private var u: CGFloat { width / 136 }
    private var dark: Bool { scheme == .dark }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            LinearGradient(colors: [Color(red: 1, green: 0.886, blue: 0.49), Color(red: 0.973, green: 0.788, blue: 0.235)],
                           startPoint: .top, endPoint: .bottom)
                .frame(height: 9 * u)
            Line()
                .stroke(dark ? Color(white: 0.42) : Color(red: 0.78, green: 0.76, blue: 0.71),
                        style: StrokeStyle(lineWidth: 1.3 * u, lineCap: .round, dash: [0, 3.4 * u]))
                .frame(height: 1.3 * u)
                .padding(.horizontal, 6 * u)
                .padding(.top, 2.5 * u)
            VStack(alignment: .leading, spacing: 3 * u) {
                if note.link != nil {
                    HStack(spacing: 4 * u) {
                        Image(systemName: "link")
                            .font(.system(size: 9.5 * u, weight: .semibold))
                            .foregroundStyle(dark ? Color(red: 0.9, green: 0.706, blue: 0.133) : Color(red: 0.788, green: 0.604, blue: 0))
                        Text(note.title)
                            .font(.system(size: 11.5 * u, weight: .bold))
                            .foregroundStyle(dark ? Color(white: 0.96) : Color(white: 0.11))
                            .lineLimit(1)
                    }
                    .layoutPriority(1)
                    if !note.linkPath.isEmpty {
                        Text(note.linkPath)
                            .font(.system(size: 8.5 * u))
                            .foregroundStyle(dark ? Color.white.opacity(0.6) : Color(white: 0.45))
                            .lineLimit(1)
                            .truncationMode(.middle)
                    }
                } else if note.code {
                    Text(note.body)
                        .font(.system(size: 7.5 * u, design: .monospaced))
                        .foregroundStyle(dark ? Color(white: 0.96) : Color(white: 0.11))
                        .lineSpacing(1.2 * u)
                        // Code keeps its lines whole and is cut at the edge.
                        .fixedSize(horizontal: true, vertical: false)
                        .frame(width: width - 28 * u, alignment: .leading)
                        .clipped()
                        .padding(5 * u)
                        .background(RoundedRectangle(cornerRadius: 4 * u, style: .continuous)
                            .fill(dark ? Color(white: 0.17) : Color(red: 0.95, green: 0.95, blue: 0.97)))
                        .layoutPriority(0)
                } else {
                    if !note.title.isEmpty {
                        Text(note.markdown ? Markdown.inline(note.title) : AttributedString(note.title))
                            .font(.system(size: (note.body.isEmpty ? 12.5 : 11) * u, weight: .bold))
                            .foregroundStyle(dark ? Color(white: 0.96) : Color(white: 0.11))
                            .lineLimit(3)
                            .layoutPriority(1)
                    }
                    if !note.body.isEmpty, note.markdown {
                        Text(Markdown.swiftUI(note.body, size: (note.title.isEmpty ? 9.5 : 8.5) * u,
                                              ink: dark ? Color(white: 0.96) : Color(white: 0.11),
                                              soft: dark ? Color.white.opacity(0.75) : Color(white: 0.24),
                                              link: dark ? Color(red: 0.9, green: 0.706, blue: 0.133) : Color(red: 0.788, green: 0.604, blue: 0)))
                            .lineSpacing(1 * u)
                            .layoutPriority(0)
                    } else if !note.body.isEmpty {
                        Text(linked(note.body))
                            // Without a title, the words are the note: a little bigger.
                            .font(.system(size: (note.title.isEmpty ? 9.5 : 8.5) * u))
                            .foregroundStyle(dark ? Color.white.opacity(0.75) : Color(white: 0.24))
                            .lineSpacing(1 * u)
                            .layoutPriority(0)
                    }
                }
                Spacer(minLength: 0)
                Text(note.dateText)
                    .font(.system(size: 7.5 * u))
                    .foregroundStyle(Color(red: 0.557, green: 0.557, blue: 0.576))
                    .lineLimit(1)
                    .layoutPriority(2)
            }
            .padding(.top, 5 * u)
            .padding(.horizontal, 9 * u)
            .padding(.bottom, 7 * u)
        }
        .frame(width: width, height: height, alignment: .top)
        .background(dark ? Color(white: 0.118) : Color.white)
    }

    /// Links in the yellow Notes uses for them.
    private func linked(_ text: String) -> AttributedString {
        var result = AttributedString(text)
        guard let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.link.rawValue) else { return result }
        let ns = text as NSString
        for match in detector.matches(in: text, range: NSRange(location: 0, length: ns.length)) {
            guard let range = Range(match.range, in: text),
                  let lower = AttributedString.Index(range.lowerBound, within: result),
                  let upper = AttributedString.Index(range.upperBound, within: result) else { continue }
            result[lower..<upper].foregroundColor = dark ? Color(red: 0.9, green: 0.706, blue: 0.133) : Color(red: 0.788, green: 0.604, blue: 0)
            result[lower..<upper].underlineStyle = .single
        }
        return result
    }

    private struct Line: Shape {
        func path(in rect: CGRect) -> Path {
            var p = Path()
            p.move(to: CGPoint(x: rect.minX, y: rect.midY))
            p.addLine(to: CGPoint(x: rect.maxX, y: rect.midY))
            return p
        }
    }
}

/// The note as a picture, measured in pixels like a photo's thumbnail. For
/// the line and the flight it has the card's shape; held in front of you it
/// is a bigger sheet with the whole text.
@MainActor func noteCard(_ url: URL, maxPixels: Int, full: Bool = false) -> NSImage? {
    guard let note = Note.reload(url) else { return nil }
    let width: CGFloat = full ? 260 : Layout.cardWidth - 14
    let cap: CGFloat = full ? 700 : Layout.photoMaxHeight
    let dark = NSApp.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
    let scheme: ColorScheme = dark ? .dark : .light
    let natural = ImageRenderer(content: NoteSheet(note: note, width: width).environment(\.colorScheme, scheme))
    natural.proposedSize = ProposedViewSize(width: width, height: nil)
    let height = min(cap, max(width * 0.42, natural.nsImage?.size.height ?? cap))
    let renderer = ImageRenderer(content: NoteSheet(note: note, width: width, height: height).environment(\.colorScheme, scheme))
    renderer.scale = full ? 2 : max(1, CGFloat(maxPixels) / width)
    guard let cg = renderer.cgImage else { return nil }
    return NSImage(cgImage: cg, size: NSSize(width: cg.width, height: cg.height))
}

/// A hidden password's face: a keyring of three translucent keys, in the
/// spirit of the Passwords app's icon, over the dots of a secure field. Not
/// shaped like a screenshot: a small square, as a widget is, all glass on
/// the line, with no background of its own. Drawn here, never from a file.
struct SecretFace: View {
    /// The square's side on a line of the size in use.
    static var side: CGFloat { (80 * Layout.size.scale).rounded() }
    var side: CGFloat = SecretFace.side
    private static let keys = [Color(red: 1.00, green: 0.76, blue: 0.18),
                               Color(red: 0.24, green: 0.76, blue: 0.32),
                               Color(red: 0.12, green: 0.46, blue: 1.00)]

    /// Drawn for a square 80 points wide and scaled from there.
    private var u: CGFloat { side / 80 }

    var body: some View {
        VStack(spacing: 9 * u) {
            ZStack {
                ForEach(0..<3) { i in
                    Image(systemName: "key.fill")
                        .font(.system(size: 22 * u, weight: .medium))
                        .foregroundStyle(Self.keys[i].opacity(0.82))
                        .offset(x: CGFloat(i - 1) * 10 * u)
                }
            }
            HStack(spacing: 2.6 * u) {
                ForEach(0..<8, id: \.self) { _ in
                    Circle().frame(width: 4.6 * u, height: 4.6 * u)
                }
            }
            .foregroundStyle(.primary)
        }
        .offset(y: 2 * u)
        .frame(width: side, height: side)
        .accessibilityLabel(L("Passwords"))
    }
}

/// The same face as a picture, for what needs one: the fall, a drag image.
@MainActor func secretCard() -> NSImage? {
    let dark = NSApp.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
    let face = SecretFace()
        .background(dark ? Color(white: 0.22) : Color(white: 0.95))
        .environment(\.colorScheme, dark ? .dark : .light)
    let renderer = ImageRenderer(content: face)
    renderer.scale = 2
    guard let cg = renderer.cgImage else { return nil }
    return NSImage(cgImage: cg, size: NSSize(width: cg.width, height: cg.height))
}

// MARK: Held in front of you

/// How big a held note's words are. Stretching the window reflows the
/// text at this size; zooming changes it.
final class NoteScale: ObservableObject {
    /// The sheet is drawn for 260 points wide when held.
    static let natural: CGFloat = 260 / 136
    @Published var u: CGFloat = NoteScale.natural
}

/// A note held in front of you: the same sheet, with real text you can
/// select, copy and scroll, and links you can click. Stretch it to any
/// shape and the text reflows; zoom it and everything grows.
struct HeldNote: View {
    let note: Note
    @ObservedObject var scale: NoteScale
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        GeometryReader { geo in
            let u = scale.u
            let dark = scheme == .dark
            VStack(alignment: .leading, spacing: 0) {
                LinearGradient(colors: [Color(red: 1, green: 0.886, blue: 0.49), Color(red: 0.973, green: 0.788, blue: 0.235)],
                               startPoint: .top, endPoint: .bottom)
                    .frame(height: 9 * u)
                Path { p in
                    p.move(to: CGPoint(x: 0, y: 0.65 * u))
                    p.addLine(to: CGPoint(x: geo.size.width - 12 * u, y: 0.65 * u))
                }
                .stroke(dark ? Color(white: 0.42) : Color(red: 0.78, green: 0.76, blue: 0.71),
                        style: StrokeStyle(lineWidth: 1.3 * u, lineCap: .round, dash: [0, 3.4 * u]))
                .frame(height: 1.3 * u)
                .padding(.horizontal, 6 * u)
                .padding(.top, 2.5 * u)
                Group {
                    if note.code {
                        NoteText(note: note, u: u, dark: dark)
                            .padding(5 * u)
                            .background(RoundedRectangle(cornerRadius: 4 * u, style: .continuous)
                                .fill(dark ? Color(white: 0.17) : Color(red: 0.95, green: 0.95, blue: 0.97)))
                    } else {
                        NoteText(note: note, u: u, dark: dark)
                    }
                }
                .padding(.top, 5 * u)
                .padding(.horizontal, 9 * u)
                Text(note.dateText)
                    .font(.system(size: 7.5 * u))
                    .foregroundStyle(Color(red: 0.557, green: 0.557, blue: 0.576))
                    .lineLimit(1)
                    .padding(.horizontal, 9 * u)
                    .padding(.vertical, 5 * u)
            }
            .frame(width: geo.size.width, height: geo.size.height, alignment: .top)
            .background(dark ? Color(white: 0.118) : Color.white)
        }
    }
}

/// The note's words in a read-only text view: selectable, scrollable when
/// long, code kept on whole lines and scrolled sideways.
private struct NoteText: NSViewRepresentable {
    let note: Note
    let u: CGFloat
    let dark: Bool

    final class Coordinator {
        var drawn: (CGFloat, Bool, String)?
    }

    func makeCoordinator() -> Coordinator { Coordinator() }

    func makeNSView(context: Context) -> NSScrollView {
        let scroll = NSTextView.scrollableTextView()
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.scrollerStyle = .overlay
        guard let text = scroll.documentView as? NSTextView else { return scroll }
        text.isEditable = false
        text.isSelectable = true
        text.drawsBackground = false
        text.textContainerInset = .zero
        text.textContainer?.lineFragmentPadding = 0
        if note.code {
            scroll.hasHorizontalScroller = true
            text.isHorizontallyResizable = true
            text.textContainer?.widthTracksTextView = false
            text.textContainer?.containerSize = NSSize(width: CGFloat.greatestFiniteMagnitude,
                                                       height: CGFloat.greatestFiniteMagnitude)
        }
        return scroll
    }

    func updateNSView(_ scroll: NSScrollView, context: Context) {
        guard let text = scroll.documentView as? NSTextView else { return }
        let words = note.title + "\n" + note.body
        if let drawn = context.coordinator.drawn, abs(drawn.0 - u) < 0.01, drawn.1 == dark, drawn.2 == words { return }
        context.coordinator.drawn = (u, dark, words)
        let link = dark ? NSColor(red: 0.9, green: 0.706, blue: 0.133, alpha: 1) : NSColor(red: 0.788, green: 0.604, blue: 0, alpha: 1)
        text.linkTextAttributes = [.foregroundColor: link, .underlineStyle: NSUnderlineStyle.single.rawValue,
                                   .cursor: NSCursor.pointingHand]
        text.textStorage?.setAttributedString(attributed(link: link))
    }

    private func attributed(link: NSColor) -> NSAttributedString {
        let ink = dark ? NSColor(white: 0.96, alpha: 1) : NSColor(white: 0.11, alpha: 1)
        if note.code {
            let style = NSMutableParagraphStyle()
            style.lineSpacing = 1.2 * u
            return NSAttributedString(string: note.body, attributes: [
                .font: NSFont.monospacedSystemFont(ofSize: 7.5 * u, weight: .regular),
                .foregroundColor: ink, .paragraphStyle: style])
        }
        let title = note.markdown ? String(Markdown.inline(note.title).characters) : note.title
        let result = NSMutableAttributedString(string: title, attributes: [
            .font: NSFont.systemFont(ofSize: (note.body.isEmpty ? 12.5 : 11) * u, weight: .bold),
            .foregroundColor: ink])
        guard !note.body.isEmpty else { return result }
        if note.markdown {
            if !title.isEmpty { result.append(NSAttributedString(string: "\n")) }
            result.append(Markdown.appKit(note.body, size: (title.isEmpty ? 9.5 : 8.5) * u, ink: ink,
                                          soft: dark ? NSColor(white: 1, alpha: 0.75) : NSColor(white: 0.24, alpha: 1),
                                          link: link, lineSpacing: 1 * u))
            return result
        }
        let style = NSMutableParagraphStyle()
        style.lineSpacing = 1 * u
        style.paragraphSpacingBefore = note.title.isEmpty ? 0 : 3 * u
        let lead = note.title.isEmpty ? "" : "\n"
        let start = result.length + lead.utf16.count
        result.append(NSAttributedString(string: lead + note.body, attributes: [
            .font: NSFont.systemFont(ofSize: (note.title.isEmpty ? 9.5 : 8.5) * u),
            .foregroundColor: dark ? NSColor(white: 1, alpha: 0.75) : NSColor(white: 0.24, alpha: 1),
            .paragraphStyle: style]))
        if let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.link.rawValue) {
            let body = note.body as NSString
            for match in detector.matches(in: note.body, range: NSRange(location: 0, length: body.length)) {
                guard let url = match.url else { continue }
                result.addAttribute(.link, value: url, range: NSRange(location: start + match.range.location, length: match.range.length))
            }
        }
        return result
    }
}

// MARK: Edited elsewhere

/// Notices when a note's file is saved by another app, such as TextEdit
/// after a double click. Editors that save by replacing the file change the
/// folder, which is what this watches; the line also checks when it comes
/// down, for editors that write in place.
@MainActor final class NoteWatcher {
    private var source: DispatchSourceFileSystemObject?
    private var pending: DispatchWorkItem?
    private let onChange: () -> Void

    init(onChange: @escaping () -> Void) { self.onChange = onChange }

    func start() {
        guard source == nil else { return }
        try? FileManager.default.createDirectory(at: NoteFolder.url, withIntermediateDirectories: true)
        let fd = open(NoteFolder.url.path, O_EVTONLY)
        guard fd >= 0 else { return }
        let src = DispatchSource.makeFileSystemObjectSource(fileDescriptor: fd, eventMask: [.write, .rename, .delete], queue: .main)
        src.setEventHandler { [weak self] in
            MainActor.assumeIsolated {
                guard let self else { return }
                self.pending?.cancel()
                let work = DispatchWorkItem { [weak self] in self?.onChange() }
                self.pending = work
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.3, execute: work)
            }
        }
        src.setCancelHandler { close(fd) }
        src.resume()
        source = src
    }
}

/// The words of a text file, in whatever encoding it was saved. UTF-16 with
/// its mark and UTF-8 are taken as they are. Otherwise every older encoding
/// that reads the bytes without error is tried, and the one whose letters look
/// most like its own language wins: Korean read as Western comes out as long
/// runs of accents, Western read as Korean as stray Chinese characters among
/// the words. A tie goes to the language the Mac is set to. Nil when it is not
/// text at all, so the card and the copy always agree.
func readText(_ data: Data, languages: [String] = Locale.preferredLanguages) -> String? {
    let mark = [UInt8](data.prefix(2))
    if mark == [0xFF, 0xFE] || mark == [0xFE, 0xFF], let text = String(data: data, encoding: .utf16) { return text }
    if let text = String(data: data, encoding: .utf8) { return text }
    func cf(_ e: CFStringEncodings) -> String.Encoding {
        String.Encoding(rawValue: CFStringConvertEncodingToNSStringEncoding(CFStringEncoding(e.rawValue)))
    }
    let candidates: [(language: String, encoding: String.Encoding, kind: TextKind)] = [
        ("ko", cf(.dosKorean), .korean), ("ja", .shiftJIS, .japanese),
        ("zh-Hant", cf(.big5), .chinese), ("zh", cf(.GB_18030_2000), .chinese),
        ("", .windowsCP1252, .western),
    ]
    func rank(_ prefix: String) -> Int {
        if prefix.isEmpty { return 50 }
        return languages.firstIndex { $0.hasPrefix(prefix) && !(prefix == "zh" && $0.hasPrefix("zh-Hant")) } ?? 100
    }
    // A short text, a few characters past English, is too little to judge:
    // it is read in the Mac's own language when that reads it cleanly (in
    // its common characters), unless that glues something to a Latin
    // letter, as accented Western text read the wrong way does.
    if data.lazy.filter({ $0 >= 0x80 }).count <= 12,
       let own = candidates.first(where: { !$0.language.isEmpty && languages.first?.own($0.language) == true }),
       String(data: data, encoding: own.kind == .korean ? cf(.EUC_KR) : own.encoding) != nil,
       let text = String(data: data, encoding: own.encoding) {
        let u = Array(text.unicodeScalars)
        let glued = u.indices.contains { i in
            u[i].value >= 0x80 && [i - 1, i + 1].contains { j in
                u.indices.contains(j) && u[j].value < 0x80 && u[j].properties.isAlphabetic
            }
        }
        if !glued { return text }
    }
    var best: (text: String, score: Double, rank: Int)?
    for candidate in candidates {
        guard let text = String(data: data, encoding: candidate.encoding) else { continue }
        let score = likeness(text, candidate.kind, eucKR: cf(.EUC_KR)), order = rank(candidate.language)
        if let b = best, score < b.score + 1e-9, !(abs(score - b.score) < 1e-9 && order < b.rank) { continue }
        best = (text, score, order)
    }
    return best?.text
}

private enum TextKind { case korean, japanese, chinese, western }

private extension String {
    /// Whether this Mac language is the one a candidate encoding is for.
    func own(_ prefix: String) -> Bool {
        hasPrefix(prefix) && !(prefix == "zh" && hasPrefix("zh-Hant"))
    }
}

/// How much a decoded text looks like real writing of its kind, from 0 to
/// about 2.3. Only 2000 characters are looked at, from the first that is
/// not plain English, so a long English start does not hide the rest.
private func likeness(_ whole: String, _ kind: TextKind, eucKR: String.Encoding) -> Double {
    let all = whole.unicodeScalars
    let start = all.firstIndex { $0.value >= 0x80 }.map { $0 == all.startIndex ? $0 : all.index(before: $0) } ?? all.startIndex
    let scalars = Array(all[start...].prefix(2000))
    func high(_ i: Int) -> Bool { i >= 0 && i < scalars.count && scalars[i].value >= 0x80 }
    func asciiLetter(_ i: Int) -> Bool {
        i >= 0 && i < scalars.count && scalars[i].value < 0x80 && scalars[i].properties.isAlphabetic
    }
    func asciiLetterOrDigit(_ i: Int) -> Bool {
        i >= 0 && i < scalars.count && scalars[i].value < 0x80
            && (scalars[i].properties.isAlphabetic || (0x30...0x39).contains(scalars[i].value))
    }
    let westernMarks: Set<UInt32> = [0x2018, 0x2019, 0x201C, 0x201D, 0x2013, 0x2014, 0x2026, 0x20AC,
                                     0xA0, 0xA1, 0xA3, 0xA7, 0xA9, 0xAB, 0xAE, 0xB0, 0xB1, 0xBB, 0xBF]
    // m², ½, ¥500, 10 µm, a · b, ß: signs that stand on their own among Latin text.
    let westernSigns: Set<UInt32> = [0xA5, 0xB2, 0xB3, 0xB5, 0xB7, 0xB9, 0xBC, 0xBD, 0xBE, 0xDF]
    // "½T©w" is 確定 read the wrong way: a word that is two bytes a letter all
    // through, begins with a sign, and has a sign and a plain character as
    // one of its pairs is no Western word. A quote, «Né», is.
    var pairs = Set<Int>()
    if kind == .western {
        var from = 0
        while from < scalars.count {
            guard scalars[from].value > 0x20 else { from += 1; continue }
            var to = from
            while to + 1 < scalars.count, scalars[to + 1].value > 0x20 { to += 1 }
            let v = scalars[from...to].map(\.value)
            func sign(_ n: Int) -> Bool { (0xA1...0xBF).contains(v[n]) }
            func plain(_ n: Int) -> Bool { (0x40...0x7E).contains(v[n]) }
            let starts = stride(from: 0, to: v.count, by: 2)
            if v.count >= 4, v.count % 2 == 0, sign(0), !(v[0] == 0xAB && v.last == 0xBB),
               starts.allSatisfy({ (0xA1...0xF9).contains(v[$0]) && (plain($0 + 1) || (0xA1...0xFE).contains(v[$0 + 1])) }),
               starts.contains(where: { sign($0) && plain($0 + 1) }) { pairs.formUnion(from...to) }
            from = to + 1
        }
    }
    var native = 0.0, total = 0.0, kana = 0.0, hangul = false
    var highText = ""
    var i = 0
    while i < scalars.count {
        guard high(i) else { i += 1; continue }
        var end = i
        while high(end + 1) { end += 1 }
        let runLength = end - i + 1
        for j in i...end {
            let v = scalars[j].value
            total += 1
            highText.unicodeScalars.append(scalars[j])
            let han = (0x4E00...0x9FFF).contains(v) || (0x3400...0x4DBF).contains(v)
            let fullKana = (0x3040...0x30FF).contains(v)
            let halfKana = (0xFF61...0xFF9F).contains(v)
            let cjkPunct = (0x3000...0x303F).contains(v) || ((0xFF00...0xFFEF).contains(v) && !halfKana)
            // One Chinese character glued to Latin letters ("Br點ke") is
            // what Western text looks like read the wrong way.
            let lone = runLength == 1 && (asciiLetter(j - 1) || asciiLetter(j + 1))
            if fullKana { kana += 1 }
            switch kind {
            case .korean:
                if (0xAC00...0xD7A3).contains(v) {
                    hangul = true
                    // Everyday Korean keeps to the 2,350 common syllables;
                    // Japanese read as Korean lands on the rare ones.
                    native += String(Character(scalars[j])).data(using: eucKR) != nil ? 1 : 0.2
                } else if (0x3131...0x318E).contains(v) {
                    // ㅋㅋ, ㅠㅠ: letters on their own, as chats are written.
                    hangul = true
                    native += 1
                } else if han || cjkPunct { native += lone ? 0.4 : 0.8 }
                // ①, ㎡, “”: symbols in Korean's common set.
                else if String(Character(scalars[j])).data(using: eucKR) != nil { native += 0.8 }
            case .japanese:
                if fullKana || halfKana || han || cjkPunct { native += lone ? 0.5 : 1 }
            case .chinese:
                if han || cjkPunct { native += lone ? 0.5 : 1 }
            case .western:
                // Accents sit inside words, one or two at a time.
                let letter = ((0xC0...0xFF).contains(v) && v != 0xD7 && v != 0xF7)
                    || [0x152, 0x153, 0x160, 0x161, 0x17D, 0x17E, 0x178].contains(v)
                if pairs.contains(j) {}
                else if runLength <= 2, letter, asciiLetter(j - 1) || asciiLetter(j + 1) { native += 1 }
                else if runLength <= 2, westernMarks.contains(v) { native += 1 }
                // m², ½, ß: one sign on its own. Two in a row, as in 1°³,
                // are a Korean or Chinese letter read wrong.
                // ²³¹ follow a letter or digit (m², x³); after a space or a
                // sign they are Chinese read the wrong way (³]©w).
                else if runLength == 1, westernSigns.contains(v),
                        ![0xB2, 0xB3, 0xB9].contains(v) || asciiLetterOrDigit(j - 1) { native += 1 }
                // "Total …………": dots and dashes come in a row.
                else if (i...end).allSatisfy({ [0x2026, 0x2013, 0x2014].contains(scalars[$0].value) }) { native += 1 }
            }
        }
        highText += " "
        i = end + 1
    }
    if total == 0 { return 1 }
    var score = native / total
    switch kind {
    case .western: return score * 2
    case .japanese: score += kana > 0 ? min(0.3, kana / total) : -0.2
    case .korean: if !hangul { score -= 0.3 }
    case .chinese: break
    }
    let recognizer = NLLanguageRecognizer()
    recognizer.processString(highText)
    let guesses = recognizer.languageHypotheses(withMaximum: 30)
    switch kind {
    case .korean: score += guesses[.korean] ?? 0
    case .japanese: score += guesses[.japanese] ?? 0
    default: score += (guesses[.simplifiedChinese] ?? 0) + (guesses[.traditionalChinese] ?? 0)
    }
    return score
}
