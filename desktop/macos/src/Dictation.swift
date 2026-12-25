import AVFoundation
import Combine
import CryptoKit
import Foundation
import Speech

// Keep rejected and provisional texts through undo, reformatting and IME
// cancellation. A new, clean dictation can approve that one spelling again.
struct DraftGuard {
  static let message = "语音稿已锁定。请修改文字或重新听写，未执行。"
  private(set) var blocked = false
  private var spoken = false
  // Remember fingerprints across turns without keeping the captions.
  private var held = Set<SHA256.Digest>()

  private static func fingerprint(_ text: String) -> SHA256.Digest {
    SHA256.hash(data: Data(key(text).utf8))
  }

  fileprivate static func key(_ text: String) -> String {
    let normalized = text.precomposedStringWithCompatibilityMapping.lowercased()
    return String(normalized.unicodeScalars.filter {
      !$0.properties.isWhitespace && !$0.properties.isDefaultIgnorableCodePoint
        && !CharacterSet.punctuationCharacters.contains($0)
        && $0.properties.generalCategory != .format
    })
  }

  mutating func begin(_ before: String) { hold(before) }

  mutating func hold(_ text: String) {
    spoken = true
    blocked = !Self.key(text).isEmpty
    if blocked { held.insert(Self.fingerprint(text)) }
  }

  mutating func finish(_ text: String, blocked veto: Bool) {
    hold(text)
    if !veto {
      held.remove(Self.fingerprint(text))
      blocked = false
    }
  }

  mutating func stop(_ text: String) {
    if spoken { hold(text) }
  }

  mutating func edit(_ text: String) {
    blocked = held.contains(Self.fingerprint(text))
    if !blocked { spoken = false }
  }

  func refuse(_ text: String) -> Bool { blocked || held.contains(Self.fingerprint(text)) }
}

private enum VoiceError: LocalizedError {
  case model, missing(String), unavailable, permission, audio, silence, unfinished
  var errorDescription: String? {
    switch self {
    case .model: return "缺少或损坏了听写校验文件，请重新安装应用。"
    case .missing(let language): return "未安装\(language)离线语音资源。请先在系统中安装，应用不会自动下载。"
    case .unavailable: return "本机不支持所选语言的离线识别，请改用键盘输入。"
    case .permission: return "需要麦克风权限。请在系统设置的“隐私与安全性”中允许访问麦克风。"
    case .audio: return "麦克风输入中断或音频处理失败，请重新听写。"
    case .silence: return "没有听清，请重新听写。"
    case .unfinished: return "听写结果不完整，请重新听写。"
    }
  }
}

// NegModel.json contains the weights and rules for Mandarin negation.
// This is a veto only. Nothing in the speech path performs a desktop action.
struct DraftVeto {
  private struct Table: Decodable {
    let weights: [String: Int]
    let context, hard: [String]
    let safety: String
  }
  private let weights: [String: Int]
  private let context, hard: [NSRegularExpression]
  private let safety: NSRegularExpression
  private let corrections: NSRegularExpression

  init(url: URL?) throws {
    guard let url, let data = try? Data(contentsOf: url),
      SHA256.hash(data: data).map({ String(format: "%02x", $0) }).joined()
        == "4e07e4f944c008f53c4c620868b02abe408a6e8b97e2727b9c231d4f975a7948"
    else { throw VoiceError.model }
    let table = try JSONDecoder().decode(Table.self, from: data)
    weights = table.weights
    context = try table.context.map { try NSRegularExpression(pattern: $0) }
    hard = try table.hard.map { try NSRegularExpression(pattern: $0) }
    safety = try NSRegularExpression(pattern: table.safety)
    corrections = try NSRegularExpression(
      pattern: #"改口|说错|换成|改为|改成|重新说|作废|撤回|撤销|取消|算了|重来|改一下|换一个|换一下|重新来|暂缓|先缓缓|(?<![a-z])(?:no|not|never|wait|pause|hold on|scratch that|undo|instead|i meant|never mind|nevermind|change (?:it |that )?to|correction|wrong|ignore that|forget it|hold off|go back|back up|do n['’]?t|(?:don|didn|can|couldn|wouldn|shouldn|won|isn|wasn)['’]?t)(?![a-z])"#)
  }

  func denied(_ text: String) -> Bool {
    guard text.utf8.count <= 4096 else { return true }
    func matches(_ re: NSRegularExpression, _ s: String) -> Bool {
      re.firstMatch(in: s, range: NSRange(s.startIndex..., in: s)) != nil
    }
    let raw = text.precomposedStringWithCompatibilityMapping.lowercased()
    let key = DraftGuard.key(raw)
    if matches(corrections, raw) || matches(corrections, key)
      || hard.contains(where: { matches($0, key) }) { return true }
    let clean = String(key.unicodeScalars.filter {
      switch $0.value {
      case 48...57, 97...122, 0x4E00...0x9FFF: return true
      default: return false
      }
    })
    guard !clean.isEmpty else { return false }
    if matches(safety, clean) { return true }

    // The model's only Latin features are four individual letters c/n/o/t.
    // They falsely veto "Open Safari" and "打开 Notes". Leave English vetoes
    // to the explicit patterns above, including in mixed-language captions.
    guard clean.unicodeScalars.contains(where: { (0x4E00...0x9FFF).contains($0.value) })
    else { return false }
    let chars = Array("^" + clean + "$")
    var seen = Set<String>()
    var sum = -383021
    for i in chars.indices {
      for n in 1...min(3, chars.count - i) {
        let feature = String(chars[i..<(i + n)])
        if n == 1, chars[i].isASCII, chars[i].isLetter { continue }
        if let value = weights[feature], seen.insert(feature).inserted { sum += value }
      }
    }
    for (i, re) in context.enumerated() where matches(re, clean) {
      sum += weights["#\(i)"] ?? 0
    }
    return 1 / (1 + exp(-Double(sum) / 100000)) >= 0.25
  }
}

// Final segments can arrive before later words. Keep a veto from *any*
// revision, even when the final recognizer output omits that revision.
struct DictationTranscript {
  private struct Part {
    let text: String
    let start, end: Double
    let final: Bool
  }
  private let veto: DraftVeto
  private var parts: [Part] = []
  private(set) var blocked = false
  private(set) var text = ""
  init(veto: DraftVeto) { self.veto = veto }

  mutating func add(_ value: String, start: Double, end: Double, final: Bool) throws {
    guard start.isFinite, end.isFinite, start >= 0, end >= start else { throw VoiceError.unfinished }
    if start == end {
      guard value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
        throw VoiceError.unfinished
      }
      return
    }
    let overlaps: (Part) -> Bool = { max($0.start, start) < min($0.end, end) }
    for old in parts where overlaps(old) {
      if old.final {
        guard final, start == old.start, end >= old.end,
          value == old.text || (end > old.end && value.hasPrefix(old.text + " "))
        else { throw VoiceError.unfinished }
      } else if old.start < start || old.end > end {
        // A shrinking interim must not silently erase an unresolved tail either.
        throw VoiceError.unfinished
      }
    }
    parts.removeAll(where: overlaps)
    parts.append(Part(text: value, start: start, end: end, final: final))
    parts.sort { $0.start < $1.start }
    var joined = ""
    for part in parts {
      if let a = joined.last, let b = part.text.first {
        let wordBreak = a.isLetter && b.isLetter && (a.isASCII || b.isASCII)
        // Only separate a digit or quoted argument after a complete verb
        // phrase. Never turn "Qwen" + "4" or a quoted payload into two words.
        let digit = b.isASCII && b.isNumber
        let quote = ["\u{22}", "“", "「"].contains(String(b))
        let prefix = joined.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let argument = !a.isWhitespace && ((digit && prefix.range(
          of: #"^(?:click|select)(?: on)?(?: the)?(?: number| key)?$"#,
          options: .regularExpression) != nil) ||
          (quote && ["click","select","type"].contains(prefix)))
        if wordBreak || argument { joined.append(" ") }
      }
      joined += part.text
    }
    text = joined.trimmingCharacters(in: .whitespacesAndNewlines)
    let raw = parts.map(\.text).joined()
    blocked = blocked || veto.denied(text) || (raw != text && veto.denied(raw))
  }

  func confirmed() throws -> (String, Bool) {
    guard !DraftGuard.key(text).isEmpty else { throw VoiceError.silence }
    guard parts.allSatisfy(\.final) else { throw VoiceError.unfinished }
    return (text, blocked)
  }
}

// A single producer (audio tap) and a single consumer (main actor).
// Admission and sealing share a lock. The consumer attempts to seal only
// after sending every sample in its current batch to the recognizer.
final class DictationPackets: @unchecked Sendable {
  private let lock = NSLock()
  private var packets = [[Float]]()
  private var closed = false
  private var failed = false
  private var expectedTime: Int64?

  func enqueue(time: Int64? = nil, _ copy: () -> [Float]?) {
    lock.withLock {
      guard !closed, !failed else { return }
      guard packets.count < 32, expectedTime == nil || expectedTime == time,
        let packet = copy(), !packet.isEmpty else { failed = true; return }
      expectedTime = time.map { $0 + Int64(packet.count) }
      packets.append(packet)
    }
  }

  func drain() throws -> [[Float]] {
    try lock.withLock {
      guard !failed else { throw VoiceError.audio }
      defer { packets = [] }
      return packets
    }
  }

  func seal() -> Bool {
    lock.withLock {
      guard !closed, !failed, packets.isEmpty else { return false }
      closed = true
      return true
    }
  }

  func tap(format: AVAudioFormat) -> AVAudioNodeTapBlock {
    { [self] buffer, time in
      enqueue(time: time.isSampleTimeValid ? time.sampleTime : nil) {
        guard buffer.format == format, let data = buffer.floatChannelData else { return nil }
        let n = Int(buffer.frameLength), channels = Int(format.channelCount)
        var mono = Array(UnsafeBufferPointer(start: data[0], count: n))
        if channels > 1 {
          for c in 1..<channels {
            for i in 0..<n { mono[i] += data[c][i] }
          }
          for i in 0..<n { mono[i] /= Float(channels) }
        }
        return mono
      }
    }
  }
}

// Count only actual audio frames. A delayed, stalled or empty input stream
// cannot manufacture a quiet interval by advancing the wall clock.
struct DictationEndpoint {
  let rate: Int
  private var started = false
  private var quiet = 0
  private var requested = false
  private var floor: Float = 0.002
  private var ambient = [Float]()
  init(rate: Int) { self.rate = rate }

  var canFinish: Bool { started && !requested && quiet * 1000 >= rate * 700 }
  var shouldSeal: Bool { requested || (started && quiet * 1000 >= rate * 1600) }

  mutating func requestFinish() {
    if canFinish { requested = true }
  }

  mutating func consume(_ packet: [Float]) throws {
    for start in stride(from: 0, to: packet.count, by: max(1, rate / 200)) {
      let end = min(start + max(1, rate / 200), packet.count)
      var energy: Float = 0
      for sample in packet[start..<end] { energy += sample * sample }
      guard energy.isFinite else { throw VoiceError.audio }
      let rms = sqrt(energy / Float(end - start))
      if !started && ambient.count < 40 && rms < 0.008 {
        ambient.append(rms)
        if ambient.count == 40 {
          floor = max(0.0012, min(0.008, ambient.sorted()[20] * 2.5))
        }
      }
      if rms >= (started ? floor : max(0.006, floor * 1.5)) {
        started = true
        quiet = 0
        requested = false
      } else if started {
        quiet += end - start
      }
    }
  }
}

@MainActor final class Dictation: ObservableObject {
  enum Outcome {
    case finished(String, blocked: Bool)
    case cancelled
    case failed(String)
  }
  @Published private(set) var listening = false
  @Published private(set) var canFinish = false
  @Published private(set) var partial = ""
  @Published private(set) var recording = false
  private var completion: ((Outcome) -> Void)?
  private var job, watchdog: Task<Void, Never>?
  private var cancelTurn, requestFinish: (() -> Void)?
  private var serial = 0

  func start(locale: String = "en-US", onPartial: @escaping (String) -> Void,
             completion: @escaping (Outcome) -> Void) {
    guard !listening else { return }
    guard #available(macOS 26.0, *) else {
      completion(.failed("离线听写需要 macOS 26 或更高版本，请使用键盘输入。"))
      return
    }
    let id = serial
    self.completion = completion
    listening = true
    let turn = AppleDictationTurn()
    cancelTurn = { turn.cancel() }
    requestFinish = { turn.finish() }
    timeout(id, seconds: 45)
    job = Task { [weak self] in
      do {
        let (text, blocked) = try await turn.run(locale: locale, ready: {
          guard let self, id == self.serial else { return }
          self.recording = true
          self.timeout(id, seconds: 25)
        }, offer: { value in
          guard let self, id == self.serial, self.canFinish != value else { return }
          self.canFinish = value
        }, sealed: {
          guard let self, id == self.serial else { return }
          self.recording = false
          self.timeout(id, seconds: 8)
        }, caption: { text in
          guard let self, id == self.serial, self.partial != text else { return }
          self.partial = text
          onPartial(text)
        })
        self?.complete(.finished(text, blocked: blocked), id: id)
      } catch {
        self?.complete(.failed(error.localizedDescription), id: id)
      }
    }
  }

  func cancel() { complete(.cancelled, id: serial) }

  func finish() {
    guard canFinish else { return }
    canFinish = false
    requestFinish?()
  }

  private func timeout(_ id: Int, seconds: UInt64) {
    watchdog?.cancel()
    watchdog = Task { [weak self] in
      do { try await Task.sleep(nanoseconds: seconds * 1_000_000_000) }
      catch { return }
      self?.complete(.failed("听写超时，请重新听写。"), id: id)
    }
  }

  private func complete(_ result: Outcome, id: Int) {
    guard id == serial, let callback = completion else { return }
    serial += 1
    completion = nil
    watchdog?.cancel()
    watchdog = nil
    job?.cancel()
    job = nil
    cancelTurn?()
    cancelTurn = nil
    requestFinish = nil
    canFinish = false
    recording = false
    partial = ""
    listening = false
    callback(result)
  }
}

@available(macOS 26.0, *)
@MainActor private final class AppleDictationTurn {
  private var engine: AVAudioEngine?
  private var analyzer: SpeechAnalyzer?
  private var reader: Task<(String, Bool), Error>?
  private var endpoint: DictationEndpoint?
  private var readerFailed = false
  private var inputComplete = false
  private var finished = false
  private let input = AsyncStream<AnalyzerInput>.makeStream(bufferingPolicy: .bufferingOldest(256))

  func finish() { endpoint?.requestFinish() }

  private func stopCapture() {
    engine?.stop()
    engine?.inputNode.removeTap(onBus: 0)
    engine = nil
  }

  func cancel() {
    stopCapture()
    input.continuation.finish()
    reader?.cancel()
    if let analyzer, !finished { Task { await analyzer.cancelAndFinishNow() } }
    analyzer = nil
  }

  func run(locale code: String, ready: () -> Void, offer: (Bool) -> Void,
           sealed: () -> Void, caption: @escaping @MainActor (String) -> Void) async throws
    -> (String, Bool) {
    try Task.checkCancellation()
    let veto = try DraftVeto(url: Bundle.main.url(forResource: "NegModel", withExtension: "json"))
    guard SpeechTranscriber.isAvailable,
      let locale = await SpeechTranscriber.supportedLocale(equivalentTo: Locale(identifier: code))
    else { throw VoiceError.unavailable }
    guard await SpeechTranscriber.installedLocales.contains(where: { $0.identifier == locale.identifier })
    else { throw VoiceError.missing(code.hasPrefix("zh") ? "中文" : "英文") }
    try Task.checkCancellation()
    guard await AVCaptureDevice.requestAccess(for: .audio) else { throw VoiceError.permission }
    try Task.checkCancellation()
    let module = SpeechTranscriber(locale: locale, transcriptionOptions: [],
      reportingOptions: [.volatileResults, .fastResults], attributeOptions: [])
    guard let format = await SpeechAnalyzer.bestAvailableAudioFormat(compatibleWith: [module])
    else { throw VoiceError.audio }
    try Task.checkCancellation()
    let analyzer = SpeechAnalyzer(modules: [module],
      options: .init(priority: .userInitiated, modelRetention: .lingering))
    self.analyzer = analyzer
    try await analyzer.prepareToAnalyze(in: format)
    try Task.checkCancellation()
    let reader = Task { [weak self] () throws -> (String, Bool) in
      do {
        var transcript = DictationTranscript(veto: veto)
        for try await change in module.results {
          try Task.checkCancellation()
          try transcript.add(String(change.text.characters), start: change.range.start.seconds,
            end: change.range.end.seconds, final: change.isFinal)
          caption(transcript.text)
        }
        try Task.checkCancellation()
        guard self?.inputComplete == true else { throw VoiceError.unfinished }
        return try transcript.confirmed()
      } catch {
        self?.readerFailed = true
        throw error
      }
    }
    self.reader = reader
    try await analyzer.start(inputSequence: input.stream)
    try Task.checkCancellation()
    let engine = AVAudioEngine()
    let node = engine.inputNode
    let source = node.outputFormat(forBus: 0)
    guard source.commonFormat == .pcmFormatFloat32, !source.isInterleaved,
      (1...32).contains(source.channelCount), (8000...384000).contains(source.sampleRate),
      let mono = AVAudioFormat(standardFormatWithSampleRate: source.sampleRate, channels: 1),
      let converter = AVAudioConverter(from: mono, to: format) else { throw VoiceError.audio }
    let packets = DictationPackets()
    endpoint = DictationEndpoint(rate: Int(source.sampleRate))
    let size = AVAudioFrameCount(source.sampleRate / 10)
    let tap = packets.tap(format: source)
    #if compiler(>=6.4)
    if #available(macOS 27.0, *) {
      try node.__installTap(onBus: 0, bufferSize: size, format: nil, error: (), block: tap)
    } else {
      node.installTap(onBus: 0, bufferSize: size, format: nil, block: tap)
    }
    #else
    node.installTap(onBus: 0, bufferSize: size, format: nil, block: tap)
    #endif
    self.engine = engine
    engine.prepare()
    try engine.start()
    ready()

    while true {
      try Task.checkCancellation()
      guard engine.isRunning else { throw VoiceError.audio }
      if readerFailed { throw VoiceError.unfinished }
      let batch = try packets.drain()
      for packet in batch {
        try endpoint?.consume(packet)
        try push(packet, converter: converter)
      }
      if !batch.isEmpty, endpoint?.shouldSeal == true, packets.seal() { break }
      offer(endpoint?.canFinish == true)
      try await Task.sleep(nanoseconds: 8_000_000)
    }
    stopCapture()
    offer(false)
    sealed()
    try push(nil, converter: converter)
    inputComplete = true
    input.continuation.finish()
    try await analyzer.finalizeAndFinishThroughEndOfInput()
    finished = true
    let result = try await reader.value
    try Task.checkCancellation()
    return result
  }

  // Keep one converter across packets. Flush its residual samples before
  // finalization, and treat any dropped input as a failed turn.
  private func push(_ packet: [Float]?, converter: AVAudioConverter) throws {
    var chunk: AVAudioPCMBuffer?
    if let packet {
      let n = AVAudioFrameCount(packet.count)
      guard let buffer = AVAudioPCMBuffer(pcmFormat: converter.inputFormat, frameCapacity: n),
        let ptr = buffer.floatChannelData?[0] else { throw VoiceError.audio }
      buffer.frameLength = n
      ptr.update(from: packet, count: packet.count)
      chunk = buffer
    }
    var supplied = false
    for _ in 0..<32 {
      guard let out = AVAudioPCMBuffer(pcmFormat: converter.outputFormat, frameCapacity: 2048)
      else { throw VoiceError.audio }
      var error: NSError?
      let status = converter.convert(to: out, error: &error) { _, state in
        guard let chunk else { state.pointee = .endOfStream; return nil }
        if supplied { state.pointee = .noDataNow; return nil }
        supplied = true
        state.pointee = .haveData
        return chunk
      }
      if let error { throw error }
      if out.frameLength > 0 {
        guard case .enqueued = input.continuation.yield(AnalyzerInput(buffer: out))
        else { throw VoiceError.audio }
      }
      switch status {
      case .inputRanDry, .endOfStream: return
      case .haveData: continue
      default: throw VoiceError.audio
      }
    }
    throw VoiceError.audio
  }
}
