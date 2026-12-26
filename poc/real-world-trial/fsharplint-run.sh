#!/usr/bin/env bash
# FSharpLint: per-test selection on 150 sampled covered mutants per test project (seed 1), one project per run with
# cool-down pauses between runs (not inside a measurement). A full run would take ~9-10 h, mostly once-per-process
# mutants in module-level initializers, each needing a fresh process and the whole suite.
cd "$(dirname "$0")"
L=out/fsharplint-run.log; : > $L
run() { echo "=== $(date +%T) $*" >> $L; env "$@" ./trial.sh fsharplint >> $L 2>&1; echo "=== $(date +%T) exit $?" >> $L; }
run TEST_FILTER=tests/FSharpLint.Console.Tests/ SAMPLE=150 EXTRA_HOST_ARGS=--select-tests
sleep 180
run TEST_FILTER=tests/FSharpLint.FunctionalTest/ SAMPLE=150 EXTRA_HOST_ARGS=--select-tests
sleep 180
run TEST_FILTER=tests/FSharpLint.Core.Tests/ SAMPLE=150 EXTRA_HOST_ARGS=--select-tests
echo "=== $(date +%T) all done" >> $L
