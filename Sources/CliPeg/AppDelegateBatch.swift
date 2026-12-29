import AppKit

/// Compressing files you already have, wired to the menu bar icon and to
/// Finder's services.
extension AppDelegate {
    /// The service in Finder's menu for pictures, recordings, PDFs and
    /// folders.
    @objc func compressWithCliPeg(_ pasteboard: NSPasteboard, userData: String?,
                                 error: AutoreleasingUnsafeMutablePointer<NSString?>) {
        let urls = pasteboard.readObjects(forClasses: [NSURL.self],
                                          options: [.urlReadingFileURLsOnly: true]) as? [URL] ?? []
        guard !urls.isEmpty else { return }
        Batch.shared.add(urls)
    }

    /// Called once the menu bar icon exists.
    func setUpBatch() {
        let target = StatusDropTarget()
        target.onDrop = { urls in Batch.shared.add(urls) }
        target.attach(to: statusItem.button)
        Self.dropTarget = target
        Batch.shared.onProgress = { [weak self] in self?.showBatchProgress() }
        Batch.shared.onFinish = { [weak self] kind, main, rest in self?.showBatchSummary(kind, main, rest) }
        Trouble.show = { kind, main, rest in Notice.show(kind, main, rest) }
        Notice.anchor = { [weak self] in
            // Pushed off the menu bar by other icons: no place to point at.
            // (A menu bar window does not report itself occluded, and it
            // reaches a little above the screen, so only its middle tells.)
            guard let window = self?.statusItem?.button?.window, window.isVisible,
                  NSScreen.screens.contains(where: { $0.frame.contains(NSPoint(x: window.frame.midX, y: window.frame.midY)) })
            else { return nil }
            return window.frame
        }
        Trouble.flush()
    }

    private static var dropTarget: StatusDropTarget?

    private func showBatchProgress() {
        guard let button = statusItem.button else { return }
        if let image = Batch.shared.statusImage {
            button.image = image
            button.appearsDisabled = false
            statusTip?.text = Batch.shared.progressTitle
            Batch.shared.menuLine?.title = Batch.shared.progressTitle
        }
    }

    /// What the run did, under the menu bar icon.
    private func showBatchSummary(_ kind: NoticeKind, _ main: String, _ rest: String) {
        refreshStatusIcon()
        Notice.show(kind, main, rest)
    }
}
