// Draws the download buttons at the top of the README, at 2x.
//   mac.png         Clothespin Red, white Apple logo (light and dark pages)
//   windows.png     Deep Navy, white window logo (light page)
//   windows-dark.png  white, Navy words (dark page, where Navy would vanish)
// Usage: swift scripts/make-readme-buttons.swift [language]
// Writes to assets/readme/<language>/. Both buttons get the same width.
import AppKit

let language = CommandLine.arguments.dropFirst().first ?? "en"
let outDir = "assets/readme/\(language)"

let words: [String: [String]] = [
    // mac title, mac line, windows title, windows line
    "en": ["Download for macOS", "Apple silicon · macOS 14+", "Download for Windows", "Windows 10, 11 · No install"],
    "ko": ["macOS용 내려받기", "Apple silicon · macOS 14 이상", "Windows용 내려받기", "Windows 10, 11 · 설치 없음"],
]
guard let w = words[language] else { fatalError("No words for \(language)") }

func rgb(_ hex: Int) -> NSColor {
    NSColor(srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255, blue: CGFloat(hex & 255) / 255, alpha: 1)
}
let red = rgb(0xE53935), navy = rgb(0x1B263B)

let height: CGFloat = 64, radius: CGFloat = 14, padLeft: CGFloat = 22, icon: CGFloat = 26, gap: CGFloat = 14, padRight: CGFloat = 24
let scale: CGFloat = 2
func title(_ s: String, _ c: NSColor) -> NSAttributedString {
    NSAttributedString(string: s, attributes: [.font: NSFont.systemFont(ofSize: 17, weight: .bold), .foregroundColor: c])
}
func line(_ s: String, _ c: NSColor) -> NSAttributedString {
    NSAttributedString(string: s, attributes: [.font: NSFont.systemFont(ofSize: 12, weight: .medium), .foregroundColor: c.withAlphaComponent(0.82)])
}
let textWidth = [w[0], w[2]].map { title($0, .white).size().width }.max()!
let lineWidth = [w[1], w[3]].map { line($0, .white).size().width }.max()!
let width = ceil(padLeft + icon + gap + max(textWidth, lineWidth) + padRight)

enum Logo { case apple, window }

func button(_ logo: Logo, _ top: String, _ bottom: String, fill: NSColor, ink: NSColor, border: NSColor?, file: String) {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(width * scale), pixelsHigh: Int(height * scale),
                               bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                               colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    rep.size = NSSize(width: width, height: height)
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    let r = NSRect(x: 0, y: 0, width: width, height: height)
    let shape = NSBezierPath(roundedRect: r.insetBy(dx: 0.5, dy: 0.5), xRadius: radius, yRadius: radius)
    fill.setFill(); shape.fill()
    if let border { border.setStroke(); shape.lineWidth = 1; shape.stroke() }
    let iconRect = NSRect(x: padLeft, y: (height - icon) / 2, width: icon, height: icon)
    switch logo {
    case .apple:
        let config = NSImage.SymbolConfiguration(pointSize: 24, weight: .semibold).applying(.init(paletteColors: [ink]))
        let s = NSImage(systemSymbolName: "apple.logo", accessibilityDescription: nil)!.withSymbolConfiguration(config)!
        s.draw(in: NSRect(x: iconRect.midX - s.size.width / 2, y: iconRect.midY - s.size.height / 2 + 1, width: s.size.width, height: s.size.height))
    case .window:
        ink.setFill()
        let pane: CGFloat = 11.5, between: CGFloat = 2
        let x0 = iconRect.midX - pane - between / 2, y0 = iconRect.midY - pane - between / 2
        for dx in 0..<2 { for dy in 0..<2 {
            NSRect(x: x0 + CGFloat(dx) * (pane + between), y: y0 + CGFloat(dy) * (pane + between), width: pane, height: pane).fill()
        } }
    }
    let tx = padLeft + icon + gap
    let t = title(top, ink), l = line(bottom, ink)
    let block = t.size().height + 1 + l.size().height
    let y0 = (height - block) / 2
    l.draw(at: NSPoint(x: tx, y: y0))
    t.draw(at: NSPoint(x: tx, y: y0 + l.size().height + 1))
    NSGraphicsContext.restoreGraphicsState()
    try! FileManager.default.createDirectory(atPath: outDir, withIntermediateDirectories: true)
    try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: "\(outDir)/\(file)"))
}

button(.apple, w[0], w[1], fill: red, ink: .white, border: nil, file: "mac.png")
button(.window, w[2], w[3], fill: navy, ink: .white, border: nil, file: "windows.png")
button(.window, w[2], w[3], fill: .white, ink: navy, border: nil, file: "windows-dark.png")
print("\(outDir): \(Int(width))×\(Int(height))")

// The word CliPeg under the photo at the end, twice the size of the text
// around it (32 points, GitHub text is 16), in GitHub's text colours.
func word(_ ink: NSColor, _ file: String) {
    let s = NSAttributedString(string: "CliPeg", attributes: [.font: NSFont.systemFont(ofSize: 32, weight: .semibold), .foregroundColor: ink])
    let size = s.size(), ww = ceil(size.width), hh = ceil(size.height)
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(ww * scale), pixelsHigh: Int(hh * scale),
                               bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                               colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    rep.size = NSSize(width: ww, height: hh)
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    s.draw(at: .zero)
    NSGraphicsContext.restoreGraphicsState()
    try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: "assets/readme/\(file)"))
    print("\(file): \(Int(ww))×\(Int(hh))")
}
if language == "en" {
    word(rgb(0x1F2328), "clipeg.png")
    word(rgb(0xF0F6FC), "clipeg-dark.png")
}
