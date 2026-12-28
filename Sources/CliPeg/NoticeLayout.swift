import AppKit

/// How a notice's words are laid out: the same width every time, the title
/// on one line, each sentence of the rest on lines of its own, never broken
/// inside a word or between a number and its unit, and two lines of a
/// sentence of even length rather than one word left alone on the last.
enum NoticeLayout {
    static let width: CGFloat = 340
    static let padX: CGFloat = 14
    static let padY: CGFloat = 12
    static let icon: CGFloat = 28
    static let gap: CGFloat = 12
    static let lineGap: CGFloat = 4
    /// Room for the words beside the icon.
    static var textWidth: CGFloat { width - padX * 2 - icon - gap }

    static let titleFont = NSFont.systemFont(ofSize: 15, weight: .semibold)
    static let bodyFont = NSFont.systemFont(ofSize: 13)

    /// A number keeps its unit: "7 days", "10만 자" never break between them.
    static func glue(_ s: String) -> String {
        s.replacingOccurrences(of: #"(\d[만억천]?) "#, with: "$1\u{00A0}", options: .regularExpression)
    }

    /// Each sentence on a line of its own. A blank line between two notes
    /// told at once stays as an empty string.
    static func sentences(_ rest: String) -> [String] {
        rest.components(separatedBy: "\n").flatMap { line -> [String] in
            let trimmed = line.trimmingCharacters(in: .whitespaces)
            guard !trimmed.isEmpty else { return [""] }
            // After . ! ? and a space, or after 。！？ in Chinese and Japanese.
            let marked = trimmed
                .replacingOccurrences(of: #"([.!?;।])\s+"#, with: "$1\u{1}", options: .regularExpression)
                .replacingOccurrences(of: #"([。！？])"#, with: "$1\u{1}", options: .regularExpression)
            return marked.components(separatedBy: "\u{1}")
                .map { $0.trimmingCharacters(in: .whitespaces) }
                .filter { !$0.isEmpty }
        }
    }

    static func paragraph() -> NSParagraphStyle {
        let p = NSMutableParagraphStyle()
        p.lineBreakMode = .byWordWrapping
        // Korean breaks between words, as Latin does, not between letters.
        p.lineBreakStrategy = [.hangulWordPriority, .pushOut]
        p.lineSpacing = 2
        return p
    }

    static func text(_ s: String, _ font: NSFont, _ color: NSColor) -> NSAttributedString {
        NSAttributedString(string: glue(s), attributes: [.font: font, .foregroundColor: color, .paragraphStyle: paragraph()])
    }

    static func height(_ a: NSAttributedString, _ w: CGFloat) -> CGFloat {
        ceil(a.boundingRect(with: NSSize(width: w, height: 10_000),
                            options: [.usesLineFragmentOrigin, .usesFontLeading]).height)
    }

    /// Where each line ends, as laid out at width `w`.
    static func lineRanges(_ a: NSAttributedString, _ w: CGFloat) -> [NSRange] {
        let storage = NSTextStorage(attributedString: a)
        let manager = NSLayoutManager()
        let container = NSTextContainer(size: NSSize(width: w, height: 10_000))
        container.lineFragmentPadding = 0
        manager.addTextContainer(container)
        storage.addLayoutManager(manager)
        manager.ensureLayout(for: container)
        var ranges: [NSRange] = []
        manager.enumerateLineFragments(forGlyphRange: NSRange(location: 0, length: manager.numberOfGlyphs)) { _, _, _, glyphs, _ in
            ranges.append(manager.characterRange(forGlyphRange: glyphs, actualGlyphRange: nil))
        }
        return ranges
    }

    static func lines(_ a: NSAttributedString, _ w: CGFloat) -> Int { max(1, lineRanges(a, w).count) }

    /// The narrowest width with the same number of lines: lines of even
    /// length, no word alone on the last.
    static func balanced(_ a: NSAttributedString, _ w: CGFloat) -> CGFloat {
        let n = lines(a, w)
        guard n > 1 else { return w }
        var lo = w / CGFloat(n), hi = w
        while hi - lo > 1 {
            let mid = (lo + hi) / 2
            if lines(a, mid) > n { lo = mid } else { hi = mid }
        }
        return ceil(hi)
    }

    /// The words of a notice, each with the width it is drawn at.
    struct Block { let text: NSAttributedString; let width: CGFloat; let height: CGFloat; let gapBefore: CGFloat }

    static func blocks(title: String, rest: String, titleColor: NSColor, bodyColor: NSColor) -> [Block] {
        var out: [Block] = []
        let t = text(title, titleFont, titleColor)
        let tw = balanced(t, textWidth)
        out.append(Block(text: t, width: tw, height: height(t, tw), gapBefore: 0))
        var gap = lineGap
        for s in sentences(rest) {
            // A blank line between two notes: a wider gap, no block.
            if s.isEmpty { gap = lineGap * 3; continue }
            let a = text(s, bodyFont, bodyColor)
            let w = balanced(a, textWidth)
            out.append(Block(text: a, width: w, height: height(a, w), gapBefore: gap))
            gap = lineGap
        }
        return out
    }

    /// The height of the whole notice.
    static func boxHeight(_ blocks: [Block]) -> CGFloat {
        let words = blocks.reduce(0) { $0 + $1.gapBefore + $1.height }
        return max(words, icon) + padY * 2
    }
}
