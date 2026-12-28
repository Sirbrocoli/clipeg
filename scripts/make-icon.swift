// CliPeg 앱 아이콘: assets/icon-art.png(빨래집게와 접힌 종이)를
// 맥 아이콘 격자(1024 캔버스 안 824 둥근 사각형, 바깥 투명)에 맞춰 그린다.
// 사용: swift scripts/make-icon.swift out.png   (app/ 폴더에서)
import AppKit

let size: CGFloat = 1024
let out = CommandLine.arguments.dropFirst().first ?? "icon.png"
guard let art = NSImage(contentsOfFile: "assets/icon-art.png") else {
    FileHandle.standardError.write("assets/icon-art.png 없음\n".data(using: .utf8)!)
    exit(1)
}

let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(size), pixelsHigh: Int(size),
                           bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                           colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
NSGraphicsContext.saveGraphicsState()
NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)

let body = NSRect(x: 100, y: 100, width: 824, height: 824)
let shape = NSBezierPath(roundedRect: body, xRadius: 185, yRadius: 185)

// 바닥 그림자(맥 아이콘처럼 아래로 옅게)
NSGraphicsContext.saveGraphicsState()
let s = NSShadow()
s.shadowColor = NSColor(white: 0, alpha: 0.28)
s.shadowBlurRadius = 18
s.shadowOffset = NSSize(width: 0, height: -10)
s.set()
NSColor.white.setFill()
shape.fill()
NSGraphicsContext.restoreGraphicsState()

// 그림을 둥근 사각형 안에만
NSGraphicsContext.saveGraphicsState()
shape.addClip()
art.draw(in: body, from: .zero, operation: .sourceOver, fraction: 1)
NSGraphicsContext.restoreGraphicsState()

// 가장자리 머리카락 선(흰 바탕에서 모양이 보이게)
NSColor(white: 0, alpha: 0.10).setStroke()
shape.lineWidth = 2
shape.stroke()

NSGraphicsContext.restoreGraphicsState()
try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: out))
