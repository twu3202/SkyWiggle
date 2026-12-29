import Foundation
import CoreGraphics
import ImageIO

// Invoke from desktop/macos. No screen capture, permission requests or delivery.
@main struct PacedPolicyTests {
    static func now() -> UInt64 { DispatchTime.now().uptimeNanoseconds }
    static func main() async throws {
        let v = VisionPolicy()
        let target = WindowTarget(id:22,pid:23,app:"Fixture",title:"Digits",
            bounds:CGRect(x:30,y:50,width:1440,height:900),bundleID:"fixtures.offline",
            launched:Date(timeIntervalSince1970:10))
        var frames = [WindowFrame]()
        for i in 0..<6 {
            let url = URL(fileURLWithPath:"../../examples/frame\(i).png")
            let source = CGImageSourceCreateWithURL(url as CFURL,nil)!
            frames.append(try WindowFrame(target:target,source:CGImageSourceCreateImageAtIndex(source,0,nil)!))
        }
        let count = Int(CommandLine.arguments[1])!
        let delay = UInt64(CommandLine.arguments[2])! * 1_000_000
        var at: UInt64 = 0
        var rows = ["frame,idx,step,digit,start,end,freq,flow_ns,guarded_x,guarded_y,parse_ns"]
        for i in -1..<count {
            let f = (i+5)%6
            if i == 0 { at = now() + delay }
            for j in 0...9 {
                let digit = j == 0 ? 6 : j
                let text = "点击\(digit)键"
                if i >= 0, delay > 0 {
                    let t = now()
                    if at > t { try await Task.sleep(nanoseconds:at-t) }
                    at += delay
                }
                let before = now()
                let request = try Request.parse(text)
                let start = now()
                let draft = try await v.propose(request,on:frames[f])
                let end = now()
                guard case .click(let p) = draft.action else { fatalError("unexpected veto") }
                let x = 180 + 181*((digit-1)%3), y = 382 + 111*(2-(digit-1)/3)
                precondition(abs(Int(p.x)-x)<=84 && abs(Int(p.y)-y)<=50)
                if i>=0 {
                    rows.append("\(f),\(i),\(j),\(digit),\(start),\(end),1000000000,\(end-start),\(Int(p.x)),\(Int(p.y)),\(start-before)")
                }
            }
        }
        print(rows.joined(separator:"\n"))
    }
}
