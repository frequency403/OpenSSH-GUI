import Cocoa
import ApplicationServices
let a = Array(CommandLine.arguments.dropFirst())
let cmd = a[0]
func app() -> NSRunningApplication? { NSWorkspace.shared.runningApplications.first { $0.executableURL?.lastPathComponent == "OpenSSH_GUI" } }
func attr(_ e: AXUIElement, _ n: String) -> CFTypeRef? { var v: CFTypeRef?; return AXUIElementCopyAttributeValue(e, n as CFString, &v) == .success ? v : nil }
func str(_ e: AXUIElement, _ n: String) -> String { (attr(e, n) as? String) ?? (attr(e, n) as? NSNumber)?.stringValue ?? "" }
func frame(_ e: AXUIElement) -> CGRect {
  var p = CGPoint.zero, s = CGSize.zero
  if let v = attr(e, "AXPosition") { AXValueGetValue(v as! AXValue, .cgPoint, &p) }
  if let v = attr(e, "AXSize") { AXValueGetValue(v as! AXValue, .cgSize, &s) }
  return CGRect(origin: p, size: s)
}
func kids(_ e: AXUIElement) -> [AXUIElement] { (attr(e, "AXChildren") as? [AXUIElement]) ?? [] }
struct N { let e: AXUIElement; let d: Int; let role: String; let t: [String]; let f: CGRect }
func walk(_ e: AXUIElement, _ d: Int, _ out: inout [N]) {
  if d > 40 || out.count > 3000 { return }
  let r = str(e, "AXRole"); if r == "AXMenuBar" { return }
  out.append(N(e: e, d: d, role: r, t: [str(e, "AXTitle"), str(e, "AXDescription"), str(e, "AXValue"), str(e, "AXIdentifier"), str(e, "AXHelp")], f: frame(e)))
  for k in kids(e) { walk(k, d + 1, &out) }
}
func tree() -> [N] {
  guard let p = app() else { return [] }
  let root = AXUIElementCreateApplication(p.processIdentifier); var o: [N] = []
  walk(root, 0, &o)
  return o
}
func post(_ e: CGEvent?) { e?.post(tap: .cghidEventTap); usleep(40000) }
func click(_ p: CGPoint) {
  post(CGEvent(mouseEventSource: nil, mouseType: .mouseMoved, mouseCursorPosition: p, mouseButton: .left)); usleep(250000)
  post(CGEvent(mouseEventSource: nil, mouseType: .leftMouseDown, mouseCursorPosition: p, mouseButton: .left)); usleep(60000)
  post(CGEvent(mouseEventSource: nil, mouseType: .leftMouseUp, mouseCursorPosition: p, mouseButton: .left))
}
// The last match belongs to the row or window that opened last; "first" takes the first one.
func find(_ s: String, _ role: String) -> [N] { tree().filter { n in n.f.width > 0 && (role.isEmpty || n.role.contains(role)) && n.t.contains { $0 == s || (s.hasSuffix("*") && $0.hasPrefix(s.dropLast())) } } }
switch cmd {
case "trusted": print("trusted", AXIsProcessTrusted())
case "dump": for n in tree() { print(String(repeating: " ", count: n.d) + n.role + " " + n.t.map { $0.replacingOccurrences(of: "\n", with: "/").prefix(70) }.joined(separator: "|") + " \(Int(n.f.minX)),\(Int(n.f.minY)) \(Int(n.f.width))x\(Int(n.f.height))") }
case "wins":
  let ax = tree().filter { $0.role == "AXWindow" || $0.role == "AXSheet" }.map { $0.t[0] }
  print(ax.joined(separator: " | "))
case "click":
  let m = find(a[1], a.count > 2 ? a[2] : ""); let i = a.count > 3 ? Int(a[3])! : 0
  if m.count > i { let f = m[i].f; click(CGPoint(x: f.midX, y: f.midY)) } else { print("NOT FOUND \(a[1])"); exit(1) }
case "at": click(CGPoint(x: Double(a[1])!, y: Double(a[2])!))
case "wait":
  let end = Date().addingTimeInterval(Double(a[2])!)
  while find(a[1], "").isEmpty { if Date() > end { print("TIMEOUT \(a[1])"); exit(1) }; usleep(300000) }
case "type":
  for c in a[1] { let u = Array(String(c).utf16); for d in [true, false] { let e = CGEvent(keyboardEventSource: nil, virtualKey: 0, keyDown: d); e?.flags = []; e?.keyboardSetUnicodeString(stringLength: u.count, unicodeString: u); post(e) } }
case "key":
  var fl: CGEventFlags = []; if a.count > 2 { if a[2].contains("c") { fl.insert(.maskCommand) }; if a[2].contains("s") { fl.insert(.maskShift) } }
  for d in [true, false] { let e = CGEvent(keyboardEventSource: nil, virtualKey: CGKeyCode(Int(a[1])!), keyDown: d); e?.flags = fl; post(e) }
case "close":
  for _ in 0..<4 {
    guard let w = tree().first(where: { $0.role == "AXWindow" && !$0.t[0].isEmpty && !$0.t[0].hasPrefix("OpenSSH GUI v") }) else { break }
    if let b = attr(w.e, "AXCloseButton") { AXUIElementPerformAction(b as! AXUIElement, "AXPress" as CFString) } else { post(CGEvent(keyboardEventSource: nil, virtualKey: 53, keyDown: true)); post(CGEvent(keyboardEventSource: nil, virtualKey: 53, keyDown: false)) }
    usleep(900000)
  }
case "value": print(find(a[1], "").first.map { $0.t[2] } ?? "")
case "texts": print(tree().filter { $0.role == "AXStaticText" && !$0.t[2].isEmpty }.map { $0.t[2].replacingOccurrences(of: "\n", with: "/") }.joined(separator: " ; "))
case "prompt":
  let l = CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as! [[String: Any]]
  for w in l where ["UserNotificationCenter", "SecurityAgent"].contains(w["kCGWindowOwnerName"] as? String ?? "") {
    let r = CGRect(dictionaryRepresentation: w["kCGWindowBounds"] as! CFDictionary)!; print("system prompt", w["kCGWindowOwnerName"]!, r)
    click(CGPoint(x: r.minX + r.width * 0.25, y: r.minY + r.height * 0.88)); usleep(800000)
  }
case "menubar":
  let root = AXUIElementCreateApplication(app()!.processIdentifier)
  print("localizedName", app()!.localizedName ?? "nil")
  func show(_ e: AXUIElement, _ d: Int) { if d > 4 { return }; print(String(repeating: "  ", count: d) + str(e, "AXRole") + " '" + str(e, "AXTitle") + "'"); if str(e, "AXTitle") == "Apple" { return }; for k in kids(e) { show(k, d + 1) } }
  let bar = attr(root, "AXMenuBar") as! AXUIElement; show(bar, 0)
  if kids(bar).count > 1 { let f = frame(kids(bar)[1]); click(CGPoint(x: f.midX, y: f.midY)) }
case "about":
  let bar = attr(AXUIElementCreateApplication(app()!.processIdentifier), "AXMenuBar") as! AXUIElement
  let item = kids(kids(kids(bar)[1])[0])[0]; let f = frame(item); print("click", str(item, "AXTitle"), f); click(CGPoint(x: f.midX, y: f.midY))
case "front": print(NSWorkspace.shared.frontmostApplication?.localizedName ?? "nil")
default: exit(2)
}
