# Third-Party Notices

Vigilance Sentinel has **zero external runtime dependencies**.  All functionality is provided by the .NET Base Class Library (BCL).

## Test Dependencies

The following packages are used in the test project only and are not included in published builds:

Package | Version | License | Copyright
--------|---------|---------|----------
Microsoft.NET.Test.Sdk | 17.x | MIT | Copyright (c) Microsoft Corporation
xunit | 2.x | Apache-2.0 | Copyright (c) .NET Foundation
xunit.runner.visualstudio | 2.x | Apache-2.0 | Copyright (c) .NET Foundation
coverlet.collector | 6.x | MIT | Copyright (c) Toni Solarin-Sodara

## Transitive Dependency Pins

The following packages are pinned in `Directory.Build.props` to resolve known vulnerabilities in transitive dependencies pulled in by the test framework:

Package | Pinned Version | Reason
--------|---------------|-------
System.Net.Http | 4.3.4 | Patches [GHSA-7jgj-8wvc-jh57](https://github.com/advisories/GHSA-7jgj-8wvc-jh57)
System.Text.RegularExpressions | 4.3.1 | Patches [GHSA-cmhx-cq75-c4mj](https://github.com/advisories/GHSA-cmhx-cq75-c4mj)
