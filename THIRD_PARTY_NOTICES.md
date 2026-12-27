# Third Party Notices

This project uses open source software components from the .NET ecosystem.
This repository contains only the source code of this project. The build downloads the components from
[NuGet](https://www.nuget.org), where you find the license of each package.
All packages are listed in [`Directory.Packages.props`](Directory.Packages.props).

## Earlier version of this project

Parts of this project were first published under the Apache License 2.0:

Copyright 2024 Kai Schmid, Ramona Glötter, Nick Maier, Timothy Schenk, Harfmann Henri, Simon Jell

The files have been changed since then. The license text is in [LICENSES/Apache-2.0.txt](LICENSES/Apache-2.0.txt).

## Packages

- Most packages are licensed under MIT, Apache-2.0, BSD-3-Clause or the PostgreSQL License, for example .NET,
  Entity Framework Core, MediatR 12.5.0, MailKit, Quartz.NET, OpenSearch.Client, Minio and Npgsql.
- **libsignal-protocol-dotnet** and **curve25519-dotnet** (encryption between app and API) are licensed under the GPL-3.0.
- **SixLabors.ImageSharp** is licensed under the Six Labors Split License. For open source projects this is the Apache License 2.0.
- **QuestPDF** (PDF files) is not open source. See below.

## QuestPDF

QuestPDF is free for open source projects, individuals, charitable organisations and companies with an annual revenue under
1 million US dollars. **Public authorities and publicly traded companies need a paid license.**
Please check the [QuestPDF license](https://www.questpdf.com/license/community.html) before you use the API.

Additional permission under section 7 of the GNU AGPL version 3: If you modify this program, or any covered work, by linking
or combining it with QuestPDF (or a modified version of that library), the copyright holders of this program grant you
additional permission to convey the resulting work. This permission covers only the code of this program.
It does not cover code of third parties, for example libsignal-protocol-dotnet.
