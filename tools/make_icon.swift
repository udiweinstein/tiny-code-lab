// Draws the app icon (a lab flask with code braces on a teal tile) as a 1024x1024 PNG.
// usage: swift tools/make_icon.swift out.png
import AppKit

let size = 1024
let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8,
                           samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                           bytesPerRow: 0, bitsPerPixel: 0)!
NSGraphicsContext.saveGraphicsState()
NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)

func col(_ r: CGFloat, _ g: CGFloat, _ b: CGFloat, _ a: CGFloat = 1) -> NSColor { NSColor(red: r, green: g, blue: b, alpha: a) }

// tile
let tile = NSBezierPath(roundedRect: NSRect(x: 62, y: 62, width: 900, height: 900), xRadius: 200, yRadius: 200)
let sh = NSShadow()
sh.shadowColor = NSColor.black.withAlphaComponent(0.35)
sh.shadowBlurRadius = 26
sh.shadowOffset = NSSize(width: 0, height: -12)
NSGraphicsContext.saveGraphicsState()
sh.set()
col(0.05, 0.35, 0.45).setFill()
tile.fill()
NSGraphicsContext.restoreGraphicsState()
NSGradient(colors: [col(0.18, 0.78, 0.74), col(0.07, 0.36, 0.55)])!.draw(in: tile, angle: -65)

// flask outline
let flask = NSBezierPath()
flask.move(to: NSPoint(x: 400, y: 800))
flask.line(to: NSPoint(x: 624, y: 800))
flask.line(to: NSPoint(x: 624, y: 620))
flask.line(to: NSPoint(x: 800, y: 270))
flask.curve(to: NSPoint(x: 720, y: 190), controlPoint1: NSPoint(x: 830, y: 210), controlPoint2: NSPoint(x: 790, y: 190))
flask.line(to: NSPoint(x: 304, y: 190))
flask.curve(to: NSPoint(x: 224, y: 270), controlPoint1: NSPoint(x: 234, y: 190), controlPoint2: NSPoint(x: 194, y: 210))
flask.line(to: NSPoint(x: 400, y: 620))
flask.close()

// glass + liquid
col(1, 1, 1, 0.20).setFill()
flask.fill()
NSGraphicsContext.saveGraphicsState()
flask.addClip()
NSGradient(colors: [col(0.99, 0.83, 0.30), col(0.98, 0.55, 0.25)])!.draw(in: NSRect(x: 0, y: 0, width: 1024, height: 470), angle: -90)
NSGraphicsContext.restoreGraphicsState()
col(1, 1, 1).setStroke()
flask.lineWidth = 36
flask.lineJoinStyle = .round
flask.lineCapStyle = .round
flask.stroke()
let rim = NSBezierPath()
rim.move(to: NSPoint(x: 370, y: 810)); rim.line(to: NSPoint(x: 654, y: 810))
rim.lineWidth = 44; rim.lineCapStyle = .round
rim.stroke()

// braces on the liquid
let font = NSFont.systemFont(ofSize: 250, weight: .heavy)
let text = NSAttributedString(string: "{ }", attributes: [.font: font, .foregroundColor: col(0.07, 0.30, 0.45), .kern: -4])
let ts = text.size()
text.draw(at: NSPoint(x: 512 - ts.width / 2, y: 385 - ts.height / 2))

// bubbles
col(1, 1, 1, 0.9).setFill()
for (x, y, r) in [(470.0, 560.0, 26.0), (560.0, 650.0, 18.0), (505.0, 720.0, 12.0)] {
    NSBezierPath(ovalIn: NSRect(x: x - r, y: y - r, width: r * 2, height: r * 2)).fill()
}

NSGraphicsContext.restoreGraphicsState()
try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: CommandLine.arguments[1]))
