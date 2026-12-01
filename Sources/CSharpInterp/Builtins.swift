import Foundation

// MARK: - Value to text

func csDouble(_ d: Double) -> String {
    if d.isNaN { return "NaN" }
    if d.isInfinite { return d < 0 ? "-Infinity" : "Infinity" }
    if d == 0 { return d.sign == .minus ? "-0" : "0" }
    var s = "\(abs(d))"
    var digits: String
    var exp: Int
    if let eIdx = s.firstIndex(where: { $0 == "e" || $0 == "E" }) {
        let mant = String(s[s.startIndex..<eIdx])
        exp = Int(s[s.index(after: eIdx)...].replacingOccurrences(of: "+", with: "")) ?? 0
        digits = mant.replacingOccurrences(of: ".", with: "")
    } else {
        if s.hasSuffix(".0") { s.removeLast(2) }
        let parts = s.split(separator: ".", omittingEmptySubsequences: false).map(String.init)
        let ip = parts[0]
        let fp = parts.count > 1 ? parts[1] : ""
        if ip != "0" {
            digits = ip + fp
            exp = ip.count - 1
        } else {
            let z = fp.prefix(while: { $0 == "0" }).count
            digits = String(fp.dropFirst(z))
            exp = -(z + 1)
        }
    }
    while digits.count > 1 && digits.hasSuffix("0") { digits.removeLast() }
    while digits.count > 1 && digits.hasPrefix("0") { digits.removeFirst() }
    var out: String
    if exp >= 15 || exp < -5 {
        let first = digits.prefix(1)
        let rest = digits.dropFirst()
        let m = rest.isEmpty ? String(first) : "\(first).\(rest)"
        let ea = abs(exp)
        out = "\(m)E\(exp < 0 ? "-" : "+")\(ea < 10 ? "0" : "")\(ea)"
    } else if exp >= 0 {
        if digits.count <= exp + 1 {
            out = digits + String(repeating: "0", count: exp + 1 - digits.count)
        } else {
            let idx = digits.index(digits.startIndex, offsetBy: exp + 1)
            out = digits[..<idx] + "." + digits[idx...]
        }
    } else {
        out = "0." + String(repeating: "0", count: -exp - 1) + digits
    }
    return d < 0 ? "-" + out : out
}

/// Fixed-point text like .NET's "F2": exact ties (2.25 -> "2.3") round away from zero.
func fixedNet(_ d: Double, _ places: Int) -> String {
    let plain = String(format: "%.\(places)f", d)
    guard d.isFinite, places >= 0, places <= 15, abs(d) < 1e15 else { return plain }
    let exact = String(format: "%.\(places + 30)f", abs(d))
    guard let dot = exact.firstIndex(of: ".") else { return plain }
    let frac = exact[exact.index(after: dot)...]
    let tail = frac.dropFirst(places)
    guard tail.first == "5", tail.dropFirst().allSatisfy({ $0 == "0" }) else { return plain }
    // exact tie: round the magnitude up
    var digits = Array(exact[..<dot] + frac.prefix(places))
    var k = digits.count - 1
    while k >= 0 {
        if digits[k] == "9" { digits[k] = "0"; k -= 1 }
        else { digits[k] = Character(String(Int(String(digits[k]))! + 1)); break }
    }
    if k < 0 { digits.insert("1", at: 0) }
    let intLen = digits.count - places
    var s = String(digits[..<intLen])
    if places > 0 { s += "." + String(digits[intLen...]) }
    return (d < 0 ? "-" : "") + s
}

func charString(_ c: UInt16) -> String {
    String(utf16CodeUnits: [c], count: 1)
}

func display(_ v: Value) -> String {
    switch v {
    case .int(let n): return String(n)
    case .double(let d): return csDouble(d)
    case .bool(let b): return b ? "True" : "False"
    case .char(let c): return charString(c)
    case .string(let s): return s
    case .array(let a):
        let names = ["int": "System.Int32", "double": "System.Double", "string": "System.String", "char": "System.Char", "bool": "System.Boolean"]
        return "\(names[a.base] ?? a.base)[\(a.rank == 2 ? "," : "")]"
    case .random: return "System.Random"
    case .object(let o): return o.cls.name
    case .null, .unassigned, .void: return ""
    }
}

extension Interpreter {
    func formatValue(_ v: Value, _ fmt: String?, _ line: Int) throws -> String {
        if case .object = v { return try str(v, line) }
        guard let fmt = fmt, !fmt.isEmpty else { return display(v) }
        let kind = fmt.prefix(1).uppercased()
        let nStr = String(fmt.dropFirst())
        let n = nStr.isEmpty ? nil : Int(nStr)
        switch kind {
        case "F":
            guard let d = dbl(v) else { return display(v) }
            return fixedNet(d, n ?? 2)
        case "N":
            guard let d = dbl(v) else { return display(v) }
            let nf = NumberFormatter()
            nf.locale = Locale(identifier: "en_US")
            nf.numberStyle = .decimal
            nf.minimumFractionDigits = n ?? 2
            nf.maximumFractionDigits = n ?? 2
            return nf.string(from: NSNumber(value: d)) ?? display(v)
        case "D":
            guard case .int(let i) = v else { return display(v) }
            let body = String(abs(Int(i)))
            let padded = String(repeating: "0", count: max(0, (n ?? 0) - body.count)) + body
            return i < 0 ? "-" + padded : padded
        default:
            if fmt == "0.00" || fmt == "0.0" || fmt == "0.000" || fmt == "0.#" || fmt == "#.##" {
                guard let d = dbl(v) else { return display(v) }
                let places = fmt.split(separator: ".").last.map { $0.count } ?? 0
                return fixedNet(d, places)
            }
            return display(v)
        }
    }

    func composite(_ fmt: String, _ args: [Value], _ line: Int) throws -> String {
        let chars = Array(fmt)
        var out = ""
        var i = 0
        while i < chars.count {
            let c = chars[i]
            if c == "{" {
                if i + 1 < chars.count, chars[i + 1] == "{" { out += "{"; i += 2; continue }
                guard let close = chars[i...].firstIndex(of: "}") else {
                    throw rt("בטקסט העיצוב חסר '}' (FormatException)", line)
                }
                var inner = String(chars[(i + 1)..<close])
                var fmtSpec: String? = nil
                if let ci = inner.firstIndex(of: ":") {
                    fmtSpec = String(inner[inner.index(after: ci)...])
                    inner = String(inner[..<ci])
                }
                var align: Int? = nil
                if let ci = inner.firstIndex(of: ",") {
                    align = Int(inner[inner.index(after: ci)...].trimmingCharacters(in: .whitespaces))
                    inner = String(inner[..<ci])
                }
                guard let idx = Int(inner.trimmingCharacters(in: .whitespaces)), idx >= 0 else {
                    throw rt("בטקסט העיצוב '{\(inner)}' אינו אינדקס תקין. צריך לכתוב {0}, {1} ...", line)
                }
                guard idx < args.count else {
                    throw rt("בטקסט העיצוב יש {\(idx)} אבל נשלחו רק \(args.count) ערכים אחרי הטקסט", line)
                }
                var s = try formatValue(args[idx], fmtSpec, line)
                if let a = align {
                    let w = abs(a)
                    if s.count < w {
                        let pad = String(repeating: " ", count: w - s.count)
                        s = a > 0 ? pad + s : s + pad
                    }
                }
                out += s
                i = close + 1
            } else if c == "}" {
                if i + 1 < chars.count, chars[i + 1] == "}" { out += "}"; i += 2; continue }
                throw rt("בטקסט העיצוב יש '}' בודד (FormatException)", line)
            } else {
                out.append(c); i += 1
            }
        }
        return out
    }

    func consoleText(_ args: [Value], _ line: Int) throws -> String {
        if args.isEmpty { return "" }
        if args.count == 1 { return try str(args[0], line) }
        guard case .string(let fmt) = args[0] else {
            throw rt("כשמדפיסים כמה ערכים, הראשון חייב להיות טקסט עיצוב כמו \"{0} {1}\"", line)
        }
        return try composite(fmt, Array(args.dropFirst()), line)
    }

    // MARK: Static builtins

    func needArgs(_ cn: String, _ m: String, _ args: [Value], _ n: Int, _ line: Int) throws {
        if args.count != n { throw rt("\(cn).\(m) מצפה ל-\(n) פרמטרים, אבל נשלחו \(args.count)", line) }
    }

    func callStatic(_ cn: String, _ m: String, _ args: [Value], _ line: Int) throws -> Value {
        switch cn {
        case "Console":
            switch m {
            case "WriteLine": try emit(try consoleText(args, line) + "\n"); return .void
            case "Write":
                if args.isEmpty { throw rt("Console.Write צריך לקבל ערך להדפסה", line) }
                try emit(try consoleText(args, line)); return .void
            case "ReadLine":
                try tick()
                let s = io.readLine()
                try tick()
                if let s = s { return .string(s) }
                return .null
            case "Clear": io.clear(); return .void
            default: throw rt("הפקודה Console.\(m) לא נתמכת", line)
            }
        case "Convert" where m == "ToString":
            try needArgs(cn, m, args, 1, line)
            return .string(try str(args[0], line))
        case "int" where m == "Parse", "Convert" where m == "ToInt32":
            try needArgs(cn, m, args, 1, line)
            if case .int = args[0] { return args[0] }
            if case .double(let d) = args[0], cn == "Convert" { return try cast(.double(d.rounded(.toNearestOrEven)), TypeRef(name: "int", rank: 0), line) }
            guard case .string(let s) = args[0] else {
                if case .null = args[0] { throw rt("אי אפשר להמיר null למספר (אולי ReadLine החזיר null?)", line) }
                throw rt("\(cn).\(m) מצפה לטקסט", line)
            }
            let t = s.trimmingCharacters(in: .whitespaces)
            guard let n = Int(t) else {
                throw rt("הטקסט \"\(s)\" אינו מספר שלם תקין (FormatException)", line)
            }
            guard n >= Int(Int32.min) && n <= Int(Int32.max) else {
                throw rt("המספר \(n) גדול מדי עבור int (OverflowException)", line)
            }
            return .int(Int32(n))
        case "double" where m == "Parse", "Convert" where m == "ToDouble":
            try needArgs(cn, m, args, 1, line)
            if let d = dbl(args[0]), !(args[0].isString) { return .double(d) }
            guard case .string(let s) = args[0] else {
                if case .null = args[0] { throw rt("אי אפשר להמיר null למספר (אולי ReadLine החזיר null?)", line) }
                throw rt("\(cn).\(m) מצפה לטקסט", line)
            }
            let t = s.trimmingCharacters(in: .whitespaces)
            let okChars = t.allSatisfy { "0123456789+-.eE".contains($0) }
            guard okChars, !t.isEmpty, let d = Double(t) else {
                throw rt("הטקסט \"\(s)\" אינו מספר תקין (FormatException)", line)
            }
            return .double(d)
        case "char":
            try needArgs(cn, m, args, 1, line)
            guard case .char(let c) = args[0] else { throw rt("char.\(m) מצפה לתו", line) }
            let sc = Unicode.Scalar(c).map { Character($0) } ?? " "
            switch m {
            case "IsDigit": return .bool(sc.isNumber && c < 128 ? sc.isWholeNumber : sc.isWholeNumber)
            case "IsLetter": return .bool(sc.isLetter)
            case "IsUpper": return .bool(sc.isUppercase)
            case "IsLower": return .bool(sc.isLowercase)
            case "IsWhiteSpace": return .bool(sc.isWhitespace)
            case "ToUpper": return .char(sc.uppercased().utf16.first ?? c)
            case "ToLower": return .char(sc.lowercased().utf16.first ?? c)
            default: throw rt("הפקודה char.\(m) לא נתמכת", line)
            }
        case "string":
            if m == "IsNullOrEmpty" {
                try needArgs(cn, m, args, 1, line)
                if case .null = args[0] { return .bool(true) }
                if case .string(let s) = args[0] { return .bool(s.isEmpty) }
                throw rt("string.IsNullOrEmpty מצפה למחרוזת", line)
            }
            if m == "Format" {
                guard let first = args.first, case .string(let fmt) = first else {
                    throw rt("string.Format מצפה לטקסט עיצוב כמו \"{0} {1}\" כפרמטר ראשון", line)
                }
                return .string(try composite(fmt, Array(args.dropFirst()), line))
            }
            throw rt("הפקודה string.\(m) לא נתמכת", line)
        case "Math":
            return try callMath(m, args, line)
        default:
            throw rt("הפקודה \(cn).\(m) לא נתמכת", line)
        }
    }

    func callMath(_ m: String, _ args: [Value], _ line: Int) throws -> Value {
        func d(_ i: Int) throws -> Double {
            guard i < args.count, let x = dbl(args[i]) else { throw rt("Math.\(m) מצפה למספרים", line) }
            return x
        }
        let allInt = args.allSatisfy { if case .int = $0 { return true }; return false }
        switch m {
        case "Abs":
            try needArgs("Math", m, args, 1, line)
            if case .int(let n) = args[0] { return .int(n == Int32.min ? n : abs(n)) }
            return .double(abs(try d(0)))
        case "Max", "Min":
            try needArgs("Math", m, args, 2, line)
            if allInt, case .int(let a) = args[0], case .int(let b) = args[1] { return .int(m == "Max" ? max(a, b) : min(a, b)) }
            let a = try d(0), b = try d(1)
            return .double(m == "Max" ? max(a, b) : min(a, b))
        case "Pow": try needArgs("Math", m, args, 2, line); return .double(pow(try d(0), try d(1)))
        case "Sqrt": try needArgs("Math", m, args, 1, line); return .double(try d(0).squareRoot())
        case "Floor": try needArgs("Math", m, args, 1, line); return .double(try d(0).rounded(.down))
        case "Ceiling": try needArgs("Math", m, args, 1, line); return .double(try d(0).rounded(.up))
        case "Truncate": try needArgs("Math", m, args, 1, line); return .double(try d(0).rounded(.towardZero))
        case "Round":
            if args.count == 2, case .int(let digits) = args[1] {
                let p = pow(10.0, Double(digits))
                return .double((try d(0) * p).rounded(.toNearestOrEven) / p)
            }
            try needArgs("Math", m, args, 1, line)
            return .double(try d(0).rounded(.toNearestOrEven))
        case "Exp": return .double(exp(try d(0)))
        case "Cbrt": return .double(cbrt(try d(0)))
        case "Asin": return .double(asin(try d(0)))
        case "Acos": return .double(acos(try d(0)))
        case "Atan": return .double(atan(try d(0)))
        case "Atan2": try needArgs("Math", m, args, 2, line); return .double(atan2(try d(0), try d(1)))
        case "Log2": return .double(log2(try d(0)))
        case "Clamp":
            try needArgs("Math", m, args, 3, line)
            if allInt, case .int(let v) = args[0], case .int(let lo) = args[1], case .int(let hi) = args[2] {
                if lo > hi { throw rt("Math.Clamp: הגבול התחתון גדול מהעליון", line) }
                return .int(min(max(v, lo), hi))
            }
            let lo = try d(1), hi = try d(2)
            if lo > hi { throw rt("Math.Clamp: הגבול התחתון גדול מהעליון", line) }
            return .double(min(max(try d(0), lo), hi))
        case "Sin": return .double(sin(try d(0)))
        case "Cos": return .double(cos(try d(0)))
        case "Tan": return .double(tan(try d(0)))
        case "Log":
            if args.count == 2 { return .double(log(try d(0)) / log(try d(1))) }
            return .double(log(try d(0)))
        case "Log10": return .double(log10(try d(0)))
        case "Sign":
            let x = try d(0)
            return .int(x > 0 ? 1 : x < 0 ? -1 : 0)
        default: throw rt("הפקודה Math.\(m) לא נתמכת", line)
        }
    }

    // MARK: Instance builtins

    func callInstance(_ target: Value, _ m: String, _ args: [Value], _ line: Int) throws -> Value {
        if m == "ToString" {
            if args.isEmpty { return .string(try str(target, line)) }
            if args.count == 1, case .string(let fs) = args[0] { return .string(try formatValue(target, fs, line)) }
        }
        switch target {
        case .null:
            throw rt("אי אפשר להפעיל את '\(m)' על null (המשתנה עוד לא קיבל ערך, או ש-ReadLine החזיר null)", line)
        case .random(let r):
            switch (m, args.count) {
            case ("Next", 0): return .int(r.next(0, Int32.max))
            case ("Next", 1):
                guard let mx = intLike(args[0]) else { throw rt("Random.Next מצפה למספר שלם", line) }
                if mx < 0 { throw rt("Random.Next: הערך המקסימלי לא יכול להיות שלילי", line) }
                return .int(r.next(0, mx))
            case ("Next", 2):
                guard let lo = intLike(args[0]), let hi = intLike(args[1]) else { throw rt("Random.Next מצפה למספרים שלמים", line) }
                if lo > hi { throw rt("Random.Next(min, max): min גדול מ-max", line) }
                return .int(r.next(lo, hi))
            case ("NextDouble", 0): return .double(r.nextDouble())
            default: throw rt("ל-Random אין פעולה בשם '\(m)' עם \(args.count) פרמטרים. יש Next() / Next(max) / Next(min, max) / NextDouble()", line)
            }
        case .array(let a):
            if m == "GetLength" {
                guard args.count == 1, let i = intLike(args[0]), i >= 0, Int(i) < a.rank else {
                    throw rt("GetLength מצפה לממד תקין: 0" + (a.rank == 2 ? " או 1" : ""), line)
                }
                return .int(Int32(a.dims[Int(i)]))
            }
            throw rt("למערך אין פעולה בשם '\(m)'", line)
        case .string(let s):
            let u = Array(s.utf16)
            func str(_ i: Int) throws -> String {
                guard i < args.count else { throw rt("\(m) חסר פרמטר", line) }
                if case .string(let x) = args[i] { return x }
                if case .char(let c) = args[i] { return charString(c) }
                throw rt("\(m) מצפה לטקסט או לתו", line)
            }
            switch m {
            case "ToUpper": return .string(s.uppercased())
            case "ToLower": return .string(s.lowercased())
            case "Trim": return .string(s.trimmingCharacters(in: .whitespacesAndNewlines))
            case "Contains":
                let needle = try str(0)
                return .bool(needle.isEmpty || s.contains(needle))
            case "StartsWith": return .bool(s.hasPrefix(try str(0)))
            case "EndsWith": return .bool(s.hasSuffix(try str(0)))
            case "Replace": return .string(s.replacingOccurrences(of: try str(0), with: try str(1)))
            case "Equals": return .bool(s == (try str(0)))
            case "IndexOf":
                let needle = try str(0)
                if needle.isEmpty { return .int(0) }
                if let r = s.range(of: needle) { return .int(Int32(s.utf16.distance(from: s.utf16.startIndex, to: r.lowerBound))) }
                return .int(-1)
            case "Substring":
                guard let st = args.first.flatMap({ intLike($0) }) else { throw rt("Substring מצפה למספר שלם", line) }
                var len = Int32(u.count) - st
                if args.count == 2 {
                    guard let l = intLike(args[1]) else { throw rt("Substring מצפה למספר שלם", line) }
                    len = l
                }
                if st < 0 || Int(st) > u.count || len < 0 || Int(st) + Int(len) > u.count {
                    throw rt("Substring יצא מגבולות המחרוזת (אורך המחרוזת \(u.count), התחלה \(st), אורך \(len))", line)
                }
                return .string(String(utf16CodeUnits: Array(u[Int(st)..<Int(st) + Int(len)]), count: Int(len)))
            case "Split":
                let sep = try str(0)
                let parts = s.components(separatedBy: sep)
                return .array(ArrayObj(base: "string", dims: [parts.count], elems: parts.map { .string($0) }))
            default: throw rt("למחרוזת אין פעולה בשם '\(m)' (או שהיא עדיין לא נתמכת)", line)
            }
        default:
            throw rt("ל-\(target.typeName) אין פעולה בשם '\(m)'", line)
        }
    }
}

extension Value {
    var isString: Bool { if case .string = self { return true }; return false }
}
