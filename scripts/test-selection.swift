import AppKit
import SwiftUI
import UniformTypeIdentifiers

// Compiled with the production views and model, without AppDelegate or
// Inbox's screenshot-settings code. All files and preferences are isolated;
// copying uses a private pasteboard. Nothing watches the user's screenshots.
enum Inbox {
    static var folder: URL!
    /// Where copied images are saved, for CliPeg's compressing.
    static var privateFolder: URL { folder }
    static func isTemporaryFile(_ url: URL) -> Bool {
        url.standardizedFileURL.path.hasPrefix(folder.standardizedFileURL.path + "/")
    }
    static var customFolder: URL?
    static func isInCustomFolder(_ url: URL) -> Bool {
        customFolder.map { url.deletingLastPathComponent().standardizedFileURL.path == $0.standardizedFileURL.path } ?? false
    }
}

struct CheckFailed: Error { let message: String }

@MainActor final class SelectionChecks {
    let root: URL
    let pasteboard = NSPasteboard.withUniqueName()
    var passed = 0
    var window: NSWindow!

    init(root: URL) { self.root = root }

    func check(_ condition: @autoclosure () throws -> Bool, _ message: String) throws {
        guard try condition() else { throw CheckFailed(message: message) }
        passed += 1
        print("PASS \(passed): \(message)")
    }

    func pump(_ seconds: TimeInterval = 0.1) {
        RunLoop.main.run(until: Date().addingTimeInterval(seconds))
    }

    func png(_ name: String, in folder: URL? = nil, red: CGFloat = 0.3) throws -> URL {
        let url = (folder ?? root).appendingPathComponent(name)
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        let context = CGContext(data: nil, width: 240, height: 140, bitsPerComponent: 8, bytesPerRow: 0,
                                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        context.setFillColor(CGColor(red: red, green: 0.5, blue: 0.8, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 240, height: 140))
        let output = CGImageDestinationCreateWithURL(url as CFURL, UTType.png.identifier as CFString, 1, nil)!
        CGImageDestinationAddImage(output, context.makeImage()!, nil)
        guard CGImageDestinationFinalize(output) else { throw CheckFailed(message: "Could not write fixture") }
        return url
    }

    func line() -> Line {
        UserDefaults.standard.removePersistentDomain(forName: Bundle.main.bundleIdentifier!)
        UserDefaults.standard.set(true, forKey: "soundOff")
        let desktop = root.appendingPathComponent("desktop", isDirectory: true)
        try! FileManager.default.createDirectory(at: desktop, withIntermediateDirectories: true)
        let line = Line(pasteboard: pasteboard, desktop: desktop)
        line.maxItems = 100
        line.visibleCount = 8
        line.revealed = true
        return line
    }

    func show(_ line: Line) {
        window?.orderOut(nil)
        window = NSWindow(contentRect: NSRect(x: 80, y: 200, width: 1100, height: 250),
                          styleMask: [.titled], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.title = "CliPeg selection checks — synthetic images"
        window.contentView = NSHostingView(rootView: LineView(line: line))
        window.orderFront(nil)
        pump(0.7)
    }

    func grab(_ url: URL) throws -> GrabView {
        func all(_ view: NSView) -> [GrabView] {
            (view as? GrabView).map { [$0] } ?? view.subviews.flatMap(all)
        }
        guard let view = all(window.contentView!).first(where: { $0.url == url }) else {
            throw CheckFailed(message: "No native card for \(url.lastPathComponent)")
        }
        return view
    }

    func click(_ view: GrabView, shift: Bool = false, count: Int = 1) {
        let point = view.convert(NSPoint(x: view.bounds.midX, y: view.bounds.midY), to: nil)
        for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
            let event = NSEvent.mouseEvent(with: type, location: point, modifierFlags: shift ? [.shift] : [],
                                          timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: view.window?.windowNumber ?? 0,
                                          context: nil, eventNumber: 1, clickCount: count, pressure: 1)!
            if type == .leftMouseDown { view.mouseDown(with: event) } else { view.mouseUp(with: event) }
        }
    }

    func fire(_ title: String, in menu: NSMenu) throws {
        guard let item = menu.items.first(where: { $0.title == title }), item.isEnabled, let action = item.action else {
            throw CheckFailed(message: "Missing enabled menu action: \(title)")
        }
        NSApp.sendAction(action, to: item.target, from: item)
        pump()
    }

    var copiedURLs: [URL] {
        (pasteboard.pasteboardItems ?? []).compactMap { $0.string(forType: .fileURL).flatMap(URL.init(string:)) }
    }

    func run() throws {
        Inbox.folder = root.appendingPathComponent("inbox", isDirectory: true)
        try checkWindowReattachment()
        try checkDeletedPutBack()
        try checkTrashedFilePutBack()
        try checkWholeImages()
        try checkKoreanNextToLatin()
        try checkTroubleBeforeIcon()
        try checkCopiedImage()
        try checkLineOutOfCaptures()
        let a = try png("A.png"), b = try png("B.png", red: 0.7), c = try png("C.png", red: 0.9)
        let line = line()
        let aID = line.hang(a, quietly: true)!, bID = line.hang(b, quietly: true)!, cID = line.hang(c, quietly: true)!
        show(line)
        pasteboard.clearContents()
        pasteboard.setString("untouched", forType: .string)
        let before = pasteboard.changeCount
        click(try grab(c), shift: true)
        click(try grab(a), shift: true)
        pump(0.65)
        try check(line.selectedItems.map(\.id) == [aID, cID], "Shift toggles individual photos in line order and survives release")
        try check(pasteboard.changeCount == before, "Shift selection does not copy or open a long-press editor")
        click(try grab(c), shift: true)
        try check(line.selectedIDs == [aID], "Shift-clicking a selected photo removes it")
        click(try grab(c), shift: true)

        let menu = try grab(a).menuProvider()
        let titles = menu.items.map(\.title)
        // b is not selected: its own menu, which takes everything down too.
        let single = try grab(b).menuProvider().items.map(\.title)
        try check(single.contains("Take everything down"), "A single photo's menu takes everything down")
        try check(titles.contains("2 selected"), "Selection menu states how many photos it affects")
        try check(["Copy", "Open", "Show in Finder", "Share…", "Pin", "Save to Desktop (inbox or Desktop only)", "Take down"].allSatisfy(titles.contains),
                  "Selection menu exposes the requested batch actions")
        try check(["Quick Look", "Hold", "Markup", "Move to Trash", "Take down everything to the left", "Take everything down"].allSatisfy { !titles.contains($0) },
                  "Single-photo editors and unrelated removal actions are absent from the selection menu")
        try check(menu.items.first { $0.title == "Save to Desktop (inbox or Desktop only)" }?.isEnabled == false, "External originals cannot be moved by Save to Desktop")
        line.clearSelection()
        line.toggleSelection(bID)
        try fire("Copy", in: menu)
        try check(copiedURLs == [a, c], "An open menu acts on its captured selection, not later changes")
        try check(pasteboard.pasteboardItems?.allSatisfy { $0.data(forType: .png) != nil } == true,
                  "Every copied photo has both PNG and file representations")
        try check(line.copiedIDs == [aID, cID], "Copy feedback covers every copied photo")
        pump(1.3)
        try check(line.copiedIDs.isEmpty, "Batch copy feedback expires")

        line.clearSelection()
        click(try grab(a))
        click(try grab(c), shift: true)
        let pending = pasteboard.changeCount
        pump(0.65)
        try check(pasteboard.changeCount == pending, "Starting selection cancels a pending copy on another card")
        click(try grab(b))
        pump(0.65)
        try check(line.selectedIDs.isEmpty && copiedURLs == [b], "An ordinary click clears selection and still copies one photo")

        let gestures = GrabView(frame: NSRect(x: 0, y: 0, width: 100, height: 80))
        var singles = 0, doubles = 0, holds = 0, toggles = 0
        gestures.onClick = { singles += 1 }
        gestures.onDoubleClick = { doubles += 1 }
        gestures.onLongPress = { holds += 1 }
        gestures.onSelect = { toggles += 1 }
        click(gestures, shift: true)
        click(gestures, shift: true, count: 2)
        pump(0.65)
        try check(toggles == 2 && singles == 0 && doubles == 0 && holds == 0, "Rapid Shift clicks never copy, open or mark up")
        click(gestures)
        click(gestures, count: 2)
        pump(0.65)
        try check(doubles == 1 && singles == 0, "Ordinary double-click still opens once without copying")

        line.toggleSelection(cID)
        line.toggleSelection(aID)
        try fire("Pin", in: try grab(a).menuProvider())
        try check(line.items.filter { !$0.falling }.map(\.id) == [aID, cID, bID], "Batch pin keeps the selected photos' relative order")
        try check(!line.canDiscard([aID, cID]), "Pinned screenshots are protected from batch discard")
        let pinnedMenu = try grab(a).menuProvider()
        try check(pinnedMenu.items.first { $0.title == "Take down" }?.isEnabled == false, "Pinned selection disables Take down")
        try fire("Unpin", in: pinnedMenu)
        try check(line.items.map(\.id) == [aID, cID, bID] && line.keptCount == 0, "Batch unpin preserves relative order")
        let d = try png("D.png")
        let savedMenu = try grab(a).menuProvider()
        let dID = line.hang(d, quietly: true)!
        try fire("Take down", in: savedMenu)
        try check(line.items.filter { !$0.falling }.map(\.id) == [bID, dID], "Batch removal does not include new arrivals")
        try check(FileManager.default.fileExists(atPath: a.path) && FileManager.default.fileExists(atPath: c.path), "Taking down external photos preserves both originals")
        try check(line.selectedIDs.isEmpty, "Removed photos leave the selection immediately")
        line.putBack()
        try check(line.items.filter { !$0.falling }.map(\.url) == [a, c, b, d], "One undo restores the whole batch in its original order")
        try check(line.canPutBack, "Undoing removal leaves the earlier pin actions available")

        let restored = Line(pasteboard: pasteboard)
        try check(restored.selectedIDs.isEmpty && restored.items.map(\.url) == [a, c, b, d], "Order persists but transient selection does not")
        line.putBack()
        try check(line.items.filter(\.kept).map(\.url) == [a, c], "One undo restores the whole batch's pinned state")
        line.putBack()
        try check(line.keptCount == 0 && line.items.filter { !$0.falling }.map(\.url) == [a, b, c, d],
                  "Undoing batch pin restores positions after a later discard and undo")
        try check(!line.canPutBack, "Each batch uses one undo step")
        line.clearSelection()
        line.toggleSelection(bID)
        _ = try grab(d).menuProvider()
        try check(line.selectedIDs.isEmpty, "Right-clicking an unselected photo returns to its single-photo menu")
        line.toggleSelection(bID)
        line.setHeld(bID, true)
        line.toggleSelection(bID)
        try check(line.selectedIDs.isEmpty, "Held photos cannot remain selected or be selected through their faded trace")
        line.copy(bID)
        try check(copiedURLs == [b], "Copy from a held photo still works")

        let trashLine = self.line()
        defer { if trashLine.canPutBack { trashLine.putBack() } }
        let i1 = try png("Inbox 1.png", in: Inbox.folder), i2 = try png("Inbox 2.png", in: Inbox.folder)
        let ids = [trashLine.hang(i1, quietly: true)!, trashLine.hang(i2, quietly: true)!, trashLine.hang(a, quietly: true)!]
        ids.forEach(trashLine.toggleSelection)
        trashLine.copy(ids)
        let originalData = [try Data(contentsOf: i1), try Data(contentsOf: i2)]
        var undoActions = 0
        trashLine.onUndoableAction = { undoActions += 1 }
        trashLine.discard(ids)
        try check(undoActions == 1, "A batch acquires the undo interaction once, not again for each file")
        try check(!FileManager.default.fileExists(atPath: i1.path) && !FileManager.default.fileExists(atPath: i2.path)
                  && FileManager.default.fileExists(atPath: a.path), "Mixed removal trashes inbox copies and preserves external originals")
        try check(copiedURLs.count == 3 && copiedURLs.allSatisfy { FileManager.default.fileExists(atPath: $0.path) },
                  "Moving copied photos to Trash keeps every clipboard file URL valid")
        trashLine.putBack()
        try check(try Data(contentsOf: i1) == originalData[0] && Data(contentsOf: i2) == originalData[1], "Undo restores both trashed files byte for byte")
        try check(copiedURLs == [i1, i2, a] && trashLine.items.filter { !$0.falling }.map(\.url) == [i1, i2, a], "Undo restores batch clipboard URLs and order")

        let saveLine = self.line()
        let s1 = try png("Save 1.png", in: Inbox.folder), s2 = try png("Save 2.png", in: Inbox.folder)
        let s1ID = saveLine.hang(s1, quietly: true)!, s2ID = saveLine.hang(s2, quietly: true)!
        _ = saveLine.hang(a, quietly: true)
        saveLine.pin(s1ID)
        let savedBytes = [try Data(contentsOf: s1), try Data(contentsOf: s2)]
        let desktop = root.appendingPathComponent("desktop", isDirectory: true)
        let saved1 = desktop.appendingPathComponent(s1.lastPathComponent)
        let saved2 = desktop.appendingPathComponent(s2.lastPathComponent)
        // An unrelated namesake on the Desktop must never be overwritten.
        let unrelated = Data("already on Desktop".utf8)
        try unrelated.write(to: saved1)
        let renamed1 = desktop.appendingPathComponent("Save 1 2.png")
        saveLine.copy([s1ID, s2ID])
        saveLine.saveToDesktop([s1ID, s2ID])
        try check(saveLine.liveCount == 1 && copiedURLs == [renamed1, saved2], "Batch save records the actual destinations and updates clipboard URLs")
        try check(try Data(contentsOf: saved1) == unrelated, "Saving never overwrites an existing Desktop file")
        // Simulate the Desktop watcher noticing the moved screenshot.
        _ = saveLine.hang(renamed1, quietly: true)
        saveLine.putBack()
        try check(try Data(contentsOf: s1) == savedBytes[0] && Data(contentsOf: s2) == savedBytes[1],
                  "One undo moves both saved files back byte for byte")
        try check(saveLine.items.filter { !$0.falling }.map(\.url) == [s1, s2, a] && saveLine.keptCount == 1,
                  "Undoing save restores pin state and order without a duplicate Desktop card")
        try check(copiedURLs == [s1, s2] && !FileManager.default.fileExists(atPath: renamed1.path)
                  && !FileManager.default.fileExists(atPath: saved2.path), "Undoing save removes only the moved copies and repairs clipboard URLs")
        saveLine.putBack()
        try check(!saveLine.canPutBack && saveLine.keptCount == 0, "Undo history continues to the pin action before saving")

        let singleID = saveLine.items.first { $0.url == s2 && !$0.falling }!.id
        saveLine.pin(singleID)
        saveLine.saveToDesktop(singleID)
        let replacement = try png("Save 2.png", in: Inbox.folder, red: 0.1)
        let replacementBytes = try Data(contentsOf: replacement)
        saveLine.putBack()
        let restored2 = Inbox.folder.appendingPathComponent("Save 2 2.png")
        try check(try Data(contentsOf: replacement) == replacementBytes && Data(contentsOf: restored2) == savedBytes[1],
                  "Undoing a single save preserves a newer file at the original path")
        try check(saveLine.canPutBack && saveLine.liveCount == 3, "Single save also creates exactly one undo step")
        saveLine.putBack()
        try check(!saveLine.canPutBack && saveLine.keptCount == 0,
                  "Earlier pin undo follows a restored file's new name without touching its namesake")

        let noChange = self.line()
        let noChangeID = noChange.hang(a, quietly: true)!
        noChange.unpin([noChangeID])
        noChange.saveToDesktop([noChangeID])
        try check(!noChange.canPutBack, "Disabled and no-op batch actions do not create undo records")

        let mixed = self.line()
        let m1 = try png("Mixed inbox 1.png", in: Inbox.folder)
        let m2 = try png("Mixed inbox 2.png", in: Inbox.folder)
        let alreadySaved = try png("Already on Desktop.png", in: desktop)
        let mixedURLs = [m1, alreadySaved, m2, b]
        let mixedBytes = try mixedURLs.map { try Data(contentsOf: $0) }
        let mixedIDs = mixedURLs.map { mixed.hang($0, quietly: true)! }
        mixedIDs.forEach(mixed.toggleSelection)
        show(mixed)
        let mixedMenu = try grab(m1).menuProvider()
        try check(mixedMenu.items.first { $0.title == "Save to Desktop" }?.isEnabled == true,
                  "Desktop and external photos do not disable saving selected inbox photos")
        mixed.copy(mixedIDs)
        try fire("Save to Desktop", in: mixedMenu)
        let moved1 = desktop.appendingPathComponent(m1.lastPathComponent)
        let moved2 = desktop.appendingPathComponent(m2.lastPathComponent)
        let desktopCopy = desktop.appendingPathComponent("Already on Desktop 2.png")
        try check(mixed.items.filter { !$0.falling }.map(\.url) == [b]
                  && copiedURLs == [moved1, alreadySaved, moved2, b],
                  "Mixed save moves inbox files, copies Desktop files, and keeps clipboard URLs on the Desktop originals")
        try check(try Data(contentsOf: alreadySaved) == mixedBytes[1] && Data(contentsOf: b) == mixedBytes[3]
                  && Data(contentsOf: desktopCopy) == mixedBytes[1],
                  "Mixed save creates a numbered Desktop copy without changing either external original")
        mixed.putBack()
        try check(try mixedURLs.map { try Data(contentsOf: $0) } == mixedBytes
                  && mixed.items.filter { !$0.falling }.map(\.url) == mixedURLs && !mixed.canPutBack
                  && !FileManager.default.fileExists(atPath: desktopCopy.path),
                  "One undo restores the moved files and order, removes the new copy, and preserves the Desktop original")
        mixed.clearSelection()
        show(mixed)
        let savedID = mixed.items.first { $0.url == alreadySaved && !$0.falling }!.id
        mixed.toggleSelection(savedID)
        mixed.toggleSelection(mixedIDs[3])
        let savedOnlyMenu = try grab(alreadySaved).menuProvider()
        try fire("Save to Desktop", in: savedOnlyMenu)
        try check(mixed.canPutBack && copiedURLs == mixedURLs
                  && FileManager.default.fileExists(atPath: desktopCopy.path),
                  "A selection containing Desktop files can save again even without any inbox files")
        mixed.putBack()
        mixed.clearSelection()
        // A fresh host avoids outgoing cards left by the synchronous runner.
        show(mixed)
        try check(try grab(alreadySaved).menuProvider().items.first { $0.title == "Save to Desktop" }?.isEnabled == true,
                  "A single Desktop photo offers an enabled Save to Desktop action")
        try check(try grab(b).menuProvider().items.first { $0.title == "Save to Desktop (inbox or Desktop only)" }?.isEnabled == false,
                  "A photo outside the inbox and Desktop keeps its original location rule")
        try check(try grab(m1).menuProvider().items.first { $0.title == "Save to Desktop" }?.isEnabled == true,
                  "A single inbox photo still offers Save to Desktop")
        mixed.toggleSelection(mixed.items.first { $0.url == alreadySaved && !$0.falling }!.id)
        try check(try grab(alreadySaved).menuProvider().items.first { $0.title == "Save to Desktop" }?.isEnabled == true,
                  "Single-photo and selection menus both allow another Desktop copy")
        mixed.clearSelection()
        let heldInboxID = mixed.items.first { $0.url == m1 && !$0.falling }!.id
        mixed.setHeld(heldInboxID, true)
        show(mixed)
        try fire("Save to Desktop", in: try grab(m1).menuProvider())
        try check(FileManager.default.fileExists(atPath: moved1.path) && !FileManager.default.fileExists(atPath: m1.path),
                  "The existing single-photo save still works for an inbox photo held in hand")
        mixed.putBack()

        let handLine = self.line()
        _ = handLine.hangKept(a)
        let hand = handLine.items[0].id
        handLine.toggleSelection(hand)
        handLine.unpin([hand])
        try check(handLine.items[0].kept, "Photos hung by hand remain pinned when unpinning a batch")
        handLine.discard([hand])
        try check(FileManager.default.fileExists(atPath: a.path) && handLine.liveCount == 0, "Taking down a manually hung photo preserves its file")
        handLine.putBack()

        let eviction = self.line()
        eviction.maxItems = 2
        let oldest = eviction.hang(a, quietly: true)!
        _ = eviction.hang(b, quietly: true)
        eviction.toggleSelection(oldest)
        _ = eviction.hang(c, quietly: true)
        try check(eviction.selectedIDs.isEmpty && FileManager.default.fileExists(atPath: a.path), "Capacity eviction clears stale selection without deleting an external file")

        // Keep on line reads what earlier versions saved the same way: 0 is as
        // many as fit, and 25, 50 and 100 stay themselves. Any number up to
        // 100 is a choice now; anything else falls back to as many as fit.
        let defaults = UserDefaults.standard
        let saved = defaults.object(forKey: "keepOnLine")
        var readings: [Int?] = []
        for stored in [0, 25, 50, 100, 1, 37, 101, -3] {
            defaults.set(stored, forKey: "keepOnLine")
            readings.append(Line.keepOnLine)
        }
        defaults.set(saved, forKey: "keepOnLine")
        try check(readings == [nil, 25, 50, 100, 1, 37, nil, nil], "Keep on line reads earlier settings unchanged and any number from 1 to 100")

        // A full line lets its oldest screenshot go, but out of the box the
        // file stays in CliPeg's folder.
        let overflow = self.line()
        overflow.maxItems = 2
        let first = try png("Overflow 1.png", in: Inbox.folder)
        let firstID = overflow.hang(first, quietly: true)!
        _ = overflow.hang(try png("Overflow 2.png", in: Inbox.folder), quietly: true)
        _ = overflow.hang(try png("Overflow 3.png", in: Inbox.folder), quietly: true)
        try check(!overflow.items.contains { $0.id == firstID && !$0.falling } && FileManager.default.fileExists(atPath: first.path),
                  "A full line keeps the file of the screenshot it lets go")

        // In the folder you chose for screenshots, your hand sends a new
        // screenshot to the Trash; the line by itself never does.
        let chosen = root.appendingPathComponent("chosen", isDirectory: true)
        Inbox.customFolder = chosen
        defer { Inbox.customFolder = nil }
        let mine = self.line()
        mine.maxItems = 2
        let c1 = try png("Chosen 1.png", in: chosen), c2 = try png("Chosen 2.png", in: chosen)
        let c3 = try png("Chosen 3.png", in: chosen), old = try png("Chosen old.png", in: chosen)
        let c1ID = mine.hang(c1, quietly: true)!, c2ID = mine.hang(c2, quietly: true)!
        try check(mine.corner(of: c1ID) == .trash, "A screenshot in the chosen folder shows the cross that trashes")
        mine.discard(c2ID)
        try check(!FileManager.default.fileExists(atPath: c2.path), "The cross sends a screenshot in the chosen folder to the Trash")
        mine.putBack()
        try check(FileManager.default.fileExists(atPath: c2.path), "Put back returns it to the chosen folder")
        _ = mine.hang(c3, quietly: true)
        try check(!mine.items.contains { $0.id == c1ID && !$0.falling } && FileManager.default.fileExists(atPath: c1.path),
                  "A full line keeps the file of a screenshot in the chosen folder")
        let oldLine = self.line()
        let oldID = oldLine.hang(old, quietly: true, byHand: true)!
        try check(oldLine.corner(of: oldID) == .hide, "A file hung by hand from the chosen folder is only taken off the line")
        let outside = self.line()
        let outsideID = outside.hang(try png("Elsewhere.png"), quietly: true)!
        try check(outside.corner(of: outsideID) == .hide, "A file outside every screenshot folder is only taken off the line")

        // A copied image is private: off a full line, it goes to the Trash.
        let copies = self.line()
        copies.maxItems = 1
        let copied = try png("Clipboard 2026-12-08 at 00.00.00.png", in: Inbox.folder)
        _ = copies.hang(copied, quietly: true)
        _ = copies.hang(try png("Overflow 4.png", in: Inbox.folder), quietly: true)
        try check(!FileManager.default.fileExists(atPath: copied.path), "A full line sends a copied image it lets go to the Trash")

        // As many pinned as the line keeps: what comes next still hangs.
        let pinnedFull = self.line()
        pinnedFull.maxItems = 1
        let pinnedID = pinnedFull.hang(try png("Pinned 1.png"), quietly: true)!
        pinnedFull.pin(pinnedID, quietly: true)
        let newID = pinnedFull.hang(try png("New on a pinned line.png"), quietly: true)!
        try check(pinnedFull.items.contains { $0.id == newID && !$0.falling },
                  "A photo that just came never falls off a line full of pinned ones")
        try check(pinnedFull.hangKept(try png("Hung by hand.png")) && pinnedFull.items.filter { !$0.falling && $0.byHand }.count == 1,
                  "Hang on CliPeg pins a photo even on a full line")
        try checkKeyboard()
        try checkHEICCopies()
        try checkDesktopCopies()
        try checkEditedElsewhere()
        try checkReorder()
        try checkFiles()
    }

    /// A file copied in Finder hangs where it is, and goes back as itself.
    func checkFiles() throws {
        let line = line()
        let doc = root.appendingPathComponent("Report.zip")
        try Data(repeating: 7, count: 2048).write(to: doc)
        let folder = root.appendingPathComponent("A folder", isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        try check(line.hang(doc, quietly: true) == nil, "A file that is not a picture never hangs as a screenshot")
        let id = line.hang(doc, quietly: true, asFile: true)
        let folderID = line.hang(folder, quietly: true, asFile: true)
        try check(id != nil && folderID != nil, "Copied files and folders hang, with a card of their own")
        try check(line.items.first { $0.id == id }?.isFile == true, "A copied file is marked as one")
        try check(fileSummary(doc).hasPrefix("ZIP · "), "A file's card says what it is and how big: \(fileSummary(doc))")
        var c = DateComponents(); c.year = 2026; c.month = 12; c.day = 28; c.hour = 15; c.minute = 34; c.second = 9
        let stamp = Pegged.stampFormat.string(from: Calendar.current.date(from: c)!)
        try check(stamp == "261228.1534", "A card shows when it was hung as 261228.1534: \(stamp)")
        let now = line.items.first { $0.id == id }!
        try check(now.stamp == Pegged.stampFormat.string(from: now.hungAt), "A card's time is when it was hung")
        line.copy(id!)
        let entry = pasteboard.pasteboardItems?.first
        try check(copiedURLs == [doc], "Copying a file card copies the original file itself")
        try check(entry?.types.contains(selfCopyType) == true, "CliPeg's own copy is marked, so it does not hang again")
        let restored = Line(pasteboard: pasteboard)
        try check(restored.items.contains { $0.url == doc && $0.isFile }, "A file card is still there after relaunch")
        try check(FileManager.default.fileExists(atPath: doc.path), "Hanging a file leaves it where it was")
    }

    /// Dragging a photo along the line gives it a new place.
    func checkReorder() throws {
        let line = line()
        let a = try png("R-A.png"), b = try png("R-B.png", red: 0.5), c = try png("R-C.png", red: 0.7), d = try png("R-D.png", red: 0.9)
        let aID = line.hang(a, quietly: true)!, bID = line.hang(b, quietly: true)!
        let cID = line.hang(c, quietly: true)!, dID = line.hang(d, quietly: true)!
        func live() -> [UUID] { line.items.filter { !$0.falling }.map(\.id) }
        line.reorder(aID, to: 2)
        try check(live() == [bID, cID, aID, dID] && line.isReordering, "Dragging over the line makes room where the photo would go")
        line.endReorder(keep: false)
        try check(live() == [aID, bID, cID, dID] && !line.isReordering, "Carried off the line, the order goes back")
        line.reorder(dID, to: 0)
        line.reorder(dID, to: 1)
        line.endReorder(keep: true)
        try check(live() == [aID, dID, bID, cID], "Dropped on the line, the photo stays in its new place")
        try check(Line(pasteboard: pasteboard).items.map(\.url) == [a, d, b, c], "The new order is kept after relaunch")
        line.endReorder(keep: false)
        try check(live() == [aID, dID, bID, cID], "Ending a drag after the drop changes nothing")

        line.pin(aID, quietly: true)
        line.reorder(cID, to: 0)
        try check(live() == [aID, cID, dID, bID], "A loose photo stops at the knot")
        line.endReorder(keep: false)
        line.reorder(aID, to: 3)
        try check(live() == [aID, dID, bID, cID], "A pinned photo stays among the pinned ones")
        line.endReorder(keep: false)

        line.toggleSelection(dID)
        line.toggleSelection(bID)
        line.reorder(dID, to: 3)
        try check(live() == [aID, cID, dID, bID], "Selected photos move together and keep their order")
        line.endReorder(keep: true)
        line.clearSelection()

        // The far end from the newest falls first, so where a photo is
        // decides how long it stays.
        line.maxItems = 4
        line.reorder(cID, to: 3)
        line.endReorder(keep: true)
        try check(live() == [aID, dID, bID, cID], "Moved photos")
        _ = line.hang(try png("R-E.png", red: 0.2), quietly: true)
        try check(!live().contains(dID) && live().contains(cID), "On a full line, the loose photo farthest from the newest falls")
    }

    /// Preview saves over a file by writing a new one and renaming it into
    /// place. The card on the line has to show the new picture.
    func checkEditedElsewhere() throws {
        let fm = FileManager.default
        let original = try png("Edited.png")
        let line = self.line()
        let id = line.hang(original, quietly: true)!
        let before = line.items.first { $0.id == id }!.thumb
        line.refreshEdited(); pump(0.4)
        try check(line.items.first { $0.id == id }!.thumb === before, "An untouched photo keeps its card")
        let context = CGContext(data: nil, width: 140, height: 240, bitsPerComponent: 8, bytesPerRow: 0,
                                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        context.setFillColor(CGColor(red: 0.9, green: 0.1, blue: 0.1, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 140, height: 240))
        let temporary = root.appendingPathComponent(".Edited.png.sb-temp")
        let output = CGImageDestinationCreateWithURL(temporary as CFURL, UTType.png.identifier as CFString, 1, nil)!
        CGImageDestinationAddImage(output, context.makeImage()!, nil)
        guard CGImageDestinationFinalize(output) else { throw CheckFailed(message: "Could not write fixture") }
        try fm.setAttributes([.modificationDate: Date().addingTimeInterval(5)], ofItemAtPath: temporary.path)
        _ = try fm.replaceItemAt(original, withItemAt: temporary)
        line.refreshEdited(); pump(0.4)
        let after = line.items.first { $0.id == id }!.thumb
        try check(after !== before && after.size.height > after.size.width, "A photo saved over in another app shows the new picture")
        line.refreshEdited(); pump(0.4)
        try check(line.items.first { $0.id == id }!.thumb === after, "A photo is read again only once per edit")
    }

    func checkDesktopCopies() throws {
        let fm = FileManager.default
        let desktop = root.appendingPathComponent("desktop", isDirectory: true)
        let original = try png("Repeat.png", in: desktop)
        let namesake = try png("Repeat 2.png", in: desktop, red: 0.9)
        let bytes = try Data(contentsOf: original)
        let namesakeBytes = try Data(contentsOf: namesake)
        let copy = desktop.appendingPathComponent("Repeat 3.png")
        let nextCopy = desktop.appendingPathComponent("Repeat 4.png")
        let line = self.line()
        let id = line.hang(original, quietly: true)!
        line.pin(id)
        line.copy(id)
        show(line)
        try fire("Save to Desktop", in: try grab(original).menuProvider())
        try check(try Data(contentsOf: copy) == bytes && Data(contentsOf: original) == bytes
                  && Data(contentsOf: namesake) == namesakeBytes,
                  "Single save creates the next available numbered copy without overwriting Desktop originals")
        try check(line.liveCount == 0 && line.isDesktopSave(copy) && copiedURLs == [original],
                  "A copied Desktop photo leaves the line, suppresses re-hang, and keeps the original clipboard URL")
        // A user may hang the copy by hand before undoing its creation.
        let copyID = line.hang(copy, quietly: true)!
        line.copy(copyID)
        line.putBack()
        try check(!fm.fileExists(atPath: copy.path) && line.liveCount == 1 && line.keptCount == 1
                  && line.items.first(where: { !$0.falling })?.url == original,
                  "Undo removes only the new copy and its card, restoring the original photo and pin state")
        try check(try copiedURLs.count == 1 && copiedURLs[0] != original && Data(contentsOf: copiedURLs[0]) == bytes,
                  "An undone copy remains recoverable in Trash and its copied file URL stays valid")
        line.putBack()
        try check(!line.canPutBack && line.keptCount == 0, "Undo continues to an earlier pin after undoing a Desktop copy")

        let firstID = line.items.first { !$0.falling }!.id
        line.saveToDesktop(firstID)
        let secondID = line.hang(original, quietly: true)!
        line.saveToDesktop(secondID)
        try check(try Data(contentsOf: copy) == bytes && Data(contentsOf: nextCopy) == bytes,
                  "Saving the same Desktop original again allocates another free numbered filename")
        line.putBack()
        try check(fm.fileExists(atPath: copy.path) && !fm.fileExists(atPath: nextCopy.path),
                  "One undo removes only the most recent copy")
        line.putBack()
        try check(!fm.fileExists(atPath: copy.path) && line.liveCount == 1 && !line.canPutBack,
                  "A second undo removes the earlier copy without duplicating an original already back on the line")

        line.saveToDesktop(line.items.first { !$0.falling }!.id)
        let parked = root.appendingPathComponent("Moved Desktop copy.png")
        try fm.moveItem(at: copy, to: parked)
        let replacement = try png(copy.lastPathComponent, in: desktop, red: 0.1)
        let replacementBytes = try Data(contentsOf: replacement)
        _ = line.hang(replacement, quietly: true)
        line.putBack()
        try check(try Data(contentsOf: replacement) == replacementBytes && Data(contentsOf: parked) == bytes
                  && Data(contentsOf: original) == bytes && line.liveCount == 2,
                  "Undo preserves a different file now using the copy's name and the copy moved elsewhere")

        line.saveToDesktop(line.items.first { $0.url == original && !$0.falling }!.id)
        let changedOriginal = try png(original.lastPathComponent, in: desktop, red: 0.6)
        let changedBytes = try Data(contentsOf: changedOriginal)
        line.putBack()
        try check(try Data(contentsOf: original) == changedBytes && !fm.fileExists(atPath: nextCopy.path)
                  && Data(contentsOf: replacement) == replacementBytes,
                  "Undo never overwrites later edits to the Desktop original or touches a namesake")
    }

    /// Exercise real directory events, delayed file checks, and overlapping
    /// watchers. The earlier menu-only checks could not catch a saved image
    /// being picked up again by the Desktop safety watcher.
    func checkDesktopWatchers() async throws {
        // Folder listings can use /private/var where the test root uses
        // /var. Compare standardized URLs, as the production gate does.
        func canonical(_ url: URL) -> URL { url.standardizedFileURL }
        let fm = FileManager.default
        let desktop = root.appendingPathComponent("watched-desktop", isDirectory: true)
        try fm.createDirectory(at: desktop, withIntermediateDirectories: true)
        UserDefaults.standard.removeObject(forKey: "pegged")
        let line = Line(pasteboard: pasteboard, desktop: desktop)
        line.maxItems = 100
        let first = try png("Watched 1.png", in: Inbox.folder)
        let second = try png("Watched 2.png", in: Inbox.folder)
        let bytes = try [first, second].map { try Data(contentsOf: $0) }
        let ids = [line.hang(first, quietly: true)!, line.hang(second, quietly: true)!]
        var reports: [URL] = []
        var changes = 0
        let watchers = (0..<2).map { _ in
            ScreenshotWatcher(folder: desktop, anyImage: true, onNew: { url in
                reports.append(url)
                // The same gate used by AppDelegate.hangCapture, before
                // either hanging the photo or starting its flight.
                guard !line.isDesktopSave(url) else { return }
                _ = line.hang(url, quietly: true)
            }, onChange: { changes += 1; line.prune() })
        }
        defer { watchers.forEach { $0.stop() } }
        watchers.forEach { $0.start() }
        try await Task.sleep(nanoseconds: 800_000_000)
        line.saveToDesktop(ids)
        let targets = [first, second].map { desktop.appendingPathComponent($0.lastPathComponent) }
        let deadline = Date().addingTimeInterval(5)
        while reports.count < 4 && Date() < deadline { try await Task.sleep(nanoseconds: 100_000_000) }
        try check(targets.allSatisfy { target in reports.filter { canonical($0) == canonical(target) }.count >= 2 },
                  "Both live folder watchers observe both exported screenshots")
        try check(line.liveCount == 0 && targets.allSatisfy(line.isDesktopSave),
                  "Saved screenshots stay off the line after asynchronous and overlapping watcher callbacks")
        try check(try targets.map { try Data(contentsOf: $0) } == bytes,
                  "Suppressing re-hang preserves both saved files byte for byte")

        let newCapture = try png("New capture.png", in: desktop)
        let newDeadline = Date().addingTimeInterval(5)
        while line.liveCount == 0 && Date() < newDeadline { try await Task.sleep(nanoseconds: 100_000_000) }
        try check(line.items.filter { !$0.falling }.map { canonical($0.url) } == [canonical(newCapture)],
                  "A genuine new image is still picked up exactly once by overlapping watchers")
        line.putBack()
        try await Task.sleep(nanoseconds: 800_000_000)
        try check(try [first, second].map { try Data(contentsOf: $0) } == bytes,
                  "Undo after watcher callbacks restores the exported files byte for byte")
        try check(line.items.filter { !$0.falling }.map { canonical($0.url) } == [first, second, newCapture].map(canonical)
                  && targets.allSatisfy { !line.isDesktopSave($0) },
                  "Undo clears export suppression and restores the original order beside new arrivals")

        let firstID = line.items.first { canonical($0.url) == canonical(first) && !$0.falling }!.id
        line.saveToDesktop(firstID)
        try await Task.sleep(nanoseconds: 800_000_000)
        let changeCount = changes
        let parked = root.appendingPathComponent("Previously exported.png")
        try fm.moveItem(at: targets[0], to: parked)
        let removedDeadline = Date().addingTimeInterval(5)
        while changes == changeCount && Date() < removedDeadline { try await Task.sleep(nanoseconds: 100_000_000) }
        try await Task.sleep(nanoseconds: 400_000_000)
        let replacement = try png(first.lastPathComponent, in: desktop, red: 0.9)
        let replacedDeadline = Date().addingTimeInterval(5)
        while !line.items.contains(where: { canonical($0.url) == canonical(replacement) && !$0.falling }) && Date() < replacedDeadline { try await Task.sleep(nanoseconds: 100_000_000) }
        try check(line.items.contains { canonical($0.url) == canonical(replacement) && !$0.falling } && !line.isDesktopSave(replacement),
                  "A different file reusing an exported filename is accepted as a new image")
        try check(try Data(contentsOf: parked) == bytes[0],
                  "A later namesake never changes the earlier exported file")

        let secondID = line.items.first { canonical($0.url) == canonical(second) && !$0.falling }!.id
        line.saveToDesktop(secondID)
        let newID = line.items.first { canonical($0.url) == canonical(newCapture) && !$0.falling }!.id
        for _ in 0..<11 { line.pin(newID); line.unpin(newID) }
        try await Task.sleep(nanoseconds: 800_000_000)
        try check(line.isDesktopSave(targets[1]) && !line.items.contains { canonical($0.url) == canonical(targets[1]) && !$0.falling },
                  "Saved files remain suppressed after their bounded undo history expires")

        let originalBytes = try Data(contentsOf: newCapture)
        let desktopCopy = desktop.appendingPathComponent("New capture 2.png")
        line.saveToDesktop(newID)
        let copiedDeadline = Date().addingTimeInterval(5)
        while reports.filter({ canonical($0) == canonical(desktopCopy) }).count < 2 && Date() < copiedDeadline {
            try await Task.sleep(nanoseconds: 100_000_000)
        }
        try check(reports.filter { canonical($0) == canonical(desktopCopy) }.count >= 2
                  && !line.items.contains { canonical($0.url) == canonical(desktopCopy) && !$0.falling }
                  && line.isDesktopSave(desktopCopy),
                  "Both watchers observe a numbered Desktop copy without hanging it again")
        line.putBack()
        try await Task.sleep(nanoseconds: 600_000_000)
        try check(try Data(contentsOf: newCapture) == originalBytes && !fm.fileExists(atPath: desktopCopy.path)
                  && line.items.filter { canonical($0.url) == canonical(newCapture) && !$0.falling }.count == 1,
                  "Undo after copy watcher callbacks preserves the original and restores exactly one card")
    }

    /// Arrows from the newest through every photo, pinned ones included;
    /// Command and a number counts only the loose ones, from the newest.
    /// A HEIC photo goes on the clipboard as a JPEG file, or a PNG one when
    /// it has see-through parts, with its own name; any other photo as itself.
    func checkHEICCopies() throws {
        func heic(_ name: String, clear: Bool) throws -> URL {
            let url = root.appendingPathComponent("heic", isDirectory: true).appendingPathComponent(name)
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            let context = CGContext(data: nil, width: 240, height: 140, bitsPerComponent: 8, bytesPerRow: 0,
                                    space: CGColorSpaceCreateDeviceRGB(),
                                    bitmapInfo: (clear ? CGImageAlphaInfo.premultipliedLast : .noneSkipLast).rawValue)!
            context.setFillColor(CGColor(red: 0.9, green: 0.4, blue: 0.2, alpha: 1))
            context.fill(CGRect(x: 0, y: 0, width: clear ? 120 : 240, height: 140))
            let output = CGImageDestinationCreateWithURL(url as CFURL, UTType.heic.identifier as CFString, 1, nil)!
            CGImageDestinationAddImage(output, context.makeImage()!, nil)
            guard CGImageDestinationFinalize(output) else { throw CheckFailed(message: "Could not write HEIC fixture") }
            return url
        }
        let line = line()
        let photo = try heic("IMG_0001.heic", clear: false), cutOut = try heic("Sticker.heic", clear: true)
        let plain = try png("Plain.png")
        let photoID = line.hang(photo, quietly: true)!, cutOutID = line.hang(cutOut, quietly: true)!
        let plainID = line.hang(plain, quietly: true)!
        let copies = Line.clipboardCopies.standardizedFileURL.path

        line.copy(photoID)
        let jpeg = copiedURLs.first
        try check(jpeg?.lastPathComponent == "IMG_0001.jpg" && jpeg?.standardizedFileURL.path.hasPrefix(copies) == true
                  && UTType(filenameExtension: jpeg!.pathExtension) == .jpeg
                  && CGImageSourceCreateWithURL(jpeg! as CFURL, nil).flatMap { CGImageSourceGetType($0) } as String? == UTType.jpeg.identifier
                  && pasteboard.pasteboardItems?.first?.data(forType: .png) != nil,
                  "A HEIC photo is copied as a JPEG file with its own name, with its picture as PNG")
        try check(FileManager.default.fileExists(atPath: photo.path), "The HEIC photo itself stays as it is")

        line.copy(cutOutID)
        let png = copiedURLs.first
        let props = png.flatMap { CGImageSourceCreateWithURL($0 as CFURL, nil) }.flatMap { CGImageSourceCopyPropertiesAtIndex($0, 0, nil) as? [CFString: Any] }
        try check(png?.lastPathComponent == "Sticker.png" && props?[kCGImagePropertyHasAlpha] as? Bool == true,
                  "A HEIC with see-through parts is copied as a PNG file that keeps them")
        try check(jpeg.map { !FileManager.default.fileExists(atPath: $0.path) } == true,
                  "The last copy makes way for the new one")

        line.copy([photoID, cutOutID, plainID])
        try check(copiedURLs.map(\.lastPathComponent) == ["IMG_0001.jpg", "Sticker.png", "Plain.png"]
                  && copiedURLs.last?.standardizedFileURL == plain.standardizedFileURL,
                  "Several photos copy together, and a PNG goes as itself")
        try? FileManager.default.removeItem(at: Line.clipboardCopies)
    }

    func checkKeyboard() throws {
        let line = line()
        Line.keepOnLine = 100
        var ids: [UUID] = []
        for i in 0..<12 { ids.append(line.hang(try png("Key-\(i).png"), quietly: true)!) }
        line.pin(ids[0], quietly: true)
        line.pin(ids[1], quietly: true)
        let order = line.items.map(\.id)
        try check(line.highlighted == nil && line.numbered(1) == ids[11] && line.numbered(9) == ids[3] && line.numbered(10) == nil,
                  "Command and a number counts the loose photos from the newest, up to nine")
        try check(line.number(of: ids[11]) == 1 && line.number(of: ids[0]) == nil && line.number(of: ids[2]) == nil,
                  "Pinned photos and those past the ninth carry no number")
        line.moveHighlight(by: -1)
        try check(line.highlighted == ids[11], "The first arrow lands on the newest photo")
        for _ in 0..<9 { line.moveHighlight(by: -1) }
        try check(line.highlighted == order[2] && line.scroll > 0, "The arrows reach older photos and scroll them into view")
        let width: CGFloat = 1600, visible = line.visibleCount
        let newest = width / 2 + CGFloat(visible - 1) * Layout.spacing / 2
        let firstLoose = newest - CGFloat(visible - 1 - line.pinnedLead) * Layout.spacing
        let x = Layout.x(index: 2, count: line.shown.count, width: width, visible: visible,
                         scroll: line.scroll, pinned: line.pinnedLead)
        try check(abs(x - firstLoose) < 0.5, "Scrolling stops once the highlighted photo hangs whole past the pinned ones")
        line.moveHighlight(by: -1)
        line.moveHighlight(by: -1)
        try check(line.highlighted == order[0], "The arrows reach the first pinned photo")
        for _ in 0..<11 { line.moveHighlight(by: 1) }
        try check(line.highlighted == ids[11], "Moving right reaches the newest")
        line.moveHighlight(by: 1)
        try check(line.highlighted == order[0], "Past the newest the arrows go round to the first")
        line.moveHighlight(by: -1)
        try check(line.highlighted == ids[11], "And back round to the newest")
        line.discard(ids[11])
        try check(line.highlighted == nil, "A photo taken down is no longer highlighted")
        line.moveHighlight(by: -1)
        try check(line.highlighted == ids[10], "The next arrow starts again from the newest")
        Line.keepOnLine = nil
    }

    /// A file card marked Deleted comes back as it left after Put back, in
    /// its place, and alive if its file returned in the meantime.
    func checkDeletedPutBack() throws {
        let line = line()
        let files = root.appendingPathComponent("elsewhere", isDirectory: true)
        let a = try png("Gone.png", in: files), b = try png("Stays.png", in: files)
        let aID = line.hang(a, quietly: true, asFile: true)!
        _ = line.hang(b, quietly: true, asFile: true)!
        try FileManager.default.removeItem(at: a)
        line.checkFiles()
        try check(line.items.first { $0.id == aID }?.gone == true, "A deleted file's card is marked Deleted")
        line.discard([aID])
        try check(!line.items.contains { $0.url == a && !$0.falling }, "Its card is taken down")
        line.putBack()
        var live = line.items.filter { !$0.falling }
        try check(live.first?.url == a && live.first?.gone == true && live.first?.isFile == true,
                  "Put back hangs the Deleted card again, in its place")
        line.discard([live[0].id])
        _ = try png("Gone.png", in: files)
        line.putBack()
        live = line.items.filter { !$0.falling }
        try check(live.first?.url == a && live.first?.gone == false && live.first?.isFile == true,
                  "Its file came back meanwhile: the card is alive again")
    }

    /// A file card sent to the Trash comes back as a file card after Put
    /// back, a zip with no picture included, and nothing says it was lost.
    func checkTrashedFilePutBack() throws {
        var said: [String] = []
        Trouble.show = { _, main, _ in said.append(main) }
        defer { Trouble.show = nil }
        let line = line()
        let files = root.appendingPathComponent("trashed", isDirectory: true)
        try FileManager.default.createDirectory(at: files, withIntermediateDirectories: true)
        let zip = files.appendingPathComponent("Archive.zip")
        try Data([0x50, 0x4B, 0x05, 0x06] + [UInt8](repeating: 0, count: 18)).write(to: zip)
        let picture = try png("Picture.png", in: files)
        for url in [zip, picture] {
            let id = line.hang(url, quietly: true, asFile: true)!
            try check(line.trash(id, quietly: true), "\(url.lastPathComponent): a file card goes to the Trash")
            line.putBack()
            let back = line.items.first { $0.url == url && !$0.falling }
            try check(FileManager.default.fileExists(atPath: url.path) && back?.isFile == true && back?.gone == false,
                      "\(url.lastPathComponent): Put back brings the file and its file card back")
        }
        // A folder put back, then copied again, is still one card.
        let folder = files.appendingPathComponent("Folder", isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let folderID = line.hang(folder, quietly: true, asFile: true)!
        try check(line.trash(folderID, quietly: true), "Folder: a folder card goes to the Trash")
        line.putBack()
        _ = line.hang(URL(fileURLWithPath: folder.path, isDirectory: true), quietly: true, asFile: true)
        try check(line.items.filter { $0.url.path == folder.path && !$0.falling }.count == 1,
                  "Folder: put back and copied again, it is still one card")
        try check(said.isEmpty, "Nothing says a card could not be put back")
    }

    /// An image counts as whole once its real end is written, even with more
    /// after it; one cut off part way or still empty waits.
    /// A picture copied from a web page hangs as itself, and a moving one copies out as itself.
    func checkCopiedImage() throws {
        func gif(_ w: Int, _ h: Int, frames: Int, red: CGFloat) -> Data {
            let data = NSMutableData()
            let out = CGImageDestinationCreateWithData(data, UTType.gif.identifier as CFString, frames, nil)!
            for i in 0..<frames {
                let context = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0,
                                        space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
                context.setFillColor(CGColor(red: red, green: CGFloat(i) / CGFloat(frames), blue: 0.5, alpha: 1))
                context.fill(CGRect(x: 0, y: 0, width: w, height: h))
                CGImageDestinationAddImage(out, context.makeImage()!, [kCGImagePropertyGIFDictionary: [kCGImagePropertyGIFDelayTime: 0.1]] as CFDictionary)
            }
            CGImageDestinationFinalize(out)
            return data as Data
        }
        func frames(_ data: Data?) -> Int { data.flatMap { CGImageSourceCreateWithData($0 as CFData, nil) }.map(CGImageSourceGetCount) ?? 0 }
        let moving = gif(60, 40, frames: 3, red: 0.2), other = gif(60, 40, frames: 2, red: 0.9), small = gif(30, 20, frames: 2, red: 0.5)
        let still = NSBitmapImageRep(data: moving)!.tiffRepresentation!
        let board = NSPasteboard.withUniqueName()
        defer { board.releaseGlobally() }

        // Safari: the styled copy carries the GIF as its attachment.
        let rtfd = FileWrapper(directoryWithFileWrappers: [
            "TXT.rtf": FileWrapper(regularFileWithContents: Data("{\\rtf1 }".utf8)),
            "Earth.gif": FileWrapper(regularFileWithContents: moving),
        ])
        board.clearContents()
        board.setData(still, forType: .tiff)
        board.setData(rtfd.serializedRepresentation!, forType: CopiedImage.rtfdType)
        let fromRTFD = CopiedImage.original(board, still: still)
        try check(fromRTFD?.data == moving && fromRTFD?.ext == "gif" && frames(fromRTFD?.data) == 3, "A GIF attached to the styled copy is taken byte for byte, every frame")

        // Safari: the page archive holds the GIF among the page's other pictures.
        func archive(_ gifs: [Data], mime: String = "image/gif") throws -> Data {
            let subs = gifs.map { ["WebResourceMIMEType": mime, "WebResourceData": $0, "WebResourceURL": "https://example.org/a.gif"] as [String: Any] }
                + [["WebResourceMIMEType": "text/javascript", "WebResourceData": Data("x".utf8), "WebResourceURL": "https://example.org/a.js"]]
            let main: [String: Any] = ["WebResourceMIMEType": "text/html", "WebResourceData": Data("<img>".utf8), "WebResourceURL": "https://example.org/"]
            return try PropertyListSerialization.data(fromPropertyList: ["WebMainResource": main, "WebSubresources": subs], format: .binary, options: 0)
        }
        board.clearContents()
        board.setData(still, forType: .tiff)
        board.setData(try archive([small, moving]), forType: CopiedImage.archiveType)
        try check(CopiedImage.original(board, still: still)?.data == moving, "The page archive gives the one GIF as large as the still picture")
        board.clearContents()
        board.setData(still, forType: .tiff)
        board.setData(try archive([moving, other]), forType: CopiedImage.archiveType)
        try check(CopiedImage.original(board, still: still) == nil, "Two GIFs that would both do: neither is guessed at")
        board.clearContents()
        board.setData(NSBitmapImageRep(data: small)!.tiffRepresentation!, forType: .tiff)
        board.setData(rtfd.serializedRepresentation!, forType: CopiedImage.rtfdType)
        try check(CopiedImage.original(board, still: NSBitmapImageRep(data: small)!.tiffRepresentation!) == nil,
                  "A GIF of another size than the picture copied is not taken")
        board.clearContents()
        board.setData(still, forType: .tiff)
        board.setData(Data("GIF89a not really".utf8), forType: CopiedImage.gifType)
        try check(CopiedImage.original(board, still: still) == nil, "Bytes that only start like a GIF are not taken")

        // Chrome: only the address of the GIF comes with its still picture.
        board.clearContents()
        board.setData(Data("<meta charset='utf-8'><img src=\"//example.org/a/b.gif?x=1&amp;y=2\"/>".utf8), forType: .html)
        try check(CopiedImage.address(board)?.absoluteString == "https://example.org/a/b.gif?x=1&y=2" && CopiedImage.address(board)?.pathExtension == "gif",
                  "The GIF's address is read from the copied picture, entities undone")
        board.clearContents()
        board.setData(Data("<img src='https://example.org/1.gif'><img src='https://example.org/2.gif'>".utf8), forType: .html)
        try check(CopiedImage.address(board) == nil, "A copy of several pictures has no one address")
        board.clearContents()
        board.setData(Data("<img src=\"javascript:alert(1)\">".utf8), forType: .html)
        try check(CopiedImage.address(board) == nil, "Only web addresses are fetched")
        board.clearContents()
        board.setData(Data("<IMG SRC=\"data:image/gif;base64,\(moving.base64EncodedString())\">".utf8), forType: .html)
        let inline = CopiedImage.address(board).flatMap(CopiedImage.inline)
        try check(inline == moving, "A GIF written into the page is taken without fetching")

        // WebP and JPEG, as Safari copies them (measured: both in the attachment and in the archive).
        let movingWebP = Data(base64Encoded: "UklGRugAAABXRUJQVlA4WAoAAAACAAAABQAAAwAAQU5JTQYAAAAAbPz/AABBTk1GKgAAAAAAAAAAAAUAAAMAAGQAAAJWUDhMEgAAAC8FwAAADxDn5o/5j8FERPQ/EEFOTUZCAAAAAAAAAAAABQAAAwAAZAAAAFZQOEwqAAAALwXAAAAXMCQK2UaAZObPs3tgYv6jXUBB2zZMuz9egzJSZR7R//jQXmgBQU5NRkAAAAAAAAAAAAAFAAADAABkAAAAVlA4TCgAAAAvBcAAABcgEEhxMMMsFkzxYMIr5j9+CBS1bQPHejIbhTJaRP9jvawf")!
        let stillWebP = Data(base64Encoded: "UklGRjoAAABXRUJQVlA4IC4AAACwAQCdASoGAAQAAgA0JaACdLoABDAAAP75k2//kB//kB//kB//ID/iF3sYUAAA")!
        let webpStill = NSBitmapImageRep(data: movingWebP)!.tiffRepresentation!
        board.clearContents()
        board.setData(webpStill, forType: .tiff)
        board.setData(FileWrapper(directoryWithFileWrappers: ["TXT.rtf": FileWrapper(regularFileWithContents: Data("{\\rtf1 }".utf8)),
                                                              "a.webp": FileWrapper(regularFileWithContents: movingWebP)]).serializedRepresentation!, forType: CopiedImage.rtfdType)
        let fromWebP = CopiedImage.original(board, still: webpStill)
        try check(fromWebP?.data == movingWebP && fromWebP?.ext == "webp" && frames(fromWebP?.data) == 3, "A moving WebP attached to the styled copy is taken byte for byte, every frame")
        let photo = NSBitmapImageRep(data: moving)!.representation(using: .jpeg, properties: [.compressionFactor: 0.8])!
        board.clearContents()
        board.setData(still, forType: .tiff)
        board.setData(try archive([photo], mime: "image/jpeg"), forType: CopiedImage.archiveType)
        let fromJPEG = CopiedImage.original(board, still: still)
        try check(fromJPEG?.data == photo && fromJPEG?.ext == "jpg", "A JPEG photo in the page archive hangs as itself, not as a PNG made anew")
        board.clearContents()
        board.setData(still, forType: .tiff)
        board.setData(try archive([Data("RIFF\0\0\0\0WEBPVP8 not really".utf8)], mime: "image/webp"), forType: CopiedImage.archiveType)
        try check(CopiedImage.original(board, still: still) == nil, "Bytes that only start like a WebP are not taken")
        try check(CopiedImage.fetchable(URL(string: "https://example.org/a.webp")!) && CopiedImage.fetchable(URL(string: "https://example.org/a.JPG?s=1")!)
                  && !CopiedImage.fetchable(URL(string: "https://example.org/a.png")!) && !CopiedImage.fetchable(URL(string: "https://example.org/a")!),
                  "Only addresses ending as a GIF, WebP or JPEG are fetched")
        let savedFetch = UserDefaults.standard.object(forKey: "clipboardFetchImages")
        defer { UserDefaults.standard.set(savedFetch, forKey: "clipboardFetchImages") }
        UserDefaults.standard.removeObject(forKey: "clipboardFetchImages")
        let untouched = CopiedImage.fetchEnabled
        CopiedImage.fetchEnabled = false
        let turnedOff = CopiedImage.fetchEnabled
        CopiedImage.fetchEnabled = true
        try check(untouched && !turnedOff && CopiedImage.fetchEnabled, "Web pictures are fetched until that is turned off, and off stays off")

        // Copied out again from the line: as a GIF, not as its first frame.
        let folder = root.appendingPathComponent("gif", isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let file = folder.appendingPathComponent("Clipboard.gif")
        try moving.write(to: file)
        let line = line()
        let id = line.hang(file, quietly: true)!
        line.copy(id)
        let item = pasteboard.pasteboardItems?.first
        try check(item?.data(forType: CopiedImage.gifType) == moving && item?.data(forType: .png) == nil && item?.string(forType: .fileURL) != nil,
                  "A GIF on the line copies as a GIF with its file, without a still PNG")
        let webpFile = folder.appendingPathComponent("Clipboard.webp"), stillFile = folder.appendingPathComponent("Still.webp")
        try movingWebP.write(to: webpFile)
        try stillWebP.write(to: stillFile)
        line.copy(line.hang(webpFile, quietly: true)!)
        let webpItem = pasteboard.pasteboardItems?.first
        try check(webpItem?.data(forType: CopiedImage.webpType) == movingWebP && webpItem?.data(forType: .png) == nil,
                  "A moving WebP on the line copies as a WebP, without a still PNG")
        line.copy(line.hang(stillFile, quietly: true)!)
        let stillItem = pasteboard.pasteboardItems?.first
        try check(stillItem?.data(forType: CopiedImage.webpType) == nil && stillItem?.data(forType: .png) != nil,
                  "A still WebP on the line copies as a PNG, as any picture")
    }

    /// The line stays out of screenshots unless turned off, so a second
    /// screenshot can be taken while it is still down.
    func checkLineOutOfCaptures() throws {
        let saved = UserDefaults.standard.object(forKey: "showLineInCaptures")
        defer { UserDefaults.standard.set(saved, forKey: "showLineInCaptures") }
        UserDefaults.standard.removeObject(forKey: "showLineInCaptures")
        try check(LinePanel.hidesFromCaptures && LinePanel(content: NSView()).sharingType == .none,
                  "Out of the box the line is left out of screenshots")
        LinePanel.hidesFromCaptures = false
        try check(LinePanel(content: NSView()).sharingType == .readOnly, "Turned off, the line shows in screenshots again")
    }

    func checkWholeImages() throws {
        let folder = root.appendingPathComponent("whole", isDirectory: true)
        let context = CGContext(data: nil, width: 400, height: 300, bitsPerComponent: 8, bytesPerRow: 0,
                                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        for x in stride(from: 0, to: 400, by: 7) {
            context.setFillColor(CGColor(red: CGFloat(x) / 400, green: 0.4, blue: 0.7, alpha: 1))
            context.fill(CGRect(x: x, y: 0, width: 5, height: 300))
        }
        let image = context.makeImage()!
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        for type in [UTType.jpeg, UTType.png] {
            let data = NSMutableData()
            let out = CGImageDestinationCreateWithData(data, type.identifier as CFString, 1, nil)!
            // A thumbnail inside carries an end mark of its own.
            CGImageDestinationAddImage(out, image, [kCGImageDestinationEmbedThumbnail: true] as CFDictionary)
            guard CGImageDestinationFinalize(out) else { throw CheckFailed(message: "Could not write fixture") }
            let full = data as Data
            let ext = type == .jpeg ? "jpg" : "png"
            func whole(_ bytes: Data, _ name: String) throws -> Bool {
                let url = folder.appendingPathComponent("\(name).\(ext)")
                try bytes.write(to: url)
                return ScreenshotWatcher.isWhole(url, size: bytes.count, before: bytes.count)
            }
            try check(try whole(full, "full"), "\(ext): a finished image is whole")
            try check(try whole(full + Data(repeating: 0x20, count: 64), "appended"), "\(ext): with more written after its end, it is whole")
            try check(!(try whole(full.prefix(full.count / 2), "half")), "\(ext): cut off half way, it waits")
            try check(!(try whole(full.prefix(full.count - 40), "almost")), "\(ext): cut off near the end, it waits")
            try check(!(try whole(Data(), "empty")), "\(ext): an empty file waits")
        }
    }

    /// On a Mac not set to Korean, a CP949 note with Korean letters next to
    /// Latin letters and digits is still read as Korean, and m² stays m².
    func checkKoreanNextToLatin() throws {
        let cp949 = String.Encoding(rawValue: CFStringConvertEncodingToNSStringEncoding(CFStringEncoding(CFStringEncodings.dosKorean.rawValue)))
        for sample in ["1개 2개 3개", "A동 3개", "101동", "Room 갈 101"] {
            let read = readText(sample.data(using: cp949)!, languages: ["en-US"])
            try check(read == sample, "English Mac reads CP949 “\(sample)” as Korean, not \(read ?? "nothing")")
        }
        try check(readText("5 m\u{B2}, \u{BD} cup".data(using: .isoLatin1)!, languages: ["en-US"]) == "5 m², ½ cup",
                  "A Latin-1 m² and ½ stay as they are")
        let big5 = String.Encoding(rawValue: CFStringConvertEncodingToNSStringEncoding(CFStringEncoding(CFStringEncodings.big5.rawValue)))
        for sample in ["設定", "許可", "設定 確定 許可 密碼", "請輸入密碼"] {
            let read = readText(sample.data(using: big5)!, languages: ["en-US"])
            try check(read == sample, "English Mac reads Big5 “\(sample)” as Chinese, not \(read ?? "nothing")")
        }
        // One word alone, whose bytes are also Western signs and letters in turn.
        for language in ["en-US", "ko-KR", "fr-FR", "ja-JP"] {
            for sample in ["確定", "密碼", "登出", "刪除", "訊息", "台灣"] {
                let read = readText(sample.data(using: big5)!, languages: [language])
                try check(read == sample, "A \(language) Mac reads Big5 “\(sample)” as Chinese, not \(read ?? "nothing")")
            }
        }
        for sample in ["\u{BD} cup", "\u{A9}CliPeg", "«Né»", "«Où»", "«A»", "\u{A3}5 \u{A3}6", "20°C \u{B1}2°C", "\u{A7}A \u{A7}B", "¡Olé!", "ÉTÉS", "\u{AE}Nestlé"] {
            let read = readText(sample.data(using: .windowsCP1252)!, languages: ["en-US"])
            try check(read == sample, "Western “\(sample)” stays as it is, not \(read ?? "nothing")")
        }
        // Every letter of the common Korean set, next to a Latin letter and a digit.
        var right = 0, all = 0
        for lead in 0xB0...0xC8 {
            for trail in 0xA1...0xFE {
                let bytes = Data([0x41, UInt8(lead), UInt8(trail), 0x20, 0x33, UInt8(lead), UInt8(trail)])
                guard let letter = String(data: Data([UInt8(lead), UInt8(trail)]), encoding: cp949) else { continue }
                all += 1
                if readText(bytes, languages: ["en-US"]) == "A\(letter) 3\(letter)" { right += 1 }
            }
        }
        print("Korean letters next to A and 3 read right: \(right)/\(all)")
        try check(all == 2350 && right >= 2062, "Most of the 2,350 common Korean letters read right next to Latin")
    }

    /// What failed before the menu bar icon was there shows as one note.
    func checkTroubleBeforeIcon() throws {
        Trouble.forgetForTest()
        Trouble.show = nil
        Trouble.tell("one", "First", "Why first")
        Trouble.say("Second")
        var shown: [(String, String)] = []
        Trouble.show = { shown.append(($1, $2)) }
        defer { Trouble.show = nil; Trouble.forgetForTest() }
        Trouble.flush()
        try check(shown.count == 1 && shown[0].0 == "First" && shown[0].1 == "Why first\n\nSecond",
                  "Notes from before the icon come together in one")
    }

    /// A replacement Space window attaches the hosting view before restoring
    /// its width. A pinned knot may then sit beyond the temporary right edge.
    func checkWindowReattachment() throws {
        let line = line()
        Line.keepOnLine = 100
        for i in 0..<9 {
            let id = line.hang(try png("Reattach-\(i).png"), quietly: true)!
            if i < 6 { line.pin(id, quietly: true) }
        }
        show(line)
        // Only cards on screen take clicks; those scrolled out of view have no
        // hit region, before or after.
        let onScreen = line.hitRects.count
        let content = window.contentView!
        window.contentView = NSView()
        let replacement = LinePanel(content: content)
        replacement.setFrame(window.frame, display: false)
        replacement.orderFrontRegardless()
        pump(0.3)
        try check(line.items.count == 9 && line.pinnedLead == 6,
                  "Reattaching a scrolling line preserves all photos and pins without crashing")
        try check(onScreen > 0 && onScreen < 9 && line.hitRects.count == onScreen,
                  "Cards on screen regain hit regions after the window width is restored")
        replacement.orderOut(nil)
    }

    func cleanUp() {
        window?.orderOut(nil)
        pasteboard.releaseGlobally()
        UserDefaults.standard.removePersistentDomain(forName: Bundle.main.bundleIdentifier!)
    }
}

@main struct RunSelectionChecks {
    @MainActor static func main() {
        guard Bundle.main.bundleIdentifier == "local.clipeg.selection-checks", CommandLine.arguments.count == 2 else {
            fatalError("Run with scripts/test-selection.sh")
        }
        _ = NSApplication.shared
        NSApp.setActivationPolicy(.accessory)
        SearchIndex.place = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
            .appendingPathComponent("SearchIndex.json")
        let checks = SelectionChecks(root: URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true))
        defer { checks.cleanUp() }
        do { try checks.run() }
        catch {
            print("FAIL: \(error)")
            checks.cleanUp()
            exit(1)
        }
        // Watcher callbacks arrive on DispatchQueue.main. Yield between
        // checks inside the application loop so delivery does not depend
        // on reentrant RunLoop draining in a synchronous main-actor call.
        Task { @MainActor in
            do {
                try await checks.checkDesktopWatchers()
                print("\(checks.passed) selection checks passed")
                checks.cleanUp()
                exit(0)
            } catch {
                print("FAIL: \(error)")
                checks.cleanUp()
                exit(1)
            }
        }
        NSApp.run()
    }
}
