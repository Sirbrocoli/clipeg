import SwiftUI
import UniformTypeIdentifiers

/// A photo dragged along the line takes a new place on it. While it moves
/// over the line, the others make room where it would go; dropped there, it
/// stays. Carried off the line, the line goes back to how it was and the
/// drag carries on to an app, a folder or the Trash as before.
///
/// Only a drag that started on this line is taken: files dragged in from
/// elsewhere pass by.
struct LineReorder: DropDelegate {
    let line: Line
    let width: CGFloat
    let count: Int
    let visible: Int
    let scroll: CGFloat
    let pinned: Int

    /// How near an edge, and for how long, before a long line moves along.
    static let edge: CGFloat = 40
    static let dwell: TimeInterval = 0.3

    /// Types every photo, note, link and password drags with.
    static let types: [UTType] = [.fileURL, .utf8PlainText, .plainText]

    func validateDrop(info: DropInfo) -> Bool {
        line.draggingID != nil && !line.isSearching
    }

    func dropEntered(info: DropInfo) {
        follow(info)
    }

    func dropUpdated(info: DropInfo) -> DropProposal? {
        guard validateDrop(info: info) else { return DropProposal(operation: .forbidden) }
        follow(info)
        return DropProposal(operation: .move)
    }

    func dropExited(info: DropInfo) {
        EdgeScroll.shared.stop()
        line.endReorder(keep: false)
    }

    func performDrop(info: DropInfo) -> Bool {
        EdgeScroll.shared.stop()
        guard validateDrop(info: info) else { return false }
        follow(info)
        line.endReorder(keep: true)
        return true
    }

    /// The place nearest the pointer, among the places photos hang at now.
    private func follow(_ info: DropInfo) {
        guard let id = line.draggingID, count > 0 else { return }
        let x = info.location.x
        let slot = (0..<count).min {
            abs(Layout.x(index: $0, count: count, width: width, visible: visible, scroll: scroll, pinned: pinned) - x)
                < abs(Layout.x(index: $1, count: count, width: width, visible: visible, scroll: scroll, pinned: pinned) - x)
        } ?? 0
        line.reorder(id, to: slot)
        EdgeScroll.shared.update(line: line, x: x, width: width, scrolls: Line.keepOnLine != nil && count > visible)
    }
}

/// Held near either end of a line longer than the screen, the line moves
/// along a step at a time: left brings older photos in, right newer ones.
@MainActor final class EdgeScroll {
    static let shared = EdgeScroll()
    private var since: Date?
    private var timer: Timer?
    private var direction: CGFloat = 0
    private weak var line: Line?

    func update(line: Line, x: CGFloat, width: CGFloat, scrolls: Bool) {
        let dir: CGFloat = !scrolls ? 0 : x < LineReorder.edge ? 1 : x > width - LineReorder.edge ? -1 : 0
        guard dir != 0 else { stop(); return }
        self.line = line
        if dir != direction { direction = dir; since = Date() }
        guard timer == nil else { return }
        let t = Timer(timeInterval: 1.0 / 30, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.tick() }
        }
        RunLoop.main.add(t, forMode: .common)
        timer = t
    }

    private func tick() {
        guard let line, let since, Date().timeIntervalSince(since) >= LineReorder.dwell else { return }
        line.scroll(by: direction * Layout.spacing / 10)
    }

    func stop() {
        timer?.invalidate()
        timer = nil
        since = nil
        direction = 0
    }
}
