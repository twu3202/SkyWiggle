import Foundation
import Vision
import CoreML

// Do not select an accelerator as a fallback. An unsupported OCR configuration
// leaves the label unresolved. Other locally supported actions remain available.
extension VNRecognizeTextRequest {
    func configureCPU() throws {
        let stages = try supportedComputeStageDevices
        guard !stages.isEmpty else { throw Request.unsupported }
        for (stage, choices) in stages {
            guard let cpu = choices.first(where: { device in
                if case .cpu = device { return true }
                return false
            }) else { throw Request.unsupported }
            setComputeDevice(cpu, for:stage)
        }
    }
}

enum Request: Equatable {
    case digit(Int), label(String), wheel(up: Bool, left: Bool?), insert(String), pick
    static let unsupported = SurfaceError("请指定单个操作。可试试“打开网页浏览器”、“向下滚动”、“点击「帮助」”或“选点”。")

    // Exact UTF-8 only. Do not retain labels, typed content or failed input.
    private final class Recent: @unchecked Sendable {
        private let lock = NSLock()
        private var entries: [Data:Request] = [:]
        func known(_ key: Data) -> Request? {
            lock.lock(); defer { lock.unlock() }
            return entries[key]
        }
        func record(_ key: Data, _ value: Request) {
            lock.lock(); defer { lock.unlock() }
            if entries.count >= 32 { entries.removeAll(keepingCapacity:true) }
            entries[key] = value
        }
    }
    private static let recent = Recent()

    static func parse(_ raw: String) throws -> Request {
        guard raw.utf8.count <= 64 else { return try parseUncached(raw) }
        let key = Data(raw.utf8)
        if let result = recent.known(key) { return result }
        let result = try parseUncached(raw)
        switch result {
        case .digit, .wheel: recent.record(key,result)
        default: break
        }
        return result
    }
    private static func parseUncached(_ raw: String) throws -> Request {
        let s = raw.trimmingCharacters(in: .whitespaces)
        guard !s.isEmpty, s.utf8.count <= 300, !s.unicodeScalars.contains(where: {
            CharacterSet.controlCharacters.contains($0) || CharacterSet.newlines.contains($0)
              || $0.properties.generalCategory == .format
        }) else { throw unsupported }
        if s.range(of: #"不|别|勿|算了|停|取消|等一|撤回|删除|付款|支付|转账|授权|密码|发送|提交|抹掉|清空|退出|关机|注销|\b(no|never|not|don't|stop|cancel|wait|delete|pay|send|submit|confirm|password|erase|remove|quit|allow)\b"#,
                   options: [.regularExpression,.caseInsensitive]) != nil { throw SurfaceError("指令可能包含否定、改口或敏感操作，已停止。") }
        let text = s.trimmingCharacters(in: CharacterSet(charactersIn:"。！!."))
        let key = text.lowercased().replacingOccurrences(of: " ", with: "")
        if ["选点","手动选点","pick"].contains(key) { return .pick }
        for (prefix, left) in [("",nil),("在左边",true),("在右边",false),("左边",true),("右边",false)] as [(String,Bool?)] where key.hasPrefix(prefix) {
            switch key.dropFirst(prefix.count) {
            case "向上滚动","往上滚","上滚","向上翻页","上翻","scrollup": return .wheel(up:true, left:left)
            case "向下滚动","往下滚","下滚","向下翻页","下翻","scrolldown": return .wheel(up:false, left:left)
            default: break
            }
        }
        for verb in ["点击","点一下","点","click ","select ","输入","type "] where text.lowercased().hasPrefix(verb) {
            let token = String(text.dropFirst(verb.count)).trimmingCharacters(in:.whitespaces)
            for (open,close) in [("「","」"),("“","”"),("\"","\"")] where token.count > 2 && token.hasPrefix(open) && token.hasSuffix(close) {
                let value = String(token.dropFirst().dropLast())
                guard !value.trimmingCharacters(in:.whitespaces).isEmpty, value.count <= 40,
                      value.rangeOfCharacter(from: CharacterSet(charactersIn:"「」“”\"")) == nil else { throw unsupported }
                if verb == "输入" || verb == "type " {
                    try SurfaceAction.type(value).validate()
                    return .insert(value)
                }
                return .label(value)
            }
            if verb == "输入" || verb == "type " { throw unsupported }
            if verb == "click " || verb == "select " {
                let words = ["zero","one","two","three","four","five","six","seven","eight","nine"]
                var pieces = token.lowercased().split(separator:" ")[...]
                for item in ["on","the"] as [Substring] where pieces.first == item { pieces = pieces.dropFirst() }
                if pieces.first == "number" || pieces.first == "key" { pieces = pieces.dropFirst() }
                guard pieces.count == 1, let word = pieces.first else { throw unsupported }
                let raw = String(word)
                if let digit = words.firstIndex(of:raw) { return .digit(digit) }
                if raw.count == 1, let digit = Int(raw), (0...9).contains(digit) { return .digit(digit) }
            }
            let n = token.hasSuffix("键") ? String(token.dropLast()) : token
            if n.count == 1, let c = n.first, let digit = c.wholeNumberValue, (0...9).contains(digit) { return .digit(digit) }
        }
        throw unsupported
    }
}

struct Proposal {
    let action: SurfaceAction?
    let origin: String
    var description: String {
        switch action {
        case .click: return "点击红圈位置"
        case .scroll(_, let n): return n > 0 ? "向上滚动 \(n) 行" : "向下滚动 \(-n) 行"
        case .type(let value): return "输入「\(value)」"
        case nil: return "请在预览中点选目标"
        }
    }
    func moved(to p: CGPoint, in frame: WindowFrame) throws -> Proposal {
        _ = try frame.global(p)
        switch action {
        case .type: throw SurfaceError("不能在输入预览中更改焦点。")
        case .scroll(_, let n): return Proposal(action:.scroll(p,n),origin:"手动调整")
        default: return Proposal(action:.click(p),origin:"手动选点")
        }
    }
}

// One serial engine retains tile features across commands. Only proposals leave this actor.
actor VisionPolicy {
    private let engine = sw_create()
    deinit { sw_destroy(engine) }
    private var published: WindowFrame.Identity?
    private var ticket: UInt64 = 0
    private func idlePass(_ id: UInt64) -> Bool {
        guard let engine, id != 0, id == ticket else { return false }
        return sw_prepare_recent(engine,id) == 1
    }
    func step(_ text: String, _ frame: WindowFrame) throws -> SWAction {
        let codes = text.unicodeScalars.map(\.value)
        guard let engine, (1...44).contains(codes.count), frame.bgra.count == 1440 * 900 * 4 else { throw Request.unsupported }
        let reuse = published === frame.identity && ticket != 0
        var result = SWAction()
        let rc = codes.withUnsafeBufferPointer { goal in
            if reuse { return sw_retarget(engine,ticket,goal.baseAddress,goal.count,&result) }
            return frame.bgra.withUnsafeBytes { pixels in
                sw_step(engine,pixels.baseAddress?.assumingMemoryBound(to:UInt8.self),pixels.count,
                        goal.baseAddress,goal.count,&result)
            }
        }
        guard rc == 0 else {
            published = nil
            ticket = 0
            throw SurfaceError("视觉推理失败。")
        }
        if !reuse {
            published = frame.identity
            ticket = sw_snapshot(engine)
            let id = ticket
            Task.detached(priority:.utility) { [weak self] in
                while await self?.idlePass(id) == true { await Task.yield() }
            }
        }
        return result
    }
    static func unique(_ candidates: [(String,Float,CGRect)], for label: String, minimum: Float = 0.70) -> CGPoint? {
        func key(_ s: String) -> String {
            s.trimmingCharacters(in:.whitespaces).folding(options:[.widthInsensitive,.caseInsensitive],locale:Locale(identifier:"en_US_POSIX"))
        }
        let hits = candidates.filter { key($0.0) == key(label) }
        guard hits.count == 1, let match = hits.first, match.1 >= minimum else { return nil }
        return CGPoint(x:1440 * match.2.midX, y:900 * (1 - match.2.midY))
    }
    private func find(_ text: String, image: CGImage) throws -> CGPoint? {
        let latin = text.unicodeScalars.allSatisfy(\.isASCII)
        func match(_ source: CGImage) throws -> CGPoint? {
            try Task.checkCancellation()
            let request = VNRecognizeTextRequest()
            request.recognitionLevel = latin ? .fast : .accurate
            request.usesLanguageCorrection = false
            request.recognitionLanguages = latin ? ["en-US"] : ["zh-Hans","en-US"]
            do {
                try request.configureCPU()
                try VNImageRequestHandler(cgImage:source, options:[:]).perform([request])
            }
            catch { try Task.checkCancellation(); return nil }
            let candidates: [(String,Float,CGRect)] = (request.results ?? []).compactMap { observation in
                guard let best = observation.topCandidates(1).first else { return nil }
                return (best.string,best.confidence,observation.boundingBox)
            }
            return Self.unique(candidates,for:text,minimum:latin ? 0.5 : 0.7)
        }
        guard let first = try match(image) else { return nil }
        guard latin else { return first }
        // Fast Vision often reports 0.5 for clean English. Require a second
        // unique exact match in the same location at a different full-frame scale.
        guard let context = CGContext(data:nil,width:1080,height:675,bitsPerComponent:8,bytesPerRow:0,
                   space:CGColorSpaceCreateDeviceRGB(),bitmapInfo:CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        context.interpolationQuality = .high
        context.draw(image,in:CGRect(x:0,y:0,width:1080,height:675))
        guard let smaller = context.makeImage(), let second = try match(smaller),
              hypot(first.x-second.x,first.y-second.y) <= 6 else { return nil }
        return first
    }
    func propose(_ request: Request, on frame: WindowFrame) throws -> Proposal {
        try Task.checkCancellation()
        let manual = Proposal(action:nil,origin:"未找到可靠落点")
        switch request {
        case .pick: return Proposal(action:nil,origin:"手动选点")
        case .insert(let value):
            try SurfaceAction.type(value).validate()
            return Proposal(action:.type(value),origin:"请核对正文插入位置")
        case .digit(let digit):
            let v = try step("点击\(digit)键",frame)
            let p = CGPoint(x:Int(v.x),y:Int(v.y))
            // Intent softmax alone cannot validate the coordinate.
            guard v.query == digit, v.intent == digit, v.probability > 0.50, v.score > 1, sw_digit_supported(engine,v.query) == 1,
                  (try? frame.global(p)) != nil else { return manual }
            return Proposal(action:.click(p),origin:"Looped Transformer · 请核对落点")
        case .wheel(let up, let left):
            let side = left == true ? "左" : "右"
            let v = try step("在\(side)边向\(up ? "上" : "下")滚动",frame)
            guard v.direction == (up ? -1 : 1), v.probability > 0.50,
                  v.x == (left == true ? 360 : 1080) else { throw Request.unsupported }
            let r = frame.contentRect
            let p = CGPoint(x:r.minX + r.width * (left == nil ? 0.5 : CGFloat(v.x)/1440), y:r.midY)
            _ = try frame.global(p)
            return Proposal(action:.scroll(p,up ? 3 : -3),origin:"Looped Transformer · 可点图调整位置")
        case .label(let text):
            guard let p = try find(text,image:frame.image), (try? frame.global(p)) != nil else { return manual }
            return Proposal(action:.click(p),origin:"本机文字识别 · 请核对「\(text)」")
        }
    }
}
