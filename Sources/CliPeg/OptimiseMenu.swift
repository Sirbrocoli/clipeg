import AppKit
import SwiftUI

// MARK: A photo's menu

/// Compress again, stronger, smaller or as WebP, or put the original back.
/// Nothing for notes, passwords and files CliPeg cannot compress.
@MainActor
func optimiseMenuItems(_ line: Line, _ id: UUID) -> [NSMenuItem] {
    guard let item = line.items.first(where: { $0.id == id && !$0.falling }), !item.isSecret else { return [] }
    let result = OptimiseLog.shared.result(id, item.url)
    guard Optimiser.kind(of: item.url) != nil || result != nil else { return [] }
    let working = OptimiseLog.shared.working.contains(id)
    let level = result?.level ?? OptimiseLevel.current
    var items: [NSMenuItem] = [.separator()]

    if working {
        let busy = NSMenuItem(title: L("Compressing…"), action: nil, keyEquivalent: "")
        busy.isEnabled = false
        let stop = ClosureMenuItem(L("Stop compressing")) { OptimiseLog.shared.stop(id) }
        stop.toolTip = item.isRecording ? L("The recording on the line is unchanged.") : L("The picture on the line is unchanged.")
        return items + [busy, stop]
    }
    if level != .strong {
        // Halved or WebP stays so: only the strength changes.
        let shape = result?.transform ?? OptimiseTransform.none
        let stronger = ClosureMenuItem(L("Compress more strongly")) { line.reoptimise(id, level: .strong, transform: shape) }
        stronger.toolTip = L("Smaller, with a loss you may see when you zoom in")
        items.append(stronger)
    }
    if result?.transform != .halve {
        let half = ClosureMenuItem(L("Half the width and height")) { line.reoptimise(id, level: level, transform: .halve) }
        half.toolTip = L("A quarter of the pixels, for a much smaller file")
        items.append(half)
    }
    if !item.isRecording && result?.transform != .webp {
        let webp = ClosureMenuItem(L("Convert to WebP")) { line.reoptimise(id, level: level, transform: .webp) }
        webp.toolTip = L("Smaller than PNG or JPEG, but some apps cannot open it")
        items.append(webp)
    }
    if let result, result.canRestore {
        let restore = ClosureMenuItem(L("Restore original")) { line.restoreOriginal(id) }
        restore.toolTip = String(format: L("Originals are kept for %d days"), Optimiser.keepDays)
        items.append(restore)
    }
    return items
}

// MARK: The menu bar

/// The Compress section, laid out as the rest of the menu: a choice among
/// several sits in a submenu, with the current value greyed on the right.
@MainActor
func compressMenuItems() -> [NSMenuItem] {
    var items: [NSMenuItem] = [.separator(), .sectionHeader(title: L("Compress"))]
    let levels: [(OptimiseLevel, String, String, String)] = [
        (.light, L("Light (lossless)"), L("Light"), L("The same pixels, smaller files")),
        (.normal, L("Normal (hard to tell apart)"), L("Normal"), L("Hard to tell apart from the original")),
        (.strong, L("Strong (smaller)"), L("Strong"), L("Smaller, with a loss you may see when you zoom in")),
    ]
    let strength = NSMenuItem(title: L("Strength"), action: nil, keyEquivalent: "")
    let menu = NSMenu()
    for (level, title, short, tip) in levels {
        let item = ClosureMenuItem(title) { OptimiseLevel.current = level }
        item.state = OptimiseLevel.current == level ? .on : .off
        item.toolTip = tip
        menu.addItem(item)
        if OptimiseLevel.current == level { strength.attributedTitle = greyedRight(L("Strength"), short) }
    }
    strength.submenu = menu
    items.append(strength)

    let originals = ClosureMenuItem(L("Open originals folder")) {
        try? FileManager.default.createDirectory(at: Optimiser.backupRoot, withIntermediateDirectories: true)
        NSWorkspace.shared.open(Optimiser.backupRoot)
    }
    originals.toolTip = String(format: L("Originals are kept for %d days"), Optimiser.keepDays)
    items.append(originals)

    if OptimiseSettings.isPaused, let until = OptimiseSettings.pausedUntil {
        let resume = ClosureMenuItem(L("Resume compressing")) { OptimiseSettings.pausedUntil = nil }
        if until < .distantFuture.addingTimeInterval(-86_400) {
            let f = DateFormatter()
            f.timeStyle = .short
            f.dateStyle = .none
            resume.attributedTitle = greyedRight(L("Resume compressing"), String(format: L("Paused until %@"), f.string(from: until)))
        }
        items.append(resume)
    } else {
        let pause = NSMenuItem(title: L("Pause compressing"), action: nil, keyEquivalent: "")
        let menu = NSMenu()
        menu.addItem(ClosureMenuItem(L("For an hour")) { OptimiseSettings.pausedUntil = Date().addingTimeInterval(3600) })
        menu.addItem(ClosureMenuItem(L("Until turned back on")) { OptimiseSettings.pausedUntil = .distantFuture })
        pause.submenu = menu
        pause.toolTip = L("New screenshots and copies hang as they are")
        items.append(pause)
    }
    items += batchMenuItems()
    return items
}

/// A title with its value greyed on the right, as the rest of the menu shows
/// a current choice.
@MainActor
func greyedRight(_ title: String, _ value: String) -> NSAttributedString {
    let font = NSFont.menuFont(ofSize: 0)
    let width = (title as NSString).size(withAttributes: [.font: font]).width
        + (value as NSString).size(withAttributes: [.font: font]).width + 32
    let style = NSMutableParagraphStyle()
    style.tabStops = [NSTextTab(textAlignment: .right, location: max(190, ceil(width)))]
    let text = NSMutableAttributedString(string: title + "\t", attributes: [.font: font, .paragraphStyle: style])
    text.append(NSAttributedString(string: value, attributes: [.font: font, .paragraphStyle: style,
                                                               .foregroundColor: NSColor.secondaryLabelColor]))
    return text
}

// MARK: The badge

/// The corner of a compressed photo: how much smaller it is, and on hover
/// the sizes before and after. A small spinner while it is being compressed.
/// It steps aside while Copied or a ⌘ number shows below, and says less on a
/// narrow photo so the photo stays the main thing.
struct OptimiseBadge: View {
    let id: UUID
    let url: URL
    let hovering: Bool
    /// Copied or a number shows at the bottom of the card.
    let hidden: Bool
    /// The width of the photo, in points.
    let width: CGFloat
    /// Its height: a low one shows the circle alone.
    var height: CGFloat = .infinity
    @ObservedObject private var log = OptimiseLog.shared

    var body: some View {
        Group {
            if log.working.contains(id), let fraction = log.progress[id] {
                // A recording: a circle filling up, and how far in words
                // when the photo is wide enough.
                HStack(spacing: 4) {
                    if width >= 60 && height >= 40 {
                        Text("\(Int((fraction * 100).rounded(.down)))%")
                            .font(.system(size: 10, weight: .semibold).monospacedDigit())
                            .padding(.leading, 4)
                    }
                    FillingCircle(fraction: fraction, side: circleSide)
                }
                .glassFrame(capsule: true)
                .animation(.linear(duration: 0.5), value: fraction)
            } else if log.working.contains(id) {
                ProgressView()
                    .controlSize(.mini)
                    .frame(width: 18, height: 18)
                    .glassFrame(circle: true)
            } else if let note = log.notes[id] {
                let small = note == .alreadyDone || note == .notWorthIt
                if small && width >= 60 {
                    ViewThatFits(in: .horizontal) {
                        badge(L("Already small"))
                        mark(small)
                    }
                    .frame(maxWidth: width - 10, alignment: .trailing)
                } else {
                    // A failure is a mark only: the notice says what and why.
                    mark(small)
                }
            } else if let r = log.result(id, url), r.changed {
                // Longest first; a narrow photo or a long language gets the
                // next shorter one instead of a badge wider than the photo.
                ViewThatFits(in: .horizontal) {
                    ForEach(texts(r), id: \.self) { badge($0) }
                }
                .frame(maxWidth: width - 10, alignment: .trailing)
            }
        }
        .padding(tiny ? 0.5 : width < 60 ? 3 : 5)
        .opacity(hidden ? 0 : 1)
        .allowsHitTesting(false)
        .animation(.easeOut(duration: 0.15), value: hidden)
        .animation(.easeOut(duration: 0.15), value: hovering)
        .animation(.easeOut(duration: 0.2), value: log.result(id, url)?.newBytes)
    }

    /// A tick for already small; an orange "!" for a failure.
    @ViewBuilder private func mark(_ small: Bool) -> some View {
        if small {
            Image(systemName: "checkmark")
                .font(.system(size: 9, weight: .bold))
                .frame(width: 18, height: 18)
                .glassFrame(circle: true)
        } else {
            Image(systemName: "exclamationmark")
                .font(.system(size: 10, weight: .bold))
                .foregroundStyle(.white)
                .frame(width: 18, height: 18)
                .background(Circle().fill(Color.orange))
        }
    }

    /// A photo too small for the usual corner.
    private var tiny: Bool { min(width, height) < 30 }

    /// The circle as big as the photo allows, at least 12 points.
    private var circleSide: CGFloat { max(12, min(18, min(width, height) - 1)) }

    /// On hover: both sizes (and "lossless"), then the new size, then the
    /// percentage, longest first; the badge shows the first that fits.
    private func texts(_ r: OptimiseResult) -> [String] {
        let percent = Self.percent(r)
        guard hovering, width >= 60 else { return [percent] }
        let both = "\(Self.bytes(r.oldBytes)) → \(Self.bytes(r.newBytes))"
        let lossless = " · " + L("lossless")
        var all = r.guarded ? [both + lossless, both] : [both]
        all += [Self.bytes(r.newBytes), percent]
        return all
    }

    private func badge(_ text: String) -> some View {
        Text(text)
            .font(.system(size: 10, weight: .semibold).monospacedDigit())
            .foregroundStyle(.primary)
            .lineLimit(1)
            .fixedSize()
            .padding(.horizontal, width < 60 ? 5 : 7)
            .padding(.vertical, 3)
            .glassFrame(capsule: true)
            .transition(.opacity)
    }

    /// −81 %, or +4 % for a file that grew on becoming a JPEG.
    static func percent(_ r: OptimiseResult) -> String {
        let p = Int((r.saving * 100).rounded())
        return p >= 0 ? "−\(p)%" : "+\(-p)%"
    }

    static func bytes(_ n: Int) -> String {
        ByteCountFormatter.string(fromByteCount: Int64(n), countStyle: .file)
    }
}

/// A ring that fills clockwise from the top as the work goes.
struct FillingCircle: View {
    let fraction: Double
    var side: CGFloat = 18

    var body: some View {
        ZStack {
            Circle().stroke(Color.primary.opacity(0.25), lineWidth: 2)
            Circle()
                .trim(from: 0, to: max(0.02, min(1, fraction)))
                .stroke(Color.primary, style: StrokeStyle(lineWidth: 2, lineCap: .round))
                .rotationEffect(.degrees(-90))
        }
        .padding(side / 6)
        .frame(width: side, height: side)
    }
}
