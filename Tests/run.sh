#!/bin/bash
# Runs every Tests/cases/*.cs and *.java that has a .expected file and compares the output.
# Also translates the C# cases to Java and back to check the translator keeps the behaviour.
cd "$(dirname "$0")/.." || exit 1
swift build -q 2>&1 | grep -E "error" && exit 1
BIN=.build/debug/csrun
fail=0
run() { # file stdin-or-empty
  if [ -f "$2" ]; then $BIN "$1" < "$2" 2>&1; else $BIN "$1" 2>&1 </dev/null; fi
}
for f in Tests/cases/*.cs Tests/cases/*.java; do
  base="${f%.*}"
  [ -f "$base.expected" ] || continue
  out=$(run "$f" "$base.stdin")
  if [ "$out" == "$(cat $base.expected)" ]; then echo "PASS $f"; else echo "FAIL $f"; diff <(echo "$out") "$base.expected" | head -10; fail=1; fi
done
# round trip: C# -> Java -> run (the Java file is translated back to C# before it runs)
mkdir -p /tmp/csharplab-rt
for name in basics input; do
  f="Tests/cases/$name.cs"
  $BIN "$f" --to-java > "/tmp/csharplab-rt/$name.java" 2>/dev/null
  out=$(run "/tmp/csharplab-rt/$name.java" "Tests/cases/$name.stdin")
  if [ "$out" == "$(cat Tests/cases/$name.expected)" ]; then echo "PASS roundtrip $name"; else echo "FAIL roundtrip $name"; diff <(echo "$out") "Tests/cases/$name.expected" | head -10; fail=1; fi
done
# Java -> C# -> Java keeps the program stable
for f in Tests/cases/java_*.java; do
  name=$(basename "$f" .java)
  $BIN "$f" --to-cs > "/tmp/csharplab-rt/$name.cs" 2>/dev/null
  $BIN "/tmp/csharplab-rt/$name.cs" --to-java > "/tmp/csharplab-rt/$name.back.java" 2>/dev/null
  out=$(run "/tmp/csharplab-rt/$name.back.java" "Tests/cases/$name.stdin")
  if [ "$out" == "$(cat Tests/cases/$name.expected)" ]; then echo "PASS roundtrip $name (java->cs->java)"; else echo "FAIL roundtrip $name (java->cs->java)"; diff <(echo "$out") "Tests/cases/$name.expected" | head -10; fail=1; fi
done
exit $fail
