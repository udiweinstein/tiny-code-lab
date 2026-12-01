#!/bin/bash
# Parity check: runs every Tests/cases file through the Swift csrun (Mac) and the C# port (Windows) and compares the output.
# Needs: swift build (for .build/debug/csrun) and dotnet.
cd "$(dirname "$0")/../.." || exit 1
swift build -q 2>&1 | grep error && exit 1
(cd Windows/Tests && dotnet build -c Release -o /tmp/csrun-cs 2>&1 | grep -E "error" && exit 1)
fail=0
cmp_run() { # label file mode stdin
  a=$(.build/debug/csrun "$2" $3 < "$4" 2>/dev/null); b=$(dotnet /tmp/csrun-cs/csrun.dll "$2" $3 < "$4" 2>/dev/null)
  if [ "$a" == "$b" ]; then echo "SAME $1"; else echo "DIFF $1"; diff <(echo "$a") <(echo "$b") | head -5; fail=1; fi
}
for f in Tests/cases/*.cs Tests/cases/*.java; do
  base="${f%.*}"; stdin=/dev/null; [ -f "$base.stdin" ] && stdin="$base.stdin"
  cmp_run "$f run" "$f" "" "$stdin"
  case "$f" in *.cs) # random_math uses an unseeded Random, so its step traces differ on every run by design
                     if [ "$base" != "Tests/cases/random_math" ]; then cmp_run "$f --trace" "$f" --trace "$stdin"; cmp_run "$f --trace-over" "$f" --trace-over "$stdin"; fi
                     cmp_run "$f --format" "$f" --format /dev/null; cmp_run "$f --to-java" "$f" --to-java /dev/null;;
              *.java) cmp_run "$f --to-cs" "$f" --to-cs /dev/null;; esac
done
exit $fail
