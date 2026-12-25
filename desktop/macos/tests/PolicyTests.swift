import Foundation
import ImageIO
import CoreGraphics

// The desktop app is never launched. Only bundled synthetic fixture files are read.
@main struct PolicyTests {
    static func main() async throws {
        var n = 0
        func check(_ ok: Bool, line: Int = #line) {
            guard ok else { fatalError("PolicyTests failed at line \(line)") }
            n += 1
        }
        for raw in ["不要打开","点击一下再发送","点击「确定」然后「取消」","输入「ab\ncd」",
                    "输入「abcdefghijklmnopqrstu」","click 12","click \"pay\"","输入「密码」","delete", "输入「abc\u{202E}」","向下滚动，等等", "Click key six and exit.", "Click to.", "Click for.", "Click fix.", "Click on the number.", "Click on the number 5 and 6.", "Don't click six.", "Click six, wait."] {
            check((try? Request.parse(raw)) == nil)
        }
        for (command,expected) in [("点击6键",Request.digit(6)),("点击六",.digit(6)), ("Click six.", .digit(6)), ("Click on the number 6.", .digit(6)), ("Select the key three.", .digit(3)), ("CLICK KEY 6.", .digit(6)), ("Scroll down.",.wheel(up:false,left:nil)),
                                  ("在左边向下滚动",.wheel(up:false,left:true)),
                                  ("点击「帮助」",.label("帮助")), ("Click \"Help\"",.label("Help")),
                                  ("输入「猫」",.insert("猫")), ("选点",.pick)] {
            check(try Request.parse(command) == expected)
        }
        let r = CGRect(x:0.25,y:0.5,width:0.5,height:0.5)
        check(VisionPolicy.unique([("Help",0.9,r)],for:"help") == CGPoint(x:720,y:225))
        check(VisionPolicy.unique([("Help",0.9,r),("help",0.51,r)],for:"Help") == nil)
        check(VisionPolicy.unique([("Help",0.5,r)],for:"Help") == nil)
        check(VisionPolicy.unique([("Help me",1,r)],for:"Help") == nil)
        let v = VisionPolicy()
        let target = WindowTarget(id:22,pid:23,app:"Fixture",title:"Digits",bounds:CGRect(x:30,y:50,width:1440,height:900),
                                  bundleID:"fixtures.offline",launched:Date(timeIntervalSince1970:10))
        var good = 0, declined = 0, wrong = 0, raw = 0
        var masked = 0, shifted = 0
        func keyBox(_ k: Int) -> CGRect {
            if k == 0 { return CGRect(x: 96, y: 665, width: 350, height: 101) }
            return CGRect(x: 96 + (k - 1) % 3 * 181, y: 332 + (2 - (k - 1) / 3) * 111,
                          width: 169, height: 101)
        }
        func changed(_ image: CGImage, mask: CGRect? = nil, dx: CGFloat = 0) throws -> WindowFrame {
            let ctx = CGContext(data: nil, width: 1440, height: 900, bitsPerComponent: 8,
                                bytesPerRow: 5760, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
            ctx.setFillColor(gray: 1, alpha: 1)
            ctx.fill(CGRect(x: 0, y: 0, width: 1440, height: 900))
            ctx.draw(image, in: CGRect(x: dx, y: 0, width: 1440, height: 900))
            if let mask {
                ctx.fill(CGRect(x: mask.minX, y: 900 - mask.maxY, width: mask.width, height: mask.height))
            }
            return try WindowFrame(target: target, source: ctx.makeImage()!)
        }
        for i in 0..<6 {
            let url = URL(fileURLWithPath:"../../examples/frame\(i).png")
            let source = CGImageSourceCreateWithURL(url as CFURL,nil)!
            let frame = try WindowFrame(target:target,source:CGImageSourceCreateImageAtIndex(source,0,nil)!)
            for digit in 1...9 {
                let a = try await v.step("点击\(digit)键",frame.bgra)
                let x = 180 + 181*((digit-1)%3), y = 382 + 111*(2-(digit-1)/3)
                let hit = abs(Int(a.x)-x) <= 84 && abs(Int(a.y)-y) <= 50
                if hit { raw += 1 }
                check(a.query == digit)
                let proposed = try await v.propose(.digit(digit),on:frame)
                if case .click(let p) = proposed.action {
                    check(p.x == CGFloat(a.x) && p.y == CGFloat(a.y))
                    if hit { good += 1 } else { wrong += 1 }
                } else { declined += 1 }
                if i == 0 && digit == 6 { check(a.x == 540 && a.y == 492) }
                if i == 0 && digit == 1 { check(proposed.action != nil && hit) }
            }
            // Mask just the key. Leave the matching page numbers visible.
            let moved = try changed(frame.image, dx: 2)
            for k in 0...9 {
                let command = try Request.parse("click \(k)")
                let hidden = try changed(frame.image, mask: keyBox(k))
                let missing = try await v.propose(command, on: hidden)
                check(missing.action == nil)
                masked += 1
                if case .click(let p) = try await v.propose(command, on: moved).action {
                    try WindowSurface.preflight(.click(p), on: moved)
                    check(keyBox(k).offsetBy(dx: 2, dy: 0).contains(p))
                    shifted += 1
                }
            }
            for up in [true,false] {
                for left in [true,false,nil] as [Bool?] {
                    let proposal = try await v.propose(.wheel(up:up,left:left),on:frame)
                    guard case .scroll(let p, let amount) = proposal.action else { fatalError("missing scroll") }
                    check(amount == (up ? 3 : -3))
                    check(p.x == (left == nil ? 720 : (left == true ? 360 : 1080)))
                }
            }
        }
        print("Synthetic digit proposals raw=\(raw)/54, guarded=\(good) correct, \(wrong) wrong, \(declined) manual")
        check(raw == 54 && good == 54 && wrong == 0 && declined == 0)
        check(masked == 60 && shifted > 0)
        print("Missing keys: \(masked)/60 manual. Shifted: \(shifted)/60 correct, rest manual.")
        print("PolicyTests PASS \(n) checks. No OCR service or event delivery.")
    }
}
