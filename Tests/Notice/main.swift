import AppKit

// Every notice in every language, laid out as the notice lays it out: the
// title on at most two lines, each sentence on at most three, no word alone
// on a last line, and numbers kept with their units. Korean titles on one.

let resources = URL(fileURLWithPath: "Sources/CliPeg/Resources")
let titles = [
    "Could not open it", "Could not copy it", "Could not compress this file", "Could not restore the original",
    "%d could not be restored", "Nothing CliPeg can compress there", "Nothing got smaller", "%d files, %@ → %@",
    "A keyboard shortcut is in use by another app", "Something copied was too large to hang",
    "What you copied could not be hung", "CliPeg could not save its records", "Only the first %d files were hung",
    "%d could not be put back", "Markup could not be saved", "Could not share", "This recording cannot be trimmed",
    "The trimmed recording could not be saved",
]
let rests = [
    "No app opens this file, or it was moved or deleted.", "The clipboard still has what was copied before.",
    "The file was moved or deleted.", "CliPeg cannot compress this kind of file.",
    "Try again from the photo's menu on the line.", "The file changed while it was being compressed.",
    "Originals are kept for only %d days, and this one is already gone.",
    "Originals are kept for only %d days, and these are already gone.",
    "Check that the file is not open in another app, then try again.",
    "Check that the files are not open in another app, then try again from the menu.",
    "%d already small, left as they were", "%d could not be compressed", "Stopped",
    "Choose another in the menu, under Shortcut.", "Up to 100,000 characters of text or 64 MB of image.",
    "The disk may be full. What you see now is unchanged.", "The Trash was emptied, or the file was moved.",
    "The picture on the line is unchanged.", "The recording on the line is unchanged.",
]

func fill(_ s: String) -> String {
    var out = s.replacingOccurrences(of: "%2$d", with: "12").replacingOccurrences(of: "%1$d", with: "3")
    out = out.replacingOccurrences(of: "%d", with: "7")
    for v in ["48.3 MB", "18.4 MB"] { if let r = out.range(of: "%@") { out.replaceSubrange(r, with: v) } }
    return out
}

/// Space-separated words on the last line, or letters for languages
/// written without spaces.
func lonely(_ a: NSAttributedString, _ w: CGFloat) -> String? {
    let ranges = NoticeLayout.lineRanges(a, w)
    guard ranges.count > 1, let last = ranges.last else { return nil }
    let text = (a.string as NSString).substring(with: last).trimmingCharacters(in: .whitespacesAndNewlines)
    let words = text.split(whereSeparator: { $0 == " " || $0 == "\u{00A0}" }).count
    let spaced = a.string.contains(" ")
    if spaced ? words < 2 : text.count < 4 { return text }
    return nil
}

var problems: [String] = []
var checked = 0
var twoLine = 0
var tightest: (String, CGFloat) = ("", 0)
let folders = try FileManager.default.contentsOfDirectory(atPath: resources.path).filter { $0.hasSuffix(".lproj") }.sorted()
for folder in folders {
    let table = NSDictionary(contentsOf: resources.appendingPathComponent(folder).appendingPathComponent("Localizable.strings")) as? [String: String] ?? [:]
    let lang = folder.replacingOccurrences(of: ".lproj", with: "")
    for key in titles {
        var s = fill(table[key] ?? key)
        if key.hasPrefix("%d files") { s = "−62% · " + s }
        let a = NoticeLayout.text(s, NoticeLayout.titleFont, .black)
        let n = NoticeLayout.lines(a, NoticeLayout.textWidth)
        let width = a.size().width
        if width > tightest.1 { tightest = ("\(lang): \(s)", width) }
        if n > (lang == "ko" ? 1 : 2) { problems.append("\(lang) title on \(n) lines: \(s)") }
        if n > 1, let alone = lonely(a, NoticeLayout.balanced(a, NoticeLayout.textWidth)) {
            problems.append("\(lang) title alone on the last line «\(alone)»: \(s)")
        }
        if n > 1 { twoLine += 1 }
        checked += 1
    }
    for key in rests {
        for sentence in NoticeLayout.sentences(fill(table[key] ?? key)) where !sentence.isEmpty {
            let a = NoticeLayout.text(sentence, NoticeLayout.bodyFont, .black)
            let n = NoticeLayout.lines(a, NoticeLayout.textWidth)
            if n > 3 { problems.append("\(lang) sentence on \(n) lines: \(sentence)") }
            let w = NoticeLayout.balanced(a, NoticeLayout.textWidth)
            if let alone = lonely(a, w) { problems.append("\(lang) alone on the last line «\(alone)»: \(sentence)") }
            if sentence.range(of: #"\d "#, options: .regularExpression) != nil, a.string.range(of: #"\d "#, options: .regularExpression) != nil {
                problems.append("\(lang) number apart from its unit: \(sentence)")
            }
            checked += 1
        }
    }
}

// The rules themselves.
let glued = NoticeLayout.glue("7 days, 10만 자")
if glued != "7\u{00A0}days, 10만\u{00A0}자" { problems.append("glue: \(glued)") }
let split = NoticeLayout.sentences("The disk may be full. What you see now is unchanged.\n\nNext")
if split != ["The disk may be full.", "What you see now is unchanged.", "", "Next"] { problems.append("sentences: \(split)") }
if NoticeLayout.sentences("一つ目。二つ目。") != ["一つ目。", "二つ目。"] { problems.append("sentences ja") }

print("widest title (\(Int(NoticeLayout.textWidth)) room): \(Int(tightest.1)) · \(tightest.0)")
for p in problems { print("FAIL " + p) }
print("titles on two lines: \(twoLine)")
print(problems.isEmpty ? "ALL OK \(checked)" : "\(problems.count) problems of \(checked)")
exit(problems.isEmpty ? 0 : 1)
