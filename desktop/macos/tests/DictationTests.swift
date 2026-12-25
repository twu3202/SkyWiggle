import Foundation

// Standalone, no Apple speech, hardware, permission or GUI calls.
@main
struct DictationTests {
  static var checks = 0

  static func check(_ condition: Bool, _ label: String) {
    guard condition else { fatalError(label) }
    checks += 1
  }
  static func rejects(_ label: String, _ run: () throws -> Void) {
    do { try run(); fatalError(label) } catch { checks += 1 }
  }

  @MainActor static func main() async throws {
    let url = URL(fileURLWithPath: "resources/NegModel.json")
    let veto = try DraftVeto(url: url)
    rejects("missing model") { _ = try DraftVeto(url: nil) }
    var g = DraftGuard()
    var shrinking = DictationTranscript(veto: veto)
    try shrinking.add("open Safari Preferences", start: 0, end: 2, final: false)
    rejects("shortening via interim") { try shrinking.add("open Safari", start: 0, end: 1, final: false) }
    rejects("then shortening via final") { try shrinking.add("open Safari", start: 0, end: 1, final: true) }
    let original = "打开记事本"
    g.edit(original)
    g.stop(original)
    check(!g.refuse(original), "ordinary typed text")
    g.begin(original)
    check(g.refuse(original), "failure before first caption")
    g.hold("打开画图")
    g.stop(original)
    for after in [" 打 开 画 图。", "打开记事本！", "打\u{200d}开记事本", "打开记事本\u{FE0F}"] {
      g.edit(after)
      check(g.refuse(after), "undo and punctuation: \(after)")
    }
    g.edit("打开浏览器")
    check(!g.refuse("打开浏览器"), "manual correction")
    g.finish(original, blocked: true)
    g.edit("")
    check(!g.blocked, "clear")
    g.edit(original)
    check(g.blocked, "undo after clear")
    g.begin("另一个草稿")
    g.edit(original)
    check(g.refuse(original), "older text remains held")
    g.finish(original, blocked: false)
    check(!g.refuse(original), "fresh positive")
    g.stop(original)
    check(g.refuse(original), "park a finished draft")
    g.hold("Open Safari")
    g.edit("Ｏｐｅｎ，SAFARI")
    check(g.refuse("open safari"), "compatibility normalization")

    for phrase in ["打开画图", "打开记事本", "分别输入", "输入天气不错", "输入你好",
                   "输入春暖花开", "输入别人家的猫", "Open Safari", "Open Notes", "click six",
                   "打开 Notes", "点击 Continue", "打开 Documents", "打开 Visual Studio Code"] {
      check(!veto.denied(phrase), "positive \(phrase)")
    }
    for phrase in ["打开记事本作废", "不要打开记事本", "打开记事本改成画图", "打开记事本取消",
                   "改 为", "作 废", "算 了", "说 错", "撤 回", "取 消", "先 别", "别在这输入",
                   "别人的地址不要输入", "别，输入", "先不填了", "不许操作", "等等", "稍等",
                   "停", "别", "勿", "没说完", "do not click", "don’t", "no", "not", "never",
                   "open safari, wait", "stop", "abort", "scratch that", "cancel", "hold on",
                   "I meant", "ignore that", "change it to", "open notes, never mind",
                   "I didn’t say that", "I can't", "hold off", "forget it", "I wouldn't"] {
      var t = DictationTranscript(veto: veto)
      try t.add(phrase, start: 0, end: 1, final: false)
      try t.add(original, start: 0, end: 1, final: true)
      let confirmed = try t.confirmed()
      check(confirmed.0 == original && confirmed.1, "veto survived: \(phrase)")
    }
    var t = DictationTranscript(veto: veto)
    try t.add("Open", start: 0, end: 1, final: true)
    try t.add("Notes", start: 1, end: 2, final: false)
    rejects("unfinished tail") { _ = try t.confirmed() }
    rejects("shorter final") { try t.add("No", start: 1, end: 1.5, final: true) }
    try t.add("Notes", start: 1, end: 2, final: true)
    check(try t.confirmed() == ("Open Notes", false), "join")
    rejects("rewrite final") { try t.add("Safari", start: 1, end: 2, final: true) }
    try t.add("do", start: 2, end: 3, final: true)
    try t.add("n't", start: 3, end: 4, final: true)
    check(t.blocked, "negation across segments")
    for (first, second, expected) in [
      ("Click", "6", "Click 6"), ("Click", " 6", "Click 6"), ("Click", "six", "Click six"),
      ("Click on the number", "6", "Click on the number 6"), ("Select key", "0", "Select key 0"),
      ("点击", "6", "点击6"), ("Qwen", "4", "Qwen4"), ("Type \"Qwen", "4\"", "Type \"Qwen4\""),
      ("Type", "\"hello\"", "Type \"hello\""), ("Click", "\"Help\"", "Click \"Help\"")
    ] {
      var segments = DictationTranscript(veto: veto)
      try segments.add(first, start: 0, end: 1, final: true)
      try segments.add(second, start: 1, end: 2, final: true)
      let (full, _) = try segments.confirmed()
      check(full == expected, "segment boundary \(first) + \(second)")
    }
    var empty = DictationTranscript(veto: veto)
    rejects("no transcript") { _ = try empty.confirmed() }
    rejects("invalid timestamps") { try empty.add("a", start: 0, end: .nan, final: true) }

    for rate in [8000, 16000, 44100, 48000] {
      let speech = [Float](repeating: 0.1, count: rate / 10)
      func silence(_ ms: Int) -> [Float] { [Float](repeating: 0, count: ms * rate / 1000) }
      var e = DictationEndpoint(rate: rate)
      try e.consume(silence(2000))
      check(!e.canFinish && !e.shouldSeal, "pure silence")
      try e.consume(speech)
      try e.consume(silence(690))
      e.requestFinish()
      check(!e.shouldSeal && !e.canFinish, "no prearming")
      try e.consume(silence(10))
      check(!e.shouldSeal && e.canFinish, "700 ms")
      e.requestFinish()
      check(e.shouldSeal && !e.canFinish, "manual request")
      try e.consume(silence(950) + speech)
      check(!e.shouldSeal && !e.canFinish, "last frame resumed")
      try e.consume(silence(1590))
      check(!e.shouldSeal && e.canFinish, "1590 ms")
      try e.consume(silence(10))
      check(e.shouldSeal, "1600 ms")
      rejects("invalid packet") { try e.consume([.nan]) }
    }
    let packets = DictationPackets()
    packets.enqueue(time: 0) { [1, 2] }
    check(!packets.seal(), "never seal before pending packet")
    check(try packets.drain() == [[1, 2]], "preserve samples")
    packets.enqueue(time: 3) { [3] }
    rejects("dropped packet") { _ = try packets.drain() }
    check(!packets.seal(), "failed queue")
    let overflow = DictationPackets()
    for _ in 0...32 { overflow.enqueue { [0] } }
    rejects("overflow") { _ = try overflow.drain() }

    for _ in 0..<500 {
      let q = DictationPackets()
      let writer = Task.detached { q.enqueue { [1] } }
      let closed = q.seal()
      await writer.value
      let batch = try q.drain()
      check(closed == batch.isEmpty, "exactly one of admission or seal")
    }
    // Stay on the same actor until cancellation. No preparation task can
    // run before cancel, and cancellation must precede any resource lookup.
    if #available(macOS 26, *) {
      let control = Dictation()
      var cancelled = 0
      for _ in 0..<3 {
        control.start(onPartial: { _ in fatalError("stale caption") }) { result in
          guard case .cancelled = result else { fatalError("stale completion") }
          cancelled += 1
        }
        check(control.listening && !control.recording, "preparing")
        control.finish()
        check(control.listening, "finish before quiet interval")
        control.cancel()
        control.cancel()
        check(!control.listening && !control.canFinish && control.partial.isEmpty, "esc reset")
      }
      await Task.yield()
      check(cancelled == 3, "exactly one callback per cancellation")
    }
    print("PASS \(checks) dictation checks (synthetic packets, no microphone or speech service)")
  }
}
