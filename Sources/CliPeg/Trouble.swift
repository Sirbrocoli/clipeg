import AppKit
import os

/// Something failed that you would otherwise not notice: a file not saved,
/// a shortcut not registered. Each kind is said once a run, in one line
/// under the menu bar icon, and always written to the log.
@MainActor
enum Trouble {
    /// Set by the app once the menu bar icon exists: shows one line under it.
    static var show: ((NoticeKind, String, String) -> Void)?
    private static var told: Set<String> = []
    private static var waiting: [(NoticeKind, String, String)] = []
    private static let log = Logger(subsystem: "io.github.sirbrocoli.clipeg", category: "trouble")

    /// `kind` keeps it to once a run; `detail` goes only to the log.
    static func tell(_ kind: String, _ message: String, _ more: String = "", detail: String = "",
                     as look: NoticeKind = .failed) {
        log.error("\(kind, privacy: .public): \(detail, privacy: .public)")
        guard told.insert(kind).inserted else { return }
        if let show { show(look, message, more) } else { waiting.append((look, message, more)) }
    }

    /// Every time: for something you just asked for.
    static func say(_ message: String, _ more: String = "", as look: NoticeKind = .failed) {
        if let show { show(look, message, more) } else { waiting.append((look, message, more)) }
    }

    /// What failed before the menu bar icon was there, all in one note:
    /// one after another, each would close the one before.
    static func flush() {
        guard let show, let first = waiting.first else { return }
        let rest = waiting.dropFirst().map { $0.2.isEmpty ? $0.1 : "\($0.1)\n\($0.2)" }
        let look: NoticeKind = waiting.contains { $0.0 == .failed } ? .failed : first.0
        waiting = []
        show(look, first.1, ([first.2] + rest).filter { !$0.isEmpty }.joined(separator: "\n\n"))
    }

    /// Only for the self-test.
    static func forgetForTest() { told = []; waiting = [] }
}
