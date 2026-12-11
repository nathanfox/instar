# mutation-testing-elements (vendored)

The HTML report's viewer: a web component from [mutation-testing-elements](https://github.com/stryker-mutator/mutation-testing-elements),
inlined into every HTML report so it opens offline (M1 decision D6).

- **Package:** `mutation-testing-elements` 3.9.0 on npm, released 2026-07-27
- **Tarball:** https://registry.npmjs.org/mutation-testing-elements/-/mutation-testing-elements-3.9.0.tgz
- **Tarball integrity (npm):** `sha512-3G4GhBO8Wc/ZrqOJ5uT8AbM1h/ew9kfX0MIlpy59gWu/amMZyKH3TreKAOMwwXNibhZMOL7A3n5nFvhYWLdtYQ==`
- **Licence:** Apache-2.0

| File | From |
|---|---|
| `mutation-test-elements.js` | `package/dist/mutation-test-elements.js`, unchanged (SHA-256 `751fb010242b0b44e32d84fe7fe0b9ff1da182823b94f59f5c52b001fcfc163b`, checked by a test) |
| `LICENSE` | `package/LICENSE`, unchanged |
| `THIRD-PARTY-NOTICES.txt` | Written for Instar: the licences of the packages the bundle is built from (its build dependencies), each text taken from that package's own npm tarball |

Every HTML report carries `LICENSE` and `THIRD-PARTY-NOTICES.txt` in a comment, so a report passed on keeps its
notices.

## Updating

1. Download the new tarball from npm and check its integrity against the registry's.
2. Replace `mutation-test-elements.js` and `LICENSE`, update this file and the hash in
   `tests/Instar.Report.Tests/HtmlTests.fs`.
3. Rebuild `THIRD-PARTY-NOTICES.txt` from the new version's build dependencies.
4. Update the schema copy in `tests/Instar.Report.Tests/schema/` from `mutation-testing-report-schema` at the same
   version, and check a report in a browser.
