import AppKit

/// The colour of the clothespin on the menu bar icon, chosen under Clothespin
/// color. Red, as on the app icon, until another is picked.
enum PinColor: String, CaseIterable {
    case white, black, blue, purple, green, red

    static let key = "pinColor"
    static var current: PinColor {
        get { UserDefaults.standard.string(forKey: key).flatMap(PinColor.init) ?? .red }
        set { UserDefaults.standard.set(newValue.rawValue, forKey: key) }
    }

    /// Brighter on a dark bar, deeper on a light one. White and black stay so.
    func color(dark: Bool) -> NSColor {
        let hex: Int
        switch self {
        case .white: hex = 0xFFFFFF
        case .black: hex = 0x000000
        case .blue: hex = dark ? 0x409CFF : 0x0A66DB
        case .purple: hex = dark ? 0xC07AFF : 0x853DCC
        case .green: hex = dark ? 0x40D16B : 0x178F3B
        case .red: hex = dark ? 0xFF544A : 0xD62E29
        }
        return Self.srgb(hex)
    }

    /// White on a light bar and black on a dark one would not be seen: only
    /// then a thin grey line goes round the clothespin.
    func edge(dark: Bool) -> NSColor? {
        switch self {
        case .white where !dark: return Self.srgb(0x707070)
        case .black where dark: return Self.srgb(0xB0B0B0)
        default: return nil
        }
    }

    private static func srgb(_ hex: Int) -> NSColor {
        NSColor(srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255,
                blue: CGFloat(hex & 255) / 255, alpha: 1)
    }

    /// CliPeg's mark: the paper in the bar's own colour and the clothespin in
    /// this one. Not a template, which would be one colour: drawn anew for
    /// each appearance, so the paper is white on a dark bar and black on a
    /// light one.
    func mark(paper: NSImage, pin: NSImage) -> NSImage {
        let image = NSImage(size: NSSize(width: 18, height: 18), flipped: false) { rect in
            let dark = NSAppearance.currentDrawing().bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
            func draw(_ layer: NSImage, _ color: NSColor, in place: NSRect) {
                NSImage(size: place.size, flipped: false) { r in
                    layer.draw(in: r)
                    color.setFill()
                    r.fill(using: .sourceIn)
                    return true
                }.draw(in: place)
            }
            let edge = self.edge(dark: dark)
            let width: CGFloat = 0.7
            // A little smaller with the line round it, so none of it is cut off.
            let place = edge == nil ? rect : rect.insetBy(dx: width, dy: width)
            draw(paper, dark ? .white : .black, in: place)
            if let edge {
                for i in 0..<16 {
                    let turn = CGFloat(i) * .pi / 8
                    draw(pin, edge, in: place.offsetBy(dx: width * cos(turn), dy: width * sin(turn)))
                }
            }
            draw(pin, self.color(dark: dark), in: place)
            return true
        }
        image.cacheMode = .never
        return image
    }
}
