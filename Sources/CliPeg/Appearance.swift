import AppKit

/// Light or dark: as System Settings says, always one of them, or light by
/// day and dark at night. The line, its cards and menus follow; the menu bar
/// icon follows the menu bar.
enum AppearanceMode: String, CaseIterable {
    case system, light, dark, dayNight
}

@MainActor
enum AppAppearance {
    private static let key = "appearanceMode"
    /// Light from 7:00 until 19:00.
    nonisolated static let dayStarts = 7, nightStarts = 19

    static var mode: AppearanceMode {
        get { UserDefaults.standard.string(forKey: key).flatMap(AppearanceMode.init) ?? .system }
        set {
            UserDefaults.standard.set(newValue.rawValue, forKey: key)
            apply()
        }
    }

    /// Called when what CliPeg looks like changed, by the setting or by the
    /// Mac itself: pictures drawn ahead, like file cards and notes, are
    /// drawn again.
    static var onChange: (() -> Void)?

    private static var timer: Timer?
    private static var watch: NSKeyValueObservation?
    private static var last: NSAppearance.Name?

    nonisolated static func isDay(_ date: Date, calendar: Calendar = .current) -> Bool {
        let hour = calendar.component(.hour, from: date)
        return hour >= dayStarts && hour < nightStarts
    }

    /// The next 7:00 or 19:00 after `date`.
    nonisolated static func nextSwitch(after date: Date, calendar: Calendar = .current) -> Date {
        let hour = isDay(date, calendar: calendar) ? nightStarts : dayStarts
        return calendar.nextDate(after: date, matching: DateComponents(hour: hour, minute: 0, second: 0),
                                 matchingPolicy: .nextTime) ?? date.addingTimeInterval(3600)
    }

    static func start() {
        last = NSApp.effectiveAppearance.bestMatch(from: [.aqua, .darkAqua])
        watch = NSApp.observe(\.effectiveAppearance) { _, _ in
            DispatchQueue.main.async { MainActor.assumeIsolated { changed() } }
        }
        // A timer is late after sleep or a change of clock: looked at again.
        let center = NSWorkspace.shared.notificationCenter
        center.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated { apply() }
        }
        for name in [Notification.Name.NSSystemClockDidChange, .NSSystemTimeZoneDidChange] {
            NotificationCenter.default.addObserver(forName: name, object: nil, queue: .main) { _ in
                MainActor.assumeIsolated { apply() }
            }
        }
        apply()
    }

    static func apply() {
        timer?.invalidate()
        timer = nil
        switch mode {
        case .system: NSApp.appearance = nil
        case .light: NSApp.appearance = NSAppearance(named: .aqua)
        case .dark: NSApp.appearance = NSAppearance(named: .darkAqua)
        case .dayNight:
            let now = Date()
            NSApp.appearance = NSAppearance(named: isDay(now) ? .aqua : .darkAqua)
            let t = Timer(fire: nextSwitch(after: now).addingTimeInterval(1), interval: 0, repeats: false) { _ in
                MainActor.assumeIsolated { apply() }
            }
            RunLoop.main.add(t, forMode: .common)
            timer = t
        }
        changed()
    }

    private static func changed() {
        let now = NSApp.effectiveAppearance.bestMatch(from: [.aqua, .darkAqua])
        guard now != last else { return }
        last = now
        onChange?()
    }
}
