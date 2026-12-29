import AppKit

// Real windows on the real screen, but the pointer is a number set here.
var failed = 0, passed = 0
@MainActor func check(_ ok: Bool, _ what: String) {
    if ok { passed += 1 } else { failed += 1; print("FAIL \(what)") }
}
@MainActor func wait(_ s: Double) { RunLoop.main.run(until: Date().addingTimeInterval(s)) }

MainActor.assumeIsolated {
    _ = NSApplication.shared
    NSApp.setActivationPolicy(.accessory)
    guard let screen = NSScreen.screens.first?.frame else { print("no screen"); exit(1) }
    let icon = NSRect(x: screen.midX, y: screen.maxY - 30, width: 34, height: 32)
    let on = NSPoint(x: icon.midX, y: icon.midY), away = NSPoint(x: icon.midX - 300, y: screen.midY)
    var at = away, down = false
    let tip = StatusTip(nil, icon: { icon }, pointer: { at }, pressed: { down })
    tip.text = "클리펙, 복사한 이미지 거는 중\n가랜드에 5개"
    let long = StatusTip.delay + 0.4

    // The bug: the pointer only brushed the icon and macOS showed the tip later, elsewhere.
    at = on; tip.entered(); wait(0.2); at = away; wait(long)
    check(tip.shownForTest == nil, "brushed the icon: no tip afterwards")
    at = away; tip.entered(); wait(long)
    check(tip.shownForTest == nil, "told late, pointer already away: no tip")

    // Rests on the icon.
    at = on; tip.entered(); wait(0.3)
    check(tip.shownForTest == nil, "not before the delay")
    wait(long)
    let shown = tip.shownForTest
    check(shown != nil, "rests on the icon: tip")
    if let shown {
        check(shown.maxY <= icon.minY && shown.maxY > icon.minY - 10, "right under the icon")
        check(abs(shown.midX - icon.midX) < 1.5, "centred on the icon")
    }
    // The line changes while it shows, as when a copied picture hangs.
    for i in 6...12 { tip.text = "클리펙, 복사한 이미지 거는 중\n가랜드에 \(i)개"; wait(0.05) }
    check(tip.shownForTest != nil, "stays while the words change")
    // Leaves, and macOS says nothing about it.
    at = away; wait(0.25)
    check(tip.shownForTest == nil, "gone within a quarter second without an exit event")
    tip.text = "가랜드에 13개"; wait(long)
    check(tip.shownForTest == nil, "new words do not bring it back")

    // The very top edge of the screen.
    at = NSPoint(x: icon.midX, y: screen.maxY); tip.entered(); wait(long)
    check(tip.shownForTest != nil, "top edge counts as the icon")
    // Pressed or menu open.
    down = true; wait(0.25)
    check(tip.shownForTest == nil, "a press closes it")
    down = false; wait(long)
    check(tip.shownForTest == nil, "stays quiet after a press")
    at = on; tip.entered(); wait(long); tip.menuOpened()
    check(tip.shownForTest == nil, "the menu closes it at once")
    // At the right edge of the screen it stays on it.
    let edge = NSRect(x: screen.maxX - 34, y: icon.minY, width: 34, height: 32)
    let corner = StatusTip(nil, icon: { edge }, pointer: { NSPoint(x: edge.midX, y: edge.midY) }, pressed: { false })
    corner.text = tip.text + " 아주 긴 안내 글이 들어가도"; corner.entered(); wait(long)
    check((corner.shownForTest?.maxX ?? .infinity) <= screen.maxX, "kept on the screen")
    corner.menuOpened()
}
print("status tip: \(passed) passed, \(failed) failed")
exit(failed == 0 ? 0 : 1)
