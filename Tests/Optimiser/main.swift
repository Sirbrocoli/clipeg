import Foundation
import ImageIO
import AppKit
import UniformTypeIdentifiers

// Exercises Optimiser with the engines in Resources/bin on files it makes
// itself: a screenshot-like PNG, a photo JPEG with a location, a HEIC turned
// sideways and a short recording.
var failures = 0
var passes = 0
func check(_ ok: Bool, _ what: String) {
    if ok { passes += 1 } else { failures += 1; print("FAIL: \(what)") }
}

let args = CommandLine.arguments
let work = URL(fileURLWithPath: args[2], isDirectory: true)
Optimiser.binFolder = URL(fileURLWithPath: args[1], isDirectory: true)
Optimiser.backupRoot = work.appendingPathComponent("Originals", isDirectory: true)
let fm = FileManager.default

func context(_ w: Int, _ h: Int) -> CGContext {
    CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0,
              space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
}

/// Flat panels, text-like stripes and a gradient, as in a screenshot.
func screenshot(_ w: Int, _ h: Int, seed: Int = 0) -> CGImage {
    let c = context(w, h)
    c.setFillColor(CGColor(red: 0.96, green: 0.96, blue: 0.97, alpha: 1)); c.fill(CGRect(x: 0, y: 0, width: w, height: h))
    c.setFillColor(CGColor(red: 0.2, green: 0.45, blue: 0.9, alpha: 1)); c.fill(CGRect(x: 0, y: h - 60, width: w, height: 60))
    for row in 0..<40 {
        let y = h - 100 - row * 18
        let len = 200 + ((row * 37 + seed * 13) % 500)
        c.setFillColor(CGColor(gray: 0.15, alpha: 1)); c.fill(CGRect(x: 40, y: y, width: len, height: 9))
    }
    for x in 0..<300 {
        c.setFillColor(CGColor(red: Double(x) / 300, green: 0.5, blue: 1 - Double(x) / 300, alpha: 1))
        c.fill(CGRect(x: w - 340 + x, y: 40, width: 1, height: 200))
    }
    return c.makeImage()!
}

/// Smooth shapes and noise, as in a photo.
func photo(_ w: Int, _ h: Int) -> CGImage {
    let c = context(w, h)
    // Opaque, as a photo is: JPEG has no transparency to compare.
    c.setFillColor(CGColor(red: 0.55, green: 0.6, blue: 0.5, alpha: 1)); c.fill(CGRect(x: 0, y: 0, width: w, height: h))
    var rng = SystemRandomNumberGenerator()
    for _ in 0..<400 {
        c.setFillColor(CGColor(red: .random(in: 0...1, using: &rng), green: .random(in: 0...1, using: &rng),
                               blue: .random(in: 0...1, using: &rng), alpha: 0.35))
        let r = Double.random(in: 10...160, using: &rng)
        c.fillEllipse(in: CGRect(x: .random(in: 0...Double(w), using: &rng), y: .random(in: 0...Double(h), using: &rng), width: r, height: r))
    }
    return c.makeImage()!
}

func write(_ image: CGImage, to url: URL, type: UTType, properties: [CFString: Any] = [:]) {
    let d = CGImageDestinationCreateWithURL(url as CFURL, type.identifier as CFString, 1, nil)!
    CGImageDestinationAddImage(d, image, properties as CFDictionary)
    precondition(CGImageDestinationFinalize(d), "could not write \(url.lastPathComponent)")
}

func properties(_ url: URL) -> [CFString: Any] {
    guard let s = CGImageSourceCreateWithURL(url as CFURL, nil) else { return [:] }
    return CGImageSourceCopyPropertiesAtIndex(s, 0, nil) as? [CFString: Any] ?? [:]
}

func size(_ url: URL) -> (Int, Int) {
    let p = properties(url)
    return (p[kCGImagePropertyPixelWidth] as? Int ?? 0, p[kCGImagePropertyPixelHeight] as? Int ?? 0)
}

// PNG screenshot, every level
for level in OptimiseLevel.allCases {
    let url = work.appendingPathComponent("Screenshot \(level.rawValue).png")
    write(screenshot(1600, 1000), to: url, type: .png)
    try? fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    let r = Optimiser.optimise(url, level: level)
    check(r.changed, "PNG \(level) changed (\(String(describing: r.skipped)))")
    check(r.out == url, "PNG \(level) stays at the same path")
    check(r.newBytes < r.oldBytes, "PNG \(level) is smaller: \(r.oldBytes) → \(r.newBytes)")
    check(size(url) == (1600, 1000), "PNG \(level) keeps its size")
    check(Optimiser.isMarked(url), "PNG \(level) is marked")
    let perms = (try? fm.attributesOfItem(atPath: url.path))?[.posixPermissions] as? Int
    check(perms == 0o600, "PNG \(level) keeps owner-only permissions")
    print("png \(level): \(r.oldBytes) → \(r.newBytes) (−\(Int(r.saving * 100))%) \(r.ms) ms")
    // A second pass leaves it alone.
    check(Optimiser.optimise(url, level: level).skipped == .alreadyDone, "PNG \(level) is not compressed twice")
    if level == .normal {
        let before = Optimiser.fileSize(url)
        try? Optimiser.restore(r)
        check(Optimiser.fileSize(url) == r.oldBytes && Optimiser.fileSize(url) != before, "PNG restore brings the original back")
        check(!Optimiser.isMarked(url), "restored PNG is not marked")
    }
}

// JPEG photo with a location and a camera
let gps: [CFString: Any] = [kCGImagePropertyGPSLatitude: 37.54, kCGImagePropertyGPSLatitudeRef: "N",
                            kCGImagePropertyGPSLongitude: 127.07, kCGImagePropertyGPSLongitudeRef: "E"]
let exif: [CFString: Any] = [kCGImagePropertyExifDateTimeOriginal: "2026:12:24 10:00:00"]
let tiff: [CFString: Any] = [kCGImagePropertyTIFFMake: "Apple", kCGImagePropertyTIFFModel: "iPhone"]
for level in OptimiseLevel.allCases {
    let url = work.appendingPathComponent("photo \(level.rawValue).jpg")
    write(photo(1200, 800), to: url, type: .jpeg,
          properties: [kCGImageDestinationLossyCompressionQuality: 0.97, kCGImagePropertyGPSDictionary: gps,
                       kCGImagePropertyExifDictionary: exif, kCGImagePropertyTIFFDictionary: tiff,
                       kCGImagePropertyOrientation: 6])
    let r = Optimiser.optimise(url, level: level)
    print("jpeg \(level): \(r.oldBytes) → \(r.newBytes) (−\(Int(r.saving * 100))%) \(r.ms) ms \(r.skipped.map(\.rawValue) ?? "")")
    check(r.changed, "JPEG \(level) changed (\(String(describing: r.skipped)))")
    let p = properties(url)
    check(p[kCGImagePropertyGPSDictionary] == nil, "JPEG \(level) loses its location")
    check((p[kCGImagePropertyTIFFDictionary] as? [CFString: Any])?[kCGImagePropertyTIFFModel] == nil, "JPEG \(level) loses the device")
    check((p[kCGImagePropertyExifDictionary] as? [CFString: Any])?[kCGImagePropertyExifDateTimeOriginal] as? String == "2026:12:24 10:00:00",
          "JPEG \(level) keeps the date taken")
    check(p[kCGImagePropertyOrientation] as? Int == 6, "JPEG \(level) keeps its orientation")
}

// HEIC turned sideways
for level in OptimiseLevel.allCases {
    let url = work.appendingPathComponent("IMG \(level.rawValue).heic")
    write(photo(1200, 800), to: url, type: .heic,
          properties: [kCGImageDestinationLossyCompressionQuality: 0.9, kCGImagePropertyGPSDictionary: gps,
                       kCGImagePropertyExifDictionary: exif, kCGImagePropertyOrientation: 6])
    let r = Optimiser.optimise(url, level: level)
    print("heic \(level): \(r.oldBytes) → \(r.newBytes) (\(Int(-r.saving * 100))%) \(r.ms) ms")
    check(r.changed, "HEIC \(level) converted (\(String(describing: r.skipped)))")
    check(r.out.pathExtension == "jpg" && fm.fileExists(atPath: r.out.path), "HEIC \(level) becomes a .jpg")
    check(!fm.fileExists(atPath: url.path), "HEIC \(level) original leaves the folder")
    check(size(r.out) == (800, 1200), "HEIC \(level) is stored upright: \(size(r.out))")
    let p = properties(r.out)
    check((p[kCGImagePropertyOrientation] as? Int ?? 1) == 1, "HEIC \(level) has no orientation left to apply")
    check(p[kCGImagePropertyGPSDictionary] == nil, "HEIC \(level) loses its location")
    check((p[kCGImagePropertyExifDictionary] as? [CFString: Any])?[kCGImagePropertyExifDateTimeOriginal] as? String == "2026:12:24 10:00:00",
          "HEIC \(level) keeps the date taken")
    if level == .normal {
        try? Optimiser.restore(r)
        check(fm.fileExists(atPath: url.path) && !fm.fileExists(atPath: r.out.path), "HEIC restore brings the HEIC back, the JPEG goes")
    }
}
check(Optimiser.optimise(work.appendingPathComponent("IMG normal.heic"), convert: false).skipped == .notWorthIt,
      "HEIC without converting is left alone")

// A recording: frames drawn here, made into a MOV by the bundled ffmpeg
let frames = work.appendingPathComponent("frames", isDirectory: true)
try fm.createDirectory(at: frames, withIntermediateDirectories: true)
// A page scrolling under a moving photo: every frame differs, as in a real
// recording, which macOS stores at a high bit rate.
let page = screenshot(1280, 3000)
let picture = photo(400, 300)
for i in 0..<60 {
    let c = context(1280, 720)
    c.draw(page, in: CGRect(x: 0, y: -2280 + i * 30, width: 1280, height: 3000))
    c.draw(picture, in: CGRect(x: 100 + i * 8, y: 200, width: 400, height: 300))
    write(c.makeImage()!, to: frames.appendingPathComponent(String(format: "%03d.png", i)), type: .png)
}
let mov = work.appendingPathComponent("Screen Recording.mov")
let made = Optimiser.run("ffmpeg", ["-nostdin", "-loglevel", "error", "-y", "-framerate", "30", "-i", frames.path + "/%03d.png",
                                    "-c:v", "libx264", "-preset", "ultrafast", "-crf", "8", "-pix_fmt", "yuv420p", mov.path])
check(made == 0, "test recording made")
for level in OptimiseLevel.allCases {
    let copy = work.appendingPathComponent("Recording \(level.rawValue).mov")
    try? fm.copyItem(at: mov, to: copy)
    let r = Optimiser.optimise(copy, level: level)
    print("video \(level): \(r.oldBytes) → \(r.newBytes) (−\(Int(r.saving * 100))%) \(r.ms) ms \(r.skipped.map(\.rawValue) ?? "")")
    check(r.changed, "video \(level) changed (\(String(describing: r.skipped)))")
    check(r.out.pathExtension == "mp4", "video \(level) becomes .mp4")
    if level != .light { check(r.newBytes < r.oldBytes, "video \(level) is smaller") }
}

// How far a recording is: the length read by ffmpeg, steps that only go up
// and end at 1; a stop half way leaves the file as it was.
do {
    check(abs((Optimiser.duration(mov) ?? 0) - 2.0) < 0.1, "recording length read: \(String(describing: Optimiser.duration(mov)))")
    check(Optimiser.duration(work.appendingPathComponent("note-none.png")) == nil, "no length for a missing file")
    let copy = work.appendingPathComponent("Progress.mov")
    try? fm.copyItem(at: mov, to: copy)
    let lock = NSLock()
    var steps: [Double] = []
    let job = OptimiseJob { f in lock.lock(); steps.append(f); lock.unlock() }
    let r = job.run { Optimiser.optimise(copy, level: .normal) }
    lock.lock(); let seen = steps; lock.unlock()
    print("progress steps: \(seen.map { String(format: "%.2f", $0) })")
    check(r.changed, "a recording with progress still compresses")
    check(!seen.isEmpty && seen == seen.sorted() && seen.last == 1, "progress only goes up and ends at 1")
    check(Optimiser.optimise(work.appendingPathComponent("note-none.mov")).skipped == .missing, "no job, nothing reported")

    // A longer recording, stopped a moment after it starts.
    let long = work.appendingPathComponent("Long.mov")
    // The frames above, over and over: 40 seconds.
    let made = Optimiser.run("ffmpeg", ["-nostdin", "-loglevel", "error", "-y", "-stream_loop", "19", "-framerate", "30",
                                        "-i", frames.path + "/%03d.png",
                                        "-c:v", "libx264", "-preset", "ultrafast", "-crf", "10", "-pix_fmt", "yuv420p", long.path],
                             timeout: 300)
    if made == 0 {
        let before = try Data(contentsOf: long)
        let stopLock = NSLock()
        var stopSteps: [Double] = []
        let stopper = OptimiseJob { f in stopLock.lock(); stopSteps.append(f); stopLock.unlock() }
        DispatchQueue.global().asyncAfter(deadline: .now() + 1.5) { stopper.cancel() }
        let start = Date()
        let stopped = stopper.run { Optimiser.optimise(long, level: .normal) }
        let took = Date().timeIntervalSince(start)
        print("stopped after \(String(format: "%.1f", took)) s: \(stopped.skipped.map(\.rawValue) ?? "changed")")
        check(took < 5, "Stop ends a running ffmpeg at once (\(took) s)")
        check(!stopped.changed && (try? Data(contentsOf: long)) == before, "a stopped recording is left as it was")
        check(!Optimiser.isMarked(long), "a stopped recording is not marked done")
        stopLock.lock(); let stopSeen = stopSteps; stopLock.unlock()
        check(stopSeen.allSatisfy { $0 < 1 }, "a stopped recording never shows 100% (\(stopSeen.last ?? -1))")
        // A limit counted in waits still stops an engine that runs too long.
        let t0 = Date()
        let late = Optimiser.run("ffmpeg", ["-nostdin", "-loglevel", "error", "-y", "-i", long.path,
                                            "-c:v", "libx264", "-preset", "veryslow", work.appendingPathComponent("late.mp4").path],
                                 timeout: 1)
        let lateTook = Date().timeIntervalSince(t0)
        check(late == -2 && lateTook < 4, "a time limit still ends an engine (\(late), \(lateTook) s)")
    } else {
        check(false, "long test recording made")
    }
}

// Stopped while a picture is compressed, at any moment: the file is either
// as it was, or replaced and the result says so (so it can be restored).
do {
    let big = work.appendingPathComponent("stop-source.jpg")
    write(photo(4032, 3024), to: big, type: .jpeg, properties: [kCGImageDestinationLossyCompressionQuality: 0.98])
    let original = try Data(contentsOf: big)
    var kept = 0, replaced = 0
    for delay in [0.05, 0.3, 0.6, 0.9, 1.2, 1.6, 2.0, 3.0] {
        let url = work.appendingPathComponent("stop-\(delay).jpg")
        try? fm.removeItem(at: url)
        try fm.copyItem(at: big, to: url)
        let job = OptimiseJob()
        DispatchQueue.global().asyncAfter(deadline: .now() + delay) { job.cancel() }
        let r = job.run { Optimiser.optimise(url, level: .normal) }
        let same = (try? Data(contentsOf: r.out)) == original
        if r.changed {
            replaced += 1
            check(!same && r.canRestore && Optimiser.isMarked(r.out), "stopped at \(delay) s after replacing: kept for Restore")
        } else {
            kept += 1
            check(same && !Optimiser.isMarked(url), "stopped at \(delay) s: the picture is as it was")
        }
    }
    print("picture stops: \(kept) as they were, \(replaced) replaced and restorable")
}

// From a photo's menu: half the size, WebP, and stronger again
do {
    let url = work.appendingPathComponent("menu.png")
    write(screenshot(1600, 1000), to: url, type: .png)
    let first = Optimiser.optimise(url, level: .normal)
    check(first.score.map { $0 >= 80 } == true, "PNG normal is scored and passes the guard: \(String(describing: first.score))")
    let half = Optimiser.optimise(url, level: .normal, transform: .halve, force: true)
    check(half.changed && size(url) == (800, 500), "halve gives 800×500: \(size(url))")
    let photoURL = work.appendingPathComponent("menu.jpg")
    write(photo(1200, 800), to: photoURL, type: .jpeg, properties: [kCGImageDestinationLossyCompressionQuality: 0.95, kCGImagePropertyGPSDictionary: gps])
    let webp = Optimiser.optimise(photoURL, level: .normal, transform: .webp)
    print("webp: \(webp.oldBytes) → \(webp.newBytes) score \(String(describing: webp.score))")
    check(webp.score != nil || webp.guarded, "WebP is scored")
    check(webp.changed && webp.out.pathExtension == "webp" && fm.fileExists(atPath: webp.out.path), "a JPEG becomes WebP")
    check(properties(webp.out)[kCGImagePropertyGPSDictionary] == nil, "WebP has no location")
    check(Optimiser.optimise(webp.out, level: .strong).skipped == .unsupported, "WebP is not compressed again")
    let jpg = work.appendingPathComponent("again.jpg")
    write(photo(1200, 800), to: jpg, type: .jpeg, properties: [kCGImageDestinationLossyCompressionQuality: 0.97])
    let normal = Optimiser.optimise(jpg, level: .normal)
    try? Optimiser.restore(normal)
    let strong = Optimiser.optimise(jpg, level: .strong)
    check(strong.changed && strong.newBytes < normal.newBytes, "stronger is smaller: \(normal.newBytes) → \(strong.newBytes)")
    check(strong.score.map { $0 >= 70 } == true || strong.guarded, "strong is scored: \(String(describing: strong.score))")
    let vid = work.appendingPathComponent("half.mov")
    try? fm.copyItem(at: mov, to: vid)
    let halfVideo = Optimiser.optimise(vid, level: .normal, transform: .halve)
    check(halfVideo.changed && halfVideo.out.pathExtension == "mp4", "a recording halves to MP4")
}

// An animated GIF and a PDF, as files you already have
do {
    let gifURL = work.appendingPathComponent("anim.gif")
    let d = CGImageDestinationCreateWithURL(gifURL as CFURL, UTType.gif.identifier as CFString, 10, nil)!
    CGImageDestinationSetProperties(d, [kCGImagePropertyGIFDictionary: [kCGImagePropertyGIFLoopCount: 0]] as CFDictionary)
    for i in 0..<10 {
        CGImageDestinationAddImage(d, screenshot(400, 300, seed: i),
                                   [kCGImagePropertyGIFDictionary: [kCGImagePropertyGIFDelayTime: 0.1]] as CFDictionary)
    }
    precondition(CGImageDestinationFinalize(d))
    let gif = Optimiser.optimise(gifURL, level: .normal)
    print("gif: \(gif.oldBytes) → \(gif.newBytes) \(gif.skipped.map(\.rawValue) ?? "")")
    check(gif.changed || gif.skipped == .notWorthIt, "GIF goes through gifsicle")
    let frames = CGImageSourceGetCount(CGImageSourceCreateWithURL(gifURL as CFURL, nil)!)
    check(frames == 10, "GIF keeps its 10 frames: \(frames)")
    check(Optimiser.optimise(gifURL, level: .normal, transform: .webp, force: true).skipped == .unsupported, "GIF is not made WebP")

    let pdfURL = work.appendingPathComponent("doc.pdf")
    var box = CGRect(x: 0, y: 0, width: 595, height: 842)
    let pdf = CGContext(pdfURL as CFURL, mediaBox: &box, nil)!
    for page in 0..<5 {
        pdf.beginPDFPage(nil)
        pdf.draw(screenshot(800, 600, seed: page), in: CGRect(x: 40, y: 200, width: 515, height: 386))
        pdf.endPDFPage()
    }
    pdf.closePDF()
    let r = Optimiser.optimise(pdfURL, level: .strong)
    print("pdf: \(r.oldBytes) → \(r.newBytes) \(r.skipped.map(\.rawValue) ?? "")")
    check(r.changed || r.skipped == .notWorthIt, "PDF goes through qpdf")
    check(CGPDFDocument(pdfURL as CFURL)?.numberOfPages == 5, "PDF keeps its 5 pages")
}

// What QA found (review 261228), so it stays fixed
do {
    // S1: the original gone from its keeping place: restore refuses and the
    // compressed file stays.
    let url = work.appendingPathComponent("s1.png")
    write(screenshot(800, 600), to: url, type: .png)
    let r = Optimiser.optimise(url, level: .normal)
    try? fm.removeItem(at: r.backup!.deletingLastPathComponent())
    check(!r.canRestore, "S1 a removed original cannot be restored")
    check((try? Optimiser.restore(r)) == nil && fm.fileExists(atPath: url.path), "S1 restore without original keeps the file")

    // S2: an animated PNG is left alone.
    let apng = work.appendingPathComponent("s2.png")
    var data = try! Data(contentsOf: url)
    let actl: [UInt8] = [0, 0, 0, 8] + Array("acTL".utf8) + [0, 0, 0, 2, 0, 0, 0, 0] + [0, 0, 0, 0]
    data.insert(contentsOf: actl, at: 33)
    try! data.write(to: apng)
    check(Optimiser.optimise(apng).skipped == .unsupported, "S2 an animated PNG is left alone")

    // S3: edited after compressing: making it stronger keeps the edit, and
    // restoring puts the edited file in the Trash rather than away.
    let edited = work.appendingPathComponent("s3.png")
    write(screenshot(800, 600), to: edited, type: .png)
    let first = Optimiser.optimise(edited, level: .normal)
    Thread.sleep(forTimeInterval: 1.1)
    write(screenshot(800, 600, seed: 7), to: edited, type: .png)
    check(Optimiser.isEdited(first), "S3 an edit is noticed")
    let again = Optimiser.remake(first, level: .strong, transform: .none)
    check(again.backup != first.backup, "S3 the edited file is compressed, not the old original")

    // S4, L1, L3: packages are left out, nothing counts twice, shortcuts
    // count as their file.
    let folder = work.appendingPathComponent("batch", isDirectory: true)
    let app = folder.appendingPathComponent("Some.app/Contents/Resources", isDirectory: true)
    try fm.createDirectory(at: app, withIntermediateDirectories: true)
    write(screenshot(100, 100), to: app.appendingPathComponent("icon.png"), type: .png)
    let lib = work.appendingPathComponent("Lib.photoslibrary", isDirectory: true)
    try fm.createDirectory(at: lib, withIntermediateDirectories: true)
    write(screenshot(100, 100), to: lib.appendingPathComponent("IMG.png"), type: .png)
    let a = folder.appendingPathComponent("a.png")
    write(screenshot(100, 100), to: a, type: .png)
    try? fm.createSymbolicLink(at: folder.appendingPathComponent("link.png"), withDestinationURL: a)
    let found = Optimiser.expand([folder, a, lib, folder.appendingPathComponent("Some.app")])
    check(found.map(\.lastPathComponent) == ["a.png"], "S4 L1 L3 packages out, once, links skipped: \(found.map(\.lastPathComponent))")

    // M6: strong is never bigger than lossless.
    let m6 = work.appendingPathComponent("m6.png")
    write(screenshot(800, 600), to: m6, type: .png)
    let lossless = work.appendingPathComponent("m6-light.png")
    try fm.copyItem(at: m6, to: lossless)
    let light = Optimiser.optimise(lossless, level: .light)
    let strong = Optimiser.optimise(m6, level: .strong)
    check(strong.newBytes <= light.newBytes, "M6 strong \(strong.newBytes) ≤ lossless \(light.newBytes)")

    // M7: a Display P3 screenshot keeps its colours and profile.
    let p3 = work.appendingPathComponent("p3.png")
    let ctx = CGContext(data: nil, width: 400, height: 300, bitsPerComponent: 8, bytesPerRow: 0,
                        space: CGColorSpace(name: CGColorSpace.displayP3)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    ctx.setFillColor(CGColor(colorSpace: CGColorSpace(name: CGColorSpace.displayP3)!, components: [1, 0, 0, 1])!)
    ctx.fill(CGRect(x: 0, y: 0, width: 200, height: 300))
    ctx.setFillColor(CGColor(colorSpace: CGColorSpace(name: CGColorSpace.displayP3)!, components: [0.2, 0.6, 0.9, 1])!)
    ctx.fill(CGRect(x: 200, y: 0, width: 200, height: 300))
    write(ctx.makeImage()!, to: p3, type: .png)
    let p3r = Optimiser.optimise(p3, level: .normal)
    let img = CGImageSourceCreateImageAtIndex(CGImageSourceCreateWithURL(p3 as CFURL, nil)!, 0, nil)!
    let profile = properties(p3)[kCGImagePropertyProfileName] as? String
    check(p3r.changed && profile?.contains("P3") == true, "M7 P3 profile kept: \(String(describing: profile))")
    let rep = NSBitmapImageRep(cgImage: img)
    let red = rep.colorAt(x: 50, y: 50)!
    check(red.redComponent > 0.97 && red.greenComponent < 0.03, "M7 P3 red stays red: \(red)")

    // M11: a signed PDF is left alone.
    let signed = work.appendingPathComponent("signed.pdf")
    try "%PDF-1.7\n1 0 obj << /Type /Sig /ByteRange [0 10 20 30] >> endobj\n%%EOF\n".write(to: signed, atomically: true, encoding: .ascii)
    check(Optimiser.optimise(signed).skipped == .unsupported, "M11 a signed PDF is left alone")

    // M1: a file on another disk.
    let image = work.appendingPathComponent("vol.dmg")
    let mount = work.appendingPathComponent("vol", isDirectory: true)
    let hd = Process()
    hd.executableURL = URL(fileURLWithPath: "/usr/bin/hdiutil")
    hd.arguments = ["create", "-size", "20m", "-fs", "APFS", "-volname", "CliPegTest", image.path]
    hd.standardOutput = FileHandle.nullDevice
    try hd.run(); hd.waitUntilExit()
    let attach = Process()
    attach.executableURL = URL(fileURLWithPath: "/usr/bin/hdiutil")
    attach.arguments = ["attach", "-nobrowse", "-mountpoint", mount.path, image.path]
    attach.standardOutput = FileHandle.nullDevice
    if hd.terminationStatus == 0 { try attach.run(); attach.waitUntilExit() }
    if hd.terminationStatus == 0 && attach.terminationStatus == 0 {
        let onDisk = mount.appendingPathComponent("ext.png")
        write(screenshot(800, 600), to: onDisk, type: .png)
        let ext = Optimiser.optimise(onDisk, level: .normal)
        check(ext.changed, "M1 compresses on another disk (\(String(describing: ext.skipped)))")
        check((try? Optimiser.restore(ext)) != nil && Optimiser.fileSize(onDisk) == ext.oldBytes, "M1 restores on another disk")
        let detach = Process()
        detach.executableURL = URL(fileURLWithPath: "/usr/bin/hdiutil")
        detach.arguments = ["detach", mount.path, "-force"]
        detach.standardOutput = FileHandle.nullDevice
        try? detach.run(); detach.waitUntilExit()
    } else {
        print("skip M1: could not make a disk image")
    }

    // M2: what CliPeg writes is known to the folder watchers.
    let heic = work.appendingPathComponent("watched.heic")
    write(photo(600, 400), to: heic, type: .heic, properties: [kCGImageDestinationLossyCompressionQuality: 0.9])
    let conv = Optimiser.optimise(heic, level: .normal)
    check(Optimiser.wasProduced(conv.out), "M2 the new JPEG is known as CliPeg's own")
}

// 1.0.1: an edit and the original survive whatever overlaps
do {
    // An edit saved while the engines run is what stays, whenever it lands.
    let big = work.appendingPathComponent("race-big.png"), small = work.appendingPathComponent("race-small.png")
    write(photo(1600, 1000), to: big, type: .png)
    write(photo(700, 500), to: small, type: .png)
    let edit = try Data(contentsOf: small)
    let timed = work.appendingPathComponent("race-timed.png")
    try fm.copyItem(at: big, to: timed)
    let whole = Double(Optimiser.optimise(timed, level: .normal).ms) / 1000
    for at in [0.2, 0.4, 0.6, 0.7, 0.8, 0.9] {
        let url = work.appendingPathComponent("race-\(at).png")
        try fm.copyItem(at: big, to: url)
        let written = DispatchSemaphore(value: 0)
        DispatchQueue.global().asyncAfter(deadline: .now() + whole * at) { try? edit.write(to: url); written.signal() }
        let r = Optimiser.optimise(url, level: .normal)
        written.wait()
        check(size(url) == (700, 500), "an edit saved at \(at) of the way stays (\(size(url)), \(r.skipped.map(\.rawValue) ?? "changed"))")
    }

    // The same file from a card and from a batch: compressed once, and
    // what is kept is the original.
    for force in [false, true] {
        let url = work.appendingPathComponent("both-\(force).png")
        try fm.copyItem(at: big, to: url)
        let original = try Data(contentsOf: url)
        var results: [OptimiseResult] = []
        let lock = NSLock(), group = DispatchGroup()
        for (queue, forced) in [(Optimiser.liveQueue, force), (Optimiser.batchQueue, false)] {
            queue.async(group: group) {
                let r = Optimiser.optimise(url, level: .normal, force: forced)
                lock.lock(); results.append(r); lock.unlock()
            }
        }
        group.wait()
        let done = results.filter(\.changed)
        check(done.count == 1, "one file from both sides is compressed once (force \(force)): \(done.count)")
        check(done.allSatisfy { $0.backup.flatMap { try? Data(contentsOf: $0) } == original }, "what is kept is the original (force \(force))")
    }

    // Both done at the very same moment, over and over.
    let quick = work.appendingPathComponent("quick.png")
    write(screenshot(500, 300), to: quick, type: .png)
    let quickBytes = try Data(contentsOf: quick)
    var twice = 0, wrong = 0
    for n in 0..<40 {
        let url = work.appendingPathComponent("quick-\(n).png")
        try fm.copyItem(at: quick, to: url)
        var results = [OptimiseResult?](repeating: nil, count: 2)
        let lock = NSLock()
        DispatchQueue.concurrentPerform(iterations: 2) { i in
            let r = Optimiser.optimise(url, level: .light, force: i == 0)
            lock.lock(); results[i] = r; lock.unlock()
        }
        let done = results.compactMap { $0 }.filter(\.changed)
        if done.count != 1 { twice += 1 }
        if !done.allSatisfy({ $0.backup.flatMap { try? Data(contentsOf: $0) } == quickBytes }) { wrong += 1 }
    }
    check(twice == 0 && wrong == 0, "both at the same moment, 40 times: \(twice) not once, \(wrong) kept the wrong original")

    // Seven days for each original, not for the day's folder.
    let now = Date()
    let day = Optimiser.backupRoot.appendingPathComponent("2026-01-01", isDirectory: true)
    let late = day.appendingPathComponent("late", isDirectory: true), old = day.appendingPathComponent("old", isDirectory: true)
    for (folder, age) in [(late, 6 * 86_400.0 + 3600), (old, 7 * 86_400.0 + 60)] {
        try fm.createDirectory(at: folder, withIntermediateDirectories: true)
        try Data([1]).write(to: folder.appendingPathComponent("a.png"))
        try fm.setAttributes([.creationDate: now.addingTimeInterval(-age)], ofItemAtPath: folder.path)
    }
    try fm.setAttributes([.creationDate: now.addingTimeInterval(-7 * 86_400 - 60)], ofItemAtPath: day.path)
    Optimiser.pruneBackups(now: now)
    check(fm.fileExists(atPath: late.path), "an original of 6 days and an hour is kept")
    check(!fm.fileExists(atPath: old.path), "an original older than 7 days goes")
}

// Something CliPeg does not handle, and a file that is gone
let txt = work.appendingPathComponent("note.txt")
try "hello".write(to: txt, atomically: true, encoding: .utf8)
check(Optimiser.optimise(txt).skipped == .unsupported, "text is left alone")
check(Optimiser.optimise(work.appendingPathComponent("gone.png")).skipped == .missing, "a missing file is reported")

// Old originals go after a week
Optimiser.pruneBackups(now: Date().addingTimeInterval(8 * 86_400))
let left = (try? fm.contentsOfDirectory(atPath: Optimiser.backupRoot.path)) ?? []
check(left.isEmpty, "originals older than a week are removed")

print("\(passes) passed, \(failures) failed")
exit(failures == 0 ? 0 : 1)
