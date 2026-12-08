#!/usr/bin/env bash
# FSharpx.Collections, step 2: whole-suite cost measured on a small sample, then per-test selection on 300 sampled
# mutants, one test project at a time with cool-down pauses (pauses fall between runs, not inside a measurement).
cd "$(dirname "$0")"
L=out/fsharpx-step2.log; : > $L
run() { echo "=== $(date +%T) $*" >> $L; env "$@" ./trial.sh fsharpx >> $L 2>&1; echo "=== $(date +%T) exit $?" >> $L; }
run TEST_FILTER=tests/FSharpx.Collections.Tests/ SAMPLE=5
sleep 180
run TEST_FILTER=tests/FSharpx.Collections.Experimental.Tests/ SAMPLE=5
sleep 180
run TEST_FILTER=tests/FSharpx.Collections.Tests/ SAMPLE=300 EXTRA_HOST_ARGS=--select-tests
sleep 180
run TEST_FILTER=tests/FSharpx.Collections.Experimental.Tests/ SAMPLE=300 EXTRA_HOST_ARGS=--select-tests
echo "=== $(date +%T) all done" >> $L
