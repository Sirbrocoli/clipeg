// Renders the README's moving picture: a screenshot is taken, the garland
// slides down with it, the new photo gets lighter (a spinner, then −81 %),
// the pointer shows the sizes before and after, a click copies it, and the
// garland tucks away again. Drawn, not recorded, so no one's desktop shows.
// The garland, photos, pointer and Copied label come from make-readme-art.swift
// (Tendedero's README art); the badge follows OptimiseBadge.
// Usage: swift scripts/make-readme-demo.swift [language] [folder]
//   writes <folder>/demo-light.gif and demo-dark.gif (folder: assets/readme/<language>),
//   then: gifsicle -O3 --lossy=30 -b <each gif>
import AppKit
import ImageIO
import UniformTypeIdentifiers

let language = CommandLine.arguments.dropFirst().first ?? "en"
let outDir = CommandLine.arguments.dropFirst(2).first ?? "assets/readme/\(language)"
try! FileManager.default.createDirectory(atPath: outDir, withIntermediateDirectories: true)
let copiedWord = ["en": "Copied", "ko": "복사됨"][language] ?? "Copied"
func T(_ english: String) -> String { english == "Copied" ? copiedWord : english }

func color(_ r: CGFloat, _ g: CGFloat, _ b: CGFloat, _ a: CGFloat = 1) -> NSColor {
    NSColor(srgbRed: r / 255, green: g / 255, blue: b / 255, alpha: a)
}

// MARK: Themes

struct Theme {
    let name: String
    let page: NSColor          // README background behind everything
    let ink: NSColor
    let secondaryInk: NSColor
    let wallpaper: [NSColor]
    let glow: NSColor
    let menuBar: NSColor
    let menuInk: NSColor
    let line: NSColor
    let glassFill: NSColor
    let edgeTop: NSColor
    let edgeBottom: NSColor
    let shadow: NSColor
    let tile: NSColor
    let tileInk: NSColor
    let tagline: [NSColor]     // the website's title gradient
}

let light = Theme(
    name: "light",
    page: color(255, 255, 255), ink: color(29, 29, 31), secondaryInk: color(110, 110, 115),
    wallpaper: [color(214, 224, 255), color(232, 222, 252), color(255, 226, 222)],
    glow: color(255, 255, 255, 0.35),
    menuBar: color(255, 255, 255, 0.55), menuInk: color(30, 32, 48, 0.5),
    line: color(120, 124, 145), glassFill: color(255, 255, 255, 0.5),
    edgeTop: color(255, 255, 255, 0.95), edgeBottom: color(255, 255, 255, 0.35),
    shadow: color(40, 40, 80, 0.22),
    tile: color(245, 245, 247), tileInk: color(29, 29, 31),
    tagline: [color(157, 75, 255), color(228, 91, 208), color(255, 138, 91)])

let dark = Theme(
    name: "dark",
    page: color(13, 17, 23), ink: color(245, 245, 247), secondaryInk: color(161, 161, 166),
    wallpaper: [color(22, 26, 52), color(40, 30, 72), color(70, 36, 70)],
    glow: color(140, 120, 255, 0.22),
    menuBar: color(20, 20, 30, 0.55), menuInk: color(255, 255, 255, 0.5),
    line: color(150, 154, 175), glassFill: color(255, 255, 255, 0.12),
    edgeTop: color(255, 255, 255, 0.45), edgeBottom: color(255, 255, 255, 0.08),
    shadow: color(0, 0, 0, 0.5),
    tile: color(28, 28, 30), tileInk: color(245, 245, 247),
    tagline: [color(181, 123, 255), color(240, 112, 216), color(255, 160, 112)])

// MARK: Canvas

func makeBitmap(_ w: CGFloat, _ h: CGFloat, scale: CGFloat) -> NSBitmapImageRep {
    NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(w * scale), pixelsHigh: Int(h * scale),
                     bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                     colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
}

func draw(_ rep: NSBitmapImageRep, scale: CGFloat, _ body: (CGContext) -> Void) {
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    let ctx = NSGraphicsContext.current!.cgContext
    ctx.scaleBy(x: scale, y: scale)
    body(ctx)
    NSGraphicsContext.restoreGraphicsState()
}

func savePNG(_ rep: NSBitmapImageRep, _ path: String) {
    try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: path))
}

func shadow(_ t: Theme, _ alpha: CGFloat, blur: CGFloat, y: CGFloat) {
    let s = NSShadow()
    s.shadowColor = t.shadow.withAlphaComponent(t.shadow.alphaComponent * alpha)
    s.shadowBlurRadius = blur
    s.shadowOffset = NSSize(width: 0, height: y)
    s.set()
}

func text(_ string: String, size: CGFloat, weight: NSFont.Weight, color: NSColor,
          tracking: CGFloat = 0, centerX: CGFloat, baselineY: CGFloat, rounded: Bool = false) {
    var font = NSFont.systemFont(ofSize: size, weight: weight)
    if rounded, let d = font.fontDescriptor.withDesign(.rounded) { font = NSFont(descriptor: d, size: size) ?? font }
    let attrs: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: color, .kern: tracking]
    let s = NSAttributedString(string: string, attributes: attrs)
    let w = s.size().width
    s.draw(at: NSPoint(x: centerX - w / 2, y: baselineY + font.descender))
}

func leftText(_ string: String, size: CGFloat, weight: NSFont.Weight, color: NSColor,
              tracking: CGFloat = 0, x: CGFloat, baselineY: CGFloat, maxWidth: CGFloat = .infinity) {
    let font = NSFont.systemFont(ofSize: size, weight: weight)
    let s = NSAttributedString(string: string, attributes: [.font: font, .foregroundColor: color, .kern: tracking])
    if s.size().width > maxWidth { fatalError("\"\(string)\" is too long: \(Int(s.size().width)) of \(Int(maxWidth)) points") }
    s.draw(at: NSPoint(x: x, y: baselineY + font.descender))
}

/// Text filled with a horizontal gradient, through a mask of the glyphs.
func gradientText(_ string: String, size: CGFloat, weight: NSFont.Weight, colors: [NSColor], tracking: CGFloat,
                  centerX: CGFloat, baselineY: CGFloat, canvas: NSSize, scale: CGFloat, ctx: CGContext) {
    let font = NSFont.systemFont(ofSize: size, weight: weight)
    let s = NSAttributedString(string: string, attributes: [.font: font, .foregroundColor: NSColor.white, .kern: tracking])
    let w = s.size().width
    let mask = CGContext(data: nil, width: Int(canvas.width * scale), height: Int(canvas.height * scale), bitsPerComponent: 8,
                         bytesPerRow: 0, space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue)!
    mask.scaleBy(x: scale, y: scale)
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(cgContext: mask, flipped: false)
    s.draw(at: NSPoint(x: centerX - w / 2, y: baselineY + font.descender))
    NSGraphicsContext.restoreGraphicsState()
    ctx.saveGState()
    ctx.clip(to: NSRect(origin: .zero, size: canvas), mask: mask.makeImage()!)
    NSGradient(colors: colors, atLocations: [0, 0.55, 1], colorSpace: .sRGB)!
        .draw(in: NSRect(x: centerX - w / 2, y: baselineY - size * 0.4, width: w, height: size * 1.4), angle: 0)
    ctx.restoreGState()
}

func textWidth(_ string: String, size: CGFloat, weight: NSFont.Weight) -> CGFloat {
    NSAttributedString(string: string, attributes: [.font: NSFont.systemFont(ofSize: size, weight: weight)]).size().width
}

// MARK: The scene

struct Frame { let x: CGFloat; let w: CGFloat; let h: CGFloat; let tilt: CGFloat; let kind: Int }

struct SceneState {
    var reveal: CGFloat = 1            // 0 tucked away, 1 down
    var swing: [CGFloat] = [0, 0, 0]   // extra degrees per photo
    var cursor: NSPoint? = nil
    var hover: Int? = nil
    var pressed: CGFloat = 0
    var copied: CGFloat = 0            // 0...1 opacity of the Copied label
    var badges: [String?] = [nil, nil, nil]   // the corner badge per photo
    var badgeAlpha: [CGFloat] = [1, 1, 1]
    var spin: [CGFloat?] = [nil, nil, nil]    // a spinner's angle while compressing
    var appear: [CGFloat] = [1, 1, 1]         // 0...1 a photo arriving on the line
    var backdrop: ((CGContext, CGFloat, CGFloat) -> Void)? = nil   // the desktop under the line
    var overlay: ((CGContext, CGFloat, CGFloat) -> Void)? = nil    // above everything but the pointer
}

func drawScene(_ ctx: CGContext, _ t: Theme, rect: NSRect, frames: [Frame], state: SceneState, cornerRadius: CGFloat) {
    ctx.saveGState()
    let W = rect.width, H = rect.height
    ctx.translateBy(x: rect.minX, y: rect.minY)
    let canvas = NSRect(x: 0, y: 0, width: W, height: H)
    NSBezierPath(roundedRect: canvas, xRadius: cornerRadius, yRadius: cornerRadius).addClip()

    NSGradient(colors: t.wallpaper, atLocations: [0, 0.55, 1], colorSpace: .sRGB)!.draw(in: canvas, angle: -35)
    NSGradient(colors: [t.glow, t.glow.withAlphaComponent(0)])!
        .draw(fromCenter: NSPoint(x: W * 0.5, y: H * 0.45), radius: 0,
              toCenter: NSPoint(x: W * 0.5, y: H * 0.45), radius: W * 0.6, options: [])
    state.backdrop?(ctx, W, H)

    let barH: CGFloat = 26
    // The line lives under the menu bar and slides out from beneath it.
    let hidden: CGFloat = 260
    let dy = (1 - state.reveal) * hidden
    let top = H - barH - 20 + dy
    let sag: CGFloat = 22
    func lineY(_ x: CGFloat) -> CGFloat { let f = x / W; return top - 4 * sag * f * (1 - f) }

    ctx.saveGState()
    NSRect(x: 0, y: 0, width: W, height: H - barH).clip()
    let linePath = NSBezierPath()
    linePath.move(to: NSPoint(x: -10, y: top))
    let c = NSPoint(x: W / 2, y: top - 2 * sag)
    linePath.curve(to: NSPoint(x: W + 10, y: top),
                   controlPoint1: NSPoint(x: -10 + (c.x + 10) * 2 / 3, y: top + (c.y - top) * 2 / 3),
                   controlPoint2: NSPoint(x: W + 10 + (c.x - W - 10) * 2 / 3, y: top + (c.y - top) * 2 / 3))
    ctx.saveGState(); shadow(t, 0.8, blur: 3, y: -2)
    linePath.lineWidth = 1.8; t.line.setStroke(); linePath.stroke()
    ctx.restoreGState()

    for (i, f) in frames.enumerated() {
        let hover = state.hover == i
        let a = state.appear[i]
        if a <= 0 { continue }
        let scale: CGFloat = (hover ? (1.03 - 0.06 * state.pressed) : 1) * (0.6 + 0.4 * a)
        ctx.saveGState()
        ctx.setAlpha(min(1, a * 1.5))
        ctx.translateBy(x: f.x, y: lineY(f.x) + 7)
        ctx.rotate(by: (f.tilt + state.swing[i]) * .pi / 180)
        ctx.scaleBy(x: scale, y: scale)
        drawGlassPhoto(ctx, t, w: f.w, h: f.h, kind: f.kind, lift: hover)
        let corner = NSPoint(x: f.w / 2 - 4.5 - 5, y: -f.h + 4.5 + 5)
        if let angle = state.spin[i] { drawSpinner(ctx, t, corner: corner, angle: angle) }
        else if let b = state.badges[i], !(hover && state.copied > 0) {
            drawBadge(ctx, t, b, corner: corner, alpha: state.badgeAlpha[i])
        }
        if hover && state.copied > 0 {
            drawCopied(ctx, t, y: -f.h - 18, alpha: state.copied)
        }
        ctx.restoreGState()
    }
    ctx.restoreGState()

    // Menu bar on top of everything.
    t.menuBar.setFill()
    NSRect(x: 0, y: H - barH, width: W, height: barH).fill()
    t.menuInk.setFill()
    NSBezierPath(ovalIn: NSRect(x: 18, y: H - barH / 2 - 5, width: 10, height: 10)).fill()
    for (i, w) in [CGFloat(46), 32, 28, 40, 34].enumerated() {
        let x = 42 + CGFloat(i) * 52
        NSBezierPath(roundedRect: NSRect(x: x, y: H - barH / 2 - 3.5, width: w, height: 7), xRadius: 3.5, yRadius: 3.5).fill()
    }
    for i in 0..<4 {
        NSBezierPath(roundedRect: NSRect(x: W - 34 - CGFloat(i) * 30, y: H - barH / 2 - 5, width: 16, height: 10), xRadius: 3, yRadius: 3).fill()
    }

    state.overlay?(ctx, W, H)
    if let p = state.cursor { drawCursor(ctx, t, at: NSPoint(x: p.x, y: min(p.y, H - 1))) }
    ctx.restoreGState()
}

func drawGlassPhoto(_ ctx: CGContext, _ t: Theme, w: CGFloat, h: CGFloat, kind: Int, lift: Bool) {
    let radius: CGFloat = 16, inset: CGFloat = 4.5
    let frame = NSRect(x: -w / 2, y: -h, width: w, height: h)
    let path = NSBezierPath(roundedRect: frame, xRadius: radius, yRadius: radius)
    ctx.saveGState(); shadow(t, lift ? 1.3 : 1, blur: lift ? 30 : 22, y: lift ? -16 : -12)
    t.glassFill.setFill(); path.fill()
    ctx.restoreGState()

    let photo = frame.insetBy(dx: inset, dy: inset)
    ctx.saveGState()
    NSBezierPath(roundedRect: photo, xRadius: radius - inset, yRadius: radius - inset).addClip()
    drawContent(kind, photo)
    ctx.restoreGState()

    ctx.saveGState()
    let ring = NSBezierPath(roundedRect: frame, xRadius: radius, yRadius: radius)
    ring.append(NSBezierPath(roundedRect: frame.insetBy(dx: 1, dy: 1), xRadius: radius - 1, yRadius: radius - 1))
    ring.windingRule = .evenOdd
    ring.addClip()
    NSGradient(colors: [t.edgeTop, t.edgeBottom])!.draw(in: frame, angle: -90)
    ctx.restoreGState()

    let clip = NSRect(x: -4.5, y: -15, width: 9, height: 25)
    let clipPath = NSBezierPath(roundedRect: clip, xRadius: 3.5, yRadius: 3.5)
    ctx.saveGState(); shadow(t, 0.9, blur: 3, y: -1.5)
    color(200, 200, 205).setFill(); clipPath.fill()
    ctx.restoreGState()
    NSGradient(colors: [color(178, 179, 186), color(238, 239, 243), color(209, 210, 216), color(158, 159, 166)],
               atLocations: [0, 0.35, 0.65, 1], colorSpace: .sRGB)!.draw(in: clipPath, angle: 0)
    color(30, 30, 40, 0.35).setFill()
    NSBezierPath(roundedRect: NSRect(x: -2.5, y: -0.7, width: 5, height: 1.4), xRadius: 0.7, yRadius: 0.7).fill()
}

func drawContent(_ kind: Int, _ r: NSRect) {
    switch kind {
    case 0:
        color(250, 250, 252).setFill(); r.fill()
        let bar = NSRect(x: r.minX, y: r.maxY - 20, width: r.width, height: 20)
        color(236, 237, 242).setFill(); bar.fill()
        for (i, c) in [color(255, 95, 87), color(254, 188, 46), color(40, 200, 64)].enumerated() {
            c.setFill()
            NSBezierPath(ovalIn: NSRect(x: r.minX + 8 + CGFloat(i) * 11, y: bar.midY - 3, width: 6.5, height: 6.5)).fill()
        }
        color(98, 120, 255).setFill()
        NSBezierPath(roundedRect: NSRect(x: r.minX + 12, y: bar.minY - 24, width: r.width * 0.45, height: 9), xRadius: 3, yRadius: 3).fill()
        color(214, 217, 226).setFill()
        for i in 0..<6 {
            let y = bar.minY - 42 - CGFloat(i) * 14
            if y < r.minY + 8 { break }
            let w = r.width * [0.8, 0.62, 0.72, 0.5, 0.66, 0.58][i]
            NSBezierPath(roundedRect: NSRect(x: r.minX + 12, y: y, width: w, height: 5.5), xRadius: 2.75, yRadius: 2.75).fill()
        }
    case 1:
        NSGradient(colors: [color(255, 156, 96), color(255, 108, 132), color(118, 88, 204)])!.draw(in: r, angle: 90)
        color(255, 232, 166).setFill()
        let s = r.height * 0.26
        NSBezierPath(ovalIn: NSRect(x: r.midX - s / 2, y: r.minY + r.height * 0.3, width: s, height: s)).fill()
        let hills = NSBezierPath()
        hills.move(to: NSPoint(x: r.minX, y: r.minY + r.height * 0.3))
        hills.curve(to: NSPoint(x: r.maxX, y: r.minY + r.height * 0.2),
                    controlPoint1: NSPoint(x: r.minX + r.width * 0.3, y: r.minY + r.height * 0.55),
                    controlPoint2: NSPoint(x: r.minX + r.width * 0.62, y: r.minY + r.height * 0.05))
        hills.line(to: NSPoint(x: r.maxX, y: r.minY)); hills.line(to: NSPoint(x: r.minX, y: r.minY)); hills.close()
        color(66, 48, 128).setFill(); hills.fill()
    case 3:
        // A note: a sheet from Notes, its yellow band and perforation, a
        // title, a few lines and a link.
        color(255, 255, 255).setFill(); r.fill()
        let band = NSRect(x: r.minX, y: r.maxY - 16, width: r.width, height: 16)
        NSGradient(colors: [color(255, 226, 125), color(248, 201, 60)])!.draw(in: band, angle: -90)
        color(199, 194, 180).setFill()
        var x = r.minX + 10
        while x < r.maxX - 10 {
            NSBezierPath(ovalIn: NSRect(x: x, y: band.minY - 6, width: 2.4, height: 2.4)).fill()
            x += 6
        }
        color(40, 40, 46).setFill()
        NSBezierPath(roundedRect: NSRect(x: r.minX + 14, y: band.minY - 26, width: r.width * 0.55, height: 9), xRadius: 4, yRadius: 4).fill()
        color(170, 172, 180).setFill()
        var y = band.minY - 44
        for w in [0.78, 0.66, 0.72, 0.58, 0.7, 0.44] where y > r.minY + 30 {
            NSBezierPath(roundedRect: NSRect(x: r.minX + 14, y: y, width: r.width * w, height: 5.5), xRadius: 2.75, yRadius: 2.75).fill()
            y -= 14
        }
        // A link, in the yellow Notes uses, right under the words.
        color(201, 154, 0).setFill()
        NSBezierPath(roundedRect: NSRect(x: r.minX + 14, y: y - 4, width: r.width * 0.34, height: 5.5), xRadius: 2.75, yRadius: 2.75).fill()
    default:
        color(24, 26, 36).setFill(); r.fill()
        let bars: [CGFloat] = [0.35, 0.55, 0.42, 0.7, 0.6, 0.85, 0.74]
        let bw = (r.width - 36) / CGFloat(bars.count)
        for (i, v) in bars.enumerated() {
            (i == bars.count - 2 ? color(120, 140, 255) : color(120, 140, 255, 0.45)).setFill()
            NSBezierPath(roundedRect: NSRect(x: r.minX + 18 + CGFloat(i) * bw + 3, y: r.minY + 16,
                                             width: bw - 6, height: (r.height - 42) * v), xRadius: 3, yRadius: 3).fill()
        }
        color(255, 255, 255, 0.7).setFill()
        NSBezierPath(roundedRect: NSRect(x: r.minX + 18, y: r.maxY - 18, width: 54, height: 5.5), xRadius: 2.75, yRadius: 2.75).fill()
    }
}

func drawCopied(_ ctx: CGContext, _ t: Theme, y: CGFloat, alpha: CGFloat) {
    let label = "\u{2713}  " + T("Copied")
    // Wide enough for the English label; longer words widen the pill.
    let w = max(84, (textWidth(label, size: 11.5, weight: .semibold) + 26).rounded(.up)), h: CGFloat = 24
    let r = NSRect(x: -w / 2, y: y - h / 2 + (1 - alpha) * 4, width: w, height: h)
    let p = NSBezierPath(roundedRect: r, xRadius: h / 2, yRadius: h / 2)
    ctx.saveGState()
    ctx.setAlpha(alpha)
    ctx.saveGState(); shadow(t, 0.8, blur: 10, y: -4)
    (t.name == "light" ? color(255, 255, 255, 0.92) : color(50, 50, 60, 0.92)).setFill(); p.fill()
    ctx.restoreGState()
    text(label, size: 11.5, weight: .semibold, color: t.ink, centerX: 0, baselineY: r.midY - 4)
    ctx.restoreGState()
}

func drawCursor(_ ctx: CGContext, _ t: Theme, at p: NSPoint) {
    let a = NSBezierPath()
    a.move(to: p)
    a.line(to: NSPoint(x: p.x, y: p.y - 20))
    a.line(to: NSPoint(x: p.x + 5, y: p.y - 15.5))
    a.line(to: NSPoint(x: p.x + 8.6, y: p.y - 23.5))
    a.line(to: NSPoint(x: p.x + 11.8, y: p.y - 22.1))
    a.line(to: NSPoint(x: p.x + 8.2, y: p.y - 14.1))
    a.line(to: NSPoint(x: p.x + 14.5, y: p.y - 14.1))
    a.close()
    ctx.saveGState(); shadow(t, 0.9, blur: 3, y: -1.5)
    NSColor.black.setFill(); a.fill()
    ctx.restoreGState()
    a.lineWidth = 1.3; NSColor.white.setStroke(); a.stroke()
}

// MARK: Hero
func easeInOut(_ x: CGFloat) -> CGFloat { let x = max(0, min(1, x)); return x * x * (3 - 2 * x) }
func lerp(_ a: CGFloat, _ b: CGFloat, _ x: CGFloat) -> CGFloat { a + (b - a) * x }
func lerp(_ a: NSPoint, _ b: NSPoint, _ x: CGFloat) -> NSPoint { NSPoint(x: lerp(a.x, b.x, x), y: lerp(a.y, b.y, x)) }

// MARK: The badge (OptimiseBadge: semibold in a glass capsule, bottom right;
// drawn larger than the app's 10 pt so it reads at README width)

func glassCapsule(_ t: Theme, _ r: NSRect) {
    let p = NSBezierPath(roundedRect: r, xRadius: r.height / 2, yRadius: r.height / 2)
    NSGraphicsContext.saveGraphicsState(); shadow(t, 0.5, blur: 4, y: -1)
    (t.name == "light" ? color(255, 255, 255, 0.82) : color(44, 44, 54, 0.82)).setFill(); p.fill()
    NSGraphicsContext.restoreGraphicsState()
    p.lineWidth = 0.6; t.edgeTop.withAlphaComponent(0.6).setStroke(); p.stroke()
}

func drawBadge(_ ctx: CGContext, _ t: Theme, _ label: String, corner: NSPoint, alpha: CGFloat) {
    let font = NSFont.monospacedDigitSystemFont(ofSize: 13.5, weight: .semibold)
    let s = NSAttributedString(string: label, attributes: [.font: font, .foregroundColor: t.ink])
    let w = s.size().width + 18, h: CGFloat = 25
    let r = NSRect(x: corner.x - w, y: corner.y, width: w, height: h)
    ctx.saveGState(); ctx.setAlpha(alpha)
    glassCapsule(t, r)
    s.draw(at: NSPoint(x: r.minX + 9, y: r.midY - s.size().height / 2))
    ctx.restoreGState()
}

func drawSpinner(_ ctx: CGContext, _ t: Theme, corner: NSPoint, angle: CGFloat) {
    let r = NSRect(x: corner.x - 25, y: corner.y, width: 25, height: 25)
    glassCapsule(t, r)
    for k in 0..<8 {
        let a = angle - CGFloat(k) * .pi / 4
        let c = NSPoint(x: r.midX, y: r.midY)
        let p = NSBezierPath()
        p.move(to: NSPoint(x: c.x + cos(a) * 4.5, y: c.y + sin(a) * 4.5))
        p.line(to: NSPoint(x: c.x + cos(a) * 8.5, y: c.y + sin(a) * 8.5))
        p.lineWidth = 2; p.lineCapStyle = .round
        t.ink.withAlphaComponent(1 - CGFloat(k) * 0.11).setStroke(); p.stroke()
    }
}

// MARK: The desktop: one window, then the ⇧⌘4 selection over it

let window = NSRect(x: 330, y: 52, width: 300, height: 196)

func drawWindow(_ ctx: CGContext, _ t: Theme) {
    let path = NSBezierPath(roundedRect: window, xRadius: 10, yRadius: 10)
    ctx.saveGState(); shadow(t, 1, blur: 24, y: -10)
    color(250, 250, 252).setFill(); path.fill()
    ctx.restoreGState()
    ctx.saveGState(); path.addClip(); drawContent(0, window); ctx.restoreGState()
}

func drawCrosshair(_ p: NSPoint) {
    let c = NSBezierPath()
    c.move(to: NSPoint(x: p.x - 9, y: p.y)); c.line(to: NSPoint(x: p.x + 9, y: p.y))
    c.move(to: NSPoint(x: p.x, y: p.y - 9)); c.line(to: NSPoint(x: p.x, y: p.y + 9))
    c.lineWidth = 3.2; NSColor.white.setStroke(); c.stroke()
    c.lineWidth = 1.4; NSColor.black.setStroke(); c.stroke()
}

// MARK: The loop

func demo(_ t: Theme) {
    let W: CGFloat = 960, H: CGFloat = 400, s: CGFloat = 1.25   // 1200 × 500 pixels
    let fps: CGFloat = 25, duration: CGFloat = 7.9
    // A note, a photo, and on the right (where new ones go) the screenshot.
    let frames = [Frame(x: 250, w: 200, h: 140, tilt: 2.5, kind: 3),
                  Frame(x: 480, w: 220, h: 150, tilt: -1.2, kind: 1),
                  Frame(x: 712, w: 210, h: 137, tilt: 2, kind: 0)]
    let rest = NSPoint(x: 760, y: 120)
    let from = NSPoint(x: window.minX - 6, y: window.maxY + 6), to = NSPoint(x: window.maxX + 6, y: window.minY - 6)
    let onPhoto = NSPoint(x: 700, y: 262), away = NSPoint(x: 840, y: 90)

    let url = URL(fileURLWithPath: "\(outDir)/demo-\(t.name).gif")
    let count = Int(fps * duration)
    let dest = CGImageDestinationCreateWithURL(url as CFURL, UTType.gif.identifier as CFString, count, nil)!
    CGImageDestinationSetProperties(dest, [kCGImagePropertyGIFDictionary: [kCGImagePropertyGIFLoopCount: 0]] as CFDictionary)
    let frameProps = [kCGImagePropertyGIFDictionary: [kCGImagePropertyGIFDelayTime: 1 / fps,
                                                      kCGImagePropertyGIFUnclampedDelayTime: 1 / fps]] as CFDictionary

    for i in 0..<count {
        let time = CGFloat(i) / fps
        var st = SceneState(reveal: 0)
        var cross: NSPoint? = nil
        var selection: NSRect? = nil
        var flash: CGFloat = 0

        // ⇧⌘4: the pointer turns into a crosshair and drags over the window.
        if time < 0.4 { st.cursor = rest }
        else if time < 0.95 { st.cursor = lerp(rest, from, easeInOut((time - 0.4) / 0.55)) }
        else if time < 1.85 {
            let p = lerp(from, to, easeInOut((time - 1.0) / 0.8))
            cross = p
            if time >= 1.0 { selection = NSRect(x: from.x, y: p.y, width: p.x - from.x, height: from.y - p.y) }
        }
        else if time < 2.4 { st.cursor = to }
        else if time < 3.5 { st.cursor = lerp(to, onPhoto, easeInOut((time - 2.4) / 1.1)) }
        else if time < 6.3 { st.cursor = onPhoto }
        else { st.cursor = lerp(onPhoto, away, easeInOut((time - 6.3) / 0.7)) }
        if time >= 1.85 && time < 2.15 { flash = 0.55 * (1 - (time - 1.85) / 0.3) }

        // The garland comes down with the new screenshot on it.
        let downAt: CGFloat = 2.0, upAt: CGFloat = 7.05
        if time >= downAt && time < upAt {
            let d = time - downAt
            st.reveal = 1 - exp(-7 * d) * cos(9 * d)
            for k in 0..<3 {
                let dk = max(0, d - 0.05 * CGFloat(k))
                st.swing[k] = 9 * exp(-2.6 * dk) * sin(8.5 * dk + 0.6) * (k % 2 == 0 ? 1 : -1)
            }
        } else if time >= upAt {
            st.reveal = 1 - easeInOut((time - upAt) / 0.3)
        }
        st.appear[2] = time < 2.25 ? 0 : easeInOut((time - 2.25) / 0.35)

        // It gets lighter on its own: a spinner, then how much.
        st.badges[1] = "−34%"
        if time >= 2.6 && time < 3.4 { st.spin[2] = -time * 7 }
        if time >= 3.4 {
            st.badges[2] = "−81%"
            st.badgeAlpha[2] = min(1, (time - 3.4) / 0.2)
        }
        // Hovering shows both sizes; a click copies it.
        if time >= 3.45 && time < 6.45 { st.hover = 2 }
        if time >= 4.45 && st.hover == 2 { st.badges[2] = "1.2 MB → 228 KB" }
        if time >= 5.2 && time < 5.4 { st.pressed = easeInOut((time - 5.2) / 0.1) * (1 - easeInOut((time - 5.3) / 0.1)) }
        if time >= 5.35 && time < 6.3 { st.copied = min(1, (time - 5.35) / 0.15) * (time > 6.1 ? max(0, 1 - (time - 6.1) / 0.2) : 1) }

        st.backdrop = { ctx, _, _ in drawWindow(ctx, t) }
        st.overlay = { ctx, W, H in
            if let r = selection {
                color(110, 110, 120, 0.28).setFill(); r.fill()
                let b = NSBezierPath(rect: r); b.lineWidth = 1; color(90, 90, 100, 0.55).setStroke(); b.stroke()
            }
            if let p = cross { drawCrosshair(p) }
            if flash > 0 { color(255, 255, 255, flash).setFill(); NSRect(x: 0, y: 0, width: W, height: H).fill() }
        }

        let rep = makeBitmap(W, H, scale: s)
        draw(rep, scale: s) { ctx in
            t.page.setFill(); NSRect(x: 0, y: 0, width: W, height: H).fill()
            drawScene(ctx, t, rect: NSRect(x: 0, y: 0, width: W, height: H), frames: frames, state: st, cornerRadius: 22)
        }
        CGImageDestinationAddImage(dest, rep.cgImage!, frameProps)
    }
    CGImageDestinationFinalize(dest)
}

for t in [light, dark] { demo(t) }
