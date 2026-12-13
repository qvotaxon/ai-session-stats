# Third-party notices

Session Insights ships the following third-party software: the .NET runtime and the ASP.NET Core shared
framework, which the self-contained executables of the application carry with them, the NuGet packages and the
frontend packages that the application contains, the installer built with Inno Setup, the GitHub CLI, which
is installed next to the application, outside the application folder, and is used only to verify the build
provenance of updates, and two fonts that the web interface bundles and serves itself (it never loads fonts
from another host).

## .NET runtime and ASP.NET Core shared framework

- Component: the .NET runtime (`Microsoft.NETCore.App`) and the ASP.NET Core shared framework
  (`Microsoft.AspNetCore.App`), which `dotnet publish --self-contained` copies next to every self-contained
  executable in the release archive, so each such executable redistributes them.
- Version: the runtime pack that the pinned SDK (`global.json`) restores for `win-x64` when the release is
  built; it is the SDK's bundled runtime version, a 10.0 patch release, not a version recorded in this
  repository. Checked against the 10.0.16 packs (`Microsoft.NETCore.App.Runtime.win-x64` and
  `Microsoft.AspNetCore.App.Runtime.win-x64`), restored by SDK 10.0.405. When `global.json` changes,
  `scripts/tests/release-readiness.tests.ps1` fails until the SDK number in this paragraph is changed too.
  That test also checks that the pack version, the SDK major version and the `v10.0.16` links below agree
  with each other; it does not read the packs that the SDK restores, so the person who changes the SDK number
  has to check this section against the new packs.
- Source: https://github.com/dotnet/runtime and https://github.com/dotnet/aspnetcore
- Licence: MIT
- Copyright (c) .NET Foundation and Contributors

The text below is the `LICENSE.TXT` of the 10.0.16 runtime pack; the ASP.NET Core pack carries the same text.

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

The runtime and the framework in turn use third-party libraries and resources under other licences (for
example ICU and the Unicode data files, zlib-ng, Brotli, and others). Their notices are in the
`THIRD-PARTY-NOTICES.TXT` file that each pack carries (the same file names in the `dotnet/runtime` and
`dotnet/aspnetcore` repositories at the release tag of the version the build used, for 10.0.16 at the tag
`v10.0.16`):

- https://github.com/dotnet/runtime/blob/v10.0.16/THIRD-PARTY-NOTICES.TXT
- https://github.com/dotnet/aspnetcore/blob/v10.0.16/THIRD-PARTY-NOTICES.txt

Those files are long and change with each runtime release, so this file points to them instead of copying
them. The release build copies the licence file and the `THIRD-PARTY-NOTICES.TXT` of both packs it used into
the `tools` folder of the release archive (Setup installs that folder, and the updater replaces it with each
update), next to this file, under these names:

- `LICENSE-dotnet-runtime.txt` and `THIRD-PARTY-NOTICES-dotnet-runtime.txt` (the .NET runtime pack)
- `LICENSE-aspnetcore.txt` and `THIRD-PARTY-NOTICES-aspnetcore.txt` (the ASP.NET Core pack)

## NuGet packages in the application folder

The self-contained publish of the web application copies these NuGet packages into the application folder next
to the runtime. The list is the set of packages in `SessionInsights.Web.deps.json` of a publish with the 10.0.16
runtime (so it includes transitive packages); the versions follow `Directory.Packages.props` and the
`packages.lock.json` files and can change with any update. For each group, the licence is the `license` element of
the package's `.nuspec` and the copyright line is its `copyright` element where it has one; the licence text is copied
from the package itself where the package carries it (Mediator.Abstractions) and otherwise from the `LICENSE` file
of the repository commit that the package's `.nuspec` names.

### Microsoft .NET libraries (MIT)

- Microsoft.AspNetCore.OpenApi 10.0.16, Microsoft.Extensions.Hosting.WindowsServices 10.0.16,
  System.ServiceProcess.ServiceController 10.0.16
- Microsoft.Extensions.Configuration, .Configuration.Abstractions, .Configuration.Binder, .DependencyInjection,
  .DependencyInjection.Abstractions, .DependencyModel, .Diagnostics.Abstractions, .FileProviders.Abstractions,
  .Hosting.Abstractions, .Logging, .Logging.Abstractions, .Options and .Primitives, all 11.0.0
- System.Diagnostics.DiagnosticSource 11.0.0, System.IO.Pipelines 11.0.1, System.Text.Encodings.Web 11.0.1,
  System.Text.Json 11.0.1
- Copyright: © Microsoft Corporation. All rights reserved.
- Licence: MIT; the text is the one under ".NET runtime and ASP.NET Core shared framework" above (the LICENSE.TXT of
  the `dotnet/dotnet` repository at the commit named in the 10.0.16 nuspecs is identical to it).
- These packages carry a `THIRD-PARTY-NOTICES.TXT` of their own, which this release does not ship.

### Microsoft.OpenApi 2.13.0 (MIT)

- Source: https://github.com/Microsoft/OpenAPI.NET
- Copyright: © Microsoft Corporation. All rights reserved. (nuspec); the licence file reads "Copyright (c) Microsoft Corporation. All rights reserved."

```text
Copyright (c) Microsoft Corporation. All rights reserved.

MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED *AS IS*, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Scalar.AspNetCore 3.4.3 (MIT)

- Source: https://github.com/scalar/scalar
- The assembly embeds the JavaScript files `scalar.js` and `scalar.aspnetcore.js` as gzip-compressed resources, which the application serves for its API reference page. The notices that the bundled code carries are listed after the licence text below.
- Copyright: none in the nuspec; the licence file reads "Copyright (c) 2023-present Scalar"

```text
MIT License

Copyright (c) 2023-present Scalar

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Notices inside the JavaScript that Scalar.AspNetCore embeds

Decompressed, the larger resource (`ScalarStaticAssets.scalar.js`, about 4.8 MB) carries these legal notices of its own. They were read from the file itself; the licence text for each is copied from the source named. Code in the file without a notice of its own is not covered.

- `@scalar/api-reference` 1.87.0: the MIT licence of Scalar, with the text shown above (the file carries the same text, "Copyright (c) 2023-present Scalar").
- Vue: `vue`, `@vue/shared`, `@vue/reactivity`, `@vue/runtime-core` and `@vue/runtime-dom`, all 3.5.46, each with the banner "(c) 2018-present Yuxi (Evan) You and Vue contributors @license MIT". The text below is the `LICENSE` of `vuejs/core` at the tag `v3.5.46`.
- Tailwind CSS: a `/*! tailwindcss v4.3.5 | MIT License | https://tailwindcss.com */` banner. The text below is the `LICENSE` of `tailwindlabs/tailwindcss` at the tag `v4.3.5`.
- pbkit 0.0.72 (https://github.com/pbkit/pbkit), modified by Scalar: the file says "pbkit is available under either the MIT License or the Apache License, Version 2.0. Scalar distributes this copy under the Apache License, Version 2.0." The notice block of the file, with the Apache License text, follows verbatim.

Vue 3.5.46 (MIT):

```text
The MIT License (MIT)

Copyright (c) 2018-present, Yuxi (Evan) You and Vue contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
```

Tailwind CSS 4.3.5 (MIT):

```text
MIT License

Copyright (c) Tailwind Labs, Inc.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

pbkit 0.0.72, notice block as in the file:

```text
pbkit 0.0.72
https://github.com/pbkit/pbkit
pbkit is available under either the MIT License or the Apache License, Version 2.0.
Scalar distributes this copy under the Apache License, Version 2.0.
Scalar modified token and string escape recognition, comment attachment, and the parser step limit.

Apache License
Version 2.0, January 2004
http://www.apache.org/licenses/

TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION

1. Definitions.

"License" shall mean the terms and conditions for use, reproduction,
and distribution as defined by Sections 1 through 9 of this document.

"Licensor" shall mean the copyright owner or entity authorized by
the copyright owner that is granting the License.

"Legal Entity" shall mean the union of the acting entity and all
other entities that control, are controlled by, or are under common
control with that entity. For the purposes of this definition,
"control" means (i) the power, direct or indirect, to cause the
direction or management of such entity, whether by contract or
otherwise, or (ii) ownership of fifty percent (50%) or more of the
outstanding shares, or (iii) beneficial ownership of such entity.

"You" (or "Your") shall mean an individual or Legal Entity
exercising permissions granted by this License.

"Source" form shall mean the preferred form for making modifications,
including but not limited to software source code, documentation
source, and configuration files.

"Object" form shall mean any form resulting from mechanical
transformation or translation of a Source form, including but
not limited to compiled object code, generated documentation,
and conversions to other media types.

"Work" shall mean the work of authorship, whether in Source or
Object form, made available under the License, as indicated by a
copyright notice that is included in or attached to the work
(an example is provided in the Appendix below).

"Derivative Works" shall mean any work, whether in Source or Object
form, that is based on (or derived from) the Work and for which the
editorial revisions, annotations, elaborations, or other modifications
represent, as a whole, an original work of authorship. For the purposes
of this License, Derivative Works shall not include works that remain
separable from, or merely link (or bind by name) to the interfaces of,
the Work and Derivative Works thereof.

"Contribution" shall mean any work of authorship, including
the original version of the Work and any modifications or additions
to that Work or Derivative Works thereof, that is intentionally
submitted to Licensor for inclusion in the Work by the copyright owner
or by an individual or Legal Entity authorized to submit on behalf of
the copyright owner. For the purposes of this definition, "submitted"
means any form of electronic, verbal, or written communication sent
to the Licensor or its representatives, including but not limited to
communication on electronic mailing lists, source code control systems,
and issue tracking systems that are managed by, or on behalf of, the
Licensor for the purpose of discussing and improving the Work, but
excluding communication that is conspicuously marked or otherwise
designated in writing by the copyright owner as "Not a Contribution."

"Contributor" shall mean Licensor and any individual or Legal Entity
on behalf of whom a Contribution has been received by Licensor and
subsequently incorporated within the Work.

2. Grant of Copyright License. Subject to the terms and conditions of
this License, each Contributor hereby grants to You a perpetual,
worldwide, non-exclusive, no-charge, royalty-free, irrevocable
copyright license to reproduce, prepare Derivative Works of,
publicly display, publicly perform, sublicense, and distribute the
Work and such Derivative Works in Source or Object form.

3. Grant of Patent License. Subject to the terms and conditions of
this License, each Contributor hereby grants to You a perpetual,
worldwide, non-exclusive, no-charge, royalty-free, irrevocable
(except as stated in this section) patent license to make, have made,
use, offer to sell, sell, import, and otherwise transfer the Work,
where such license applies only to those patent claims licensable
by such Contributor that are necessarily infringed by their
Contribution(s) alone or by combination of their Contribution(s)
with the Work to which such Contribution(s) was submitted. If You
institute patent litigation against any entity (including a
cross-claim or counterclaim in a lawsuit) alleging that the Work
or a Contribution incorporated within the Work constitutes direct
or contributory patent infringement, then any patent licenses
granted to You under this License for that Work shall terminate
as of the date such litigation is filed.

4. Redistribution. You may reproduce and distribute copies of the
Work or Derivative Works thereof in any medium, with or without
modifications, and in Source or Object form, provided that You
meet the following conditions:

(a) You must give any other recipients of the Work or
Derivative Works a copy of this License; and

(b) You must cause any modified files to carry prominent notices
stating that You changed the files; and

(c) You must retain, in the Source form of any Derivative Works
that You distribute, all copyright, patent, trademark, and
attribution notices from the Source form of the Work,
excluding those notices that do not pertain to any part of
the Derivative Works; and

(d) If the Work includes a "NOTICE" text file as part of its
distribution, then any Derivative Works that You distribute must
include a readable copy of the attribution notices contained
within such NOTICE file, excluding those notices that do not
pertain to any part of the Derivative Works, in at least one
of the following places: within a NOTICE text file distributed
as part of the Derivative Works; within the Source form or
documentation, if provided along with the Derivative Works; or,
within a display generated by the Derivative Works, if and
wherever such third-party notices normally appear. The contents
of the NOTICE file are for informational purposes only and
do not modify the License. You may add Your own attribution
notices within Derivative Works that You distribute, alongside
or as an addendum to the NOTICE text from the Work, provided
that such additional attribution notices cannot be construed
as modifying the License.

You may add Your own copyright statement to Your modifications and
may provide additional or different license terms and conditions
for use, reproduction, or distribution of Your modifications, or
for any such Derivative Works as a whole, provided Your use,
reproduction, and distribution of the Work otherwise complies with
the conditions stated in this License.

5. Submission of Contributions. Unless You explicitly state otherwise,
any Contribution intentionally submitted for inclusion in the Work
by You to the Licensor shall be under the terms and conditions of
this License, without any additional terms or conditions.
Notwithstanding the above, nothing herein shall supersede or modify
the terms of any separate license agreement you may have executed
with Licensor regarding such Contributions.

6. Trademarks. This License does not grant permission to use the trade
names, trademarks, service marks, or product names of the Licensor,
except as required for reasonable and customary use in describing the
origin of the Work and reproducing the content of the NOTICE file.

7. Disclaimer of Warranty. Unless required by applicable law or
agreed to in writing, Licensor provides the Work (and each
Contributor provides its Contributions) on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
implied, including, without limitation, any warranties or conditions
of TITLE, NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A
PARTICULAR PURPOSE. You are solely responsible for determining the
appropriateness of using or redistributing the Work and assume any
risks associated with Your exercise of permissions under this License.

8. Limitation of Liability. In no event and under no legal theory,
whether in tort (including negligence), contract, or otherwise,
unless required by applicable law (such as deliberate and grossly
negligent acts) or agreed to in writing, shall any Contributor be
liable to You for damages, including any direct, indirect, special,
incidental, or consequential damages of any character arising as a
result of this License or out of the use or inability to use the
Work (including but not limited to damages for loss of goodwill,
work stoppage, computer failure or malfunction, or any and all
other commercial damages or losses), even if such Contributor
has been advised of the possibility of such damages.

9. Accepting Warranty or Additional Liability. While redistributing
the Work or Derivative Works thereof, You may choose to offer,
and charge a fee for, acceptance of support, warranty, indemnity,
or other liability obligations and/or rights consistent with this
License. However, in accepting such obligations, You may act only
on Your own behalf and on Your sole responsibility, not on behalf
of any other Contributor, and only if You agree to indemnify,
defend, and hold each Contributor harmless for any liability
incurred by, or claims asserted against, such Contributor by reason
of your accepting any such warranty or additional liability.

END OF TERMS AND CONDITIONS
```


### Mediator.Abstractions 3.0.2 (MIT)

- Source: https://github.com/martinothamar/Mediator
- Copyright: Copyright 2022 Martin Othamar (nuspec)

```text
MIT License

Copyright (c) 2022 Martin Othamar

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### System.IO.Abstractions, TestableIO.System.IO.Abstractions and TestableIO.System.IO.Abstractions.Wrappers 23.1.0 (MIT)

- Source: https://github.com/TestableIO/System.IO.Abstractions
- Copyright: Copyright © Tatham Oddie & friends 2010-2026 (nuspec); the licence file reads "Copyright (c) Tatham Oddie and Contributors"

```text
The MIT License (MIT)

Copyright (c) Tatham Oddie and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Testably.Abstractions.FileSystem.Interface 11.1.0 (MIT)

- Source: https://github.com/Testably/Testably.Abstractions
- Copyright: Copyright (c) 2024- 2026 Testably (nuspec); the licence file reads "Copyright (c) 2022 Valentin Breuß"

```text
MIT License

Copyright (c) 2022 Valentin Breuß

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### YamlDotNet 18.1.0 (MIT)

- Source: https://github.com/aaubry/YamlDotNet
- Copyright: Copyright (c) Antoine Aubry and contributors (nuspec)

```text
Copyright (c) 2008, 2009, 2010, 2011, 2012, 2013, 2014 Antoine Aubry and contributors

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies
of the Software, and to permit persons to whom the Software is furnished to do
so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Serilog packages (Apache-2.0)

- Serilog 4.4.2, Serilog.AspNetCore 11.0.1, Serilog.Extensions.Hosting 11.0.1, Serilog.Extensions.Logging 11.0.1,
  Serilog.Settings.Configuration 11.0.1, Serilog.Formatting.Compact 3.1.0, Serilog.Sinks.Console 6.1.2,
  Serilog.Sinks.Debug 3.0.1, Serilog.Sinks.File 7.0.0
- Source: https://github.com/serilog/serilog (Serilog.Sinks.File: https://github.com/serilog/serilog-sinks-file)
- Copyright: Serilog Contributors (the `copyright` element of the Serilog 4.4.2 nuspec; the other packages name none)
- Licence: Apache License, Version 2.0. The text below is the `LICENSE` of `serilog/serilog` at the commit named in
  the nuspecs; the `LICENSE` of `serilog/serilog-sinks-file` is the same licence (not compared line by line). Neither repository has a `NOTICE` file at that commit.

```text
Apache License
Version 2.0, January 2004
http://www.apache.org/licenses/

TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION

1. Definitions.

"License" shall mean the terms and conditions for use, reproduction, and
distribution as defined by Sections 1 through 9 of this document.

"Licensor" shall mean the copyright owner or entity authorized by the copyright
owner that is granting the License.

"Legal Entity" shall mean the union of the acting entity and all other entities
that control, are controlled by, or are under common control with that entity.
For the purposes of this definition, "control" means (i) the power, direct or
indirect, to cause the direction or management of such entity, whether by
contract or otherwise, or (ii) ownership of fifty percent (50%) or more of the
outstanding shares, or (iii) beneficial ownership of such entity.

"You" (or "Your") shall mean an individual or Legal Entity exercising
permissions granted by this License.

"Source" form shall mean the preferred form for making modifications, including
but not limited to software source code, documentation source, and configuration
files.

"Object" form shall mean any form resulting from mechanical transformation or
translation of a Source form, including but not limited to compiled object code,
generated documentation, and conversions to other media types.

"Work" shall mean the work of authorship, whether in Source or Object form, made
available under the License, as indicated by a copyright notice that is included
in or attached to the work (an example is provided in the Appendix below).

"Derivative Works" shall mean any work, whether in Source or Object form, that
is based on (or derived from) the Work and for which the editorial revisions,
annotations, elaborations, or other modifications represent, as a whole, an
original work of authorship. For the purposes of this License, Derivative Works
shall not include works that remain separable from, or merely link (or bind by
name) to the interfaces of, the Work and Derivative Works thereof.

"Contribution" shall mean any work of authorship, including the original version
of the Work and any modifications or additions to that Work or Derivative Works
thereof, that is intentionally submitted to Licensor for inclusion in the Work
by the copyright owner or by an individual or Legal Entity authorized to submit
on behalf of the copyright owner. For the purposes of this definition,
"submitted" means any form of electronic, verbal, or written communication sent
to the Licensor or its representatives, including but not limited to
communication on electronic mailing lists, source code control systems, and
issue tracking systems that are managed by, or on behalf of, the Licensor for
the purpose of discussing and improving the Work, but excluding communication
that is conspicuously marked or otherwise designated in writing by the copyright
owner as "Not a Contribution."

"Contributor" shall mean Licensor and any individual or Legal Entity on behalf
of whom a Contribution has been received by Licensor and subsequently
incorporated within the Work.

2. Grant of Copyright License.

Subject to the terms and conditions of this License, each Contributor hereby
grants to You a perpetual, worldwide, non-exclusive, no-charge, royalty-free,
irrevocable copyright license to reproduce, prepare Derivative Works of,
publicly display, publicly perform, sublicense, and distribute the Work and such
Derivative Works in Source or Object form.

3. Grant of Patent License.

Subject to the terms and conditions of this License, each Contributor hereby
grants to You a perpetual, worldwide, non-exclusive, no-charge, royalty-free,
irrevocable (except as stated in this section) patent license to make, have
made, use, offer to sell, sell, import, and otherwise transfer the Work, where
such license applies only to those patent claims licensable by such Contributor
that are necessarily infringed by their Contribution(s) alone or by combination
of their Contribution(s) with the Work to which such Contribution(s) was
submitted. If You institute patent litigation against any entity (including a
cross-claim or counterclaim in a lawsuit) alleging that the Work or a
Contribution incorporated within the Work constitutes direct or contributory
patent infringement, then any patent licenses granted to You under this License
for that Work shall terminate as of the date such litigation is filed.

4. Redistribution.

You may reproduce and distribute copies of the Work or Derivative Works thereof
in any medium, with or without modifications, and in Source or Object form,
provided that You meet the following conditions:

You must give any other recipients of the Work or Derivative Works a copy of
this License; and
You must cause any modified files to carry prominent notices stating that You
changed the files; and
You must retain, in the Source form of any Derivative Works that You distribute,
all copyright, patent, trademark, and attribution notices from the Source form
of the Work, excluding those notices that do not pertain to any part of the
Derivative Works; and
If the Work includes a "NOTICE" text file as part of its distribution, then any
Derivative Works that You distribute must include a readable copy of the
attribution notices contained within such NOTICE file, excluding those notices
that do not pertain to any part of the Derivative Works, in at least one of the
following places: within a NOTICE text file distributed as part of the
Derivative Works; within the Source form or documentation, if provided along
with the Derivative Works; or, within a display generated by the Derivative
Works, if and wherever such third-party notices normally appear. The contents of
the NOTICE file are for informational purposes only and do not modify the
License. You may add Your own attribution notices within Derivative Works that
You distribute, alongside or as an addendum to the NOTICE text from the Work,
provided that such additional attribution notices cannot be construed as
modifying the License.
You may add Your own copyright statement to Your modifications and may provide
additional or different license terms and conditions for use, reproduction, or
distribution of Your modifications, or for any such Derivative Works as a whole,
provided Your use, reproduction, and distribution of the Work otherwise complies
with the conditions stated in this License.

5. Submission of Contributions.

Unless You explicitly state otherwise, any Contribution intentionally submitted
for inclusion in the Work by You to the Licensor shall be under the terms and
conditions of this License, without any additional terms or conditions.
Notwithstanding the above, nothing herein shall supersede or modify the terms of
any separate license agreement you may have executed with Licensor regarding
such Contributions.

6. Trademarks.

This License does not grant permission to use the trade names, trademarks,
service marks, or product names of the Licensor, except as required for
reasonable and customary use in describing the origin of the Work and
reproducing the content of the NOTICE file.

7. Disclaimer of Warranty.

Unless required by applicable law or agreed to in writing, Licensor provides the
Work (and each Contributor provides its Contributions) on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied,
including, without limitation, any warranties or conditions of TITLE,
NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A PARTICULAR PURPOSE. You are
solely responsible for determining the appropriateness of using or
redistributing the Work and assume any risks associated with Your exercise of
permissions under this License.

8. Limitation of Liability.

In no event and under no legal theory, whether in tort (including negligence),
contract, or otherwise, unless required by applicable law (such as deliberate
and grossly negligent acts) or agreed to in writing, shall any Contributor be
liable to You for damages, including any direct, indirect, special, incidental,
or consequential damages of any character arising as a result of this License or
out of the use or inability to use the Work (including but not limited to
damages for loss of goodwill, work stoppage, computer failure or malfunction, or
any and all other commercial damages or losses), even if such Contributor has
been advised of the possibility of such damages.

9. Accepting Warranty or Additional Liability.

While redistributing the Work or Derivative Works thereof, You may choose to
offer, and charge a fee for, acceptance of support, warranty, indemnity, or
other liability obligations and/or rights consistent with this License. However,
in accepting such obligations, You may act only on Your own behalf and on Your
sole responsibility, not on behalf of any other Contributor, and only if You
agree to indemnify, defend, and hold each Contributor harmless for any liability
incurred by, or claims asserted against, such Contributor by reason of your
accepting any such warranty or additional liability.

END OF TERMS AND CONDITIONS

APPENDIX: How to apply the Apache License to your work

To apply the Apache License to your work, attach the following boilerplate
notice, with the fields enclosed by brackets "[]" replaced with your own
identifying information. (Don't include the brackets!) The text should be
enclosed in the appropriate comment syntax for the file format. We also
recommend that a file or class name and description of purpose be included on
the same "printed page" as the copyright notice for easier identification within
third-party archives.

   Copyright [yyyy] [name of copyright owner]

   Licensed under the Apache License, Version 2.0 (the "License");
   you may not use this file except in compliance with the License.
   You may obtain a copy of the License at

     http://www.apache.org/licenses/LICENSE-2.0

   Unless required by applicable law or agreed to in writing, software
   distributed under the License is distributed on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
   See the License for the specific language governing permissions and
   limitations under the License.
```

## Inno Setup (installer)

- Component: Inno Setup 6.6.1, which builds `SessionInsights-Setup.exe` (the release workflow installs the version and SHA-256 it pins). The installer executable contains Inno Setup's own setup code, so it redistributes part of Inno Setup.
- Source: https://github.com/jrsoftware/issrc
- Licence: the Inno Setup License, copied from `license.txt` of the `is-6_6_1` tag. Its condition 2 requires that redistributions in binary form retain all occurrences of the copyright notice and web site addresses that are currently in place (for example, in the About boxes). Whether the built installer shows them was not checked.

```text
Inno Setup License
==================

Except where otherwise noted, all of the documentation and software included in the Inno
Setup package is copyrighted by Jordan Russell.

Copyright (C) 1997-2025 Jordan Russell. All rights reserved.
Portions Copyright (C) 2000-2025 Martijn Laan. All rights reserved.

This software is provided "as-is," without any express or implied warranty. In no event shall
the author be held liable for any damages arising from the use of this software.

Permission is granted to anyone to use this software for any purpose, including commercial
applications, and to alter and redistribute it, provided that the following conditions are met:

1. All redistributions of source code files must retain all copyright notices that are currently
   in place, and this list of conditions without modification.

2. All redistributions in binary form must retain all occurrences of the above copyright notice
   and web site addresses that are currently in place (for example, in the About boxes).

3. The origin of this software must not be misrepresented; you must not claim that you wrote
   the original software. If you use this software to distribute a product, an acknowledgment
   in the product documentation would be appreciated but is not required.

4. Modified versions in source or binary form must be plainly marked as such, and must not
   be misrepresented as being the original software.


Jordan Russell
jr-2020 AT jrsoftware.org
https://jrsoftware.org/
```

## Frontend packages bundled into the web interface

The production build of the web interface (`pnpm build`, Vite) bundles the packages below into the JavaScript that the application serves. The list is the set of `node_modules` packages named in the source maps of a production build made from `pnpm-lock.yaml` with `pnpm install --frozen-lockfile` (157 packages, direct and transitive), so it covers what the bundle contains at the versions of that lock file; it can change with any dependency update. Licence and copyright are read from each package's own `package.json` and licence file; the "copyright" column is the copyright lines found in that licence file. Each package's licence text is the one listed under its letter below, taken from one package of that group (texts of one licence differ in wording and layout between packages, and are grouped by identical wording once copyright lines are left out). The two fonts are listed separately above. The CSS of the production build is covered by the subsection "CSS of the production build" below, and the application's own code is not third-party code.

| Package | Version | Licence | Copyright (from its licence file) | Text |
| --- | --- | --- | --- | --- |
| @floating-ui/core | 1.8.0 | MIT | Copyright (c) 2021-present Floating UI contributors | A |
| @floating-ui/dom | 1.8.0 | MIT | Copyright (c) 2021-present Floating UI contributors | A |
| @floating-ui/react-dom | 2.1.9 | MIT | Copyright (c) 2021-present Floating UI contributors | A |
| @floating-ui/utils | 0.2.12 | MIT | Copyright (c) 2021-present Floating UI contributors | A |
| @radix-ui/number | 1.1.3 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/primitive | 1.2.0 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-alert-dialog | 1.2.1 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-arrow | 1.1.17 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-collection | 1.2.0 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-compose-refs | 1.1.5 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-context | 1.3.0 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-dialog | 1.3.1 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-direction | 1.2.0 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-dismissable-layer | 1.2.1 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-dropdown-menu | 2.2.1 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-focus-guards | 1.2.0 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-focus-scope | 1.3.1 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-id | 1.1.4 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-menu | 2.2.1 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-popper | 1.4.0 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-portal | 1.2.0 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-presence | 1.1.11 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-primitive | 2.2.0 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-roving-focus | 1.2.1 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-select | 2.4.1 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-slot | 1.5.0 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-switch | 1.4.1 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-tabs | 1.2.1 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-tooltip | 1.4.1 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-use-callback-ref | 1.1.5 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-use-controllable-state | 1.3.0 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-use-effect-event | 0.0.5 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-use-is-hydrated | 0.1.3 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-use-layout-effect | 1.1.4 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-use-size | 1.1.5 | MIT | Copyright (c) 2022 WorkOS | A |
| @radix-ui/react-visually-hidden | 1.2.13 | MIT | Copyright (c) 2022 WorkOS | A |
| @reduxjs/toolkit | 2.16.0 | MIT | Copyright (c) 2018 Mark Erikson | A |
| @tanstack/history | 1.162.5 | MIT | Copyright (c) 2021-present Tanner Linsley | A |
| @tanstack/query-core | 5.108.4 | MIT | Copyright (c) 2021-present Tanner Linsley | A |
| @tanstack/react-query | 5.108.4 | MIT | Copyright (c) 2021-present Tanner Linsley | A |
| @tanstack/react-router | 1.170.46 | MIT | Copyright (c) 2021-present Tanner Linsley | A |
| @tanstack/react-store | 0.11.4 | MIT | Copyright (c) 2021 Tanner Linsley | A |
| @tanstack/react-table | 9.3.1 | MIT | Copyright (c) 2016 Tanner Linsley | A |
| @tanstack/router-core | 1.171.39 | MIT | Copyright (c) 2021-present Tanner Linsley | A |
| @tanstack/store | 0.11.3 | MIT | Copyright (c) 2021 Tanner Linsley | A |
| @tanstack/table-core | 9.3.1 | MIT | Copyright (c) 2016 Tanner Linsley | A |
| @ungap/structured-clone | 1.4.0 | ISC | Copyright (c) 2021, Andrea Giammarchi, @WebReflection | B |
| aria-hidden | 1.2.6 | MIT | Copyright (c) 2017 Anton Korzunov | A |
| axios | 1.22.0 | MIT | Copyright (c) 2014-present Matt Zabriskie & Collaborators | C |
| bail | 2.0.2 | MIT | Copyright (c) 2015 Titus Wormer | D |
| ccount | 2.0.1 | MIT | Copyright (c) 2015 Titus Wormer | D |
| class-variance-authority | 0.7.1 | Apache-2.0 | Copyright 2022 Joe Bell | E |
| clsx | 2.1.1 | MIT | Copyright (c) Luke Edwards (lukeed.com) | A |
| comma-separated-tokens | 2.0.3 | MIT | Copyright (c) 2016 Titus Wormer | D |
| d3-array | 3.2.5 | ISC | Copyright 2010-2026 Mike Bostock | F |
| d3-color | 3.1.1 | ISC | Copyright 2010-2026 Mike Bostock | F |
| d3-format | 3.1.3 | ISC | Copyright 2010-2026 Mike Bostock | F |
| d3-interpolate | 3.0.2 | ISC | Copyright 2010-2026 Mike Bostock | F |
| d3-path | 3.1.1 | ISC | Copyright 2015-2026 Mike Bostock | F |
| d3-scale | 4.0.3 | ISC | Copyright 2010-2026 Mike Bostock | F |
| d3-shape | 3.2.1 | ISC | Copyright 2010-2026 Mike Bostock | F |
| d3-time | 3.1.1 | ISC | Copyright 2010-2026 Mike Bostock | F |
| d3-time-format | 4.1.1 | ISC | Copyright 2010-2026 Mike Bostock | F |
| decimal.js-light | 2.5.1 | MIT | Copyright (c) 2020 Michael Mclaughlin | G |
| decode-named-character-reference | 1.3.0 | MIT | Copyright (c) Titus Wormer | D |
| devlop | 1.1.0 | MIT | Copyright (c) 2023 Titus Wormer | D |
| es-toolkit | 1.53.2 | MIT | Copyright (c) 2024 Viva Republica, Inc. | A |
| escape-string-regexp | 5.0.0 | MIT | Copyright (c) Sindre Sorhus (https://sindresorhus.com) | A |
| estree-util-is-identifier-name | 3.0.0 | MIT | Copyright (c) 2020 Titus Wormer | D |
| eventemitter3 | 5.0.4 | MIT | Copyright (c) 2014 Arnout Kazemier | H |
| extend | 3.0.2 | MIT | Copyright (c) 2014 Stefan Thomas | H |
| get-nonce | 1.0.1 | MIT | Copyright (c) 2020 Anton Korzunov | A |
| hast-util-to-jsx-runtime | 2.3.7 | MIT | Copyright (c) Titus Wormer | D |
| hast-util-whitespace | 3.0.0 | MIT | Copyright (c) 2016 Titus Wormer | D |
| html-url-attributes | 3.0.1 | MIT | Copyright (c) Titus Wormer | I |
| immer | 11.2.14 | MIT | Copyright (c) 2017 Michel Weststrate | A |
| inline-style-parser | 0.2.9 | MIT | Copyright (c) 2012 TJ Holowaychuk | D |
| is-plain-obj | 4.1.0 | MIT | Copyright (c) Sindre Sorhus (https://sindresorhus.com) | A |
| longest-streak | 3.1.0 | MIT | Copyright (c) 2015 Titus Wormer | D |
| lucide-react | 1.87.0 | ISC | Copyright (c) 2026 Lucide Icons and Contributors; Copyright (c) 2013-present Cole Bemis | J |
| markdown-table | 3.1.0 | MIT | Copyright (c) Titus Wormer | D |
| mdast-util-find-and-replace | 3.0.5 | MIT | Copyright (c) Titus Wormer | D |
| mdast-util-from-markdown | 2.1.0 | MIT | Copyright (c) Titus Wormer | D |
| mdast-util-gfm | 3.1.0 | MIT | Copyright (c) Titus Wormer | D |
| mdast-util-gfm-autolink-literal | 2.1.2 | MIT | Copyright (c) Titus Wormer | D |
| mdast-util-gfm-footnote | 2.1.0 | MIT | Copyright (c) Titus Wormer | D |
| mdast-util-gfm-strikethrough | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| mdast-util-gfm-table | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| mdast-util-gfm-task-list-item | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| mdast-util-phrasing | 4.1.0 | MIT | Copyright (c) 2017 Titus Wormer; Copyright (c) 2017 Victor Felder | D |
| mdast-util-to-hast | 13.2.2 | MIT | Copyright (c) Titus Wormer | D |
| mdast-util-to-markdown | 2.2.5 | MIT | Copyright (c) Titus Wormer | D |
| mdast-util-to-string | 4.0.0 | MIT | Copyright (c) 2015 Titus Wormer | D |
| micromark | 4.0.3 | MIT | Copyright (c) Titus Wormer | D |
| micromark-core-commonmark | 2.0.4 | MIT | Copyright (c) Titus Wormer | D |
| micromark-extension-gfm | 3.0.0 | MIT | Copyright (c) 2020 Titus Wormer | D |
| micromark-extension-gfm-autolink-literal | 2.1.0 | MIT | Copyright (c) 2020 Titus Wormer | D |
| micromark-extension-gfm-footnote | 2.1.0 | MIT | Copyright (c) 2021 Titus Wormer | D |
| micromark-extension-gfm-strikethrough | 2.1.0 | MIT | Copyright (c) 2020 Titus Wormer | D |
| micromark-extension-gfm-table | 2.1.2 | MIT | Copyright (c) Titus Wormer | D |
| micromark-extension-gfm-task-list-item | 2.1.0 | MIT | Copyright (c) 2020 Titus Wormer | D |
| micromark-factory-destination | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-factory-label | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-factory-space | 2.1.0 | MIT | Copyright (c) Titus Wormer | D |
| micromark-factory-title | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-factory-whitespace | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-util-character | 2.1.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-util-chunked | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-util-classify-character | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-util-combine-extensions | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-util-decode-numeric-character-reference | 2.0.2 | MIT | Copyright (c) Titus Wormer | D |
| micromark-util-decode-string | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-util-edit-map | 1.0.0 | MIT | Copyright (c) Titus Wormer | D |
| micromark-util-html-tag-name | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-util-normalize-identifier | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-util-resolve-all | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-util-sanitize-uri | 2.0.1 | MIT | Copyright (c) Titus Wormer | D |
| micromark-util-subtokenize | 2.1.0 | MIT | Copyright (c) Titus Wormer | D |
| property-information | 7.2.0 | MIT | Copyright (c) Titus Wormer | D |
| react | 19.3.1 | MIT | Copyright (c) Meta Platforms, Inc. and affiliates. | A |
| react-dom | 19.3.1 | MIT | Copyright (c) Meta Platforms, Inc. and affiliates. | A |
| react-error-boundary | 6.1.6 | MIT | Copyright (c) 2020 Brian Vaughn | H |
| react-is | 19.3.1 | MIT | Copyright (c) Meta Platforms, Inc. and affiliates. | A |
| react-markdown | 10.1.0 | MIT | Copyright (c) Espen Hovlandsdal | H |
| react-redux | 9.3.1 | MIT | Copyright (c) 2015-present Dan Abramov | H |
| react-remove-scroll | 2.7.2 | MIT | Copyright (c) 2017 Anton Korzunov | A |
| react-remove-scroll-bar | 2.3.8 | MIT | none in the licence file | none |
| react-style-singleton | 2.2.3 | MIT | Copyright (c) 2017 Anton Korzunov | A |
| recharts | 3.11.3 | MIT | Copyright (c) 2015-present recharts | H |
| redux | 5.0.1 | MIT | Copyright (c) 2015-present Dan Abramov | H |
| redux-thunk | 3.1.0 | MIT | Copyright (c) 2015-present Dan Abramov | H |
| remark-gfm | 4.0.1 | MIT | Copyright (c) Titus Wormer | D |
| remark-parse | 11.0.0 | MIT | Copyright (c) 2014 Titus Wormer | I |
| remark-rehype | 11.1.2 | MIT | Copyright (c) Titus Wormer | D |
| reselect | 5.2.0 | MIT | Copyright (c) 2015-2018 Reselect Contributors | H |
| scheduler | 0.28.0 | MIT | Copyright (c) Meta Platforms, Inc. and affiliates. | A |
| sonner | 2.0.8 | MIT | Copyright (c) 2023 Emil Kowalski | A |
| space-separated-tokens | 2.0.2 | MIT | Copyright (c) 2016 Titus Wormer | D |
| style-to-object | 2.0.2 | MIT | Copyright (c) 2017 Menglin "Mark" Xu | H |
| tailwind-merge | 3.7.3 | MIT | Copyright (c) 2021 Dany Castillo | A |
| tiny-invariant | 1.3.3 | MIT | Copyright (c) 2019 Alexander Reardon | A |
| trim-lines | 3.0.1 | MIT | Copyright (c) 2015 Titus Wormer | D |
| trough | 2.2.0 | MIT | Copyright (c) 2016 Titus Wormer | I |
| tslib | 2.9.1 | 0BSD | Copyright (c) Microsoft Corporation. | K |
| unified | 11.0.5 | MIT | Copyright (c) 2015 Titus Wormer | I |
| unist-util-is | 6.0.1 | MIT | Copyright (c) 2015 Titus Wormer | L |
| unist-util-position | 5.0.0 | MIT | Copyright (c) 2015 Titus Wormer | D |
| unist-util-stringify-position | 4.0.0 | MIT | Copyright (c) 2016 Titus Wormer | D |
| unist-util-visit | 5.2.0 | MIT | Copyright (c) Titus Wormer | D |
| unist-util-visit-parents | 6.1.0 | MIT | Copyright (c) Titus Wormer | D |
| use-callback-ref | 1.3.3 | MIT | Copyright (c) 2017 Anton Korzunov | A |
| use-sidecar | 1.1.3 | MIT | Copyright (c) 2017 Anton Korzunov | A |
| use-sync-external-store | 1.7.0 | MIT | Copyright (c) Meta Platforms, Inc. and affiliates. | A |
| vfile | 6.0.3 | MIT | Copyright (c) 2015 Titus Wormer | I |
| vfile-message | 4.0.4 | MIT | Copyright (c) Titus Wormer | D |
| victory-vendor | 38.1.1 | MIT AND ISC AND BSD-3-Clause | Copyright (c) 2015-2026 Nearform.; Copyright (c) 2016-2020 Alexey Svetliakov <https://github.com/asvetliakov>,; Copyright 2010-2022 Mike Bostock; Copyright 2010-2021 Mike Bostock; Copyright 2015-2021 Mike Bostock; Copyright 2021 Mike Bostock; Copyright 2010-2021 Mike Bostock; Copyright 2001 Robert Penner; Copyright 2010-2016 Mike Bostock; Copyright (C) 2010-2013 Raymond Hill | M |
| zod | 4.6.7 | MIT | Copyright (c) 2025 Colin McDonnell | A |

`react-remove-scroll-bar` 2.3.8 declares MIT in its `package.json` and ships no licence file; no text or copyright line could be read for it.

### Licence texts for the packages above

#### Text A: MIT (from `@floating-ui/core` 1.8.0, `LICENSE`; 66 packages)

````text
MIT License

Copyright (c) 2021-present Floating UI contributors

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
````

#### Text B: ISC (from `@ungap/structured-clone` 1.4.0, `LICENSE`; 1 package)

````text
ISC License

Copyright (c) 2021, Andrea Giammarchi, @WebReflection

Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES WITH
REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF MERCHANTABILITY
AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL, DIRECT,
INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM
LOSS OF USE, DATA OR PROFITS, WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE
OR OTHER TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR
PERFORMANCE OF THIS SOFTWARE.
````

#### Text C: MIT (from `axios` 1.22.0, `LICENSE`; 1 package)

````text
# Copyright (c) 2014-present Matt Zabriskie & Collaborators

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
````

#### Text D: MIT (from `bail` 2.0.2, `license`; 58 packages)

````text
(The MIT License)

Copyright (c) 2015 Titus Wormer <tituswormer@gmail.com>

Permission is hereby granted, free of charge, to any person obtaining
a copy of this software and associated documentation files (the
'Software'), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish,
distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject to
the following conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED 'AS IS', WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.
IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,
TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
````

#### Text E: Apache-2.0 (from `class-variance-authority` 0.7.1, `LICENSE`; 1 package)

````text
                                 Apache License
                           Version 2.0, January 2004
                        http://www.apache.org/licenses/

   TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION

   1. Definitions.

      "License" shall mean the terms and conditions for use, reproduction,
      and distribution as defined by Sections 1 through 9 of this document.

      "Licensor" shall mean the copyright owner or entity authorized by
      the copyright owner that is granting the License.

      "Legal Entity" shall mean the union of the acting entity and all
      other entities that control, are controlled by, or are under common
      control with that entity. For the purposes of this definition,
      "control" means (i) the power, direct or indirect, to cause the
      direction or management of such entity, whether by contract or
      otherwise, or (ii) ownership of fifty percent (50%) or more of the
      outstanding shares, or (iii) beneficial ownership of such entity.

      "You" (or "Your") shall mean an individual or Legal Entity
      exercising permissions granted by this License.

      "Source" form shall mean the preferred form for making modifications,
      including but not limited to software source code, documentation
      source, and configuration files.

      "Object" form shall mean any form resulting from mechanical
      transformation or translation of a Source form, including but
      not limited to compiled object code, generated documentation,
      and conversions to other media types.

      "Work" shall mean the work of authorship, whether in Source or
      Object form, made available under the License, as indicated by a
      copyright notice that is included in or attached to the work
      (an example is provided in the Appendix below).

      "Derivative Works" shall mean any work, whether in Source or Object
      form, that is based on (or derived from) the Work and for which the
      editorial revisions, annotations, elaborations, or other modifications
      represent, as a whole, an original work of authorship. For the purposes
      of this License, Derivative Works shall not include works that remain
      separable from, or merely link (or bind by name) to the interfaces of,
      the Work and Derivative Works thereof.

      "Contribution" shall mean any work of authorship, including
      the original version of the Work and any modifications or additions
      to that Work or Derivative Works thereof, that is intentionally
      submitted to Licensor for inclusion in the Work by the copyright owner
      or by an individual or Legal Entity authorized to submit on behalf of
      the copyright owner. For the purposes of this definition, "submitted"
      means any form of electronic, verbal, or written communication sent
      to the Licensor or its representatives, including but not limited to
      communication on electronic mailing lists, source code control systems,
      and issue tracking systems that are managed by, or on behalf of, the
      Licensor for the purpose of discussing and improving the Work, but
      excluding communication that is conspicuously marked or otherwise
      designated in writing by the copyright owner as "Not a Contribution."

      "Contributor" shall mean Licensor and any individual or Legal Entity
      on behalf of whom a Contribution has been received by Licensor and
      subsequently incorporated within the Work.

   2. Grant of Copyright License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      copyright license to reproduce, prepare Derivative Works of,
      publicly display, publicly perform, sublicense, and distribute the
      Work and such Derivative Works in Source or Object form.

   3. Grant of Patent License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      (except as stated in this section) patent license to make, have made,
      use, offer to sell, sell, import, and otherwise transfer the Work,
      where such license applies only to those patent claims licensable
      by such Contributor that are necessarily infringed by their
      Contribution(s) alone or by combination of their Contribution(s)
      with the Work to which such Contribution(s) was submitted. If You
      institute patent litigation against any entity (including a
      cross-claim or counterclaim in a lawsuit) alleging that the Work
      or a Contribution incorporated within the Work constitutes direct
      or contributory patent infringement, then any patent licenses
      granted to You under this License for that Work shall terminate
      as of the date such litigation is filed.

   4. Redistribution. You may reproduce and distribute copies of the
      Work or Derivative Works thereof in any medium, with or without
      modifications, and in Source or Object form, provided that You
      meet the following conditions:

      (a) You must give any other recipients of the Work or
          Derivative Works a copy of this License; and

      (b) You must cause any modified files to carry prominent notices
          stating that You changed the files; and

      (c) You must retain, in the Source form of any Derivative Works
          that You distribute, all copyright, patent, trademark, and
          attribution notices from the Source form of the Work,
          excluding those notices that do not pertain to any part of
          the Derivative Works; and

      (d) If the Work includes a "NOTICE" text file as part of its
          distribution, then any Derivative Works that You distribute must
          include a readable copy of the attribution notices contained
          within such NOTICE file, excluding those notices that do not
          pertain to any part of the Derivative Works, in at least one
          of the following places: within a NOTICE text file distributed
          as part of the Derivative Works; within the Source form or
          documentation, if provided along with the Derivative Works; or,
          within a display generated by the Derivative Works, if and
          wherever such third-party notices normally appear. The contents
          of the NOTICE file are for informational purposes only and
          do not modify the License. You may add Your own attribution
          notices within Derivative Works that You distribute, alongside
          or as an addendum to the NOTICE text from the Work, provided
          that such additional attribution notices cannot be construed
          as modifying the License.

      You may add Your own copyright statement to Your modifications and
      may provide additional or different license terms and conditions
      for use, reproduction, or distribution of Your modifications, or
      for any such Derivative Works as a whole, provided Your use,
      reproduction, and distribution of the Work otherwise complies with
      the conditions stated in this License.

   5. Submission of Contributions. Unless You explicitly state otherwise,
      any Contribution intentionally submitted for inclusion in the Work
      by You to the Licensor shall be under the terms and conditions of
      this License, without any additional terms or conditions.
      Notwithstanding the above, nothing herein shall supersede or modify
      the terms of any separate license agreement you may have executed
      with Licensor regarding such Contributions.

   6. Trademarks. This License does not grant permission to use the trade
      names, trademarks, service marks, or product names of the Licensor,
      except as required for reasonable and customary use in describing the
      origin of the Work and reproducing the content of the NOTICE file.

   7. Disclaimer of Warranty. Unless required by applicable law or
      agreed to in writing, Licensor provides the Work (and each
      Contributor provides its Contributions) on an "AS IS" BASIS,
      WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
      implied, including, without limitation, any warranties or conditions
      of TITLE, NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A
      PARTICULAR PURPOSE. You are solely responsible for determining the
      appropriateness of using or redistributing the Work and assume any
      risks associated with Your exercise of permissions under this License.

   8. Limitation of Liability. In no event and under no legal theory,
      whether in tort (including negligence), contract, or otherwise,
      unless required by applicable law (such as deliberate and grossly
      negligent acts) or agreed to in writing, shall any Contributor be
      liable to You for damages, including any direct, indirect, special,
      incidental, or consequential damages of any character arising as a
      result of this License or out of the use or inability to use the
      Work (including but not limited to damages for loss of goodwill,
      work stoppage, computer failure or malfunction, or any and all
      other commercial damages or losses), even if such Contributor
      has been advised of the possibility of such damages.

   9. Accepting Warranty or Additional Liability. While redistributing
      the Work or Derivative Works thereof, You may choose to offer,
      and charge a fee for, acceptance of support, warranty, indemnity,
      or other liability obligations and/or rights consistent with this
      License. However, in accepting such obligations, You may act only
      on Your own behalf and on Your sole responsibility, not on behalf
      of any other Contributor, and only if You agree to indemnify,
      defend, and hold each Contributor harmless for any liability
      incurred by, or claims asserted against, such Contributor by reason
      of your accepting any such warranty or additional liability.

   END OF TERMS AND CONDITIONS

   Copyright 2022 Joe Bell

   Licensed under the Apache License, Version 2.0 (the "License");
   you may not use this file except in compliance with the License.
   You may obtain a copy of the License at

       http://www.apache.org/licenses/LICENSE-2.0

   Unless required by applicable law or agreed to in writing, software
   distributed under the License is distributed on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
   See the License for the specific language governing permissions and
   limitations under the License.
````

#### Text F: ISC (from `d3-array` 3.2.5, `LICENSE`; 9 packages)

````text
Copyright 2010-2026 Mike Bostock

Permission to use, copy, modify, and/or distribute this software for any purpose
with or without fee is hereby granted, provided that the above copyright notice
and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES WITH
REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF MERCHANTABILITY AND
FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL, DIRECT,
INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS
OF USE, DATA OR PROFITS, WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER
TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE OF
THIS SOFTWARE.
````

#### Text G: MIT (from `decimal.js-light` 2.5.1, `LICENCE.md`; 1 package)

````text
The MIT Expat Licence.

Copyright (c) 2020 Michael Mclaughlin

Permission is hereby granted, free of charge, to any person obtaining
a copy of this software and associated documentation files (the
'Software'), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish,
distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject to
the following conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED 'AS IS', WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.
IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,
TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
````

#### Text H: MIT (from `eventemitter3` 5.0.4, `LICENSE`; 10 packages)

````text
The MIT License (MIT)

Copyright (c) 2014 Arnout Kazemier

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
````

#### Text I: MIT (from `html-url-attributes` 3.0.1, `license`; 5 packages)

````text
(The MIT License)

Copyright (c) Titus Wormer

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
````

#### Text J: ISC (from `lucide-react` 1.87.0, `LICENSE`; 1 package)

````text
ISC License

Copyright (c) 2026 Lucide Icons and Contributors

Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

---

The following Lucide icons are derived from the Feather project:

airplay, alert-circle, alert-octagon, alert-triangle, aperture, arrow-down-circle, arrow-down-left, arrow-down-right, arrow-down, arrow-left-circle, arrow-left, arrow-right-circle, arrow-right, arrow-up-circle, arrow-up-left, arrow-up-right, arrow-up, at-sign, calendar, cast, check, chevron-down, chevron-left, chevron-right, chevron-up, chevrons-down, chevrons-left, chevrons-right, chevrons-up, circle, clipboard, clock, code, columns, command, compass, corner-down-left, corner-down-right, corner-left-down, corner-left-up, corner-right-down, corner-right-up, corner-up-left, corner-up-right, crosshair, database, divide-circle, divide-square, dollar-sign, download, external-link, feather, frown, hash, headphones, help-circle, info, italic, key, layout, life-buoy, link-2, link, loader, lock, log-in, log-out, maximize, meh, minimize, minimize-2, minus-circle, minus-square, minus, monitor, moon, more-horizontal, more-vertical, move, music, navigation-2, navigation, octagon, pause-circle, percent, plus-circle, plus-square, plus, power, radio, rss, search, server, share, shopping-bag, sidebar, smartphone, smile, square, table-2, tablet, target, terminal, trash-2, trash, triangle, tv, type, upload, x-circle, x-octagon, x-square, x, zoom-in, zoom-out

The MIT License (MIT) (for the icons listed above)

Copyright (c) 2013-present Cole Bemis

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
````

#### Text K: 0BSD (from `tslib` 2.9.1, `LICENSE.txt`; 1 package)

````text
Copyright (c) Microsoft Corporation.

Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES WITH
REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF MERCHANTABILITY
AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL, DIRECT,
INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM
LOSS OF USE, DATA OR PROFITS, WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR
OTHER TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR
PERFORMANCE OF THIS SOFTWARE.
````

#### Text L: MIT (from `unist-util-is` 6.0.1, `license`; 1 package)

````text
(The MIT license)

Copyright (c) 2015 Titus Wormer <tituswormer@gmail.com>

Permission is hereby granted, free of charge, to any person obtaining
a copy of this software and associated documentation files (the
'Software'), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish,
distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject to
the following conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED 'AS IS', WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.
IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,
TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
````

#### Text M: MIT AND ISC AND BSD-3-Clause (from `victory-vendor` 38.1.1, `LICENSE.txt`; 1 package)

````text
The MIT License (MIT)

Copyright (c) 2015-2026 Nearform.

Copyright (c) 2016-2020 Alexey Svetliakov <https://github.com/asvetliakov>,
snerks <https://github.com/snerks>, Krzysztof Cebula <https://github.com
Havret>, Vitaliy Polyanskiy <https://github.com/alreadyExisted>, James Lismore
<https://github.com/jlismore>, Stack Builders <https://github.com
stackbuilders>, Esteban Ibarra <https://github.com/ibarrae>, Dominic Lee
<https://github.com/dominictwlee>, Dave Vedder <https://github.com
veddermatic>, Alec Flett <https://github.com/alecf> and potentially other
DefinitelyTyped contributors.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

================================================================================
Third-party software
================================================================================

`victory-vendor` bundles transpiled copies of the following libraries in
`lib-vendor/` (used by the CommonJS build). Their licenses are reproduced
below. The original license file for each library is also available at
`lib-vendor/<library>/LICENSE`.

--------------------------------------------------------------------------------
d3-array (ISC), d3-color (ISC), d3-format (ISC), d3-interpolate (ISC),
d3-path (ISC), d3-scale (ISC), d3-shape (ISC), d3-time (ISC),
d3-time-format (ISC), d3-timer (ISC), internmap (ISC)
--------------------------------------------------------------------------------

Copyright 2010-2022 Mike Bostock
Copyright 2010-2021 Mike Bostock
Copyright 2015-2021 Mike Bostock
Copyright 2021 Mike Bostock

Permission to use, copy, modify, and/or distribute this software for any purpose
with or without fee is hereby granted, provided that the above copyright notice
and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES WITH
REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF MERCHANTABILITY AND
FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL, DIRECT,
INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS
OF USE, DATA OR PROFITS, WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER
TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE OF
THIS SOFTWARE.

--------------------------------------------------------------------------------
d3-ease (BSD-3-Clause)
--------------------------------------------------------------------------------

Copyright 2010-2021 Mike Bostock
Copyright 2001 Robert Penner
All rights reserved.

Redistribution and use in source and binary forms, with or without modification,
are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.

* Neither the name of the author nor the names of contributors may be used to
  endorse or promote products derived from this software without specific prior
  written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR
ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON
ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

--------------------------------------------------------------------------------
d3-voronoi (BSD-3-Clause)
--------------------------------------------------------------------------------

Copyright 2010-2016 Mike Bostock
All rights reserved.

Redistribution and use in source and binary forms, with or without modification,
are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.

* Neither the name of the author nor the names of contributors may be used to
  endorse or promote products derived from this software without specific prior
  written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR
ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON
ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

Copyright (C) 2010-2013 Raymond Hill
https://github.com/gorhill/Javascript-Voronoi

Licensed under The MIT License
http://en.wikipedia.org/wiki/MIT_License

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
````

### CSS of the production build

The stylesheet of the production build (`index-*.css`) is generated from `apps/frontend/src/index.css`, which imports `tailwindcss`, `tw-animate-css` and the two font stylesheets. In a production build made from the lock file, the stylesheet begins with the banner `/*! tailwindcss v4.3.5 | MIT License | https://tailwindcss.com */` and contains the `@keyframes` of `tw-animate-css`. Neither package appears in the JavaScript source maps above, so they are listed here:

- `tailwindcss` 4.3.5 (MIT), Copyright (c) Tailwind Labs, Inc.: the licence file of the package is identical to the text given under Scalar above (the `LICENSE` of `tailwindlabs/tailwindcss` at the tag `v4.3.5`). Parts of its generated CSS may derive from other projects that the stylesheet carries no separate notice for; those are not covered.
- `tw-animate-css` 1.4.0 (MIT), Copyright (c) 2025 Wombosvideo: the text below is the `LICENSE` of the package.

```text
MIT License

Copyright (c) 2025 Wombosvideo

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## GitHub CLI (`gh`)

- Version: pinned in `scripts/tools/gh-pin.json` (the same file records the SHA-256 the build checks).
- Source: https://github.com/cli/cli
- Licence: MIT

```text
MIT License

Copyright (c) 2019 GitHub Inc.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Inter

- Package: `@fontsource-variable/inter` 5.3.1 (the `.woff2` files of the variable font, bundled into the web interface)
- Source: https://github.com/rsms/inter
- Licence: SIL Open Font License, Version 1.1
- Copyright 2016 The Inter Project Authors (https://github.com/rsms/inter)

## JetBrains Mono

- Package: `@fontsource-variable/jetbrains-mono` 5.3.1 (the `.woff2` files of the variable font, bundled into the web interface)
- Source: https://github.com/JetBrains/JetBrainsMono
- Licence: SIL Open Font License, Version 1.1
- Copyright 2020 The JetBrains Mono Project Authors (https://github.com/JetBrains/JetBrainsMono)

## SIL Open Font License, Version 1.1

Both fonts are licensed under this text.

```text
SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007
-----------------------------------------------------------

PREAMBLE
The goals of the Open Font License (OFL) are to stimulate worldwide
development of collaborative font projects, to support the font creation
efforts of academic and linguistic communities, and to provide a free and
open framework in which fonts may be shared and improved in partnership
with others.

The OFL allows the licensed fonts to be used, studied, modified and
redistributed freely as long as they are not sold by themselves. The
fonts, including any derivative works, can be bundled, embedded,
redistributed and/or sold with any software provided that any reserved
names are not used by derivative works. The fonts and derivatives,
however, cannot be released under any other type of license. The
requirement for fonts to remain under this license does not apply
to any document created using the fonts or their derivatives.

DEFINITIONS
"Font Software" refers to the set of files released by the Copyright
Holder(s) under this license and clearly marked as such. This may
include source files, build scripts and documentation.

"Reserved Font Name" refers to any names specified as such after the
copyright statement(s).

"Original Version" refers to the collection of Font Software components as
distributed by the Copyright Holder(s).

"Modified Version" refers to any derivative made by adding to, deleting,
or substituting -- in part or in whole -- any of the components of the
Original Version, by changing formats or by porting the Font Software to a
new environment.

"Author" refers to any designer, engineer, programmer, technical
writer or other person who contributed to the Font Software.

PERMISSION & CONDITIONS
Permission is hereby granted, free of charge, to any person obtaining
a copy of the Font Software, to use, study, copy, merge, embed, modify,
redistribute, and sell modified and unmodified copies of the Font
Software, subject to the following conditions:

1) Neither the Font Software nor any of its individual components,
in Original or Modified Versions, may be sold by itself.

2) Original or Modified Versions of the Font Software may be bundled,
redistributed and/or sold with any software, provided that each copy
contains the above copyright notice and this license. These can be
included either as stand-alone text files, human-readable headers or
in the appropriate machine-readable metadata fields within text or
binary files as long as those fields can be easily viewed by the user.

3) No Modified Version of the Font Software may use the Reserved Font
Name(s) unless explicit written permission is granted by the corresponding
Copyright Holder. This restriction only applies to the primary font name as
presented to the users.

4) The name(s) of the Copyright Holder(s) or the Author(s) of the Font
Software shall not be used to promote, endorse or advertise any
Modified Version, except to acknowledge the contribution(s) of the
Copyright Holder(s) and the Author(s) or with their explicit written
permission.

5) The Font Software, modified or unmodified, in part or in whole,
must be distributed entirely under this license, and must not be
distributed under any other license. The requirement for fonts to
remain under this license does not apply to any document created
using the Font Software.

TERMINATION
This license becomes null and void if any of the above conditions are
not met.

DISCLAIMER
THE FONT SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO ANY WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL THE
COPYRIGHT HOLDER BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
INCLUDING ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL
DAMAGES, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF THE USE OR INABILITY TO USE THE FONT SOFTWARE OR FROM
OTHER DEALINGS IN THE FONT SOFTWARE.
```

## What this file does not cover

This file lists what was found by the checks described in each section, at the versions named there. It is not a statement that the notices are complete or sufficient. Not covered:

- The `THIRD-PARTY-NOTICES.TXT` files of the NuGet packages from Microsoft (see the Microsoft .NET libraries section), which the release does not ship.
- Code in the JavaScript that `Scalar.AspNetCore` embeds that carries no notice of its own (the notices found in it are listed in the Scalar section), and any notice in the other NuGet packages beyond the licence file named for each.
- The licences of the Serilog.Sinks.File text, compared only by its heading with the Serilog text.
- Whether the built `SessionInsights-Setup.exe` shows the notices that the Inno Setup License requires.
- Build and test tools (Vite, the .NET SDK, xunit and others): they are not shipped in the release. Code that these and the generated CSS may carry without a notice of its own is not covered; the application's own code is not third-party code.
- The tray and the scripts that the release archive ships next to the application (PowerShell), and the Sigstore trusted root that is shipped with the GitHub CLI (`trusted_root.jsonl`).
- Changes after the versions named in each section: the lists follow `Directory.Packages.props`, the `packages.lock.json` files and `pnpm-lock.yaml`, and nothing checks them against this file except the runtime version check described under the .NET runtime.
