# Tiny Code Lab

A small app (macOS and Windows) for teaching programming to high-school students.
Write C# (or Java) on the left, see the output on the right. There is no real
compiler and nothing to install: the code is run by a built-in interpreter for
a teaching subset of the language.

![Tiny Code Lab: code, memory view, trace table and output](docs/screenshot.png)

## Features

- Code editor with syntax highlighting, auto-indent, code formatting and VS-style completion
- Run, or run step by step (step into / step over / auto / continue)
- **Memory view**: stack frames, heap objects, arrays and reference arrows
- **Trace table**: a column per variable and per condition (True/False), plus the output
- Output, memory and trace panels can each be shown or hidden
- Classes and objects, properties, constructors, static members, `Math`, `Random`
- C# / Java switch: changing the language converts the code in the editor
- Editable "ready-made code" bar (add, delete, edit, hide, export and import as JSON)
- Hebrew error messages with line numbers

## Download

**macOS:** get the latest `TinyCodeLab-<version>.zip` from the [Releases page](https://github.com/udiweinstein/tiny-code-lab/releases/latest),
unzip it and drag the app to Applications. The app is signed and notarized by Apple,
so it opens normally. It checks for new releases once a day
(or via the app menu, Check for Updates…).

**Windows:** get `TinyCodeLab-<version>-windows.zip` from the release named `windows-v<version>` on the [Releases page](https://github.com/udiweinstein/tiny-code-lab/releases),
unzip it and run `TinyCodeLab.exe`. Nothing to install: it uses .NET Framework 4.8, which is part of Windows 10 and 11.
The app is not code-signed, so Windows SmartScreen may warn on the first launch: click "More info", then "Run anyway".

## Build

Requires macOS 13+ and the Swift command line tools (no Xcode needed).

```bash
VERSION=1.0.1 ./make_app.sh   # builds (ad-hoc signed; set SIGN_ID to sign with a Developer ID) "Tiny Code Lab.app" in this folder
./Tests/run.sh       # runs the interpreter and translator tests
```

The interpreter is also available as a command line tool:

```bash
swift run csrun Tests/cases/basics.cs
```

### Windows version

The Windows app (`Windows/`) is a WinForms port with the same features: C# and Java, memory view, trace table,
editable ready-made code, auto-completion. Build it with `Windows/build.sh` (needs the .NET SDK, works on Mac or Linux too).
`Windows/Tests/compare.sh` checks that the interpreter and the C#/Java translator give the same results as the Mac version.

## Limitations

Not supported: inheritance, try/catch, collections, `long`/`float`. The Java mode is a
spelling layer translated to C# before running, so output keeps C# formatting
(`True`, not `true`).

## License

MIT, see [LICENSE](LICENSE).
