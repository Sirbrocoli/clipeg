import AppKit
import SwiftUI
import UniformTypeIdentifiers

/// A file hung from elsewhere that has no picture of its own: its icon, its
/// name and how big it is, on a small card the size of a note. A PDF or a
/// photo shows itself instead (makeThumbnail).
/// A file not there now, deleted or on a disk not plugged in, still gets one
/// with its kind's icon when `missing` is allowed.
@MainActor func fileCard(_ url: URL, maxPixels: Int = Int(320 * Layout.size.scale), missing: Bool = false) -> NSImage? {
    guard missing || FileManager.default.fileExists(atPath: url.path) else { return nil }
    let width: CGFloat = Layout.cardWidth - 14
    let dark = NSApp.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
    let renderer = ImageRenderer(content: FileFace(url: url, width: width)
        .environment(\.colorScheme, dark ? .dark : .light))
    renderer.scale = max(1, CGFloat(maxPixels) / width)
    guard let cg = renderer.cgImage else { return nil }
    return NSImage(cgImage: cg, size: NSSize(width: cg.width, height: cg.height))
}

/// For code that is not on the main actor's books but runs there, as the
/// line does.
func fileThumbnail(_ url: URL, missing: Bool = false) -> NSImage? { MainActor.assumeIsolated { fileCard(url, missing: missing) } }

/// What a file is and how big, for its card: «PDF · 2.4 MB», «Folder».
func fileSummary(_ url: URL) -> String {
    let values = try? url.resourceValues(forKeys: [.isDirectoryKey, .fileSizeKey, .localizedTypeDescriptionKey])
    if values?.isDirectory == true { return values?.localizedTypeDescription ?? "" }
    let kind = url.pathExtension.isEmpty ? (values?.localizedTypeDescription ?? "") : url.pathExtension.uppercased()
    let size = values?.fileSize.map { ByteCountFormatter.string(fromByteCount: Int64($0), countStyle: .file) }
    return [kind, size].compactMap { $0 }.filter { !$0.isEmpty }.joined(separator: " · ")
}

private struct FileFace: View {
    let url: URL
    let width: CGFloat
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        VStack(spacing: 6) {
            Image(nsImage: FileManager.default.fileExists(atPath: url.path)
                  ? NSWorkspace.shared.icon(forFile: url.path)
                  : NSWorkspace.shared.icon(for: UTType(filenameExtension: url.pathExtension) ?? .data))
                .resizable()
                .frame(width: 44, height: 44)
            Text(url.lastPathComponent)
                .font(.system(size: 11, weight: .medium))
                .lineLimit(2)
                .truncationMode(.middle)
                .multilineTextAlignment(.center)
                .foregroundStyle(.primary)
            Text(fileSummary(url))
                .font(.system(size: 9.5))
                .lineLimit(1)
                .foregroundStyle(.secondary)
        }
        .padding(.horizontal, 8)
        .padding(.vertical, 10)
        .frame(width: width, height: (width * 0.72).rounded())
        .background(scheme == .dark ? Color(white: 0.2) : Color.white)
    }
}
