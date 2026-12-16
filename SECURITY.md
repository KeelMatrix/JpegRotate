# Security Policy

## Reporting a Vulnerability

Use the private [GitHub vulnerability reporting form](https://github.com/KeelMatrix/JpegRotate/security/advisories/new) when it is available. Keep vulnerability details out of public issues. Use [GitHub Issues](https://github.com/KeelMatrix/JpegRotate/issues) for ordinary bugs.

Include the affected package version or commit, the operating system and .NET version, reproduction steps with a minimized synthetic example, and the potential impact. Keep confidential images and metadata out of reports.

## Supported Versions

Before the first public release, there is no supported NuGet release. After publication, security fixes target the latest stable release.

## Input handling

The library checks the entire JPEG and its scan boundaries within the configured admission limits. It treats codec warnings as errors, suppresses raw codec diagnostics and omits image and metadata bytes from failure messages. It performs no file, network, process or telemetry operations.

The memory estimate is scoped to each call. Hosts control aggregate concurrency and can isolate calls in a process with external time and memory limits. Cancellation may wait for a codec phase to return. ICC profile bytes are preserved after validating their JPEG chunk packaging. Treat the profile as untrusted data and evaluate it separately for privacy and intended use.
