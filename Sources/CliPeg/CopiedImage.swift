import AppKit
import ImageIO

/// A picture copied from a web page. Browsers put a still picture made anew
/// on the clipboard, which would hang as a PNG: a moving GIF or WebP stops,
/// and a JPEG photo grows several times over. The picture itself is often
/// there as well: Safari puts it in the styled copy (RTFD) and in the page
/// archive. Chrome puts only its web address, and fetching it from there is
/// a choice of its own, on until turned off.
enum CopiedImage {
    static let gifType = NSPasteboard.PasteboardType("com.compuserve.gif")
    static let webpType = NSPasteboard.PasteboardType("org.webmproject.webp")
    static let rtfdType = NSPasteboard.PasteboardType("com.apple.flat-rtfd")
    static let archiveType = NSPasteboard.PasteboardType("com.apple.webarchive")
    static let sourceType = NSPasteboard.PasteboardType("org.chromium.source-url")

    /// As for any copied image.
    static let maxBytes = 64 * 1024 * 1024
    static let maxPixels = 80_000_000
    /// How long a fetch may take before the still picture hangs instead.
    static let fetchWait: TimeInterval = 10

    /// The kinds kept as they are, by the extension their file gets.
    static let mimeTypes = ["image/gif": "gif", "image/webp": "webp", "image/jpeg": "jpg", "image/jpg": "jpg"]
    /// Web addresses that are fetched, by how they end.
    static let fetchedExtensions: Set<String> = ["gif", "webp", "jpg", "jpeg"]

    /// Fetch the picture from its web address when a browser copied only a
    /// still picture made anew. On until turned off; off, CliPeg sends nothing anywhere.
    static var fetchEnabled: Bool {
        get { UserDefaults.standard.object(forKey: "clipboardFetchImages") == nil || UserDefaults.standard.bool(forKey: "clipboardFetchImages") }
        set { UserDefaults.standard.set(newValue, forKey: "clipboardFetchImages") }
    }

    /// The extension for bytes that are a GIF, a WebP or a JPEG by their
    /// first bytes; nil for anything else.
    static func kind(of data: Data) -> String? {
        let head = [UInt8](data.prefix(12))
        if head.count >= 6, let s = String(bytes: head[0..<6], encoding: .ascii), s == "GIF87a" || s == "GIF89a" { return "gif" }
        if head.count >= 12, head[0..<4] == [0x52, 0x49, 0x46, 0x46], head[8..<12] == [0x57, 0x45, 0x42, 0x50] { return "webp" }
        if head.count >= 3, head[0..<3] == [0xFF, 0xD8, 0xFF] { return "jpg" }
        return nil
    }

    /// Width, height and frame count of a GIF, WebP or JPEG that decodes and
    /// has a sane size; nil for anything else.
    static func measure(_ data: Data) -> (width: Int, height: Int, frames: Int)? {
        guard data.count <= maxBytes, kind(of: data) != nil,
              let source = CGImageSourceCreateWithData(data as CFData, nil),
              CGImageSourceGetCount(source) > 0,
              let props = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
              let w = props[kCGImagePropertyPixelWidth] as? Int, let h = props[kCGImagePropertyPixelHeight] as? Int,
              w > 0, h > 0, w <= maxPixels / h else { return nil }
        return (w, h, CGImageSourceGetCount(source))
    }

    /// Width and height of the still picture that came with it.
    static func size(ofStill data: Data) -> (Int, Int)? {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil),
              let props = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
              let w = props[kCGImagePropertyPixelWidth] as? Int, let h = props[kCGImagePropertyPixelHeight] as? Int
        else { return nil }
        return (w, h)
    }

    /// The picture is the one copied only when it is as wide and as tall as
    /// the still one: a page archive also holds the page's other pictures.
    static func fits(_ image: Data, still: Data) -> Bool {
        guard let m = measure(image), let s = size(ofStill: still) else { return false }
        return m.width == s.0 && m.height == s.1
    }

    /// The picture copied with the extension it hangs with, when the
    /// clipboard holds it: as a GIF, as the one picture attached to the
    /// styled copy that fits, or as the one in the page archive that fits.
    /// Nil when there is none or more than one would do.
    static func original(_ pb: NSPasteboard, still: Data) -> (data: Data, ext: String)? {
        func found(_ data: Data) -> (data: Data, ext: String)? { kind(of: data).map { (data, $0) } }
        for type in [gifType, webpType] {
            if let data = pb.data(forType: type), fits(data, still: still) { return found(data) }
        }
        if let data = pb.data(forType: rtfdType), data.count <= maxBytes,
           let wrapper = FileWrapper(serializedRepresentation: data), let files = wrapper.fileWrappers {
            let pictures = Set(files.values.compactMap(\.regularFileContents).filter { fits($0, still: still) })
            if pictures.count == 1 { return found(pictures.first!) }
        }
        if let data = pb.data(forType: archiveType), data.count <= 4 * maxBytes,
           let archive = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any] {
            let resources = (archive["WebSubresources"] as? [[String: Any]] ?? []) + [archive["WebMainResource"] as? [String: Any] ?? [:]]
            let pictures = Set(resources.compactMap { resource -> Data? in
                guard let mime = (resource["WebResourceMIMEType"] as? String)?.lowercased(), mimeTypes[mime] != nil,
                      let data = resource["WebResourceData"] as? Data, fits(data, still: still) else { return nil }
                return data
            })
            if pictures.count == 1 { return found(pictures.first!) }
        }
        return nil
    }

    /// Where the picture copied lives, when the copy is a single picture:
    /// an http(s) address, or a GIF, WebP or JPEG written into the page.
    static func address(_ pb: NSPasteboard) -> URL? {
        guard let data = pb.data(forType: .html), data.count <= 2_000_000,
              let html = String(data: data, encoding: .utf8) else { return nil }
        let tags = html.ranges(of: try! Regex(#"<img\b[^>]*>"#).ignoresCase())
        guard tags.count == 1,
              let match = html[tags[0]].firstMatch(of: try! Regex(#"\bsrc\s*=\s*(?:"([^"]*)"|'([^']*)')"#).ignoresCase()) else { return nil }
        var src = String(match.output[1].substring ?? match.output[2].substring ?? "")
        for (entity, char) in [("&quot;", "\""), ("&#39;", "'"), ("&lt;", "<"), ("&gt;", ">"), ("&amp;", "&")] {
            src = src.replacingOccurrences(of: entity, with: char)
        }
        src = src.trimmingCharacters(in: .whitespacesAndNewlines)
        if src.hasPrefix("//") { src = "https:" + src }
        if mimeTypes.keys.contains(where: { src.lowercased().hasPrefix("data:" + $0) }) { return URL(string: src) }
        guard let url = URL(string: src), ["http", "https"].contains(url.scheme?.lowercased() ?? "") else { return nil }
        return url
    }

    /// A picture written into the page needs no fetching.
    static func inline(_ url: URL) -> Data? {
        let s = url.absoluteString
        guard mimeTypes.keys.contains(where: { s.lowercased().hasPrefix("data:" + $0) }), let comma = s.firstIndex(of: ","),
              s[..<comma].lowercased().hasSuffix(";base64") else { return nil }
        let body = String(s[s.index(after: comma)...]).removingPercentEncoding ?? ""
        return Data(base64Encoded: body, options: .ignoreUnknownCharacters).flatMap { kind(of: $0) == nil ? nil : $0 }
    }

    /// Whether an address is one fetched when fetching is on.
    static func fetchable(_ url: URL) -> Bool {
        url.scheme != "data" && fetchedExtensions.contains(url.pathExtension.lowercased())
    }

    /// Fetches the picture, sending no cookies and keeping nothing. Calls
    /// back on the main thread with the picture, or nil when it did not come
    /// in time, was not a GIF, WebP or JPEG, or was too large.
    static func fetch(_ url: URL, page: URL?, done: @escaping @MainActor (Data?) -> Void) {
        let config = URLSessionConfiguration.ephemeral
        config.httpShouldSetCookies = false
        config.httpCookieAcceptPolicy = .never
        config.urlCache = nil
        config.timeoutIntervalForRequest = fetchWait
        config.timeoutIntervalForResource = fetchWait
        let session = URLSession(configuration: config)
        var request = URLRequest(url: url)
        request.setValue("image/gif,image/webp,image/jpeg,image/*;q=0.8", forHTTPHeaderField: "Accept")
        // Some sites give their pictures only to their own pages, as they did in the browser.
        if let page, let scheme = page.scheme, let host = page.host {
            request.setValue("\(scheme)://\(host)/", forHTTPHeaderField: "Referer")
        }
        session.dataTask(with: request) { data, response, error in
            session.finishTasksAndInvalidate()
            let ok = (response as? HTTPURLResponse).map { (200..<300).contains($0.statusCode) } ?? false
            let picture = ok && error == nil ? data.flatMap { measure($0) == nil ? nil : $0 } : nil
            if picture == nil { log.notice("A copied picture could not be fetched: \(error?.localizedDescription ?? "not a GIF, WebP or JPEG")") }
            DispatchQueue.main.async { done(picture) }
        }.resume()
    }

    /// A moving WebP or any GIF goes as itself when copied from the line:
    /// its first frame as a PNG would be what apps paste, and it would stop.
    static func copiedAsItself(_ url: URL) -> (data: Data, type: NSPasteboard.PasteboardType)? {
        switch url.pathExtension.lowercased() {
        case "gif":
            return (try? Data(contentsOf: url, options: .mappedIfSafe)).map { ($0, gifType) }
        case "webp":
            guard let data = try? Data(contentsOf: url, options: .mappedIfSafe), (measure(data)?.frames ?? 0) > 1 else { return nil }
            return (data, webpType)
        default:
            return nil
        }
    }
}
