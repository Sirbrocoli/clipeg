import AppKit

/// What a notice is about, by its round icon on the left.
enum NoticeKind {
    /// Something you asked for did not happen: orange, a sound, a shake.
    case failed
    /// Finished: green.
    case done
    /// Worth knowing: blue.
    case info
}

/// Every notice of CliPeg in one place: right under its menu bar icon, or
/// in the top right corner when the icon is hidden. Always the same width,
/// on a plain panel that reads the same on any desktop picture. Stays six
/// seconds or longer for more words, while the pointer is on it; a click
/// closes it. A new notice takes the place of the one before.
@MainActor
final class Notice {
    private static var current: Notice?

    /// Where the menu bar icon is, set by the app.
    static var anchor: (() -> NSRect?)?

    private let panel: NSPanel
    private var closeWork: DispatchWorkItem?
    private let seconds: Double

    static func show(_ kind: NoticeKind, _ title: String, _ rest: String = "") {
        current?.close(animated: false)
        let notice = Notice(kind, title, rest)
        current = notice
        notice.present()
    }

    private init(_ kind: NoticeKind, _ title: String, _ rest: String) {
        let view = NoticeView(kind: kind, title: title, rest: rest)
        let size = NSSize(width: NoticeLayout.width, height: view.boxHeight)
        panel = NSPanel(contentRect: NSRect(origin: .zero, size: size),
                        styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.level = .statusBar
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        panel.collectionBehavior = [.canJoinAllSpaces, .transient, .ignoresCycle, .fullScreenAuxiliary]
        panel.contentView = view
        panel.setAccessibilityRole(.popover)
        panel.setAccessibilityLabel(rest.isEmpty ? title : title + ". " + rest)
        let words = (title + rest).count
        seconds = min(12, 6 + Double(max(0, words - 60)) * 0.05)
        self.kind = kind
        view.onClick = { [weak self] in self?.close(animated: true) }
        view.onHover = { [weak self] inside in
            guard let self else { return }
            if inside { self.closeWork?.cancel() } else { self.closeLater(after: 2) }
        }
    }

    private let kind: NoticeKind

    /// Right under the icon, its right edge kept on the screen; the top
    /// right corner of the screen with the pointer when the icon is hidden.
    private func frame() -> NSRect {
        let size = panel.frame.size
        if let icon = Self.anchor?(), let screen = NSScreen.screens.first(where: { $0.frame.intersects(icon) }) {
            let visible = screen.visibleFrame
            let x = min(max(icon.midX - size.width / 2, visible.minX + 8), visible.maxX - size.width - 8)
            return NSRect(x: x, y: icon.minY - 6 - size.height, width: size.width, height: size.height)
        }
        let screen = LinePanel.screenUnderPointer() ?? NSScreen.main ?? NSScreen.screens[0]
        let visible = screen.visibleFrame
        return NSRect(x: visible.maxX - size.width - 10, y: visible.maxY - 6 - size.height,
                      width: size.width, height: size.height)
    }

    private func present() {
        let end = frame()
        let still = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        // Unfolds from the icon: a little higher and see-through first.
        panel.setFrame(still ? end : end.offsetBy(dx: 0, dy: 8), display: false)
        panel.alphaValue = 0
        panel.orderFrontRegardless()
        if kind == .failed { NSSound.beep() }
        NSAnimationContext.runAnimationGroup({ context in
            context.duration = 0.25
            context.timingFunction = CAMediaTimingFunction(name: .easeOut)
            panel.animator().alphaValue = 1
            panel.animator().setFrame(end, display: true)
        }, completionHandler: { [weak self] in
            MainActor.assumeIsolated {
                guard let self, self.kind == .failed, !still else { return }
                self.shake(end)
            }
        })
        closeLater(after: seconds)
    }

    /// Once to the left and right: something did not happen.
    private func shake(_ end: NSRect) {
        let steps: [CGFloat] = [-6, 5, -3, 0]
        func step(_ i: Int) {
            guard i < steps.count, Self.current === self else { return }
            NSAnimationContext.runAnimationGroup({ context in
                context.duration = 0.06
                panel.animator().setFrame(end.offsetBy(dx: steps[i], dy: 0), display: true)
            }, completionHandler: { MainActor.assumeIsolated { step(i + 1) } })
        }
        step(0)
    }

    private func closeLater(after delay: Double) {
        closeWork?.cancel()
        let work = DispatchWorkItem { [weak self] in
            MainActor.assumeIsolated { self?.close(animated: true) }
        }
        closeWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: work)
    }

    private func close(animated: Bool) {
        closeWork?.cancel()
        if Self.current === self { Self.current = nil }
        guard animated else { panel.orderOut(nil); return }
        NSAnimationContext.runAnimationGroup({ context in
            context.duration = 0.2
            panel.animator().alphaValue = 0
        }, completionHandler: { [panel] in panel.orderOut(nil) })
    }

    /// Only for the self-test: what is shown now.
    static var shownForTest: (title: String, frame: NSRect)? {
        guard let current, current.panel.isVisible,
              let view = current.panel.contentView as? NoticeView else { return nil }
        return (view.title, current.panel.frame)
    }
}

/// The panel itself: a rounded plain plate, a round icon, the words.
private final class NoticeView: NSView {
    let kind: NoticeKind
    let title: String
    let rest: String
    var onClick: (() -> Void)?
    var onHover: ((Bool) -> Void)?

    init(kind: NoticeKind, title: String, rest: String) {
        self.kind = kind
        self.title = title
        self.rest = rest
        super.init(frame: .zero)
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseEnteredAndExited, .activeAlways, .inVisibleRect],
                                       owner: self, userInfo: nil))
    }

    required init?(coder: NSCoder) { fatalError() }

    var boxHeight: CGFloat {
        NoticeLayout.boxHeight(NoticeLayout.blocks(title: title, rest: rest, titleColor: .labelColor, bodyColor: .labelColor))
    }

    private var dark: Bool { effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua }

    override var isFlipped: Bool { true }

    override func viewDidChangeEffectiveAppearance() { needsDisplay = true }

    override func draw(_ dirtyRect: NSRect) {
        let box = bounds.insetBy(dx: 0.5, dy: 0.5)
        let path = NSBezierPath(roundedRect: box, xRadius: 12, yRadius: 12)
        // Plain, not glass: the same contrast on a dark or a bright desktop.
        (dark ? NSColor(white: 0.17, alpha: 1) : NSColor(white: 0.99, alpha: 1)).setFill()
        path.fill()
        (dark ? NSColor(white: 1, alpha: 0.14) : NSColor(white: 0, alpha: 0.14)).setStroke()
        path.lineWidth = 0.5
        path.stroke()

        let circle = NSRect(x: NoticeLayout.padX, y: NoticeLayout.padY, width: NoticeLayout.icon, height: NoticeLayout.icon)
        let (color, symbol): (NSColor, String) = switch kind {
        case .failed: (.systemOrange, "exclamationmark")
        case .done: (.systemGreen, "checkmark")
        case .info: (.systemBlue, "info")
        }
        color.setFill()
        NSBezierPath(ovalIn: circle).fill()
        if let image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)?
            .withSymbolConfiguration(.init(pointSize: 14, weight: .bold).applying(.init(paletteColors: [.white]))) {
            let s = image.size
            image.draw(in: NSRect(x: circle.midX - s.width / 2, y: circle.midY - s.height / 2, width: s.width, height: s.height),
                       from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
        }

        let first = dark ? NSColor(white: 0.96, alpha: 1) : NSColor(white: 0.08, alpha: 1)
        let second = dark ? NSColor(white: 0.80, alpha: 1) : NSColor(white: 0.28, alpha: 1)
        let x = circle.maxX + NoticeLayout.gap
        var y = NoticeLayout.padY
        for block in NoticeLayout.blocks(title: title, rest: rest, titleColor: first, bodyColor: second) {
            y += block.gapBefore
            block.text.draw(with: NSRect(x: x, y: y, width: block.width, height: block.height),
                            options: [.usesLineFragmentOrigin, .usesFontLeading])
            y += block.height
        }
    }

    override func mouseDown(with event: NSEvent) { onClick?() }
    override func mouseEntered(with event: NSEvent) { onHover?(true) }
    override func mouseExited(with event: NSEvent) { onHover?(false) }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}
