import AppKit

/// The menu bar icon's tip, drawn by CliPeg. The one macOS shows can come up
/// after the pointer has left the icon, wherever the pointer is by then, and
/// nothing closes it any more. This one looks where the pointer is before it
/// shows and ten times a second while it is up, so it cannot be left behind.
@MainActor
final class StatusTip: NSResponder {
    /// What it says; changes at once while it shows.
    var text = "" {
        didSet {
            guard text != oldValue else { return }
            button?.setAccessibilityHelp(text)
            if panel.isVisible { layOut() }
        }
    }

    static let delay: TimeInterval = 0.7

    private weak var button: NSStatusBarButton?
    private let icon: () -> NSRect?
    private let pointer: () -> NSPoint
    private let pressed: () -> Bool
    private let panel: NSPanel
    private let plate = TipPlate()
    private var timer: Timer?
    private var zone = NSRect.zero
    private var since = Date.distantPast
    /// Clicked: quiet until the pointer comes to the icon again.
    private var quiet = false

    /// The closures are there for the test, which has no pointer to move.
    init(_ button: NSStatusBarButton?,
         icon: (() -> NSRect?)? = nil,
         pointer: @escaping () -> NSPoint = { NSEvent.mouseLocation },
         pressed: @escaping () -> Bool = { NSEvent.pressedMouseButtons != 0 }) {
        self.button = button
        self.icon = icon ?? { [weak button] in button?.window?.frame }
        self.pointer = pointer
        self.pressed = pressed
        panel = NSPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        super.init()
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.level = .popUpMenu
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        panel.ignoresMouseEvents = true
        panel.collectionBehavior = [.canJoinAllSpaces, .transient, .ignoresCycle, .fullScreenAuxiliary]
        panel.contentView = plate
        // The words are the button's help already.
        panel.setAccessibilityElement(false)
        button?.toolTip = nil
        button?.addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseEnteredAndExited, .mouseMoved, .activeAlways, .inVisibleRect],
                                               owner: self, userInfo: nil))
    }

    required init?(coder: NSCoder) { nil }

    override func mouseEntered(with event: NSEvent) { entered() }
    override func mouseMoved(with event: NSEvent) { if timer == nil, !quiet { entered() } }
    override func mouseExited(with event: NSEvent) { quiet = false; close() }

    /// The menu opened: the tip would lie over it.
    func menuOpened() {
        quiet = true
        close()
    }

    func entered() {
        close()
        quiet = false
        guard let zone = zoneUnderPointer() else { return }
        self.zone = zone
        since = Date()
        let timer = Timer(timeInterval: 0.1, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.look() }
        }
        self.timer = timer
        // Also while a menu or a drag holds the main loop.
        RunLoop.main.add(timer, forMode: .common)
    }

    private func look() {
        guard zone.contains(pointer()) else { close(); return }
        if pressed() { menuOpened(); return }
        if !panel.isVisible, Date().timeIntervalSince(since) >= Self.delay, !text.isEmpty {
            layOut()
            panel.orderFrontRegardless()
        }
    }

    private func close() {
        timer?.invalidate()
        timer = nil
        if panel.isVisible { panel.orderOut(nil) }
    }

    /// The icon, if the pointer is on it. The menu bar of another screen has
    /// a copy of the icon that the window does not tell about: there, the
    /// piece of the menu bar around the pointer.
    private func zoneUnderPointer() -> NSRect? {
        guard let icon = icon() else { return nil }
        let at = pointer()
        // The very edge of the screen counts too.
        let own = icon.insetBy(dx: -1, dy: -1)
        if own.contains(at) { return own }
        guard let screen = NSScreen.screens.first(where: { $0.frame.insetBy(dx: 0, dy: -1).contains(at) }),
              !screen.frame.intersects(icon), at.y >= screen.frame.maxY - icon.height else { return nil }
        return NSRect(x: at.x - icon.width / 2, y: screen.frame.maxY - icon.height, width: icon.width, height: icon.height + 1)
    }

    /// Right under the icon, kept on its screen.
    private func layOut() {
        plate.text = text
        let size = plate.fittingSize
        let bounds = NSScreen.screens.first { $0.frame.intersects(zone) }?.frame ?? zone
        let x = min(max(zone.midX - size.width / 2, bounds.minX + 6), max(bounds.minX + 6, bounds.maxX - size.width - 6))
        panel.setFrame(NSRect(x: x.rounded(), y: (zone.minY - 4 - size.height).rounded(), width: size.width, height: size.height), display: true)
        panel.invalidateShadow()
    }

    /// Only for the test: where it shows now.
    var shownForTest: NSRect? { panel.isVisible ? panel.frame : nil }
}

/// A small plain plate with the words.
private final class TipPlate: NSView {
    var text = "" { didSet { needsDisplay = true } }

    private static let pad = NSSize(width: 8, height: 5)

    private var words: NSAttributedString {
        // Centred, as the plate is under the icon.
        let style = NSMutableParagraphStyle()
        style.alignment = .center
        return NSAttributedString(string: text, attributes: [.font: NSFont.toolTipsFont(ofSize: 0), .foregroundColor: NSColor.labelColor,
                                                             .paragraphStyle: style])
    }

    private var wordsSize: NSSize {
        let s = words.boundingRect(with: NSSize(width: 320, height: 1000), options: [.usesLineFragmentOrigin, .usesFontLeading]).size
        return NSSize(width: ceil(s.width), height: ceil(s.height))
    }

    override var fittingSize: NSSize {
        NSSize(width: wordsSize.width + 2 * Self.pad.width, height: wordsSize.height + 2 * Self.pad.height)
    }

    override var isFlipped: Bool { true }

    override func viewDidChangeEffectiveAppearance() { needsDisplay = true }

    override func draw(_ dirtyRect: NSRect) {
        let dark = effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
        let path = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: 5, yRadius: 5)
        (dark ? NSColor(white: 0.17, alpha: 1) : NSColor(white: 0.99, alpha: 1)).setFill()
        path.fill()
        (dark ? NSColor(white: 1, alpha: 0.14) : NSColor(white: 0, alpha: 0.14)).setStroke()
        path.lineWidth = 0.5
        path.stroke()
        words.draw(with: NSRect(origin: NSPoint(x: Self.pad.width, y: Self.pad.height), size: wordsSize),
                   options: [.usesLineFragmentOrigin, .usesFontLeading])
    }
}
