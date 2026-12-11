# Third-party notices

Instar's tool package redistributes the components below. Instar itself is MIT-licensed (`LICENSE`).

Paths under `notices/` are in the tool package; in the repository, the viewer's files are in
`src/Instar.Report/vendor/mutation-testing-elements/` and the others in `src/Instar.Cli/notices/`.

| Component | Version | Licence | Copyright | Source | Use |
|---|---|---|---|---|---|
| Argu | 6.2.5 | MIT | Copyright (c) 2016 Eirik Tsarpalis | https://github.com/fsprojects/Argu | Command-line parsing |
| FSharp.Compiler.Service | 43.14.102 | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://github.com/dotnet/fsharp | Analysis of the projects to mutate |
| FSharp.Core | 11.0.102 | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://github.com/dotnet/fsharp | The F# runtime library |
| Ionide.ProjInfo, Ionide.ProjInfo.FCS | 0.76.0 | MIT | Copyright (c) 2017 Enrico Sada | https://github.com/ionide/proj-info | Loading projects through MSBuild |
| SemanticVersioning | 2.0.2 | MIT | Copyright (c) Adam Reeve | https://github.com/adamreeve/semver.net | A dependency of Ionide.ProjInfo |
| Microsoft.VisualStudio.SolutionPersistence | 1.0.28 | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://github.com/microsoft/vs-solutionpersistence | A dependency of Ionide.ProjInfo; its NOTICE: `notices/Microsoft.VisualStudio.SolutionPersistence-1.0.28-NOTICE.txt` |
| System.Configuration.ConfigurationManager, System.Security.Cryptography.ProtectedData | 4.4.0 | MIT | Copyright (c) .NET Foundation and Contributors | https://github.com/dotnet/runtime | Dependencies of Ionide.ProjInfo; their notices: `notices/System.Configuration.ConfigurationManager-4.4.0-THIRD-PARTY-NOTICES.TXT` (the same for both) |
| Microsoft.Testing.Platform.ServerMode.Client.Sources | 2.5.3 | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://github.com/microsoft/testfx | Source code compiled into Instar.Host.dll: the client for test applications in server mode |
| mutation-testing-elements | 3.9.0 | Apache-2.0 | The Stryker Mutator project (the package's licence file carries no copyright line) | https://github.com/stryker-mutator/mutation-testing-elements | The HTML report's viewer, embedded in Instar.Report.dll and inlined into each HTML report. Its licence: `notices/mutation-testing-elements/LICENSE`; the licences of the packages its bundle is built from (Lit, Prism, Tailwind CSS and others: BSD-3-Clause, MIT, Apache-2.0, 0BSD): `notices/mutation-testing-elements/THIRD-PARTY-NOTICES.txt`. Every HTML report carries both |

## The MIT licence

The components above marked MIT are each licensed under these terms, with the copyright notice listed for them:

```
Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```
