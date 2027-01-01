import AppKit

/// The menu bar icons one can pick from. Each is drawn in code as an 18 pt
/// template image (black on clear), so the menu bar tints it for light and
/// dark bars. `filled` is the "hanging copied images" state, as the shirt of
/// the original was.
enum StatusIconStyle: String, CaseIterable {
    case mark, pin, paper, pinPaper, line, shirt

    static let key = "statusIcon"
    /// Always CliPeg's mark (from 0.2.4): the drawn ones are no longer offered.
    static var current: StatusIconStyle {
        get { .mark }
        set { UserDefaults.standard.set(newValue.rawValue, forKey: key) }
    }

    func image(filled: Bool) -> NSImage? {
        // CliPeg's own mark, the same whether or not copies hang: the paper in
        // the menu bar's own colour and the clothespin in the one picked.
        if self == .mark {
            guard let paper = Bundle.main.image(forResource: "StatusIcon"),
                  let pin = Bundle.main.image(forResource: "StatusPin") else { return nil }
            return PinColor.current.mark(paper: paper, pin: pin)
        }
        if self == .shirt {
            let image = NSImage(systemSymbolName: filled ? "tshirt.fill" : "tshirt",
                                accessibilityDescription: nil)
            image?.isTemplate = true
            return image
        }
        let image = NSImage(size: NSSize(width: 18, height: 18), flipped: false) { _ in
            let sketch = Sketch(filled: filled)
            switch self {
            case .pin: sketch.pin(centerX: 9, bottom: 1, height: 16)
            case .paper: sketch.foldedPaper()
            case .pinPaper:
                sketch.sheet(NSRect(x: 2.5, y: 1, width: 13, height: 10), radius: 1.2)
                sketch.pin(centerX: 9.2, bottom: 6, height: 11.5)
            case .line: sketch.clothesline()
            case .shirt, .mark: break
            }
            return true
        }
        image.isTemplate = true
        return image
    }
}

/// Draws parts back to front: each part first clears what is under it, so an
/// outline drawn over another stays clean instead of crossing it.
private struct Sketch {
    let filled: Bool
    let stroke: CGFloat = 1.3

    private func clear(_ path: NSBezierPath) {
        NSGraphicsContext.current?.compositingOperation = .clear
        path.fill()
        NSGraphicsContext.current?.compositingOperation = .sourceOver
    }

    /// One closed shape. `shape(inset)` gives it shrunk by `inset`.
    private func part(_ shape: (CGFloat) -> NSBezierPath, alpha: CGFloat = 1) {
        // A thin gap around each part keeps it apart from what is behind.
        let gap = shape(-0.8)
        clear(gap)
        NSColor.black.withAlphaComponent(alpha).setFill()
        shape(0).fill()
        if !filled { clear(shape(stroke)) }
    }

    private func rounded(_ rect: NSRect, _ radius: CGFloat, turn degrees: CGFloat = 0,
                         about pivot: NSPoint = .zero) -> (CGFloat) -> NSBezierPath {
        { inset in
            let r = rect.insetBy(dx: inset, dy: inset)
            let path = NSBezierPath(roundedRect: r, xRadius: max(radius - inset, 0.2),
                                    yRadius: max(radius - inset, 0.2))
            if degrees != 0 {
                let t = NSAffineTransform()
                t.translateX(by: pivot.x, yBy: pivot.y)
                t.rotate(byDegrees: degrees)
                t.translateX(by: -pivot.x, yBy: -pivot.y)
                path.transform(using: t as AffineTransform)
            }
            return path
        }
    }

    /// A clothespin like the app icon: one leg upright, the other leaning
    /// open, a wire spring where they cross.
    func pin(centerX x: CGFloat, bottom y: CGFloat, height h: CGFloat) {
        let w = h * 0.27
        let pivot = NSPoint(x: x, y: y + h * 0.36)
        let leaning = NSRect(x: x - w * 0.1, y: y + h * 0.16, width: w, height: h * 0.84)
        part(rounded(leaning, w / 2, turn: -24, about: pivot))
        part(rounded(NSRect(x: x - w * 0.95, y: y, width: w, height: h), w / 2))
        // The spring: a small ring through both legs.
        let d = h * 0.2
        let ring = NSBezierPath(ovalIn: NSRect(x: pivot.x - d / 2, y: pivot.y - d / 2, width: d, height: d))
        NSGraphicsContext.current?.compositingOperation = .clear
        ring.lineWidth = 2.6
        ring.stroke()
        NSGraphicsContext.current?.compositingOperation = .sourceOver
        NSColor.black.setStroke()
        ring.lineWidth = 1.1
        ring.stroke()
    }

    func sheet(_ rect: NSRect, radius: CGFloat) {
        part(rounded(rect, radius))
    }

    /// A sheet with its top corner folded down.
    func foldedPaper() {
        let ear: CGFloat = 5.5
        let page: (CGFloat) -> NSBezierPath = { i in
            let p = NSBezierPath()
            p.move(to: NSPoint(x: 3 + i, y: 1.2 + i))
            p.line(to: NSPoint(x: 15 - i, y: 1.2 + i))
            p.line(to: NSPoint(x: 15 - i, y: 16.8 - ear - i * 0.4))
            p.line(to: NSPoint(x: 15 - ear - i * 0.4, y: 16.8 - i))
            p.line(to: NSPoint(x: 3 + i, y: 16.8 - i))
            p.close(); p.lineJoinStyle = .round
            return p
        }
        let flap: (CGFloat) -> NSBezierPath = { i in
            let p = NSBezierPath()
            p.move(to: NSPoint(x: 15 - ear + i, y: 16.8 - i * 2.4))
            p.line(to: NSPoint(x: 15 - ear + i, y: 16.8 - ear + i))
            p.line(to: NSPoint(x: 15 - i * 2.4, y: 16.8 - ear + i))
            p.close()
            return p
        }
        part(page)
        part(flap, alpha: filled ? 0.5 : 1)
    }

    /// A sagging line with two sheets pegged on it.
    func clothesline() {
        sheet(NSRect(x: 1.8, y: 2.5, width: 6.4, height: 10.2), radius: 1)
        sheet(NSRect(x: 9.8, y: 4, width: 6.4, height: 8.6), radius: 1)
        let line = NSBezierPath()
        line.move(to: NSPoint(x: 0.5, y: 15.8))
        line.curve(to: NSPoint(x: 17.5, y: 15.8), controlPoint1: NSPoint(x: 6, y: 11.2),
                   controlPoint2: NSPoint(x: 12, y: 11.2))
        NSColor.black.setStroke()
        line.lineWidth = 1.25
        line.lineCapStyle = .round
        line.stroke()
        // Two small pegs where the sheets meet the line.
        for x in [5.0, 13.0] as [CGFloat] {
            let peg = NSBezierPath(roundedRect: NSRect(x: x - 0.9, y: 10.8, width: 1.8, height: 3.6),
                                   xRadius: 0.9, yRadius: 0.9)
            NSGraphicsContext.current?.compositingOperation = .clear
            NSBezierPath(roundedRect: NSRect(x: x - 1.5, y: 10.2, width: 3, height: 4.8),
                         xRadius: 1.4, yRadius: 1.4).fill()
            NSGraphicsContext.current?.compositingOperation = .sourceOver
            NSColor.black.setFill()
            peg.fill()
        }
    }
}

/// 「Menu bar icon ▸」: CliPeg's mark and the five drawn icons, each shown as it looks, the current
/// one ticked. Picking one changes the menu bar at once.
@MainActor
func statusIconMenuItem(refresh: @escaping () -> Void) -> NSMenuItem {
    let names: [(StatusIconStyle, String)] = [
        (.mark, "CliPeg"), (.pin, L("Clothespin")), (.paper, L("Folded paper")), (.pinPaper, L("Pegged paper")),
        (.line, L("Clothesline")), (.shirt, L("T-shirt")),
    ]
    let item = NSMenuItem(title: L("Menu bar icon"), action: nil, keyEquivalent: "")
    let menu = NSMenu()
    for (style, name) in names {
        let choice = ClosureMenuItem(name) {
            StatusIconStyle.current = style
            refresh()
        }
        choice.image = style.image(filled: false)
        choice.state = StatusIconStyle.current == style ? .on : .off
        if StatusIconStyle.current == style { item.attributedTitle = greyedRight(L("Menu bar icon"), name) }
        menu.addItem(choice)
    }
    item.submenu = menu
    return item
}

/// 「Clothespin color ▸」: six colours, each shown as the icon will look, the
/// current one ticked. Picking one changes the menu bar at once.
@MainActor
func pinColorMenuItem(refresh: @escaping () -> Void) -> NSMenuItem {
    let names: [(PinColor, String)] = [
        (.white, L("White")), (.black, L("Black")), (.blue, L("Blue")),
        (.purple, L("Purple")), (.green, L("Green")), (.red, L("Red")),
    ]
    let item = NSMenuItem(title: L("Clothespin color"), action: nil, keyEquivalent: "")
    let menu = NSMenu()
    for (color, name) in names {
        let choice = ClosureMenuItem(name) {
            PinColor.current = color
            refresh()
        }
        if let paper = Bundle.main.image(forResource: "StatusIcon"), let pin = Bundle.main.image(forResource: "StatusPin") {
            choice.image = color.mark(paper: paper, pin: pin)
        }
        choice.state = PinColor.current == color ? .on : .off
        if PinColor.current == color { item.attributedTitle = greyedRight(L("Clothespin color"), name) }
        menu.addItem(choice)
    }
    item.submenu = menu
    return item
}
