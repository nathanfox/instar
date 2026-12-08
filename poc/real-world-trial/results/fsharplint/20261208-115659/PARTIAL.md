# Core.Tests: partial run (stopped at the owner's request)

- **Run:** 150 sampled covered mutants (seed 1) with per-test selection; stopped at about 12:33 after 29 verdicts
- **Why stopped:** laptop heat and time. Fresh-process (once-per-process) mutants that hang wait out 5 × the 68 s cold
  suite (342 s) each, and mutants in the shared lint pipeline reach 885 of 1,023 tests, so selection barely helps
  them. The projected remainder was 1.5–3 h of sustained load.
- **Verdicts (29):** Killed 8, Survived 17, Timeout 4; 8 of the 29 ran in fresh processes. Mutant time 30.6 min.
- **Evidence:** [`core-tests-partial.log`](core-tests-partial.log), the host's per-mutant log. The host was killed,
  so no outcomes file or Stryker report was written for this project.
