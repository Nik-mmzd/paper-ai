# Third-party notices

Paper AI is licensed under the GNU LGPL 3.0 or later (see `COPYING` and `COPYING.LESSER`); the plugin contract
(`PaperAi.Plugin.Abstractions`) is licensed under the MIT license. The portable build includes the components below,
each under its own license. Versions are those of the release this file comes with.

## Components

| Component | License | Copyright | Project |
|---|---|---|---|
| .NET runtime, Windows Desktop, ASP.NET Core components, Microsoft.Extensions.*, Microsoft.Data.Sqlite, Microsoft.JSInterop, System.Memory.Data | MIT | .NET Foundation and Contributors; Microsoft Corporation | https://github.com/dotnet |
| Microsoft.AspNetCore.Components.WebView.Wpf | MIT | .NET Foundation and Contributors | https://github.com/dotnet/maui |
| Microsoft.Web.WebView2 (SDK) | BSD-style, text below | Microsoft Corporation | https://aka.ms/webview |
| System.ClientModel | MIT | Microsoft Corporation | https://github.com/Azure/azure-sdk-for-net |
| OpenAI .NET library | MIT | OpenAI | https://github.com/openai/openai-dotnet |
| AngleSharp | MIT | AngleSharp contributors | https://anglesharp.github.io/ |
| AngleSharp.XPath | MIT | Denis Ivanov | https://github.com/AngleSharp/AngleSharp.XPath |
| CodeHollow.FeedReader | MIT | Armin Reiter | https://github.com/arminreiter/FeedReader |
| H.NotifyIcon, H.GeneratedIcons.System.Drawing | MIT | HavenDV | https://github.com/HavenDV/H.NotifyIcon |
| WTelegramClient (Telegram plugin) | MIT | Wizou | https://github.com/wiz0u/WTelegramClient |
| Dapper | Apache-2.0 | Sam Saffron, Marc Gravell, Nick Craver | https://github.com/DapperLib/Dapper |
| Serilog, Serilog.Sinks.File, Serilog.Sinks.Console, Serilog.Extensions.Logging | Apache-2.0 | Serilog Contributors | https://serilog.net/ |
| SmartReader | Apache-2.0 | Gabriele Tomassetti | https://github.com/strumenta/SmartReader |
| SQLitePCLRaw | Apache-2.0 | Eric Sink | https://github.com/ericsink/SQLitePCL.raw |
| SQLite | Public domain | — | https://sqlite.org/ |
| Scriban | BSD-2-Clause | Alexandre Mutel | https://github.com/scriban/scriban |
| PT Serif, PT Sans fonts (in `templates\*\fonts`) | SIL Open Font License 1.1, full text next to the fonts | ParaType Inc. | https://www.paratype.com/ |

The Microsoft WebView2 Runtime itself is not part of Paper AI: it is a component of Windows installed separately.

## MIT License

Applies to the components marked MIT above, each with its own copyright line.

```
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## Apache License 2.0

Applies to the components marked Apache-2.0 above. Full text: https://www.apache.org/licenses/LICENSE-2.0

```
Licensed under the Apache License, Version 2.0 (the "License"); you may not use this file except in compliance with
the License. You may obtain a copy of the License at http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software distributed under the License is distributed on
an "AS IS" BASIS, WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied. See the License for the
specific language governing permissions and limitations under the License.
```

## BSD 2-Clause License (Scriban)

```
Copyright (c) Alexandre Mutel. All rights reserved.

Redistribution and use in source and binary forms, with or without modification, are permitted provided that the
following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following
   disclaimer.
2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following
   disclaimer in the documentation and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES,
INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY,
WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Microsoft.Web.WebView2

```
Copyright (C) Microsoft Corporation. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

   * Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.
   * Redistributions in binary form must reproduce the above
copyright notice, this list of conditions and the following disclaimer
in the documentation and/or other materials provided with the
distribution.
   * The name of Microsoft Corporation, or the names of its contributors 
may not be used to endorse or promote products derived from this
software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```
